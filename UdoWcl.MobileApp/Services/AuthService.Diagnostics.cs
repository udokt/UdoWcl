namespace UdoWcl.MobileApp.Services;

public partial class AuthService
{
    static partial void CaptureLogoutException(Exception ex) =>
        Sentry.SentrySdk.CaptureException(ex);
}
