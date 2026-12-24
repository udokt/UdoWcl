namespace UdoWcl.ApiService.Common;

/// <summary>Thrown when too many OTP requests are made for the same mobile number in a short window.</summary>
public sealed class OtpRateLimitedException(string mobileNumber)
    : Exception($"Too many OTP requests for {mobileNumber}. Try again later.");
