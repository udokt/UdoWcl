// QR / barcode scanner interop for Blazor.
// Decoders, in order of preference:
//   1. native     - the browser's BarcodeDetector (ML Kit on Chrome for Android, Apple Vision on macOS
//                   Chrome/Edge), used when it supports every requested format.
//   2. zxing-wasm - zxing-cpp compiled to WebAssembly (self-hosted under lib/zxing-wasm). Also takes
//                   over at runtime if the native detector starts failing.
//   3. html5-qrcode - used only if neither of the above is available.
// Each element gets its own independent scanner instance, keyed by elementId.
// Rules: no exported function may throw or return a rejecting promise (that would
// terminate the Blazor circuit), and an instance is only stopped once it is running.
(function () {
    const scanners = {};   // elementId -> entry
    const STATE_NOT_STARTED = 1, STATE_SCANNING = 2, STATE_PAUSED = 3;

    const log  = (...a) => console.log  ("[qrScanner]", ...a);
    const warn = (...a) => console.warn ("[qrScanner]", ...a);
    const err  = (...a) => console.error("[qrScanner]", ...a);

    // App.razor passes the fingerprinted .wasm URL on this script tag; otherwise use the plain path.
    const WASM_URL = (function () {
        try {
            const tagUrl = document.currentScript && document.currentScript.getAttribute("data-zxing-wasm");
            return new URL(tagUrl || "lib/zxing-wasm/3.1.5/zxing_reader.wasm", document.baseURI).href;
        } catch (_) { return "lib/zxing-wasm/3.1.5/zxing_reader.wasm"; }
    })();

    const PREF_KEY = "qrScanner.cameraId";
    const getPref = () => { try { return localStorage.getItem(PREF_KEY) || ""; } catch (_) { return ""; } };
    const setPref = id => { try { id ? localStorage.setItem(PREF_KEY, id) : localStorage.removeItem(PREF_KEY); } catch (_) {} };

    // Support kill switch: localStorage["qrScanner.engine"] = "zxing" disables the native detector on that device.
    const nativeDisabledByUser = () => { try { return localStorage.getItem("qrScanner.engine") === "zxing"; } catch (_) { return false; } };

    const FPS = 15;
    const MIN_BOX = 50;            // html5-qrcode rejects a scan box smaller than 50px
    const MAX_DECODE_EDGE = 1024;  // larger crops are downscaled before decoding to bound CPU per frame

    // preferUrl mode (receipts): some receipts print a second, non-URL QR ("QRCODE MOBILE ΕΦΑΡΜΟΓΗΣ")
    // next to the tax QR the server needs. Decode several codes per frame, pick the https one, and only
    // fall back to a non-URL code once it has been the only thing in view for NON_URL_GRACE_MS.
    const MAX_SYMBOLS_PREFER_URL = 4;
    const NON_URL_GRACE_MS = 1500;
    const NON_URL_GAP_MS = 1000;   // a sighting gap longer than this restarts the grace window
    const isHttpsUrl = text => {
        try { return new URL(String(text).trim()).protocol === "https:"; } catch (_) { return false; }
    };

    // The scan box is sized from the rendered video (CSS px), so it scales across phones and tablets.
    // Square for QR codes; wide for 1D barcodes such as the EAN-13 member cards.
    // Never smaller than the previous fixed 250px (when it fits), so small phone videos don't regress.
    const squareBox = (w, h) => {
        const edge = Math.min(w, h);
        const s = Math.max(MIN_BOX, Math.min(250, edge), Math.floor(edge * 0.85));
        return { width: s, height: s };
    };
    const wideBox = (w, h) => ({
        width:  Math.max(MIN_BOX, Math.floor(w * 0.8)),
        height: Math.max(MIN_BOX, Math.floor(h * 0.4))
    });

    const buildConfig = (wide, videoConstraints) => {
        const config = { fps: FPS, qrbox: wide ? wideBox : squareBox };
        if (videoConstraints) config.videoConstraints = videoConstraints;
        return config;
    };
    // 1080p: the dense AADE tax QR (version 7+) needs more pixels per module than 720p gives.
    // "ideal" is only a hint - cameras without 1080p get their closest mode. The square receipt crop
    // (85% of 1080 = 918px) still fits under MAX_DECODE_EDGE, so per-frame decode cost barely changes.
    const hdSize = { width: { ideal: 1920 }, height: { ideal: 1080 } };

    // Public format names are the html5-qrcode ones (Pos.razor passes these); mapped for zxing-wasm
    // and for the native BarcodeDetector.
    const ZXING_FORMATS = {
        QR_CODE: "QRCode", EAN_13: "EAN13", EAN_8: "EAN8", UPC_A: "UPCA", UPC_E: "UPCE",
        CODE_128: "Code128", CODE_39: "Code39", CODE_93: "Code93", CODABAR: "Codabar",
        ITF: "ITF", DATA_MATRIX: "DataMatrix", PDF_417: "PDF417", AZTEC: "Aztec"
    };
    const NATIVE_FORMATS = {
        QR_CODE: "qr_code", EAN_13: "ean_13", EAN_8: "ean_8", UPC_A: "upc_a", UPC_E: "upc_e",
        CODE_128: "code_128", CODE_39: "code_39", CODE_93: "code_93", CODABAR: "codabar",
        ITF: "itf", DATA_MATRIX: "data_matrix", PDF_417: "pdf417", AZTEC: "aztec"
    };

    // ── native BarcodeDetector (Shape Detection API) ──────────────────────────────────────
    const NATIVE_MAX_ERRORS = 3;  // consecutive detect() failures before switching to zxing-wasm
    let nativeBroken = false;     // set once the native detector has failed at runtime on this page
    let nativeSupported = null;   // Promise<string[]>

    // Returns a BarcodeDetector for the requested formats, or null when the browser has none or
    // can't read every requested format (a partial match would silently drop e.g. member-card EANs).
    async function getNativeDetector(names) {
        if (nativeBroken || nativeDisabledByUser() || typeof window.BarcodeDetector !== "function") return null;
        try {
            nativeSupported = nativeSupported || Promise.resolve(window.BarcodeDetector.getSupportedFormats())
                .then(f => Array.isArray(f) ? f : [], () => []);
            const supported = await nativeSupported;
            const wanted = names.map(n => NATIVE_FORMATS[n]);
            if (wanted.length === 0 || wanted.some(f => !f || !supported.includes(f))) {
                log("Native detector unavailable for " + names.join(",") + " (supported: " + (supported.join(",") || "none") + ")");
                return null;
            }
            return new window.BarcodeDetector({ formats: wanted });
        } catch (e) {
            warn("Native detector init failed - using zxing-wasm:", e);
            return null;
        }
    }

    // ── zxing-wasm loading (once per page; falls back to html5-qrcode on failure) ──────────
    let decoderReady = null;   // Promise<boolean>
    function ensureDecoder() {
        if (decoderReady) return decoderReady;
        decoderReady = (async () => {
            if (!window.ZXingWASM || typeof window.ZXingWASM.prepareZXingModule !== "function") {
                warn("zxing-wasm script not loaded - using html5-qrcode.");
                return false;
            }
            try {
                const t0 = performance.now();
                await window.ZXingWASM.prepareZXingModule({
                    overrides: {
                        // Self-hosted: without this the library silently fetches the .wasm from jsDelivr.
                        locateFile: (path, prefix) => path.endsWith(".wasm") ? WASM_URL : prefix + path
                    },
                    fireImmediately: true
                });
                log("zxing-wasm " + window.ZXingWASM.ZXING_WASM_VERSION + " ready in " + Math.round(performance.now() - t0) + "ms");
                return true;
            } catch (e) {
                warn("zxing-wasm failed to load - using html5-qrcode:", e);
                return false;
            }
        })();
        return decoderReady;
    }

    // ── frame scanner: same surface as the Html5Qrcode methods used below ─────────────────
    // Decodes with the native detector when given one, otherwise (or once it fails) with zxing-wasm.
    class FrameScanner {
        constructor(elementId, zxingFormats, preferUrl, nativeDetector) {
            this._host = document.getElementById(elementId);
            this._elementId = elementId;
            this._preferUrl = !!preferUrl;
            this._native = nativeDetector || null;
            this._nativeErrors = 0;
            this._zxingMissingLogged = false;
            this._options = { formats: zxingFormats, tryHarder: true,
                              maxNumberOfSymbols: preferUrl ? MAX_SYMBOLS_PREFER_URL : 1 };
            this._state = STATE_NOT_STARTED;
            this._stream = null;
            this._timer = null;
            this._wrap = null;
            this._video = null;
            this._overlay = null;
            this._canvas = null;
            this._ctx = null;
            this._decodeErrorLogged = false;
        }

        async start(camera, config, onSuccess) {
            const video = config.videoConstraints
                || (typeof camera === "string" ? { deviceId: { exact: camera } } : camera);
            const stream = await navigator.mediaDevices.getUserMedia({ video, audio: false });
            try {
                const wrap = document.createElement("div");
                wrap.style.cssText = "position:relative;width:100%;overflow:hidden;line-height:0;";

                const v = document.createElement("video");
                // iOS Safari only plays inline, muted video without a user gesture.
                v.setAttribute("playsinline", "");
                v.setAttribute("muted", "");
                v.setAttribute("autoplay", "");
                v.muted = true;
                v.playsInline = true;
                v.style.cssText = "display:block;width:100%;height:auto;";

                const overlay = document.createElement("div");
                overlay.style.cssText = "position:absolute;pointer-events:none;box-sizing:border-box;" +
                    "border:2px solid rgba(255,255,255,.9);border-radius:8px;" +
                    "box-shadow:0 0 0 9999px rgba(0,0,0,.45);";

                wrap.appendChild(v);
                wrap.appendChild(overlay);
                this._host.appendChild(wrap);
                this._wrap = wrap; this._video = v; this._overlay = overlay; this._stream = stream;

                v.srcObject = stream;
                await v.play();
                if (!v.videoWidth) {
                    await new Promise((resolve, reject) => {
                        const t = setTimeout(() => reject(new Error("Camera produced no video")), 5000);
                        v.addEventListener("loadedmetadata", () => { clearTimeout(t); resolve(); }, { once: true });
                    });
                }
            } catch (e) {
                this._release();
                throw e;
            }

            this._qrbox = config.qrbox;
            this._interval = 1000 / (config.fps || FPS);
            this._onSuccess = onSuccess;
            this._canvas = document.createElement("canvas");
            this._ctx = this._canvas.getContext("2d", { willReadFrequently: true });
            this._state = STATE_SCANNING;
            this._tick();
        }

        // One decode in flight at a time; the next frame is scheduled only after it finishes.
        async _tick() {
            if (this._state !== STATE_SCANNING) return;
            const began = performance.now();
            try {
                const text = await this._decodeFrame();
                if (text && this._state === STATE_SCANNING) this._onSuccess(text);
            } catch (e) {
                if (!this._decodeErrorLogged) { this._decodeErrorLogged = true; warn("decode error:", e); }
            }
            if (this._state === STATE_SCANNING) {
                this._timer = setTimeout(() => this._tick(), Math.max(0, this._interval - (performance.now() - began)));
            }
        }

        async _decodeFrame() {
            const v = this._video;
            if (!v || v.readyState < 2 || !v.videoWidth) return null;
            const cw = v.clientWidth, ch = v.clientHeight;
            if (!cw || !ch) return null;   // hidden

            // Box in CSS px, recomputed every frame so rotation/resizes need no restart.
            const box = this._qrbox(cw, ch);
            const bw = Math.min(box.width, cw), bh = Math.min(box.height, ch);
            const ov = this._overlay.style;
            ov.width = bw + "px"; ov.height = bh + "px";
            ov.left = Math.round((cw - bw) / 2) + "px"; ov.top = Math.round((ch - bh) / 2) + "px";

            const scale = v.videoWidth / cw;
            const sw = Math.min(v.videoWidth,  Math.round(bw * scale));
            const sh = Math.min(v.videoHeight, Math.round(bh * scale));
            const sx = Math.round((v.videoWidth - sw) / 2), sy = Math.round((v.videoHeight - sh) / 2);
            const k = Math.min(1, MAX_DECODE_EDGE / Math.max(sw, sh));
            const dw = Math.max(1, Math.round(sw * k)), dh = Math.max(1, Math.round(sh * k));

            if (this._canvas.width !== dw) this._canvas.width = dw;
            if (this._canvas.height !== dh) this._canvas.height = dh;
            this._ctx.drawImage(v, sx, sy, sw, sh, 0, 0, dw, dh);

            const texts = this._native
                ? await this._detectNative()
                : await this._detectZxing(dw, dh);
            if (!texts || texts.length === 0) return null;
            return (this._preferUrl && texts.find(isHttpsUrl)) || texts[0];
        }

        async _detectNative() {
            try {
                const codes = await this._native.detect(this._canvas);
                this._nativeErrors = 0;
                return codes.map(c => c && c.rawValue).filter(Boolean);
            } catch (e) {
                if (++this._nativeErrors >= NATIVE_MAX_ERRORS) {
                    warn("Native detector failing [" + this._elementId + "] - switching to zxing-wasm:", e);
                    nativeBroken = true;   // later scanners on this page skip native too
                    this._native = null;
                }
                return null;
            }
        }

        async _detectZxing(dw, dh) {
            if (!(await ensureDecoder())) {
                if (!this._zxingMissingLogged) { this._zxingMissingLogged = true; err("zxing-wasm unavailable - cannot decode."); }
                return null;
            }
            const image = this._ctx.getImageData(0, 0, dw, dh);
            const results = await window.ZXingWASM.readBarcodes(image, this._options);
            return results.filter(r => r && r.text).map(r => r.text);
        }

        getState() { return this._state; }

        getRunningTrackSettings() {
            const track = this._stream && this._stream.getVideoTracks()[0];
            return track ? track.getSettings() : {};
        }

        async stop() {
            this._state = STATE_NOT_STARTED;
            clearTimeout(this._timer);
            this._release();
        }

        async clear() { this._release(); }

        _release() {
            try { if (this._stream) this._stream.getTracks().forEach(t => t.stop()); } catch (_) {}
            this._stream = null;
            try { if (this._video) { this._video.pause(); this._video.srcObject = null; } } catch (_) {}
            try { if (this._wrap && this._wrap.parentNode) this._wrap.parentNode.removeChild(this._wrap); } catch (_) {}
            this._wrap = this._video = this._overlay = null;
        }
    }

    // Restart requests queued by an orientation change; stop()/start() cancel them.
    const pendingRestarts = {};

    function report(entry, message) {
        try {
            if (entry.dotNetRef) {
                entry.dotNetRef.invokeMethodAsync("OnQrError", message).catch(() => {});
            }
        } catch (_) {}
    }

    async function safeStop(instance) {
        try {
            const state = instance.getState();
            if (state === STATE_SCANNING || state === STATE_PAUSED) {
                await instance.stop();
            }
        } catch (e) { warn("stop error:", e); }
        try { await instance.clear(); } catch (_) {}
    }

    // Waits for any in-flight start() to settle, then stops. Never rejects.
    function teardown(entry) {
        if (entry.teardown) return entry.teardown;
        entry.locked = true;
        entry.cancelled = true;
        entry.teardown = (async () => {
            try { await entry.startPromise; } catch (_) {}
            if (entry.instance) await safeStop(entry.instance);
            if (scanners[entry.elementId] === entry) delete scanners[entry.elementId];
        })();
        return entry.teardown;
    }

    // True while a non-URL code should be held back in preferUrl mode (still inside its grace window).
    function holdNonUrl(entry, decodedText) {
        if (!entry.preferUrl || isHttpsUrl(decodedText)) return false;
        const now = performance.now();
        if (!entry.nonUrlSince || now - entry.nonUrlLast > NON_URL_GAP_MS) {
            entry.nonUrlSince = now;
            log("Non-URL code [" + entry.elementId + "] - waiting up to " + NON_URL_GRACE_MS + "ms for an https QR");
        }
        entry.nonUrlLast = now;
        return now - entry.nonUrlSince < NON_URL_GRACE_MS;
    }

    function onDecode(entry, decodedText) {
        if (entry.locked) return;      // drop every frame after the first decode
        if (holdNonUrl(entry, decodedText)) return;
        entry.locked = true;
        if (entry.engine === "native" && nativeBroken) entry.engine = "zxing-wasm";
        log("Decoded [" + entry.elementId + "] (" + entry.engine + "):", decodedText);

        teardown(entry).then(() => {
            try {
                if (entry.dotNetRef) {
                    entry.dotNetRef.invokeMethodAsync(entry.callbackMethod, decodedText)
                        .then(() => log(entry.callbackMethod + " OK [" + entry.elementId + "]"))
                        .catch(e => err(entry.callbackMethod + " invoke failed:", e));
                }
            } catch (e) { err("callback failed:", e); }
        });
    }

    // options: { preferUrl?: boolean } - see preferUrl mode above.
    function startInstance(elementId, dotNetReference, callbackMethod, formatNames, options) {
        try {
            const preferUrl = !!(options && options.preferUrl);
            log("startInstance()", elementId, "callback:", callbackMethod, "formats:", formatNames, "preferUrl:", preferUrl);

            if (!document.getElementById(elementId)) {
                err("Element #" + elementId + " NOT found in DOM - aborting.");
                return;
            }

            const names = formatNames || [];
            // Wide box when any 1D format is requested (e.g. the EAN-13 member cards).
            const wide = names.some(n => n !== "QR_CODE");

            const entry = { elementId, instance: null, dotNetRef: dotNetReference, callbackMethod,
                            locked: false, cancelled: false, live: false, startPromise: null, teardown: null,
                            engine: null, preferUrl, nonUrlSince: 0, nonUrlLast: 0,
                            args: [elementId, dotNetReference, callbackMethod, formatNames, options] };
            scanners[elementId] = entry;

            // Saved camera -> high-res rear -> basic rear -> basic front
            const attempts = [
                { label: "rear HD", camera: { facingMode: "environment" }, config: buildConfig(wide, { facingMode: "environment", ...hdSize }) },
                { label: "rear",    camera: { facingMode: "environment" }, config: buildConfig(wide) },
                { label: "front",   camera: { facingMode: "user" },        config: buildConfig(wide) }
            ];
            const preferred = getPref();
            if (preferred) {
                // HD first, then the same lens with no extra constraints, then the automatic cameras.
                attempts.unshift(
                    { label: "saved HD", camera: preferred, config: buildConfig(wide, { deviceId: { exact: preferred }, ...hdSize }) },
                    { label: "saved",    camera: preferred, config: buildConfig(wide) });
            }

            let createInstance = null;

            const attempt = async (i) => {
                if (entry.cancelled) return;
                const a = attempts[i];
                const instance = createInstance();
                entry.instance = instance;
                try {
                    await instance.start(a.camera, a.config,
                        text => onDecode(entry, text),
                        () => {});
                    log("Camera LIVE " + a.label + " [" + elementId + "] engine=" + entry.engine);
                    // "ideal" sizes are hints, so log what the browser actually delivered.
                    try {
                        const s = instance.getRunningTrackSettings();
                        log("Resolution [" + elementId + "]: " + s.width + "x" + s.height);
                    } catch (_) {}
                    entry.live = true;
                    // Camera labels are only available once permission is granted
                    if (!entry.cancelled) {
                        try { dotNetReference.invokeMethodAsync("OnCameraStarted").catch(() => {}); } catch (_) {}
                    }
                } catch (e) {
                    warn("Camera " + a.label + " failed [" + elementId + "]:", e && e.message ? e.message : e);
                    try { await instance.clear(); } catch (_) {}
                    if (i + 1 < attempts.length && !entry.cancelled) return attempt(i + 1);
                    throw e;
                }
            };

            entry.startPromise = (async () => {
                const zx = names.map(n => ZXING_FORMATS[n]).filter(f => f !== undefined);
                const native = await getNativeDetector(names);
                if (native) {
                    entry.engine = "native";
                    ensureDecoder();   // warm zxing-wasm in the background as the runtime fallback
                    createInstance = () => new FrameScanner(elementId, zx, preferUrl, native);
                } else if (await ensureDecoder()) {
                    entry.engine = "zxing-wasm";
                    createInstance = () => new FrameScanner(elementId, zx, preferUrl, null);
                } else if (typeof Html5Qrcode !== "undefined") {
                    // Names match Html5QrcodeSupportedFormats keys. Unknown names are ignored.
                    const formats = names
                        .map(n => Html5QrcodeSupportedFormats[n])
                        .filter(f => f !== undefined);
                    const instanceConfig = formats.length > 0
                        ? { verbose: false, formatsToSupport: formats }
                        : { verbose: false };
                    entry.engine = "html5-qrcode";
                    createInstance = () => new Html5Qrcode(elementId, instanceConfig);
                } else {
                    throw new Error("No barcode decoder available");
                }
                return attempt(0);
            })().catch(e => {
                err("All cameras failed [" + elementId + "]:", e);
                if (scanners[elementId] === entry) delete scanners[elementId];
                if (!entry.cancelled) {
                    report(entry, (e && e.name ? e.name + ": " : "") + (e && e.message ? e.message : String(e)));
                }
            });
        } catch (e) {
            err("startInstance threw [" + elementId + "]:", e);
            delete scanners[elementId];
            report({ dotNetRef: dotNetReference }, String(e && e.message ? e.message : e));
        }
    }

    // html5-qrcode computes its scan box only when the camera starts, so restart it after a rotation.
    // The native/zxing frame scanner resizes its box every frame and needs no restart.
    let rotateTimer = null;
    function onOrientationChange() {
        clearTimeout(rotateTimer);
        rotateTimer = setTimeout(() => {
            try {
                Object.values(scanners).forEach(entry => {
                    if (!entry.live || entry.locked || entry.engine !== "html5-qrcode") return;
                    const id = entry.elementId;
                    log("Orientation changed - restarting [" + id + "]");
                    pendingRestarts[id] = true;
                    teardown(entry).then(() => {
                        // Skip if stop()/start() ran meanwhile, or another scanner already owns the element.
                        if (!pendingRestarts[id] || scanners[id]) return;
                        delete pendingRestarts[id];
                        startInstance(...entry.args);
                    });
                });
            } catch (e) { err("orientation restart failed:", e); }
        }, 400);
    }
    try {
        if (screen.orientation && screen.orientation.addEventListener) {
            screen.orientation.addEventListener("change", onOrientationChange);
        }
        window.addEventListener("orientationchange", onOrientationChange);
    } catch (_) {}

    window.qrScanner = {

        start: function (elementId, dotNetReference, callbackMethod, formatNames, options) {
            try {
                callbackMethod = callbackMethod || "OnQrScanned";
                log("--- qrScanner.start() ---", elementId, "| callback:", callbackMethod);
                delete pendingRestarts[elementId];

                const existing = scanners[elementId];
                if (existing) {
                    warn("Scanner for [" + elementId + "] already running - stopping first.");
                    teardown(existing).then(() => startInstance(elementId, dotNetReference, callbackMethod, formatNames, options));
                    return;
                }
                startInstance(elementId, dotNetReference, callbackMethod, formatNames, options);
            } catch (e) { err("start failed:", e); }
        },

        stop: function (elementId) {
            try {
                if (elementId) {
                    delete pendingRestarts[elementId];
                    const entry = scanners[elementId];
                    if (entry) {
                        log("stop(" + elementId + ")");
                        teardown(entry);
                    }
                } else {
                    Object.keys(scanners).forEach(id => window.qrScanner.stop(id));
                }
            } catch (e) { err("stop failed:", e); }
        },

        stopAll: function () {
            try {
                log("stopAll() active:", Object.keys(scanners).join(", "));
                Object.keys(pendingRestarts).forEach(id => delete pendingRestarts[id]);
                Object.keys(scanners).forEach(id => window.qrScanner.stop(id));
            } catch (e) { err("stopAll failed:", e); }
        },

        // enumerateDevices() opens no stream, so it can't interrupt the running camera
        // (Html5Qrcode.getCameras() calls getUserMedia again, which can mute it on iOS).
        getCameras: async function () {
            try {
                const devices = await navigator.mediaDevices.enumerateDevices();
                return devices
                    .filter(d => d.kind === "videoinput" && d.deviceId)
                    .map((d, i) => ({ id: d.deviceId, label: d.label || ("Camera " + (i + 1)) }));
            } catch (e) { warn("getCameras failed:", e); return []; }
        },

        getPreferredCamera: function () { return getPref(); },

        setPreferredCamera: function (id) { setPref(id); },

        isActive: function (elementId) {
            return elementId in scanners;
        }
    };

})();