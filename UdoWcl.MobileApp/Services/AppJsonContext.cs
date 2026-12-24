using System.Text.Json.Serialization;
using UdoWcl.MobileApp.Models;

namespace UdoWcl.MobileApp.Services;

/// <summary>
/// Source-generated JSON metadata for every DTO/model that flows through
/// <see cref="JsonSerializer"/> in this app (API responses/requests, SecureStorage
/// payloads, and the on-disk reward cache).
///
/// Why this exists: without a <see cref="JsonSerializerContext"/>, System.Text.Json
/// falls back to reflection to build serialization metadata for each type. The .NET
/// linker/trimmer used for Release iOS/Android builds can strip the constructors,
/// properties, or converters that reflection-based (de)serialization relies on,
/// causing deserialize failures (or silent null results) only in Release — never
/// seen in Debug, where trimming is disabled.
///
/// <see cref="UdoWclMobileApiClient"/> and <see cref="TokenService"/> use this context
/// exclusively (no reflection-based fallback resolver) and call the
/// <c>JsonSerializer.Serialize/Deserialize(value, JsonTypeInfo&lt;T&gt;)</c> overloads
/// with e.g. <c>AppJsonContext.Default.MemberAuthResult</c>, so these call sites are
/// completely free of IL2026 trim-analysis warnings and safe under full linking.
/// Every DTO added to the API surface must be added to this context, or the app will
/// throw <see cref="NotSupportedException"/> for that type at runtime instead of silently
/// falling back to (potentially trimmed-away) reflection.
/// </summary>
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(object))]
[JsonSerializable(typeof(MemberInfo))]
[JsonSerializable(typeof(RewardTypeCache))]
[JsonSerializable(typeof(List<RewardTypeCache>))]
[JsonSerializable(typeof(HomeScreenCache))]
[JsonSerializable(typeof(PromoCacheItem))]
[JsonSerializable(typeof(List<PromoCacheItem>))]
[JsonSerializable(typeof(MemberAuthResult))]
[JsonSerializable(typeof(MemberDetailResult))]
[JsonSerializable(typeof(RegisterMemberBody))]
[JsonSerializable(typeof(UpdateMemberBody))]
[JsonSerializable(typeof(ReceiptResult))]
[JsonSerializable(typeof(TransactionResult))]
[JsonSerializable(typeof(PagedTransactionResult))]
[JsonSerializable(typeof(PendingReceiptResult))]
[JsonSerializable(typeof(List<PendingReceiptResult>))]
[JsonSerializable(typeof(RewardTypeResult))]
[JsonSerializable(typeof(List<RewardTypeResult>))]
[JsonSerializable(typeof(CreateRewardTypeRequest))]
[JsonSerializable(typeof(StoreResult))]
[JsonSerializable(typeof(List<StoreResult>))]
[JsonSerializable(typeof(MemberCategoryResult))]
[JsonSerializable(typeof(List<MemberCategoryResult>))]
[JsonSerializable(typeof(CategoryRewardsResult))]
[JsonSerializable(typeof(List<CategoryRewardsResult>))]
[JsonSerializable(typeof(RedemptionResult))]
[JsonSerializable(typeof(PostalCodeResult))]
[JsonSerializable(typeof(VersionCheckResult))]
[JsonSerializable(typeof(LegalDocumentResult))]
[JsonSerializable(typeof(SupportInfoResult))]
[JsonSerializable(typeof(FaqItem))]
[JsonSerializable(typeof(List<FaqItem>))]
[JsonSerializable(typeof(PromotionResult))]
[JsonSerializable(typeof(List<PromotionResult>))]
[JsonSerializable(typeof(SpecialOfferCouponResult))]
[JsonSerializable(typeof(List<SpecialOfferCouponResult>))]
[JsonSerializable(typeof(SpecialOfferCycleResult))]
[JsonSerializable(typeof(List<SpecialOfferCycleResult>))]
[JsonSerializable(typeof(SpecialOfferSummaryResult))]
[JsonSerializable(typeof(List<SpecialOfferSummaryResult>))]
[JsonSerializable(typeof(SpecialOfferNearMissResult))]
[JsonSerializable(typeof(List<SpecialOfferNearMissResult>))]
[JsonSerializable(typeof(RefreshTokenRequest))]
[JsonSerializable(typeof(SendOtpRequest))]
[JsonSerializable(typeof(VerifyOtpRequest))]
[JsonSerializable(typeof(MemberLoginRequest))]
[JsonSerializable(typeof(ScanReceiptRequest))]
[JsonSerializable(typeof(CreateRedemptionRequest))]
[JsonSerializable(typeof(ChallengeRedemptionRequest))]
[JsonSerializable(typeof(ChallengeRedemptionResult))]
[JsonSerializable(typeof(ConfirmRedemptionRequest))]
[JsonSerializable(typeof(RecordInteractionRequest))]
[JsonSerializable(typeof(List<RecordInteractionRequest>))]
[JsonSerializable(typeof(RecordInteractionBatchRequest))]
[JsonSerializable(typeof(EmptyRequest))]
[JsonSerializable(typeof(MemberLogoutRequestBody))]
internal partial class AppJsonContext : JsonSerializerContext
{
}
