using System.Text.RegularExpressions;
using UdoWcl.Site.Components;
using UdoWcl.Site.Services;
using UdoWcl.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);

// ApiBaseUrl and Analytics:GaId differ per server and come from the environment;
// Notifications:ContactTo is the same everywhere and lives in appsettings.json.
var requiredConfig = new RequiredConfiguration(builder.Configuration);
var apiBase = requiredConfig.BaseUrl("ApiBaseUrl");
requiredConfig.Value("Notifications:ContactTo");
// Optional: empty disables Google Analytics and the cookie banner (e.g. on the standby server).
var gaId = builder.Configuration["Analytics:GaId"];
if (!string.IsNullOrWhiteSpace(gaId) && !Regex.IsMatch(gaId.Trim(), "^G-[A-Z0-9]+$"))
    requiredConfig.AddProblem("Analytics:GaId", $"must be a GA4 measurement ID like G-XXXXXXXXXX or empty, but is '{gaId}'");
requiredConfig.ThrowIfInvalid("Site");

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.AddServiceDefaults();

builder.Services.Configure<SiteBrandOptions>(builder.Configuration.GetSection("Brand"));
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient<SiteApiClient>(c => c.BaseAddress = apiBase);
// Email configuration and sender
builder.Services.Configure<UdoWcl.Site.Services.EmailSettings>(builder.Configuration.GetSection("Email"));
builder.Services.AddSingleton<UdoWcl.Site.Services.IEmailSender, UdoWcl.Site.Services.SmtpEmailSender>();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

// Existing apps request images as /wwwroot/img/...; map that to the web root.
app.Use((context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/wwwroot", out var rest))
        context.Request.Path = rest;
    return next();
});
// Serves files present on disk at runtime (e.g. coupon images copied after publish).
app.UseStaticFiles();

app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();
app.MapDefaultEndpoints();

app.Run();
