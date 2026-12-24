namespace UdoWcl.MobileApp.Helpers;

/// <summary>
/// Maps API error codes to <c>AppResources</c> names. Kept free of MAUI/resx
/// so unit tests can cover aliases and the generic fallback.
/// </summary>
public static class ApiErrorKeys
{
    public const string Generic = "ApiError_Generic";

    public static string ForCode(string? code) => code switch
    {
        "QrParseError"                => "ApiError_QrParseError",
        "AadeUnavailable"             => "ApiError_AadeUnavailable",
        "ProviderNotSupported"        => "ApiError_ProviderNotSupported",
        "MemberNotFound"              => "ApiError_MemberNotFound",
        "ReceiptAlreadyQueued"        => "ApiError_ReceiptAlreadyQueued",
        "ReceiptPendingAade"          => "ApiError_ReceiptPendingAade",
        "ReceiptNotSent"              => "ApiError_ReceiptNotSent",
        "StoreNotMember"              => "ApiError_StoreNotMember",
        "NewTaxMachine"               => "ApiError_NewTaxMachine",
        "ReceiptAlreadyExists"        => "ApiError_ReceiptAlreadyExists",
        "DailyReceiptLimitReached"    => "ApiError_DailyReceiptLimitReached",
        "ReceiptTooOldForMember"      => "ApiError_ReceiptTooOldForMember",
        "ReceiptTooOld"               => "ApiError_ReceiptTooOld",
        "AadeSmallReceiptDailyLimitReached" => "ApiError_AadeSmallReceiptDailyLimitReached",
        "TaxMachineNotRegistered"     => "ApiError_TaxMachineNotRegistered",
        "ProfileNotCompleted"         => "ApiError_ProfileNotCompleted",
        "RewardNotFound"              => "ApiError_RewardNotFound",
        "TierNotEligible"             => "ApiError_TierNotEligible",
        "InsufficientPoints"          => "ApiError_InsufficientPoints",
        "BelowMinimumRedeemThreshold" => "ApiError_BelowMinimumRedeemThreshold",
        "MaxRedemptionsReached"       => "ApiError_MaxRedemptionsReached",
        "MaxIssuedPerMemberReached"   => "ApiError_MaxIssuedPerMemberReached",
        "InvalidOrExpiredOtp"         => "ApiError_InvalidOrExpiredOtp",
        "InvalidOtp"                  => "ApiError_InvalidOrExpiredOtp",
        "EmailAlreadyExists"          => "ApiError_EmailAlreadyExists",
        "StoreNotFound"               => "ApiError_StoreNotFound",
        "CompanyNotFound"             => "ApiError_CompanyNotFound",
        "BannedVat"                   => "ApiError_BannedVat",
        "MobileAlreadyRegistered"     => "ApiError_MobileAlreadyRegistered",
        "TooManyRequests"             => "ApiError_TooManyRequests",
        "OtpDeliveryFailed"           => "ApiError_OtpDeliveryFailed",
        "SessionRefreshUnavailable"   => "ApiError_SessionRefreshUnavailable",
        "ScanFailed"                  => "ApiError_ScanFailed",
        "RegisterFailed"              => Generic,
        "UpdateFailed"                => Generic,
        "LoadFailed"                  => Generic,
        "AlreadyPendingDeletion"      => "ApiError_AlreadyPendingDeletion",
        "AlreadyUsed"                 => "ApiError_AlreadyUsed",
        "ConcurrencyConflict"         => "ApiError_ConcurrencyConflict",
        "UnexpectedError"             => Generic,
        _                             => Generic,
    };
}
