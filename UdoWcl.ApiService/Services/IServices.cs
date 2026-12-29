using UdoWcl.ApiService.DTOs;

namespace UdoWcl.ApiService.Services;

public interface ICompanyService
{
    Task<IEnumerable<CompanyDto>> GetAllAsync();
    Task<CompanyDto?> GetByIdAsync(int id);
    Task<CompanyDto> CreateAsync(CreateCompanyRequest request);
    Task UpdateAsync(int id, CreateCompanyRequest request);
    Task DeactivateAsync(int id);
    Task<SupportInfoDto?> GetSupportInfoAsync(int id);
    Task UpdateSupportInfoAsync(int id, UpdateSupportInfoRequest request);
}

public interface IMemberService
{
    Task<MemberDetailDto?> GetByMobileAsync(int companyId, string mobileNumber);
    Task<MemberDetailDto?> GetByCardAsync(int companyId, string cardNumber);
    Task<MemberDetailDto?> GetByIdAsync(int companyId, int id);
    /// <param name="sort">
    /// <c>newest</c> (default), <c>points</c> (most usable points first) or <c>name</c> (A-Z, unnamed members last).
    /// Unknown values fall back to <c>newest</c>.
    /// </param>
    Task<PagedResult<MemberSummaryDto>> GetByCompanyAsync(
        int companyId, string? search = null, string? status = null, string? source = null,
        string? category = null, int page = 1, int pageSize = 50, CancellationToken ct = default,
        int? storeId = null, int? purchasedStoreId = null, string? sort = null);
    Task<MemberDetailDto> RegisterAsync(int companyId, RegisterMemberRequest request);
    Task UpdateAsync(int companyId, int id, UpdateMemberRequest request);
    /// <summary>
    /// Operator/PlatformAdmin update of physical card and address. The member must belong to
    /// <paramref name="companyId"/>. Null fields are left unchanged; empty string clears.
    /// Does not touch the system-generated e-card.
    /// </summary>
    Task UpdateCardAddressAsync(int companyId, int id, UpdateMemberCardAddressRequest request);
    Task DeactivateAsync(int companyId, int id);
    Task PatchLimitOverrideAsync(int companyId, int id, bool bypass);
    /// <summary>Disable account, mark pending deletion (20-day grace), revoke marketing consent, send Greek confirmation email.</summary>
    Task RequestDeletionAsync(int companyId, int id);
    /// <summary>Operator cancels a pending deletion: re-enables the account and clears deletion flags.</summary>
    Task CancelDeletionAsync(int companyId, int id);
    /// <summary>Immediately and permanently remove a member and all related data (GDPR hard delete).</summary>
    Task HardDeleteAsync(int companyId, int id);
}

public interface IStoreService
{
    Task<IEnumerable<StoreDto>> GetByCompanyAsync(int companyId);
    Task<StoreDto?> GetByIdAsync(int companyId, int id);
    Task<StoreDto> CreateAsync(int companyId, CreateStoreRequest request);
    Task UpdateAsync(int companyId, int id, CreateStoreRequest request);
    Task DeleteAsync(int companyId, int id);
    Task<IEnumerable<TaxMachineDto>> GetTaxMachinesAsync(int companyId, int storeId);
    Task<TaxMachineDto> AddTaxMachineAsync(int companyId, int storeId, CreateTaxMachineRequest request);
    Task RemoveTaxMachineAsync(int companyId, string serialNumber);
    Task<StoreStatsDto> GetStatsAsync(int companyId, int storeId);

    // Store Groups
    Task<IEnumerable<StoreGroupDto>> GetGroupsAsync(int companyId);
    Task<StoreGroupDto?> GetGroupByIdAsync(int companyId, int groupId);
    Task<StoreGroupDto> CreateGroupAsync(int companyId, CreateStoreGroupRequest request);
    Task UpdateGroupAsync(int companyId, int groupId, UpdateStoreGroupRequest request);
    Task DeleteGroupAsync(int companyId, int groupId);
    Task AddStoreToGroupAsync(int storeId, int groupId, int companyId);
    Task RemoveStoreFromGroupAsync(int storeId, int groupId, int companyId);
}

public interface IReceiptService
{
    Task<(bool success, string? error, ReceiptDto? receipt)> ScanAsync(
        int companyId, ScanReceiptRequest request, string scannedBy = "Operator");
    Task<IEnumerable<ReceiptDto>> GetByMemberAsync(int companyId, int memberId);
    Task<double> GetBalanceAsync(int companyId, int memberId);
    Task<PagedResult<TransactionDto>> GetTransactionsAsync(int memberId, int companyId, int page, int pageSize,
        string? kind = null, string? search = null);
    Task<List<TransactionDto>> ExportTransactionsAsync(int memberId, int companyId,
        string? kind = null, string? search = null);
    /// <summary>The member's recently queued AADE receipts and what became of each.</summary>
    Task<List<PendingReceiptDto>> GetPendingReceiptsAsync(int companyId, int memberId);
    /// <summary>Company-wide, filterable, paged receipt browse for operators/admins (web only).</summary>
    Task<ReceiptBrowseResult> GetCompanyReceiptsAsync(
        int companyId, DateTime? from, DateTime? to, int? storeId, int? memberId,
        string? memberSearch, int page, int pageSize, bool includeSummary);
    Task ManualAdjustmentAsync(int companyId, ManualAdjustmentRequest request, string operatorUserId);
}

public enum StaffDeleteResult
{
    NotFound,
    NotAllowed,
    Deleted,
    Anonymised,
    Failed
}

public interface IAuthService
{
    // ── OTP / Member ─────────────────────────────────────────────────────────
    /// <summary>Generate and persist an OTP; SMS delivery is a TODO stub.</summary>
    Task SendOtpAsync(string mobileNumber, string purpose);

    /// <summary>Read-only check that an OTP is valid (not yet used, not expired). Does NOT consume it,
    /// but a wrong code counts towards the code's attempt limit. Returns "TooManyRequests" when the mobile is locked out.</summary>
    Task<(bool valid, string? error)> VerifyOtpAsync(string mobileNumber, string otpCode, string purpose);

    /// <summary>Atomically validates an OTP and marks it used. Must be called before any consequential
    /// action (login, registration) that depends on OTP proof — this is the only place an OTP is consumed.</summary>
    Task<(bool valid, string? error)> ConsumeOtpAsync(string mobileNumber, string otpCode, string purpose);

    /// <summary>
    /// Verifies and consumes the OTP, then looks up the member by mobile within the company and issues a JWT.
    /// </summary>
    Task<(MemberAuthResponse? data, string? error)> MemberLoginAsync(int companyId, string mobileNumber, string otpCode);

    /// <summary>
    /// Issues access + refresh tokens for an already-authenticated member (OTP already consumed).
    /// Used after atomic MemberRegister so clients do not need a second OTP purpose.
    /// </summary>
    Task<MemberAuthResponse?> IssueMemberTokensAsync(int memberId);

    /// <summary>Refresh a member access token using a refresh token.</summary>
    Task<MemberAuthResponse?> RefreshMemberTokenAsync(string refreshToken);

    /// <summary>
    /// Revoke a member's refresh token(s). When <paramref name="refreshToken"/> is provided,
    /// only that specific token is revoked (its hash is looked up and matched) — this is what
    /// a client-side logout call should send, so a logout that was captured/queued while offline
    /// and retried later can never revoke a newer session the member has since logged into with
    /// a different refresh token. When null, all active tokens for the member are revoked (used
    /// for an explicit "logout all sessions" action, not the normal single-device logout).
    /// </summary>
    Task LogoutMemberAsync(int memberId, string? refreshToken = null);

    /// <summary>Returns true if an active member with the given mobile exists for the company.</summary>
    Task<bool> MemberExistsAsync(int companyId, string mobileNumber);

    // ── Operator ─────────────────────────────────────────────────────────────
    /// <summary>Email + password login for Operators and PlatformAdmins.</summary>
    Task<AuthTokenResponse?> OperatorLoginAsync(OperatorLoginRequest request);

    /// <summary>Refresh an operator/app-user access token using a refresh token.</summary>
    Task<AuthTokenResponse?> RefreshOperatorTokenAsync(string refreshToken);

    /// <summary>Revoke all refresh tokens for an operator (logout all sessions).</summary>
    Task LogoutOperatorAsync(string userId);

    /// <summary>
    /// Create an inactive AppUser for the operator and return the set-password token.
    /// Caller is responsible for emailing the token.
    /// </summary>
    Task<(bool success, string? error, string? setPasswordToken)> InviteOperatorAsync(InviteOperatorRequest request);

    /// <summary>PlatformAdmin creates an operator account directly with a known password (active immediately).</summary>
    Task<(bool success, string? error, OperatorDto? dto)> CreateOperatorDirectAsync(CreateOperatorRequest request);

    /// <summary>PlatformAdmin creates a CashierPos account for a specific store (active immediately).</summary>
    Task<(bool success, string? error, OperatorDto? dto)> CreateCashierDirectAsync(CreateCashierRequest request);

    /// <summary>
    /// Deletes an Operator / CashierPos account. A user that no record references is removed outright;
    /// otherwise the account is anonymised (name, email, password and roles erased, sign-in blocked,
    /// <c>DeletedAt</c> stamped) so ledger rows, redemptions and audit entries keep a valid user id.
    /// Authorisation (company / store / role scoping) is the caller's responsibility.
    /// </summary>
    Task<StaffDeleteResult> DeleteStaffUserAsync(string userId);

    /// <summary>Trigger a password-reset token for the given email (forgot-password flow).</summary>
    Task<(bool success, string? resetToken)> ForgotPasswordAsync(string email);

    /// <summary>Apply a reset / invite set-password token issued by Identity.</summary>
    Task<(bool success, string? error)> SetPasswordAsync(SetPasswordRequest request);

    /// <summary>Authenticated operator changes their own password.</summary>
    Task<(bool success, string? error)> ChangePasswordAsync(string userId, ChangePasswordRequest request);
}

public interface IBannedVatService
{
    Task<IEnumerable<BannedVatDto>> GetByCompanyAsync(int companyId);
    Task<BannedVatDto> CreateAsync(int companyId, CreateBannedVatRequest request, string createdByUserId);
    Task DeleteAsync(int companyId, int id);
}

public interface IFaqService
{
    Task<IEnumerable<FaqItemDto>> GetByCompanyAsync(int companyId);
    Task<FaqItemDto> CreateAsync(int companyId, CreateFaqItemRequest request, string createdByUserId);
    Task UpdateAsync(int companyId, int id, UpdateFaqItemRequest request, string updatedByUserId);
    Task DeleteAsync(int companyId, int id);
}

public interface IProfileTokenService
{
    /// <summary>
    /// Creates (or replaces) an unused profile token for the member and
    /// sends an SMS with the completion link.
    /// </summary>
    Task<Guid> CreateAndSendAsync(int memberId, int companyId);

    /// <summary>Returns token info for the /join/{token} page, or null if invalid/already used.</summary>
    Task<ProfileTokenInfoDto?> GetInfoAsync(Guid token);

    /// <summary>Applies the profile data and marks the token as used.</summary>
    Task<(bool success, string? error)> CompleteAsync(Guid token, CompleteProfileRequest request);
}
