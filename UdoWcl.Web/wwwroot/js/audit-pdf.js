window.udowclPdf = {
    async downloadAuditReport(fileName, report) {
        if (!window.jspdf || !window.jspdf.jsPDF) {
            throw new Error("jsPDF is not loaded");
        }

        const { jsPDF } = window.jspdf;
        const doc = new jsPDF({ unit: "pt", format: "a4" });

        await registerFonts(doc);

        const page = {
            width: doc.internal.pageSize.getWidth(),
            height: doc.internal.pageSize.getHeight()
        };
        const margin = 48;
        const contentRight = page.width - margin;

        // Brand palette
        const brand = [179, 33, 33];        // #b32121
        const brandDark = [122, 20, 20];
        const ink = [26, 26, 26];
        const muted = [110, 110, 110];
        const hairline = [222, 222, 222];
        const sectionBg = [247, 243, 243];

        const setFill = c => doc.setFillColor(c[0], c[1], c[2]);
        const setText = c => doc.setTextColor(c[0], c[1], c[2]);
        const setDraw = c => doc.setDrawColor(c[0], c[1], c[2]);

        // ---- Header band -------------------------------------------------
        const bandHeight = 92;
        setFill(brand);
        doc.rect(0, 0, page.width, bandHeight, "F");
        // subtle darker accent strip at the very top
        setFill(brandDark);
        doc.rect(0, 0, page.width, 5, "F");

        doc.setFont("NotoSans", "bold");
        doc.setFontSize(18);
        setText([255, 255, 255]);
        doc.text(report.companyName || "", margin, 44);

        if (report.vat) {
            doc.setFont("NotoSans", "normal");
            doc.setFontSize(9.5);
            setText([255, 224, 224]);
            doc.text(report.vat, margin, 62);
        }

        // Report title block (right aligned, inside band)
        doc.setFont("NotoSans", "bold");
        doc.setFontSize(12);
        setText([255, 255, 255]);
        doc.text((report.title || "").toUpperCase(), contentRight, 40, { align: "right" });
        if (report.subtitle) {
            doc.setFont("NotoSans", "normal");
            doc.setFontSize(10);
            setText([255, 224, 224]);
            doc.text(report.subtitle, contentRight, 58, { align: "right" });
        }

        let y = bandHeight + 34;

        // ---- Sections ----------------------------------------------------
        for (const section of report.sections || []) {
            y = ensureSpace(doc, y, 70, page);

            // Section header bar
            const barH = 22;
            setFill(sectionBg);
            doc.rect(margin, y - 14, contentRight - margin, barH, "F");
            setFill(brand);
            doc.rect(margin, y - 14, 3.5, barH, "F"); // accent tab
            doc.setFont("NotoSans", "bold");
            doc.setFontSize(9.5);
            setText(brandDark);
            doc.text((section.title || "").toUpperCase(), margin + 12, y + 1.5, { baseline: "middle" });
            y += barH - 2;

            const badge = section.badge || null;

            doc.autoTable({
                startY: y,
                body: section.rows || [],
                theme: "plain",
                styles: {
                    font: "NotoSans",
                    fontSize: 10,
                    cellPadding: { top: 6, bottom: 6, left: 10, right: 10 },
                    textColor: ink,
                    lineColor: hairline,
                    lineWidth: { bottom: 0.5 }
                },
                alternateRowStyles: { fillColor: [251, 250, 250] },
                columnStyles: {
                    0: { cellWidth: 190, textColor: muted, font: "NotoSans", fontStyle: "normal" },
                    1: { halign: "right", font: "NotoSans", fontStyle: "bold" }
                },
                margin: { left: margin, right: margin },
                willDrawCell: data => {
                    if (badge && data.section === "body" &&
                        data.column.index === 1 && data.row.index === badge.row) {
                        // suppress default text; we draw a pill instead
                        data.cell.text = [];
                    }
                },
                didDrawCell: data => {
                    if (badge && data.section === "body" &&
                        data.column.index === 1 && data.row.index === badge.row) {
                        drawPill(doc, data.cell, badge);
                    }
                }
            });
            y = doc.lastAutoTable.finalY + 20;
        }

        // ---- Footnote ----------------------------------------------------
        if (report.footnote) {
            y = ensureSpace(doc, y, 60, page);
            setDraw(hairline);
            doc.setLineWidth(0.75);
            doc.line(margin, y - 8, contentRight, y - 8);
            doc.setFont("NotoSans", "normal");
            doc.setFontSize(8);
            setText(muted);
            const lines = doc.splitTextToSize(report.footnote, contentRight - margin);
            doc.text(lines, margin, y + 4);
        }

        // ---- Footer (page numbers) on every page -------------------------
        const pageCount = doc.internal.getNumberOfPages();
        for (let p = 1; p <= pageCount; p++) {
            doc.setPage(p);
            setDraw(hairline);
            doc.setLineWidth(0.5);
            doc.line(margin, page.height - 34, contentRight, page.height - 34);
            doc.setFont("NotoSans", "normal");
            doc.setFontSize(8);
            setText(muted);
            doc.text(report.title || "", margin, page.height - 20);
            doc.text(`${p} / ${pageCount}`, contentRight, page.height - 20, { align: "right" });
        }

        doc.save(fileName || "redemption-audit.pdf");
    }
};

function drawPill(doc, cell, badge) {
    const text = badge.text || "";
    doc.setFont("NotoSans", "bold");
    doc.setFontSize(9);
    const padX = 9;
    const textWidth = doc.getTextWidth(text);
    const pillW = textWidth + padX * 2;
    const pillH = 16;
    const x = cell.x + cell.width - cell.padding("right") - pillW;
    const y = cell.y + (cell.height - pillH) / 2;

    doc.setFillColor(badge.bg[0], badge.bg[1], badge.bg[2]);
    doc.roundedRect(x, y, pillW, pillH, 8, 8, "F");
    doc.setTextColor(badge.fg[0], badge.fg[1], badge.fg[2]);
    doc.text(text, x + pillW / 2, y + pillH / 2 + 0.5, { align: "center", baseline: "middle" });
}

function ensureSpace(doc, y, needed, page) {
    if (y + needed > page.height - 48) {
        doc.addPage();
        return 56;
    }
    return y;
}

let fontCache = {};

async function registerFonts(doc) {
    const regular = await loadFont("NotoSans-Regular.ttf");
    doc.addFileToVFS("NotoSans-Regular.ttf", regular);
    doc.addFont("NotoSans-Regular.ttf", "NotoSans", "normal");

    try {
        const bold = await loadFont("NotoSans-Bold.ttf");
        doc.addFileToVFS("NotoSans-Bold.ttf", bold);
        doc.addFont("NotoSans-Bold.ttf", "NotoSans", "bold");
    } catch {
        // Fall back to the regular face if the bold file is unavailable.
        doc.addFont("NotoSans-Regular.ttf", "NotoSans", "bold");
    }

    doc.setFont("NotoSans", "normal");
}

async function loadFont(file) {
    if (fontCache[file]) return fontCache[file];
    const base = document.querySelector("base")?.href || "/";
    const response = await fetch(new URL(`fonts/${file}`, base));
    if (!response.ok) throw new Error(`Font failed to load: ${file}`);
    const bytes = new Uint8Array(await response.arrayBuffer());
    let binary = "";
    const chunk = 0x8000;
    for (let i = 0; i < bytes.length; i += chunk) {
        binary += String.fromCharCode.apply(null, bytes.subarray(i, i + chunk));
    }
    fontCache[file] = btoa(binary);
    return fontCache[file];
}
