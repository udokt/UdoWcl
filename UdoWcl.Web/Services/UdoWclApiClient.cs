using System.Net.Http.Headers;
using System.Net.Http.Json;
using UdoWcl.Web.Models;

namespace UdoWcl.Web.Services;

/// <summary>
/// Typed HTTP client for the UdoWcl API service.
/// The token is set externally by JwtAuthStateProvider after login.
/// </summary>
public class UdoWclApiClient(HttpClient http, IHttpClientFactory httpClientFactory)
{
    public void SetToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
            http.DefaultRequestHeaders.Authorization = null;
        else
            http.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", token);
    }

    // ── Auth ─────────────────────────────────────────────────────────────────

    public Task<HttpResponseMessage> OperatorLoginAsync(object body) =>
        http.PostAsJsonAsync("api/auth/operator/login", body);
    public Task<HttpResponseMessage> RefreshOperatorAsync(object body) =>
        http.PostAsJsonAsync("api/auth/operator/refresh", body);

    public Task<HttpResponseMessage> SendOtpAsync(object body) =>
        http.PostAsJsonAsync("api/auth/otp/send", body);

    public Task<HttpResponseMessage> VerifyOtpAsync(object body) =>
        http.PostAsJsonAsync("api/auth/otp/verify", body);
    public Task<HttpResponseMessage> RefreshMemberAsync(object body) =>
        http.PostAsJsonAsync("api/auth/member/refresh", body);
    public Task<HttpResponseMessage> OperatorLogoutAsync() =>
        http.PostAsync("api/auth/operator/logout", null);
    public Task<HttpResponseMessage> MemberLogoutAsync() =>
        http.PostAsync("api/auth/member/logout", null);

    // ── Companies (PlatformAdmin) ─────────────────────────────────────────────

    public Task<HttpResponseMessage> GetDashboardOverviewAsync(int companyId, string period) =>
        http.GetAsync($"api/companies/{companyId}/dashboard/overview?period={Uri.EscapeDataString(period)}");

    public Task<HttpResponseMessage> GetCompaniesAsync() =>
        http.GetAsync("api/companies");

    public Task<HttpResponseMessage> GetCompanyByIdAsync(int id) =>
        http.GetAsync($"api/companies/{id}");

    public Task<HttpResponseMessage> CreateCompanyAsync(object body) =>
        http.PostAsJsonAsync("api/companies", body);

    public Task<HttpResponseMessage> UpdateCompanyAsync(int id, object body) =>
        http.PutAsJsonAsync($"api/companies/{id}", body);

    public Task<HttpResponseMessage> DeactivateCompanyAsync(int id) =>
        http.DeleteAsync($"api/companies/{id}");

    public Task<HttpResponseMessage> GetMembersAsync(
        int companyId, string? search = null, string? status = null, string? source = null,
        string? category = null, int page = 1, int size = 50, int? storeId = null,
        int? purchasedStoreId = null, string? sort = null)
    {
        var query = new List<string> { $"page={page}", $"size={size}" };
        if (!string.IsNullOrWhiteSpace(sort)) query.Add($"sort={Uri.EscapeDataString(sort)}");
        if (storeId is > 0) query.Add($"storeId={storeId}");
        if (purchasedStoreId is > 0) query.Add($"purchasedStoreId={purchasedStoreId}");
        if (!string.IsNullOrWhiteSpace(search)) query.Add($"search={Uri.EscapeDataString(search)}");
        if (!string.IsNullOrWhiteSpace(status)) query.Add($"status={Uri.EscapeDataString(status)}");
        if (!string.IsNullOrWhiteSpace(source)) query.Add($"source={Uri.EscapeDataString(source)}");
        if (!string.IsNullOrWhiteSpace(category)) query.Add($"category={Uri.EscapeDataString(category)}");
        return http.GetAsync($"api/companies/{companyId}/members?{string.Join("&", query)}");
    }

    // ── Support Info (App text) ─────────────────────────────────────────────

    public Task<HttpResponseMessage> GetSupportInfoAsync(int companyId) =>
        http.GetAsync($"api/companies/{companyId}/support-info");

    public Task<HttpResponseMessage> UpdateSupportInfoAsync(int companyId, object body) =>
        http.PutAsJsonAsync($"api/companies/{companyId}/support-info", body);

    // ── Stores ────────────────────────────────────────────────────────────────

    public Task<HttpResponseMessage> GetStoresAsync(int companyId) =>
        http.GetAsync($"api/companies/{companyId}/stores");

    public Task<HttpResponseMessage> GetCreditNoteGroupsAsync(int companyId) =>
        http.GetAsync($"api/companies/{companyId}/credit-notes/groups");

    public Task<HttpResponseMessage> GetCreditNoteStoresAsync(int companyId, int groupId, int year, int month) =>
        http.GetAsync($"api/companies/{companyId}/credit-notes/stores?groupId={groupId}&year={year}&month={month}");

    public Task<HttpResponseMessage> GetCreditNoteReportAsync(
        int companyId, int groupId, int storeId, int year, int month) =>
        http.GetAsync($"api/companies/{companyId}/credit-notes/report?groupId={groupId}&storeId={storeId}&year={year}&month={month}");

    // ── Receipts (operator/admin browser) ─────────────────────────────────
    public Task<HttpResponseMessage> BrowseReceiptsAsync(
        int companyId, DateTime? from = null, DateTime? to = null,
        int? storeId = null, int? memberId = null, string? memberSearch = null,
        int page = 1, int pageSize = 25, bool includeSummary = false)
    {
        var query = new List<string> { $"page={page}", $"pageSize={pageSize}" };
        // Local calendar days -> UTC instants; `to` is the exclusive start of the next local day.
        if (from is { } f)
            query.Add($"from={Uri.EscapeDataString(DateTime.SpecifyKind(f.Date, DateTimeKind.Local).ToUniversalTime().ToString("o"))}");
        if (to is { } t)
            query.Add($"to={Uri.EscapeDataString(DateTime.SpecifyKind(t.Date.AddDays(1), DateTimeKind.Local).ToUniversalTime().ToString("o"))}");
        if (storeId is { } s) query.Add($"storeId={s}");
        if (memberId is { } m) query.Add($"memberId={m}");
        if (!string.IsNullOrWhiteSpace(memberSearch)) query.Add($"memberSearch={Uri.EscapeDataString(memberSearch)}");
        if (includeSummary) query.Add("includeSummary=true");
        return http.GetAsync($"api/companies/{companyId}/receipts?{string.Join("&", query)}");
    }

    public Task<HttpResponseMessage> GetReceiptLinesAsync(int companyId, string receiptId) =>
        http.GetAsync($"api/companies/{companyId}/receipt-lines?receiptId={Uri.EscapeDataString(receiptId)}");

    public Task<HttpResponseMessage> GetLineCoverageAsync(int companyId, int days) =>
        http.GetAsync($"api/companies/{companyId}/receipt-lines/coverage?days={days}");

    public Task<HttpResponseMessage> GetCompanyProductsAsync(int companyId, string? search, int page, int pageSize) =>
        http.GetAsync($"api/companies/{companyId}/products?search={Uri.EscapeDataString(search ?? string.Empty)}&page={page}&pageSize={pageSize}");

    public Task<HttpResponseMessage> RemoveCompanyProductNameAsync(int companyId, int productId) =>
        http.DeleteAsync($"api/companies/{companyId}/products/{productId}/name");

    // ── FAQ
    public Task<HttpResponseMessage> GetFaqsAsync(int companyId) =>
        http.GetAsync($"api/companies/{companyId}/faq");

    public Task<HttpResponseMessage> CreateFaqAsync(int companyId, object body) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/faq", body);

    public Task<HttpResponseMessage> UpdateFaqAsync(int companyId, int id, object body) =>
        http.PutAsJsonAsync($"api/companies/{companyId}/faq/{id}", body);

    public Task<HttpResponseMessage> DeleteFaqAsync(int companyId, int id) =>
        http.DeleteAsync($"api/companies/{companyId}/faq/{id}");

    public Task<HttpResponseMessage> GetStoreByIdAsync(int companyId, int storeId) =>
        http.GetAsync($"api/companies/{companyId}/stores/{storeId}");

    public Task<HttpResponseMessage> CreateStoreAsync(int companyId, object body) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/stores", body);

    public Task<HttpResponseMessage> UpdateStoreAsync(int companyId, int storeId, object body) =>
        http.PutAsJsonAsync($"api/companies/{companyId}/stores/{storeId}", body);

    public Task<HttpResponseMessage> DeleteStoreAsync(int companyId, int storeId) =>
        http.DeleteAsync($"api/companies/{companyId}/stores/{storeId}");
    public Task<HttpResponseMessage> GetStoreStatsAsync(int companyId, int storeId) =>
        http.GetAsync($"api/companies/{companyId}/stores/{storeId}/stats");

    // ── Tax Machines ──────────────────────────────────────────────────────────

    public Task<HttpResponseMessage> GetTaxMachinesAsync(int companyId, int storeId) =>
        http.GetAsync($"api/companies/{companyId}/stores/{storeId}/taxmachines");

    public Task<HttpResponseMessage> AddTaxMachineAsync(int companyId, int storeId, object body) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/stores/{storeId}/taxmachines", body);

    public Task<HttpResponseMessage> DeleteTaxMachineAsync(int companyId, string serialNumber) =>
        http.DeleteAsync($"api/companies/{companyId}/stores/taxmachines/{serialNumber}");

    // ── Store Groups ────────────────────────────────────────────────────────────────────────

    public Task<HttpResponseMessage> GetStoreGroupsAsync(int companyId) =>
        http.GetAsync($"api/companies/{companyId}/stores/groups");

    public Task<HttpResponseMessage> GetStoreGroupByIdAsync(int companyId, int groupId) =>
        http.GetAsync($"api/companies/{companyId}/stores/groups/{groupId}");

    public Task<HttpResponseMessage> CreateStoreGroupAsync(int companyId, object body) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/stores/groups", body);

    public Task<HttpResponseMessage> UpdateStoreGroupAsync(int companyId, int groupId, object body) =>
        http.PutAsJsonAsync($"api/companies/{companyId}/stores/groups/{groupId}", body);

    public Task<HttpResponseMessage> DeleteStoreGroupAsync(int companyId, int groupId) =>
        http.DeleteAsync($"api/companies/{companyId}/stores/groups/{groupId}");

    public Task<HttpResponseMessage> AddStoreToGroupAsync(int companyId, int storeId, int groupId) =>
        http.PostAsync($"api/companies/{companyId}/stores/{storeId}/groups/{groupId}", null);

    public Task<HttpResponseMessage> RemoveStoreFromGroupAsync(int companyId, int storeId, int groupId) =>
        http.DeleteAsync($"api/companies/{companyId}/stores/{storeId}/groups/{groupId}");

    // ── Members ─────────────────────────────────────────────────────────────────────────────

    public Task<HttpResponseMessage> GetMemberByMobileAsync(int companyId, string mobile) =>
        http.GetAsync($"api/companies/{companyId}/members/by-mobile/{mobile}");

    public Task<HttpResponseMessage> GetMemberByCardAsync(int companyId, string cardNumber) =>
        http.GetAsync($"api/companies/{companyId}/members/by-card/{Uri.EscapeDataString(cardNumber)}");

    public Task<HttpResponseMessage> GetMemberByIdAsync(int companyId, int memberId) =>
        http.GetAsync($"api/companies/{companyId}/members/{memberId}");

    public Task<HttpResponseMessage> RegisterMemberAsync(int companyId, object body) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/members", body);

    public Task<HttpResponseMessage> UpdateMemberCardAddressAsync(int companyId, int memberId, object body) =>
        http.PutAsJsonAsync($"api/companies/{companyId}/members/{memberId}/card-address", body);

    public Task<HttpResponseMessage> UpdateMemberLimitOverrideAsync(int companyId, int memberId, object body) =>
        http.PutAsJsonAsync($"api/companies/{companyId}/members/{memberId}/limit-override", body);

    public Task<HttpResponseMessage> RequestMemberDeletionAsync(int companyId, int memberId) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/members/{memberId}/request-deletion", new { });

    public Task<HttpResponseMessage> CancelMemberDeletionAsync(int companyId, int memberId) =>
        http.DeleteAsync($"api/companies/{companyId}/members/{memberId}/request-deletion");

    public Task<HttpResponseMessage> HardDeleteMemberAsync(int companyId, int memberId) =>
        http.DeleteAsync($"api/companies/{companyId}/members/{memberId}/hard");

    public Task<HttpResponseMessage> ResendProfileLinkAsync(int companyId, int memberId) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/members/{memberId}/profile-link", new { });

    // ── Profile completion (public, no token needed) ──────────────────────────

    public Task<HttpResponseMessage> GetProfileTokenInfoAsync(Guid token) =>
        http.GetAsync($"api/profile/{token}");

    public Task<HttpResponseMessage> CompleteProfileAsync(Guid token, object body) =>
        http.PostAsJsonAsync($"api/profile/{token}/complete", body);

    public Task<HttpResponseMessage> GetPostalCodeAsync(string postalCode, CancellationToken ct = default) =>
        http.GetAsync($"api/postal-codes/{postalCode}", ct);

    /// <summary>Generic GET passthrough for ad-hoc URLs.</summary>
    public Task<HttpResponseMessage> GetAsync(string url) => http.GetAsync(url);

    // ── Operators ─────────────────────────────────────────────────────────

    public Task<HttpResponseMessage> GetOperatorsAsync(int companyId) =>
        http.GetAsync($"api/companies/{companyId}/operators");

    public Task<HttpResponseMessage> CreateOperatorAsync(int companyId, object body) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/operators", body);

    public Task<HttpResponseMessage> DeactivateOperatorAsync(int companyId, string userId) =>
        http.DeleteAsync($"api/companies/{companyId}/operators/{userId}");

    public Task<HttpResponseMessage> UpdateOperatorAsync(int companyId, string userId, object body) =>
        http.PutAsJsonAsync($"api/companies/{companyId}/operators/{userId}", body);

    public Task<HttpResponseMessage> ReactivateOperatorAsync(int companyId, string userId) =>
        http.PostAsync($"api/companies/{companyId}/operators/{userId}/reactivate", null);

    public Task<HttpResponseMessage> DeleteOperatorAsync(int companyId, string userId) =>
        http.DeleteAsync($"api/companies/{companyId}/operators/{userId}/permanent");

    // ── Cashiers ──────────────────────────────────────────────────────────────

    public Task<HttpResponseMessage> GetCompanyCashiersAsync(int companyId) =>
        http.GetAsync($"api/companies/{companyId}/cashiers");

    public Task<HttpResponseMessage> GetCashiersAsync(int companyId, int storeId) =>
        http.GetAsync($"api/companies/{companyId}/stores/{storeId}/cashiers");

    public Task<HttpResponseMessage> CreateCashierAsync(int companyId, int storeId, object body) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/stores/{storeId}/cashiers", body);

    public Task<HttpResponseMessage> UpdateCashierAsync(int companyId, int storeId, string userId, object body) =>
        http.PutAsJsonAsync($"api/companies/{companyId}/stores/{storeId}/cashiers/{userId}", body);

    public Task<HttpResponseMessage> DeactivateCashierAsync(int companyId, int storeId, string userId) =>
        http.DeleteAsync($"api/companies/{companyId}/stores/{storeId}/cashiers/{userId}");

    public Task<HttpResponseMessage> ReactivateCashierAsync(int companyId, int storeId, string userId) =>
        http.PostAsync($"api/companies/{companyId}/stores/{storeId}/cashiers/{userId}/reactivate", null);

    public Task<HttpResponseMessage> DeleteCashierAsync(int companyId, int storeId, string userId) =>
        http.DeleteAsync($"api/companies/{companyId}/stores/{storeId}/cashiers/{userId}/permanent");

    public Task<HttpResponseMessage> GetMemberReceiptsAsync(int companyId, int memberId) =>
        http.GetAsync($"api/companies/{companyId}/receipts/member/{memberId}");

    public Task<HttpResponseMessage> GetMemberTransactionsAsync(int companyId, int memberId, int page = 1, int pageSize = 50,
        string? kind = null, string? search = null)
    {
        var url = $"api/companies/{companyId}/receipts/member/{memberId}/transactions?page={page}&pageSize={pageSize}";
        if (!string.IsNullOrWhiteSpace(kind)) url += $"&kind={Uri.EscapeDataString(kind)}";
        if (!string.IsNullOrWhiteSpace(search)) url += $"&search={Uri.EscapeDataString(search)}";
        return http.GetAsync(url);
    }

    public Task<HttpResponseMessage> ExportMemberTransactionsAsync(int companyId, int memberId,
        string? kind = null, string? search = null)
    {
        var url = $"api/companies/{companyId}/receipts/member/{memberId}/transactions/export";
        var query = new List<string>();
        if (!string.IsNullOrWhiteSpace(kind)) query.Add($"kind={Uri.EscapeDataString(kind)}");
        if (!string.IsNullOrWhiteSpace(search)) query.Add($"search={Uri.EscapeDataString(search)}");
        if (query.Count > 0) url += "?" + string.Join("&", query);
        return http.GetAsync(url);
    }

    public Task<HttpResponseMessage> ScanReceiptAsync(int companyId, object body) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/receipts/scan", body);

    public Task<HttpResponseMessage> AdjustPointsAsync(int companyId, object body) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/receipts/adjust", body);

    // ── Reward Scheme ─────────────────────────────────────────────────────────

    public Task<HttpResponseMessage> GetRewardSchemeAsync(int companyId) =>
        http.GetAsync($"api/companies/{companyId}/reward-scheme");

    public Task<HttpResponseMessage> SaveRewardSchemeAsync(int companyId, object body) =>
        http.PutAsJsonAsync($"api/companies/{companyId}/reward-scheme", body);

    // ── Points Rules ──────────────────────────────────────────────────────────

    public Task<HttpResponseMessage> GetPointsRulesAsync(int companyId) =>
        http.GetAsync($"api/companies/{companyId}/points-rules");

    public Task<HttpResponseMessage> CreatePointsRuleAsync(int companyId, object body) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/points-rules", body);

    public Task<HttpResponseMessage> UpdatePointsRuleAsync(int companyId, int id, object body) =>
        http.PutAsJsonAsync($"api/companies/{companyId}/points-rules/{id}", body);

    public Task<HttpResponseMessage> DeletePointsRuleAsync(int companyId, int id) =>
        http.DeleteAsync($"api/companies/{companyId}/points-rules/{id}");

    // ── Fuel Codes ─────────────────────────────────────────────────────────────

    public Task<HttpResponseMessage> GetFuelCodesAsync(int companyId) =>
        http.GetAsync($"api/companies/{companyId}/fuel-codes");

    public Task<HttpResponseMessage> GetFuelCodesAsync(int companyId, int? storeId) =>
        http.GetAsync(storeId is null
            ? $"api/companies/{companyId}/fuel-codes"
            : $"api/companies/{companyId}/fuel-codes?storeId={storeId}");

    public Task<HttpResponseMessage> CreateFuelCodeAsync(int companyId, object body) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/fuel-codes", body);

    public Task<HttpResponseMessage> UpdateFuelCodeAsync(int companyId, int id, object body) =>
        http.PutAsJsonAsync($"api/companies/{companyId}/fuel-codes/{id}", body);

    public Task<HttpResponseMessage> DeleteFuelCodeAsync(int companyId, int id) =>
        http.DeleteAsync($"api/companies/{companyId}/fuel-codes/{id}");

    // ── Reward Types ──────────────────────────────────────────────────────────

    public Task<HttpResponseMessage> GetRewardTypesAsync(int companyId) =>
        http.GetAsync($"api/companies/{companyId}/reward-types?allTiers=true");

    // POS: only rewards with no tier restriction (MemberCategoryId IS NULL)
    public Task<HttpResponseMessage> GetPosRewardTypesAsync(int companyId) =>
        http.GetAsync($"api/companies/{companyId}/reward-types");

    public Task<HttpResponseMessage> CreateRewardTypeAsync(int companyId, object body) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/reward-types", body);

    public Task<HttpResponseMessage> UpdateRewardTypeAsync(int companyId, int id, object body) =>
        http.PutAsJsonAsync($"api/companies/{companyId}/reward-types/{id}", body);

    public Task<HttpResponseMessage> DeleteRewardTypeAsync(int companyId, int id) =>
        http.DeleteAsync($"api/companies/{companyId}/reward-types/{id}");

    // ── Promotions (in-app Home cards; not messaging Campaigns) ────────────────

    public Task<HttpResponseMessage> GetPromotionsAsync(int companyId) =>
        http.GetAsync($"api/companies/{companyId}/promotions");

    public Task<HttpResponseMessage> CreatePromotionAsync(int companyId, object body) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/promotions", body);

    public Task<HttpResponseMessage> UpdatePromotionAsync(int companyId, int id, object body) =>
        http.PutAsJsonAsync($"api/companies/{companyId}/promotions/{id}", body);

    public Task<HttpResponseMessage> DeletePromotionAsync(int companyId, int id) =>
        http.DeleteAsync($"api/companies/{companyId}/promotions/{id}");

    // ── Special Offers (fuel-triggered, store-scoped cash products) ───────────

    public Task<HttpResponseMessage> GetSpecialOffersAsync(int companyId) =>
        http.GetAsync($"api/companies/{companyId}/special-offers");

    public Task<HttpResponseMessage> GetSpecialOfferAsync(int companyId, int id) =>
        http.GetAsync($"api/companies/{companyId}/special-offers/{id}");

    public Task<HttpResponseMessage> CreateSpecialOfferAsync(int companyId, object body) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/special-offers", body);

    public Task<HttpResponseMessage> UpdateSpecialOfferAsync(int companyId, int id, object body) =>
        http.PutAsJsonAsync($"api/companies/{companyId}/special-offers/{id}", body);

    public Task<HttpResponseMessage> DeleteSpecialOfferAsync(int companyId, int id) =>
        http.DeleteAsync($"api/companies/{companyId}/special-offers/{id}");

    public Task<HttpResponseMessage> GetSpecialOfferStoresAsync(int companyId, int id) =>
        http.GetAsync($"api/companies/{companyId}/special-offers/{id}/stores");

    public Task<HttpResponseMessage> UpsertSpecialOfferStoreAsync(int companyId, int id, object body) =>
        http.PutAsJsonAsync($"api/companies/{companyId}/special-offers/{id}/stores", body);

    public Task<HttpResponseMessage> RemoveSpecialOfferStoreAsync(int companyId, int id, int storeId) =>
        http.DeleteAsync($"api/companies/{companyId}/special-offers/{id}/stores/{storeId}");

    public Task<HttpResponseMessage> GetOpenSpecialOfferCycleAsync(int companyId, int memberId, int storeId) =>
        http.GetAsync($"api/companies/{companyId}/special-offers/cycles/open?memberId={memberId}&storeId={storeId}");

    public Task<HttpResponseMessage> UseSpecialOfferCouponAsync(int companyId, int couponId, object body) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/special-offers/coupons/{couponId}/use", body);

    public Task<HttpResponseMessage> GetSpecialOfferCouponsAsync(
        int companyId, int? memberId = null, int? storeId = null, string? status = null)
    {
        var q = new List<string>();
        if (memberId.HasValue) q.Add($"memberId={memberId.Value}");
        if (storeId.HasValue) q.Add($"storeId={storeId.Value}");
        if (!string.IsNullOrWhiteSpace(status)) q.Add($"status={Uri.EscapeDataString(status)}");
        var qs = q.Count == 0 ? string.Empty : "?" + string.Join("&", q);
        return http.GetAsync($"api/companies/{companyId}/special-offers/coupons{qs}");
    }

    // Monitoring — from/to are Greek calendar dates (inclusive).

    public Task<HttpResponseMessage> GetSpecialOfferReportAsync(
        int companyId, DateOnly? from = null, DateOnly? to = null, int? storeId = null)
    {
        var q = new List<string>();
        AddDateRange(q, from, to);
        if (storeId.HasValue) q.Add($"storeId={storeId.Value}");
        return http.GetAsync($"api/companies/{companyId}/special-offers/report{ToQuery(q)}");
    }

    public Task<HttpResponseMessage> GetSpecialOfferDetailReportAsync(
        int companyId, int offerId, DateOnly? from = null, DateOnly? to = null)
    {
        var q = new List<string>();
        AddDateRange(q, from, to);
        return http.GetAsync($"api/companies/{companyId}/special-offers/{offerId}/report{ToQuery(q)}");
    }

    public Task<HttpResponseMessage> SearchSpecialOfferCouponsAsync(
        int companyId, SpecialOfferCouponSearchFilterModel filter, int page, int pageSize)
    {
        var q = new List<string> { $"page={page}", $"pageSize={pageSize}" };
        if (filter.OfferId.HasValue) q.Add($"offerId={filter.OfferId.Value}");
        if (filter.StoreId.HasValue) q.Add($"storeId={filter.StoreId.Value}");
        if (!string.IsNullOrWhiteSpace(filter.Status)) q.Add($"status={Uri.EscapeDataString(filter.Status)}");
        if (!string.IsNullOrWhiteSpace(filter.CancelReason)) q.Add($"cancelReason={Uri.EscapeDataString(filter.CancelReason)}");
        if (!string.IsNullOrWhiteSpace(filter.DateField)) q.Add($"dateField={Uri.EscapeDataString(filter.DateField)}");
        if (!string.IsNullOrWhiteSpace(filter.Search)) q.Add($"search={Uri.EscapeDataString(filter.Search.Trim())}");
        AddDateRange(q, filter.From, filter.To);
        return http.GetAsync($"api/companies/{companyId}/special-offers/coupons/search{ToQuery(q)}");
    }

    public Task<HttpResponseMessage> ExportSpecialOfferCouponsAsync(
        int companyId, SpecialOfferCouponSearchFilterModel filter) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/special-offers/coupons/export", filter);

    // ── Special-offer packages (choice groups) ──

    public Task<HttpResponseMessage> GetSpecialOfferPackagesAsync(int companyId) =>
        http.GetAsync($"api/companies/{companyId}/special-offer-packages");

    public Task<HttpResponseMessage> GetSpecialOfferPackageAsync(int companyId, int id) =>
        http.GetAsync($"api/companies/{companyId}/special-offer-packages/{id}");

    public Task<HttpResponseMessage> CreateSpecialOfferPackageAsync(int companyId, object body) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/special-offer-packages", body);

    public Task<HttpResponseMessage> UpdateSpecialOfferPackageAsync(int companyId, int id, object body) =>
        http.PutAsJsonAsync($"api/companies/{companyId}/special-offer-packages/{id}", body);

    public Task<HttpResponseMessage> DeleteSpecialOfferPackageAsync(int companyId, int id) =>
        http.DeleteAsync($"api/companies/{companyId}/special-offer-packages/{id}");

    public Task<HttpResponseMessage> AddSpecialOfferPackageOptionsAsync(int companyId, int id, IEnumerable<int> offerIds) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/special-offer-packages/{id}/options", new { OfferIds = offerIds });

    public Task<HttpResponseMessage> RemoveSpecialOfferPackageOptionAsync(int companyId, int id, int offerId) =>
        http.DeleteAsync($"api/companies/{companyId}/special-offer-packages/{id}/options/{offerId}");

    public Task<HttpResponseMessage> UpsertSpecialOfferPackageStationAsync(int companyId, int id, object body) =>
        http.PutAsJsonAsync($"api/companies/{companyId}/special-offer-packages/{id}/stations", body);

    public Task<HttpResponseMessage> RemoveSpecialOfferPackageStationAsync(int companyId, int id, int storeId) =>
        http.DeleteAsync($"api/companies/{companyId}/special-offer-packages/{id}/stations/{storeId}");

    public Task<HttpResponseMessage> GetSpecialOfferPackageReportAsync(
        int companyId, int id, DateOnly? from = null, DateOnly? to = null)
    {
        var q = new List<string>();
        AddDateRange(q, from, to);
        return http.GetAsync($"api/companies/{companyId}/special-offer-packages/{id}/report{ToQuery(q)}");
    }

    private static void AddDateRange(List<string> q, DateOnly? from, DateOnly? to)
    {
        if (from.HasValue) q.Add("from=" + from.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        if (to.HasValue) q.Add("to=" + to.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
    }

    private static string ToQuery(List<string> q) => q.Count == 0 ? string.Empty : "?" + string.Join("&", q);

    // ── Member Categories ───────────────────────────────────────────────────────

    public Task<HttpResponseMessage> GetMemberCategoriesAsync(int companyId) =>
        http.GetAsync($"api/companies/{companyId}/member-categories");

    public Task<HttpResponseMessage> CreateMemberCategoryAsync(int companyId, object body) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/member-categories", body);

    public Task<HttpResponseMessage> UpdateMemberCategoryAsync(int companyId, int id, object body) =>
        http.PutAsJsonAsync($"api/companies/{companyId}/member-categories/{id}", body);

    public Task<HttpResponseMessage> DeleteMemberCategoryAsync(int companyId, int id) =>
        http.DeleteAsync($"api/companies/{companyId}/member-categories/{id}");

    // ── Tier notification recipients (emailed on confirmed tiered-coupon redemptions) ──

    public Task<HttpResponseMessage> GetTierNotificationRecipientsAsync(int companyId, int categoryId) =>
        http.GetAsync($"api/companies/{companyId}/member-categories/{categoryId}/notification-recipients");

    public Task<HttpResponseMessage> CreateTierNotificationRecipientAsync(int companyId, int categoryId, object body) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/member-categories/{categoryId}/notification-recipients", body);

    public Task<HttpResponseMessage> UpdateTierNotificationRecipientAsync(int companyId, int categoryId, int id, object body) =>
        http.PutAsJsonAsync($"api/companies/{companyId}/member-categories/{categoryId}/notification-recipients/{id}", body);

    public Task<HttpResponseMessage> DeleteTierNotificationRecipientAsync(int companyId, int categoryId, int id) =>
        http.DeleteAsync($"api/companies/{companyId}/member-categories/{categoryId}/notification-recipients/{id}");

    // ── Redemptions ───────────────────────────────────────────────────────────

    public Task<HttpResponseMessage> GetRedemptionsAsync(int companyId, int? memberId = null) =>
        http.GetAsync($"api/companies/{companyId}/redemptions" +
                      (memberId.HasValue ? $"?memberId={memberId}" : string.Empty));

    public Task<HttpResponseMessage> CreateRedemptionAsync(int companyId, object body) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/redemptions", body);

    public Task<HttpResponseMessage> UseRedemptionAsync(int companyId, int id, object body) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/redemptions/{id}/use", body);

    public Task<HttpResponseMessage> CancelRedemptionAsync(int companyId, int id) =>
        http.DeleteAsync($"api/companies/{companyId}/redemptions/{id}");

    public Task<HttpResponseMessage> GetCouponTrackingAsync(int companyId, int id) =>
        http.GetAsync($"api/companies/{companyId}/redemptions/{id}/tracking");

    public Task<HttpResponseMessage> UpsertCouponTrackingAsync(int companyId, int id, object body) =>
        http.PutAsJsonAsync($"api/companies/{companyId}/redemptions/{id}/tracking", body);

    public Task<HttpResponseMessage> GetRedemptionAuditReportAsync(int companyId, int id) =>
        http.GetAsync($"api/companies/{companyId}/redemptions/{id}/audit-report");

    // ── Banned VATs ───────────────────────────────────────────────────────────

    public Task<HttpResponseMessage> GetBannedVatsAsync(int companyId) =>
        http.GetAsync($"api/companies/{companyId}/banned-vats");

    public Task<HttpResponseMessage> CreateBannedVatAsync(int companyId, object body) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/banned-vats", body);

    public Task<HttpResponseMessage> DeleteBannedVatAsync(int companyId, int id) =>
        http.DeleteAsync($"api/companies/{companyId}/banned-vats/{id}");

    // ── Campaigns ─────────────────────────────────────────────────────────────────────────────

    public Task<HttpResponseMessage> PreviewCampaignAudienceAsync(int companyId, object body) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/campaigns/preview", body);

    public Task<HttpResponseMessage> CreateCampaignAsync(int companyId, object body) =>
        http.PostAsJsonAsync($"api/companies/{companyId}/campaigns", body);

    public Task<HttpResponseMessage> GetCampaignAsync(int companyId, int campaignId) =>
        http.GetAsync($"api/companies/{companyId}/campaigns/{campaignId}");

    public Task<HttpResponseMessage> UpdateCampaignAsync(int companyId, int campaignId, object body) =>
        http.PutAsJsonAsync($"api/companies/{companyId}/campaigns/{campaignId}", body);

    public Task<HttpResponseMessage> SendExistingCampaignAsync(int companyId, int campaignId) =>
        http.PostAsync($"api/companies/{companyId}/campaigns/{campaignId}/send", null);

    public Task<HttpResponseMessage> CancelCampaignAsync(int companyId, int campaignId) =>
        http.PostAsync($"api/companies/{companyId}/campaigns/{campaignId}/cancel", null);

    public Task<HttpResponseMessage> GetCampaignsAsync(int companyId) =>
        http.GetAsync($"api/companies/{companyId}/campaigns");

    public Task<HttpResponseMessage> GetCampaignRecipientsAsync(int companyId, int campaignId) =>
        http.GetAsync($"api/companies/{companyId}/campaigns/{campaignId}/recipients");

    public Task<HttpResponseMessage> GetMemberCampaignsAsync(int companyId, int memberId) =>
        http.GetAsync($"api/companies/{companyId}/members/{memberId}/campaigns");

    public Task<HttpResponseMessage> GetCampaignResultsAsync(int companyId) =>
        http.GetAsync($"api/companies/{companyId}/campaigns/results");

    public Task<HttpResponseMessage> GetCampaignResultAsync(int companyId, int campaignId) =>
        http.GetAsync($"api/companies/{companyId}/campaigns/{campaignId}/result");

    public Task<HttpResponseMessage> GetCampaignProgressAsync(int companyId, int campaignId) =>
        http.GetAsync($"api/companies/{companyId}/campaigns/{campaignId}/progress");

    public Task<HttpResponseMessage> GetCampaignStoreAudienceAsync(int companyId) =>
        http.GetAsync($"api/companies/{companyId}/campaigns/store-audience");

    // ──

    public Task<HttpResponseMessage> GetQivosStatsAsync() =>
        http.GetAsync("api/qivos/stats");

    public Task<HttpResponseMessage> GetQivosMembersAsync(string? search, int page, int size = 50) =>
        http.GetAsync($"api/qivos/members?page={page}&size={size}" +
                      (string.IsNullOrWhiteSpace(search) ? "" : $"&search={Uri.EscapeDataString(search)}"));

    public Task<HttpResponseMessage> GetQivosMemberAsync(Guid memberQid) =>
        http.GetAsync($"api/qivos/members/{memberQid}");

    public Task<HttpResponseMessage> GetQivosPointLogsAsync(Guid memberQid, int page, int size = 50) =>
        http.GetAsync($"api/qivos/members/{memberQid}/pointlogs?page={page}&size={size}");

    public Task<HttpResponseMessage> GetQivosCouponsAsync(Guid memberQid, int page, int size = 50) =>
        http.GetAsync($"api/qivos/members/{memberQid}/coupons?page={page}&size={size}");

    public Task<HttpResponseMessage> GetQivosTransactionsAsync(Guid memberQid, int page, int size = 50) =>
        http.GetAsync($"api/qivos/members/{memberQid}/transactions?page={page}&size={size}");

    // ── Migration ────────────────────────────────────────────────────────────────────────────────

    public Task<HttpResponseMessage> RunQivosMigrationAsync(bool dryRun = false) =>
        http.PostAsync($"api/migration/qivos-members?dryRun={dryRun}", null);

    public Task<HttpResponseMessage> RunQivosPointExpiryMigrationAsync(bool dryRun = false)
    {
        // Separate client: this one-off import outlives the shared client's 100s timeout
        // and the standard resilience attempt timeout.
        var migration = httpClientFactory.CreateClient("QivosMigration");
        if (http.DefaultRequestHeaders.Authorization is { } auth)
            migration.DefaultRequestHeaders.Authorization = auth;
        return migration.PostAsync($"api/migration/qivos-point-expiries?dryRun={dryRun}", null);
    }

    public Task<HttpResponseMessage> RunPointsExpiryBackfillAsync(bool dryRun, int? memberId = null)
    {
        // Same long-running admin client as the Qivos import: a full replay can outlive 100s.
        var migration = httpClientFactory.CreateClient("QivosMigration");
        if (http.DefaultRequestHeaders.Authorization is { } auth)
            migration.DefaultRequestHeaders.Authorization = auth;
        var url = $"api/migration/points-expiry-backfill?dryRun={dryRun}"
                + (memberId is int id ? $"&memberId={id}" : string.Empty);
        return migration.PostAsync(url, null);
    }

    // ── Legal Documents ──────────────────────────────────────────────────────

    public Task<HttpResponseMessage> GetLegalDocumentAsync(string slug) =>
        http.GetAsync($"api/legal/{slug}");

    public Task<HttpResponseMessage> UpsertLegalDocumentAsync(string slug, object body) =>
        http.PutAsJsonAsync($"api/legal/{slug}", body);
}
