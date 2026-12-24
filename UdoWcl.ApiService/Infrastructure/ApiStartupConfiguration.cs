using UdoWcl.ServiceDefaults;

namespace UdoWcl.ApiService.Infrastructure;

public sealed record ApiStartupSettings(bool BackgroundJobsEnabled);

/// <summary>
/// Validates the API's required settings before anything touches the database (migration runs
/// right after the host is built). Connection string, Jwt:Key, ApiBaseUrl, WebBaseUrl,
/// BackgroundJobs:Enabled and Hangfire:Password differ per server and come from environment
/// variables. Jwt:Issuer/Audience and Hangfire:User are shared and come from appsettings.json;
/// they are checked so a broken published file fails at startup instead of at first use.
/// </summary>
public static class ApiStartupConfiguration
{
    public static ApiStartupSettings Validate(IConfiguration configuration, IHostEnvironment environment)
    {
        var required = new RequiredConfiguration(configuration);

        required.Value("ConnectionStrings:udowcldb");
        required.Value("Jwt:Key");
        required.Value("Jwt:Issuer");
        required.Value("Jwt:Audience");
        required.BaseUrl("ApiBaseUrl");
        required.BaseUrl("WebBaseUrl");

        // Explicit on every server: production runs the jobs, a standby in test mode must not,
        // or it would send SMS/email and expire points against its copy of the data.
        var backgroundJobsEnabled = required.Flag("BackgroundJobs:Enabled");

        // Development allows the dashboard from loopback without credentials (HangfireAdminFilter).
        if (!environment.IsDevelopment())
        {
            required.Value("Hangfire:User");
            required.Value("Hangfire:Password");
        }

        required.ThrowIfInvalid("UdoWcl API");
        return new ApiStartupSettings(backgroundJobsEnabled);
    }
}
