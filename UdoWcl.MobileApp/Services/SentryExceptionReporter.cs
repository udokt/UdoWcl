namespace UdoWcl.MobileApp.Services;

public sealed class SentryExceptionReporter : IExceptionReporter
{
    public void Capture(Exception exception) => Sentry.SentrySdk.CaptureException(exception);
}
