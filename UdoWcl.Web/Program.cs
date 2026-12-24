using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Localization;
using System.Globalization;
using UdoWcl.Web;
using UdoWcl.Web.Auth;
using UdoWcl.Web.Components;
using UdoWcl.Web.Services;
using UdoWcl.ServiceDefaults;
using Microsoft.FluentUI.AspNetCore.Components;

var builder = WebApplication.CreateBuilder(args);

// Per-server setting: comes from the environment (ApiBaseUrl), never from a published appsettings file.
var requiredConfig = new RequiredConfiguration(builder.Configuration);
var apiBaseUrl = requiredConfig.BaseUrl("ApiBaseUrl");
requiredConfig.ThrowIfInvalid("UdoWcl admin web");

// Add service defaults & Aspire client integrations.
builder.AddServiceDefaults();

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents(options =>
        options.MaxBufferedUnacknowledgedRenderBatches = 20)
    .AddHubOptions(hub =>
        hub.MaximumReceiveMessageSize = 1024 * 1024); // 1 MB

// Localization
builder.Services.AddLocalization(options => options.ResourcesPath = "Resources");

builder.Services.AddAuthentication();
builder.Services.AddAuthorizationCore();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<JwtAuthStateProvider>();
builder.Services.AddScoped<AuthenticationStateProvider>(sp =>
    sp.GetRequiredService<JwtAuthStateProvider>());
builder.Services.AddScoped<CompanyContext>();
// Token refresh services and handler for automatic 401 retry
builder.Services.AddScoped<ITokenRefresher, TokenRefresher>();
builder.Services.AddTransient<AuthTokenRefreshHandler>();

builder.Services.AddFluentUIComponents();

builder.Services.AddOutputCache();

#pragma warning disable EXTEXP0001 // RemoveAllResilienceHandlers is experimental
builder.Services.AddHttpClient<UdoWclApiClient>(client =>
    {
        client.BaseAddress = apiBaseUrl;
    })
   // attach refresh handler so API requests transparently attempt refresh on 401
   .AddHttpMessageHandler<AuthTokenRefreshHandler>()
   // CRITICAL: this client issues non-idempotent writes (e.g. campaign create/send).
   // The shared service defaults attach AddStandardResilienceHandler(), whose retry
   // strategy would re-issue a POST after a lost/timed-out response and could create a
   // duplicate campaign (announcements have no offer-overlap guard to catch it). Strip
   // resilience so writes are never auto-retried; the SignalR-driven UI surfaces failures.
   .RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001

// One-off Qivos expiry import. The shared client keeps the default 100s timeout.
// Standard resilience (10s attempt / 30s total) is removed so this call can finish.
#pragma warning disable EXTEXP0001 // RemoveAllResilienceHandlers is experimental
builder.Services.AddHttpClient("QivosMigration", client =>
    {
        client.BaseAddress = apiBaseUrl;
        client.Timeout = TimeSpan.FromMinutes(30);
    })
    .RemoveAllResilienceHandlers()
    .AddHttpMessageHandler<AuthTokenRefreshHandler>();
#pragma warning restore EXTEXP0001


var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

app.UseAntiforgery();

app.UseOutputCache();

// Localisation — el-GR default, en-US available; preference stored in a cookie
var supportedCultures = new[] { new CultureInfo("el-GR"), new CultureInfo("en-US") };
var localizationOptions = new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture("el-GR"),
    SupportedCultures    = supportedCultures.ToList(),
    SupportedUICultures  = supportedCultures.ToList()
};
// Cookie provider first so user preference overrides the default
localizationOptions.RequestCultureProviders.Insert(0, new CookieRequestCultureProvider());

app.UseRequestLocalization(localizationOptions);

// Culture-switching endpoint — sets the ASP.NET Core culture cookie and redirects
app.MapGet("/api/culture", (string culture, string redirectUri, HttpContext ctx) =>
{
    if (!string.IsNullOrWhiteSpace(culture))
    {
        ctx.Response.Cookies.Append(
            CookieRequestCultureProvider.DefaultCookieName,
            CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(culture)),
            new CookieOptions { Expires = DateTimeOffset.UtcNow.AddYears(1), IsEssential = true, SameSite = SameSiteMode.Lax });
    }
    return Results.LocalRedirect(redirectUri);
});

app.MapStaticAssets();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.MapDefaultEndpoints();

app.Run();
