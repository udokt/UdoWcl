namespace UdoWcl.MobileApp.Services;

/// <summary>Reports unexpected scan failures. Production wires this to Sentry.</summary>
public interface IExceptionReporter
{
    void Capture(Exception exception);
}
