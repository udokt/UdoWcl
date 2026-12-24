using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using UdoWcl.ApiService.Infrastructure;
using UdoWcl.ServiceDefaults;

namespace UdoWcl.Tests;

public class StartupConfigurationTests
{
    private static Dictionary<string, string?> ValidApiSettings() => new()
    {
        ["ConnectionStrings:udowcldb"] = "Host=localhost;Database=x",
        ["Jwt:Key"] = "test-jwt-key-0123456789-0123456789-abcdef",
        ["Jwt:Issuer"] = "https://api.example.test",
        ["Jwt:Audience"] = "https://api.example.test",
        ["ApiBaseUrl"] = "https://api.example.test/",
        ["WebBaseUrl"] = "https://admin.example.test",
        ["BackgroundJobs:Enabled"] = "true",
        ["Hangfire:User"] = "admin",
        ["Hangfire:Password"] = "secret"
    };

    private static IConfiguration Config(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private static IHostEnvironment Env(string name) => new HostingEnvironment { EnvironmentName = name };

    private static InvalidOperationException ValidateFails(Dictionary<string, string?> values, string env = "Production") =>
        Assert.Throws<InvalidOperationException>(() => ApiStartupConfiguration.Validate(Config(values), Env(env)));

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("False", false)]
    [InlineData(" TRUE ", true)]
    public void Api_ValidSettings_ReturnsBackgroundJobsSwitch(string value, bool expected)
    {
        var values = ValidApiSettings();
        values["BackgroundJobs:Enabled"] = value;

        var settings = ApiStartupConfiguration.Validate(Config(values), Env(Environments.Production));

        Assert.Equal(expected, settings.BackgroundJobsEnabled);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("yes")]
    [InlineData("0")]
    public void Api_BackgroundJobsSwitch_MustBeExplicitTrueOrFalse(string? value)
    {
        // A forgotten variable must stop startup, never silently switch production jobs off.
        var values = ValidApiSettings();
        values["BackgroundJobs:Enabled"] = value;

        var ex = ValidateFails(values);

        Assert.Contains("BackgroundJobs__Enabled", ex.Message);
    }

    [Fact]
    public void Api_ListsEveryProblemInOneError()
    {
        var ex = ValidateFails([]);

        foreach (var key in new[] { "ConnectionStrings__udowcldb", "Jwt__Key", "Jwt__Issuer", "Jwt__Audience",
                     "ApiBaseUrl", "WebBaseUrl", "BackgroundJobs__Enabled", "Hangfire__User", "Hangfire__Password" })
            Assert.Contains(key, ex.Message);
    }

    [Fact]
    public void Api_HangfirePassword_NotRequiredInDevelopment()
    {
        var values = ValidApiSettings();
        values.Remove("Hangfire:User");
        values.Remove("Hangfire:Password");

        ApiStartupConfiguration.Validate(Config(values), Env(Environments.Development));

        Assert.Contains("Hangfire__Password", ValidateFails(values, Environments.Production).Message);
    }

    [Theory]
    [InlineData("api.example.test")]
    [InlineData("/relative")]
    [InlineData("ftp://api.example.test")]
    public void Api_BaseUrls_MustBeAbsoluteHttp(string url)
    {
        var values = ValidApiSettings();
        values["WebBaseUrl"] = url;

        Assert.Contains("WebBaseUrl", ValidateFails(values).Message);
    }

    [Theory]
    [InlineData("https://api.example.test", "https://api.example.test/")]
    [InlineData("https://api.example.test/", "https://api.example.test/")]
    [InlineData("https://host.test/api", "https://host.test/api/")]
    [InlineData(" http://localhost:5427 ", "http://localhost:5427/")]
    public void BaseUrl_IsNormalisedWithTrailingSlash(string value, string expected)
    {
        var required = new RequiredConfiguration(Config(new() { ["ApiBaseUrl"] = value }));

        var uri = required.BaseUrl("ApiBaseUrl");

        Assert.Empty(required.Problems);
        Assert.Equal(expected, uri!.AbsoluteUri);
    }
}
