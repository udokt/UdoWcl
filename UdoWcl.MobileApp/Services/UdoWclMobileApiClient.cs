using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using UdoWcl.MobileApp.Messages;
using UdoWcl.MobileApp.Resources.Strings;
using CommunityToolkit.Mvvm.Messaging;
using System.Diagnostics;
using System.Net.Sockets;
using Polly;
using Polly.Retry;

namespace UdoWcl.MobileApp.Services;

public class UdoWclMobileApiClient : IMemberAuthApi, IContentInteractionApi, IScanApi
{
    private readonly HttpClient _http;
    private readonly ConnectivityService _connectivity;
    // token is attached per-request by AuthHeaderHandler (TokenService is source of truth)

    // Polly v8 pipeline for idempotent GETs: 3 retries, exponential backoff 1s/2s/4s.
    // Respects Retry-After on 429. Deliberate CT cancellations (page nav) are NOT retried.
    // NOTE: Non-idempotent POSTs use a separate _postRetryPipeline that only retries
    // on pre-send transport failures (connection/DNS errors) to avoid double-submits.
    private static readonly ResiliencePipeline<HttpResponseMessage> _retryPipeline =
        new ResiliencePipelineBuilder<HttpResponseMessage>()
            .AddRetry(new RetryStrategyOptions<HttpResponseMessage>
            {
                ShouldHandle = new PredicateBuilder<HttpResponseMessage>()
                    .Handle<HttpRequestException>()
                    .Handle<TaskCanceledException>(ex => ex.InnerException is TimeoutException)
                    .HandleResult(r => !r.IsSuccessStatusCode && (
                        (int)r.StatusCode >= 500 ||
                        r.StatusCode == System.Net.HttpStatusCode.RequestTimeout ||
                        r.StatusCode == System.Net.HttpStatusCode.TooManyRequests)),
                MaxRetryAttempts = 3,
                BackoffType = DelayBackoffType.Exponential,
                Delay = TimeSpan.FromSeconds(1),
                UseJitter = false,
                // Return null to use the default exponential delay; return a value to honour Retry-After.
                DelayGenerator = args =>
                {
                    try
                    {
                        if (args.Outcome.Result?.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
                        {
                            var ra = args.Outcome.Result.Headers.RetryAfter;
                            if (ra?.Delta.HasValue == true && ra.Delta.Value > TimeSpan.Zero)
                                return new ValueTask<TimeSpan?>(ra.Delta.Value);
                            if (ra?.Date.HasValue == true)
                            {
                                var rem = ra.Date.Value - DateTimeOffset.UtcNow;
                                if (rem > TimeSpan.Zero) return new ValueTask<TimeSpan?>(rem);
                            }
                        }
                    }
                    catch { }
                    return new ValueTask<TimeSpan?>((TimeSpan?)null);
                },
                OnRetry = args =>
                {
                    args.Outcome.Result?.Dispose();
                    return default;
                }
            })
            .Build();

    // POST pipeline: conservative retries (only on pre-send socket/DNS failures).
    private static readonly ResiliencePipeline<HttpResponseMessage> _postRetryPipeline =
        new ResiliencePipelineBuilder<HttpResponseMessage>()
            .AddRetry(new RetryStrategyOptions<HttpResponseMessage>
            {
                ShouldHandle = new PredicateBuilder<HttpResponseMessage>()
                    .Handle<HttpRequestException>(ex => IsPreSendSocketException(ex)),
                MaxRetryAttempts = 2,
                BackoffType = DelayBackoffType.Constant,
                Delay = TimeSpan.FromMilliseconds(500),
                UseJitter = false,
                OnRetry = args =>
                {
                    args.Outcome.Result?.Dispose();
                    return default;
                }
            })
            .Build();

    public UdoWclMobileApiClient(HttpClient http, ConnectivityService connectivity)
    {
        _http = http;
        _connectivity = connectivity;
    }

    private static bool IsPreSendSocketException(HttpRequestException ex)
    {
        try
        {
            var se = ex.InnerException as SocketException;
            if (se is null) return false;
            switch (se.SocketErrorCode)
            {
                case SocketError.ConnectionRefused:
                case SocketError.HostNotFound:
                case SocketError.HostUnreachable:
                case SocketError.NetworkUnreachable:
                case SocketError.TryAgain:
                    return true;
                default:
                    return false;
            }
        }
        catch { return false; }
    }

    // SetToken removed: TokenService is authoritative and AuthHeaderHandler attaches the header.

    // ── Version ──────────────────────────────────────────────────────────────

    public Task<ApiResult<VersionCheckResult>> CheckVersionAsync(CancellationToken ct = default)
    {
        var version = AppInfo.VersionString;
        var platform = DeviceInfo.Platform == DevicePlatform.Android ? "android" : "ios";
        return GetAsync($"api/version/check?version={version}&platform={platform}", AppJsonContext.Default.VersionCheckResult, ct);
    }

    // ── Legal Documents ───────────────────────────────────────────────────────

    public Task<ApiResult<LegalDocumentResult>> GetLegalDocumentAsync(string slug, CancellationToken ct = default) =>
        GetAsync($"api/legal/{slug}", AppJsonContext.Default.LegalDocumentResult, ct);

    public Task<ApiResult<SupportInfoResult>> GetSupportInfoAsync(int companyId, CancellationToken ct = default) =>
        GetAsync($"api/public/{companyId}/support-info", AppJsonContext.Default.SupportInfoResult, ct);

    // ── Auth

    public Task<ApiResult<string>> SendOtpAsync(string mobileNumber, string purpose = "MemberLogin", CancellationToken ct = default) =>
        PostAsync("api/auth/otp/send", new SendOtpRequest(mobileNumber, purpose), AppJsonContext.Default.SendOtpRequest, AppJsonContext.Default.String, ct);

    public Task<ApiResult<string>> VerifyOtpAsync(string mobileNumber, string otpCode, string purpose = "MemberLogin", CancellationToken ct = default) =>
        PostAsync("api/auth/otp/verify", new VerifyOtpRequest(mobileNumber, otpCode, purpose), AppJsonContext.Default.VerifyOtpRequest, AppJsonContext.Default.String, ct);

    public Task<ApiResult<bool>> CheckMemberExistsAsync(int companyId, string mobileNumber, CancellationToken ct = default) =>
        GetAsync($"api/auth/member-exists?companyId={companyId}&mobile={mobileNumber}", AppJsonContext.Default.Boolean, ct);

    public Task<ApiResult<MemberAuthResult>> MemberLoginAsync(int companyId, string mobileNumber, string otpCode, CancellationToken ct = default) =>
        PostAsync(
            $"api/auth/member/login?companyId={companyId}",
            new MemberLoginRequest(mobileNumber, otpCode, "MemberLogin"), AppJsonContext.Default.MemberLoginRequest, AppJsonContext.Default.MemberAuthResult, ct);

    public Task<ApiResult<MemberAuthResult>> RefreshMemberAsync(string refreshToken, CancellationToken ct = default) =>
        PostAsync("api/auth/member/refresh", new RefreshTokenRequest(refreshToken), AppJsonContext.Default.RefreshTokenRequest, AppJsonContext.Default.MemberAuthResult, ct);

    public Task<ApiResult<object>> MemberLogoutAsync(string? refreshToken = null, CancellationToken ct = default) =>
        PostAsync("api/auth/member/logout", new MemberLogoutRequestBody(refreshToken), AppJsonContext.Default.MemberLogoutRequestBody, AppJsonContext.Default.Object, ct);

    // ── Member ────────────────────────────────────────────────────────────────

    public Task<ApiResult<MemberDetailResult>> GetMemberByMobileAsync(int companyId, string mobile, CancellationToken ct = default) =>
        GetAsync($"api/companies/{companyId}/members/by-mobile/{mobile}", AppJsonContext.Default.MemberDetailResult, ct);

    public Task<ApiResult<MemberDetailResult>> GetMemberByIdAsync(int companyId, int memberId, CancellationToken ct = default) =>
        GetAsync($"api/companies/{companyId}/members/{memberId}", AppJsonContext.Default.MemberDetailResult, ct);

    public Task<ApiResult<MemberAuthResult>> RegisterMemberAsync(int companyId, RegisterMemberBody body, CancellationToken ct = default) =>
        PostAsync($"api/companies/{companyId}/members", body, AppJsonContext.Default.RegisterMemberBody, AppJsonContext.Default.MemberAuthResult, ct);

    public Task<ApiResult<object>> UpdateMemberAsync(int companyId, int memberId, UpdateMemberBody body, CancellationToken ct = default) =>
        PutAsync($"api/companies/{companyId}/members/{memberId}", body, AppJsonContext.Default.UpdateMemberBody, AppJsonContext.Default.Object, ct);

    public Task<ApiResult<object>> RequestDeletionAsync(int companyId, int memberId, CancellationToken ct = default) =>
        PostAsync($"api/companies/{companyId}/members/{memberId}/request-deletion", new EmptyRequest(), AppJsonContext.Default.EmptyRequest, AppJsonContext.Default.Object, ct);

    // ── Receipts ──────────────────────────────────────────────────────────────

    public Task<ApiResult<ReceiptResult>> ScanReceiptAsync(int companyId, string qrUrl, string mobileNumber, string? idempotencyKey = null, CancellationToken ct = default)
    {
        int scanSource = DeviceInfo.Platform == DevicePlatform.Android ? 1 : 2;
        return PostAsync($"api/companies/{companyId}/receipts/scan",
            new ScanReceiptRequest(qrUrl, mobileNumber, scanSource, idempotencyKey ?? Guid.NewGuid().ToString(), SupportsPendingState: true),
            AppJsonContext.Default.ScanReceiptRequest, AppJsonContext.Default.ReceiptResult, ct);
    }

    public Task<ApiResult<List<PendingReceiptResult>>> GetPendingReceiptsAsync(
        int companyId, int memberId, CancellationToken ct = default) =>
        GetAsync(
            $"api/companies/{companyId}/receipts/member/{memberId}/pending",
            AppJsonContext.Default.ListPendingReceiptResult, ct);

    public Task<ApiResult<PagedTransactionResult>> GetTransactionsAsync(
        int companyId, int memberId, int page = 1, int pageSize = 20, CancellationToken ct = default) =>
        GetAsync(
            $"api/companies/{companyId}/receipts/member/{memberId}/transactions?page={page}&pageSize={pageSize}",
            AppJsonContext.Default.PagedTransactionResult, ct);

    // ── Rewards ───────────────────────────────────────────────────────────────

    public Task<ApiResult<List<RewardTypeResult>>> GetRewardTypesAsync(int companyId, int? tier = null, CancellationToken ct = default)
    {
        var url = tier.HasValue
            ? $"api/companies/{companyId}/reward-types?tier={tier.Value}"
            : $"api/companies/{companyId}/reward-types";
        return GetAsync(url, AppJsonContext.Default.ListRewardTypeResult, ct);
    }

    public Task<ApiResult<List<MemberCategoryResult>>> GetMemberCategoriesAsync(int companyId, CancellationToken ct = default) =>
        GetAsync($"api/companies/{companyId}/member-categories", AppJsonContext.Default.ListMemberCategoryResult, ct);

    /// <summary>
    /// Fetches all member categories together with their active tier-scoped rewards
    /// in a single round trip, avoiding one request per category on Home load.
    /// </summary>
    public Task<ApiResult<List<CategoryRewardsResult>>> GetCategoryRewardsBatchAsync(int companyId, CancellationToken ct = default) =>
        GetAsync($"api/companies/{companyId}/reward-types/by-category", AppJsonContext.Default.ListCategoryRewardsResult, ct);

    // ── Redemptions ───────────────────────────────────────────────────────────

    public Task<ApiResult<RedemptionResult>> CreateRedemptionAsync(int companyId, int memberId, int rewardTypeId, string? idempotencyKey = null, CancellationToken ct = default) =>
        PostAsync(
            $"api/companies/{companyId}/redemptions",
            new CreateRedemptionRequest(memberId, rewardTypeId, idempotencyKey ?? Guid.NewGuid().ToString()), AppJsonContext.Default.CreateRedemptionRequest, AppJsonContext.Default.RedemptionResult, ct);

    /// <summary>
    /// Step 1 of the tiered-coupon OTP redemption: validates eligibility server-side, sends an OTP
    /// to the member's mobile and records a tax-audit evidence row. Does NOT deduct points.
    /// </summary>
    public Task<ApiResult<ChallengeRedemptionResult>> ChallengeRedemptionAsync(int companyId, int memberId, int rewardTypeId, CancellationToken ct = default) =>
        PostAsync(
            $"api/companies/{companyId}/redemptions/challenge",
            new ChallengeRedemptionRequest(memberId, rewardTypeId), AppJsonContext.Default.ChallengeRedemptionRequest, AppJsonContext.Default.ChallengeRedemptionResult, ct);

    /// <summary>
    /// Step 2 of the tiered-coupon OTP redemption: consumes the OTP and performs the actual
    /// redemption (points deduction + Redemption row), stamping the evidence row as Confirmed.
    /// </summary>
    public Task<ApiResult<RedemptionResult>> ConfirmRedemptionAsync(int companyId, int confirmationId, string otpCode, string? idempotencyKey = null, int? storeId = null, CancellationToken ct = default) =>
        PostAsync(
            $"api/companies/{companyId}/redemptions/confirm",
            new ConfirmRedemptionRequest(confirmationId, otpCode, storeId, idempotencyKey ?? Guid.NewGuid().ToString()), AppJsonContext.Default.ConfirmRedemptionRequest, AppJsonContext.Default.RedemptionResult, ct);

    // ── Stores

    public Task<ApiResult<List<StoreResult>>> GetStoresAsync(int companyId, CancellationToken ct = default) =>
        GetAsync($"api/companies/{companyId}/stores", AppJsonContext.Default.ListStoreResult, ct);

    // ── FAQ

        public Task<ApiResult<List<UdoWcl.MobileApp.Models.FaqItem>>> GetFaqsAsync(int companyId, CancellationToken ct = default) =>
            GetAsync($"api/companies/{companyId}/faq", AppJsonContext.Default.ListFaqItem, ct);

        // ── Promotions (in-app Home cards)

        public Task<ApiResult<List<PromotionResult>>> GetActivePromotionsAsync(
            int companyId, int? memberCategoryId = null, CancellationToken ct = default)
        {
            var url = memberCategoryId.HasValue
                ? $"api/companies/{companyId}/promotions/active?memberCategoryId={memberCategoryId.Value}"
                : $"api/companies/{companyId}/promotions/active";
            return GetAsync(url, AppJsonContext.Default.ListPromotionResult, ct);
        }

    // ── Special Offers (member-facing coupon cycle)

    /// <summary>
    /// Returns the member's open special-offer cycles across all stores. The member id is
    /// derived server-side from the JWT, so nothing identifying is sent from the device.
    /// An empty list means there is nothing to show and the UI must stay hidden.
    /// </summary>
    public Task<ApiResult<List<SpecialOfferCycleResult>>> GetMyOpenSpecialOfferCyclesAsync(
        int companyId, CancellationToken ct = default) =>
        GetAsync($"api/companies/{companyId}/special-offers/cycles/mine",
                 AppJsonContext.Default.ListSpecialOfferCycleResult, ct);

    /// <summary>
    /// Returns the special offers the member could still unlock (discovery/"catalog"), shown
    /// before a qualifying scan. Optionally scoped to a single store for the store/map detail.
    /// An empty list means there is nothing to show and the UI must stay hidden.
    /// </summary>
    public Task<ApiResult<List<SpecialOfferSummaryResult>>> GetAvailableSpecialOffersAsync(
        int companyId, int? storeId = null, CancellationToken ct = default)
    {
        var url = storeId.HasValue
            ? $"api/companies/{companyId}/special-offers/offers/available?storeId={storeId.Value}"
            : $"api/companies/{companyId}/special-offers/offers/available";
        return GetAsync(url, AppJsonContext.Default.ListSpecialOfferSummaryResult, ct);
    }

    /// <summary>
    /// Returns "you almost qualified" teasers computed from the member's recent receipts.
    /// An empty list means there is nothing close and the UI must stay hidden.
    /// </summary>
    public Task<ApiResult<List<SpecialOfferNearMissResult>>> GetSpecialOfferNearMissAsync(
        int companyId, CancellationToken ct = default) =>
        GetAsync($"api/companies/{companyId}/special-offers/offers/near-miss",
                 AppJsonContext.Default.ListSpecialOfferNearMissResult, ct);

    // ── Postal Codes

    public Task<ApiResult<PostalCodeResult>> LookupPostalCodeAsync(string code, CancellationToken ct = default) =>
        GetAsync($"api/postal-codes/{code}", AppJsonContext.Default.PostalCodeResult, ct);

    // ── Content Interactions (Promotion / SpecialOffer funnel) ──────────────────

    /// <summary>
    /// Records a batch of Impression/Click/Dismiss events. Never awaited by the UI critical
    /// path — <see cref="IInteractionTracker"/> calls this in the background and swallows
    /// failures, so a dropped batch never affects the member experience.
    /// </summary>
    public Task<ApiResult<object>> RecordContentInteractionsAsync(
        int companyId, List<RecordInteractionRequest> interactions, CancellationToken ct = default) =>
        PostAsync($"api/companies/{companyId}/content-interactions",
            new RecordInteractionBatchRequest(interactions),
            AppJsonContext.Default.RecordInteractionBatchRequest,
            AppJsonContext.Default.Object, ct);


    // ── Private helpers ───────────────────────────────────────────────────────
    // HttpRequestMessage is created INSIDE the execute delegate — it cannot be
    // reused across retries (HttpClient marks it disposed after the first send).
    // All overloads take a JsonTypeInfo<T> (source-generated via AppJsonContext) instead
    // of a plain JsonSerializerOptions so these calls stay free of IL2026 trim-analysis
    // warnings and work correctly under full linking/trimming in Release builds.

    private async Task<ApiResult<T>> GetAsync<T>(string url, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo, CancellationToken ct = default)
    {
        if (!_connectivity.IsConnected)
            return ApiResult<T>.Failure(AppResources.NoInternet_Message);
        try
        {
            using var response = await _retryPipeline.ExecuteAsync(async cancellationToken =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                return await _http.SendAsync(request, cancellationToken);
            }, ct);
            return await ParseAsync(response, typeInfo);
        }
        catch (Exception ex)
        {
            CaptureTransportException(ex, "GET", url, ct);
            return ApiResult<T>.Failure(AppResources.ApiError_Generic);
        }
    }

    private async Task<ApiResult<TResponse>> PostAsync<TBody, TResponse>(
        string url, TBody body,
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<TBody> bodyTypeInfo,
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<TResponse> responseTypeInfo,
        CancellationToken ct = default)
    {
        if (!_connectivity.IsConnected)
            return ApiResult<TResponse>.Failure(AppResources.NoInternet_Message);
        try
        {
            // Serialise once — bytes are immutable and safe to share across retry attempts
            var bodyBytes = JsonSerializer.SerializeToUtf8Bytes(body, bodyTypeInfo);
            using var response = await _postRetryPipeline.ExecuteAsync(async cancellationToken =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = new ByteArrayContent(bodyBytes)
                };
                request.Content.Headers.ContentType =
                    new System.Net.Http.Headers.MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
                return await _http.SendAsync(request, cancellationToken);
            }, ct);
            return await ParseAsync(response, responseTypeInfo);
        }
        catch (Exception ex)
        {
            CaptureTransportException(ex, "POST", url, ct);
            return ApiResult<TResponse>.Failure(AppResources.ApiError_Generic);
        }
    }

    private async Task<ApiResult<TResponse>> PutAsync<TBody, TResponse>(
        string url, TBody body,
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<TBody> bodyTypeInfo,
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<TResponse> responseTypeInfo,
        CancellationToken ct = default)
    {
        if (!_connectivity.IsConnected)
            return ApiResult<TResponse>.Failure(AppResources.NoInternet_Message);
        try
        {
            var bodyBytes = JsonSerializer.SerializeToUtf8Bytes(body, bodyTypeInfo);
            using var response = await _postRetryPipeline.ExecuteAsync(async cancellationToken =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Put, url)
                {
                    Content = new ByteArrayContent(bodyBytes)
                };
                request.Content.Headers.ContentType =
                    new System.Net.Http.Headers.MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
                return await _http.SendAsync(request, cancellationToken);
            }, ct);
            return await ParseAsync(response, responseTypeInfo);
        }
        catch (Exception ex)
        {
            CaptureTransportException(ex, "PUT", url, ct);
            return ApiResult<TResponse>.Failure(AppResources.ApiError_Generic);
        }
    }

    /// <summary>
    /// Reports a transport-level failure (thrown before/instead of an HTTP response being parsed —
    /// e.g. exhausted retries, DNS/TLS errors, non-socket connection failures) to Sentry so these
    /// aren't silently swallowed. Environmental failures (offline, backgrounded, network/route
    /// errors) are recorded as breadcrumbs only. The request path is scrubbed the same way as HTTP
    /// breadcrumbs elsewhere (see MauiProgram.Scrub) since it can carry member ids / receipt
    /// transaction ids. Sentry reporting itself must never throw or break the calling API call.
    /// </summary>
    private void CaptureTransportException(Exception ex, string method, string url, CancellationToken ct)
    {
        // Deliberate cancellations (page navigated away, request superseded, etc.) surface as
        // OperationCanceledException/TaskCanceledException — sometimes wrapping an
        // ObjectDisposedException/IOException from the aborted socket read. These are expected,
        // not transport failures, so they must never be reported to Sentry as errors (mirrors the
        // same exclusion in TaskExtensions.FireAndForgetSafe).
        if (IsDeliberateCancellation(ex, ct))
            return;

        try
        {
            Sentry.SentrySdk.AddBreadcrumb($"{method} {MauiProgram.Scrub(url)} failed: {ex.GetType().Name}", category: "http.transport", level: Sentry.BreadcrumbLevel.Error);

            // Device-side connectivity problems (offline, OS blocking background network,
            // route failures on flaky networks) are not actionable app errors — keep the
            // breadcrumb for context but don't raise a Sentry issue. TLS, HTTP-protocol and
            // unexpected failures are still captured.
            if (IsEnvironmentalNetworkFailure(ex))
                return;

            Sentry.SentrySdk.CaptureException(ex);
        }
        catch { /* Sentry must never break the calling request */ }
    }

    private bool IsEnvironmentalNetworkFailure(Exception ex)
    {
        if (App.IsInBackground || !_connectivity.IsConnected)
            return true;

        // DNS failures while foregrounded and online are still reported: they may mean the
        // API domain itself is broken, not just the device's network.
        for (var e = ex; e is not null; e = e.InnerException)
        {
            if (e is SocketException
                {
                    SocketErrorCode: SocketError.NetworkDown or SocketError.NetworkUnreachable or SocketError.HostUnreachable
                        or SocketError.ConnectionReset or SocketError.ConnectionAborted
                })
                return true;
        }

        return false;
    }

    private static bool IsDeliberateCancellation(Exception ex, CancellationToken ct) =>
        ex is OperationCanceledException && ct.IsCancellationRequested;

    private static async Task<ApiResult<T>> ParseAsync<T>(HttpResponseMessage response, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo)
    {
        var isUnauthorized = response.StatusCode == System.Net.HttpStatusCode.Unauthorized;
        var isAnonymous = AuthHeaderHandler.IsAnonymousEndpoint(response.RequestMessage?.RequestUri);
        var alreadyHandled = response.RequestMessage?.Options
            .TryGetValue(AuthTokenRefreshHandler.UnauthorizedHandledKey, out var handled) == true && handled;
        var transientRefresh = response.RequestMessage?.Options
            .TryGetValue(AuthTokenRefreshHandler.TransientAuthFailureKey, out var transient) == true && transient;

        // Refresh failed because the network or API was unavailable, not because the
        // refresh token was rejected. Tokens were kept; do not sign the member out.
        if (transientRefresh)
            return ApiResult<T>.Failure(AuthTokenRefreshHandler.SessionRefreshUnavailableCode);

        // Authenticated-call 401s mean session recovery failed. Force logout once,
        // but never for anonymous auth routes (wrong OTP / login / register).
        if (isUnauthorized && !isAnonymous && !alreadyHandled)
            WeakReferenceMessenger.Default.Send(new UnauthorizedMessage());

        var json = await response.Content.ReadAsStringAsync();
        if (string.IsNullOrWhiteSpace(json))
            return response.IsSuccessStatusCode
                ? ApiResult<T>.Success(default!)
                : ApiResult<T>.Failure(isUnauthorized ? "HTTP 401" : $"HTTP {(int)response.StatusCode}");
        try
        {
            var doc = JsonDocument.Parse(json);

            // case-insensitive lookup to handle both camelCase and PascalCase APIs
            JsonElement successEl = default, errorEl = default, dataEl = default;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Name.Equals("success",      StringComparison.OrdinalIgnoreCase)) successEl = prop.Value;
                if (prop.Name.Equals("errorMessage", StringComparison.OrdinalIgnoreCase)) errorEl   = prop.Value;
                if (prop.Name.Equals("data",         StringComparison.OrdinalIgnoreCase)) dataEl    = prop.Value;
            }

            // Not an ApiResponse envelope — could be ProblemDetails or plain error
            if (successEl.ValueKind == JsonValueKind.Undefined)
            {
                // Try to extract "title" or "detail" from ProblemDetails
                string? detail = null;
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (prop.Name.Equals("detail", StringComparison.OrdinalIgnoreCase) ||
                        prop.Name.Equals("title",  StringComparison.OrdinalIgnoreCase))
                    { detail = prop.Value.GetString(); break; }
                }
                return ApiResult<T>.Failure(detail ?? (isUnauthorized ? "HTTP 401" : $"HTTP {(int)response.StatusCode}: unexpected response"));
            }

            var success = successEl.ValueKind == JsonValueKind.True;
            if (!success)
            {
                // Prefer API error codes (InvalidOrExpiredOtp, MemberNotFound, ...) over bare HTTP 401
                // so login/register can localize and stay on-screen without a global session kill.
                var err = errorEl.ValueKind == JsonValueKind.String ? errorEl.GetString() : null;
                return ApiResult<T>.Failure(err ?? (isUnauthorized ? "HTTP 401" : $"HTTP {(int)response.StatusCode}"));
            }
            if (dataEl.ValueKind != JsonValueKind.Undefined && dataEl.ValueKind != JsonValueKind.Null)
            {
                var result = JsonSerializer.Deserialize(dataEl.GetRawText(), typeInfo);
                return ApiResult<T>.Success(result!);
            }
            return ApiResult<T>.Success(default!);
        }
        catch (Exception ex)
        {
            try
            {
                Sentry.SentrySdk.AddBreadcrumb($"ParseAsync failed: {ex.GetType().Name}; Status={(int)response.StatusCode}; Length={json.Length}", level: Sentry.BreadcrumbLevel.Debug);
                Sentry.SentrySdk.CaptureException(ex);
            }
            catch { /* Sentry must never break the calling request */ }
            return ApiResult<T>.Failure(AppResources.ApiError_Generic);
        }
    }
}
