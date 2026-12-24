namespace UdoWcl.ApiService.Common;

/// <summary>Thrown when the SMS provider fails to accept/deliver an OTP message.</summary>
public sealed class OtpDeliveryFailedException(string mobileNumber)
    : Exception($"Failed to deliver OTP SMS to {mobileNumber}.");
