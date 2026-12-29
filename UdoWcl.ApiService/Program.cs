using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Serilog;
using Hangfire;
using Hangfire.PostgreSql;
using UdoWcl.ApiService.EngineNo9;
using UdoWcl.ApiService.Middleware;
using UdoWcl.ApiService.Infrastructure;
using UdoWcl.ApiService.Jobs;
using UdoWcl.ApiService.Options;
using UdoWcl.ApiService.Services;
using UdoWcl.ApiService.Services.Qivos;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

try
{
    Log.Information("Starting UdoWcl API...");
    var builder = WebApplication.CreateBuilder(args);

    // Fail fast, before migration, if any per-server environment variable is missing.
    var startupSettings = ApiStartupConfiguration.Validate(builder.Configuration, builder.Environment);

    builder.Host.UseSerilog((context, services, configuration) => configuration
        .ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext());

    // Add service defaults & Aspire client integrations.
    builder.AddServiceDefaults();

    // Register PostgreSQL DbContext
    builder.Services.AddHttpContextAccessor();
    builder.Services.AddScoped<AuditSaveChangesInterceptor>();
    builder.Services.AddDbContext<AppDbContext>((sp, options) =>
        options.UseNpgsql(builder.Configuration.GetConnectionString("udowcldb"))
               .AddInterceptors(sp.GetRequiredService<AuditSaveChangesInterceptor>()));

    // Qivos legacy schema (read-only, same database)
    builder.Services.AddDbContext<QivosDbContext>(options =>
        options.UseNpgsql(builder.Configuration.GetConnectionString("udowcldb")));

    // elpostcodes schema (same database). Own context so AppDbContext migrations never own these tables.
    builder.Services.AddDbContext<ElPostcodesDbContext>(options =>
        options.UseNpgsql(
            builder.Configuration.GetConnectionString("udowcldb"),
            npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "elpostcodes")));

    // Identity
    builder.Services.AddIdentity<AppUser, IdentityRole>(options =>
    {
        options.Password.RequireDigit           = true;
        options.Password.RequiredLength         = 8;
        options.Password.RequireNonAlphanumeric = false;
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders();

    // JWT Authentication
    var jwtKey = builder.Configuration["Jwt:Key"] ?? throw new InvalidOperationException("Jwt:Key is not configured");
    builder.Services.AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme    = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultForbidScheme       = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultSignInScheme       = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultSignOutScheme      = JwtBearerDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer           = true,
            ValidateAudience         = true,
            ValidateLifetime         = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer              = builder.Configuration["Jwt:Issuer"],
            ValidAudience            = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey         = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            RoleClaimType            = System.Security.Claims.ClaimTypes.Role,
            NameClaimType            = System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Sub
        };
    });
    builder.Services.AddAuthorization(options =>
    {
        options.AddPolicy("PlatformAdminPolicy", p => p.RequireRole("PlatformAdmin"));
        options.AddPolicy("OperatorPolicy",      p => p.RequireRole("PlatformAdmin", "Operator"));
        options.AddPolicy("MemberPolicy",        p => p.RequireRole("Member"));
        options.AddPolicy("AnyAuthPolicy",       p => p.RequireAuthenticatedUser());
    });

    // Named HttpClient for QR provider fetches (no auto-redirect, 5 s connect timeout,
    // own retry pipeline) — see ReceiptProviderHttpClient.
    builder.Services.AddReceiptProviderHttpClient();
    builder.Services.Configure<ReceiptProviderOptions>(builder.Configuration.GetSection(ReceiptProviderOptions.SectionName));
    builder.Services.AddScoped<QrSelector>();

    // Application services
    builder.Services.AddScoped<ICompanyService, CompanyService>();
    builder.Services.AddScoped<IDashboardService, DashboardService>();
    builder.Services.AddScoped<IMemberService,  MemberService>();
    builder.Services.AddScoped<IStoreService,   StoreService>();
    builder.Services.AddScoped<ICreditNoteService, CreditNoteService>();
    builder.Services.AddScoped<IReceiptService, ReceiptService>();
    builder.Services.AddScoped<IReceiptLineService, ReceiptLineService>();
    builder.Services.AddScoped<IAuthService,    AuthService>();
    builder.Services.AddScoped<IPointsEngine,   PointsEngine>();
    builder.Services.AddScoped<IRedemptionNotificationService, RedemptionNotificationService>();
    builder.Services.AddScoped<IConsentService, ConsentService>();
    builder.Services.AddScoped<IConsentActorAccessor, HttpConsentActorAccessor>();
    builder.Services.AddScoped<ISpecialOfferEngine, SpecialOfferEngine>();
    builder.Services.AddScoped<ISpecialOfferPackageService, SpecialOfferPackageService>();
    builder.Services.AddScoped<ISpecialOfferReportService, SpecialOfferReportService>();
    builder.Services.AddScoped<IBannedVatService, BannedVatService>();
    builder.Services.AddScoped<IProfileTokenService, ProfileTokenService>();
    builder.Services.AddScoped<IQivosService,      QivosService>();
    builder.Services.AddScoped<ICampaignService, CampaignService>();
    builder.Services.AddScoped<ILegalDocumentService, LegalDocumentService>();
    builder.Services.AddScoped<IFaqService, FaqService>();
        builder.Services.AddScoped<IPromotionService, PromotionService>();
    builder.Services.AddScoped<IContentInteractionService, ContentInteractionService>();
    builder.Services.AddScoped<QivosMigrationService>();
    builder.Services.AddScoped<PointsExpiryBackfillService>();
    // Idempotency helper
    builder.Services.AddScoped<IIdempotencyService, IdempotencyService>();

    // SMS
    builder.Services.Configure<EasySmsOptions>(builder.Configuration.GetSection("EasySms"));
    // Register the concrete EasySmsService as the typed HttpClient, then expose it under both
    // capability interfaces so the sender and the balance pre-flight resolve consistently.
    //
    // CRITICAL: bulk SMS submission is NON-IDEMPOTENT — the provider has no client
    // idempotency key, so a retried request can accept (and charge for) the same batch
    // again. The shared service defaults attach AddStandardResilienceHandler(), whose
    // retry strategy would re-issue a POST after a lost/timed-out response. Strip all
    // resilience handlers from this client so provider submissions are NEVER auto-retried;
    // keep a bounded per-request timeout so a hung submission cannot block a job forever.
#pragma warning disable EXTEXP0001 // RemoveAllResilienceHandlers is experimental
    builder.Services.AddHttpClient<EasySmsService>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(100);
        })
        .RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
    builder.Services.AddTransient<ISmsSender>(sp => sp.GetRequiredService<EasySmsService>());
    builder.Services.AddTransient<ISmsBalanceChecker>(sp => sp.GetRequiredService<EasySmsService>());

    // App Review reviewer login bypass (H-04)
    builder.Services.Configure<ReviewerOptions>(builder.Configuration.GetSection("Reviewer"));

    // OTP brute-force protection (H1): per-code attempt limit, per-mobile lockout, daily SMS cap
    builder.Services.Configure<OtpSecurityOptions>(builder.Configuration.GetSection("OtpSecurity"));

    // Brand shown to members in SMS/email texts (per customer: Brand__* environment variables)
    builder.Services.Configure<BrandOptions>(builder.Configuration.GetSection("Brand"));

    // Email
    builder.Services.Configure<EmailSettings>(builder.Configuration.GetSection("Email"));
    builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
    builder.Services.AddSingleton<IUnsubscribeLinkService, UnsubscribeLinkService>();

    // Hangfire — scheduled jobs backed by the same PostgreSQL database
    builder.Services.AddHangfire(config => config
        .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
        .UseSimpleAssemblyNameTypeSerializer()
        .UseRecommendedSerializerSettings()
        .UsePostgreSqlStorage(
            o => o.UseNpgsqlConnection(builder.Configuration.GetConnectionString("udowcldb")),
            new PostgreSqlStorageOptions
            {
                // Reclaim orphaned lock rows quickly so a process killed mid-run (e.g. Stop
                // Debugging) can't wedge the next startup for the 10-minute default.
                DistributedLockTimeout = TimeSpan.FromMinutes(1)
            }));
    // Storage stays registered even with jobs off: CampaignService enqueues sends and the
    // dashboard reads it. Only the server that executes jobs is switched.
    if (startupSettings.BackgroundJobsEnabled)
        builder.Services.AddHangfireServer();

    // Register jobs for DI (scoped so they get a fresh AppDbContext per run)
    builder.Services.AddScoped<DeletionPurgeJob>();
    builder.Services.AddScoped<ReceiptLineRetentionJob>();
    builder.Services.AddScoped<PointsExpiryJob>();
    builder.Services.AddScoped<SpecialOfferCouponExpiryJob>();
    builder.Services.AddScoped<BirthdayPointsJob>();
    builder.Services.AddScoped<AadeRetryJob>();
    builder.Services.AddScoped<CampaignAttributionJob>();
    builder.Services.AddScoped<CampaignDispatchJob>();
    builder.Services.AddScoped<SmsDeliveryReportJob>();
    builder.Services.Configure<AlertOptions>(builder.Configuration.GetSection("Alerts"));
    builder.Services.AddScoped<SmsHealthMonitorJob>();

    // Rate limiting, partitioned per client IP (IPv6 per /64) — a limiter with no partition key
    // is shared globally across ALL callers. These per-IP limits only slow down a single source;
    // the real OTP brute-force protection is the per-code/per-mobile counting in AuthService.
    builder.Services.AddRateLimiter(options =>
    {
        static System.Threading.RateLimiting.RateLimitPartition<string> PerClientPerMinute(
            HttpContext httpContext, int permitLimit) =>
            System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
                RateLimitPartitions.ClientKey(httpContext), _ =>
                    new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
                    {
                        PermitLimit          = permitLimit,
                        Window               = TimeSpan.FromMinutes(1),
                        QueueProcessingOrder = System.Threading.RateLimiting.QueueProcessingOrder.OldestFirst,
                        QueueLimit           = 0
                    });

        // otp/send and otp/verify
        options.AddPolicy("otp", httpContext => PerClientPerMinute(httpContext, 5));
        // Endpoints that consume an OTP (member/login, register, redemptions/confirm). Generous
        // because mobile carriers put many members behind one IP (CGNAT).
        options.AddPolicy("otp-consume", httpContext => PerClientPerMinute(httpContext, 20));
        // member-exists: soft limit only — the mobile app retries GETs on 429 honouring Retry-After.
        options.AddPolicy("member-exists", httpContext => PerClientPerMinute(httpContext, 30));

        options.RejectionStatusCode = 429;
        // Same envelope as the controllers' own 429s so published app versions show their
        // localized "TooManyRequests" message instead of a raw "HTTP 429".
        options.OnRejected = async (context, cancellationToken) =>
        {
            if (context.Lease.TryGetMetadata(System.Threading.RateLimiting.MetadataName.RetryAfter, out var retryAfter))
                context.HttpContext.Response.Headers.RetryAfter =
                    ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);

            Log.Warning("Rate limit rejected {Method} {Path} from {ClientKey}",
                context.HttpContext.Request.Method, context.HttpContext.Request.Path,
                RateLimitPartitions.ClientKey(context.HttpContext));

            await context.HttpContext.Response.WriteAsJsonAsync(
                UdoWcl.ApiService.Common.ApiResponse<object>.Fail("TooManyRequests"), cancellationToken);
        };
    });

    // MVC controllers
    builder.Services.AddControllers(o => o.Filters.Add<UdoWcl.ApiService.Infrastructure.CompanyAccessFilter>())
        .AddJsonOptions(o => o.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase);

    builder.Services.AddProblemDetails();
    builder.Services.AddOpenApi();

    var app = builder.Build();

    // ── Seed roles and default admin ──────────────────────────────────────────
    using (var scope = app.Services.CreateScope())
    {
        var db          = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();          // creates DB + applies all migrations

        var roleManager     = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager     = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var config          = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var reviewerOptions = scope.ServiceProvider.GetRequiredService<IOptions<ReviewerOptions>>().Value;
        var logger          = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        await DbSeeder.SeedAsync(db, roleManager, userManager, config, reviewerOptions, logger);
        await GreekPostalCodeSeeder.SeedAsync(db, logger);
    }

    app.UseExceptionHandler(new Microsoft.AspNetCore.Builder.ExceptionHandlerOptions
    {
        ExceptionHandler = GlobalExceptionHandler.HandleAsync
    });
    app.UseRateLimiter();

    if (app.Environment.IsDevelopment())
        app.MapOpenApi();

    app.UseAuthentication();
    app.UseAuthorization();

    // Hangfire dashboard — local access in dev, PlatformAdmin only in prod
    app.UseHangfireDashboard("/hangfire", new DashboardOptions
    {
        Authorization = [new HangfireAdminFilter(app.Environment, app.Configuration)]
    });

    if (!startupSettings.BackgroundJobsEnabled)
    {
        Log.Warning("Background jobs are DISABLED (BackgroundJobs:Enabled=false): no recurring jobs run and " +
                    "enqueued campaign sends stay queued in the database until a server with jobs enabled starts.");
    }
    else
    {
        // Recurring jobs. Registering these is not fatal: if a lock is momentarily held
        // (e.g. an orphaned row from a killed process, or another instance starting up),
        // don't take the whole API down — the next start will register them.
        try
        {
            RecurringJob.AddOrUpdate<BirthdayPointsJob>("birthday-points",
                job => job.RunAsync(), "5 0 * * *");    // 00:05 UTC daily

            RecurringJob.AddOrUpdate<PointsExpiryJob>("points-expiry",
                job => job.RunAsync(), "0 1 * * *");    // 01:00 UTC daily

            RecurringJob.AddOrUpdate<DeletionPurgeJob>("deletion-purge",
                job => job.RunAsync(), "0 2 * * *");    // 02:00 UTC daily

            RecurringJob.AddOrUpdate<ReceiptLineRetentionJob>("receipt-line-retention",
                job => job.RunAsync(), "30 2 * * *");   // 02:30 UTC daily

            RecurringJob.AddOrUpdate<AadeRetryJob>("aade-retry",
                job => job.RunAsync(), "0 3 * * *");  // 03:00 UTC daily — counts retries

            // Picks up recently queued receipts soon after AADE issues them. Does not count
            // retries, so AadeRetryMaxCount stays a number of daily checks. Offset from :00 so it
            // rarely waits on the daily pass (both share one concurrency lock).
            RecurringJob.AddOrUpdate<AadeRetryJob>("aade-retry-frequent",
                job => job.RunAsync(false), "7 */6 * * *");  // every 6 h at 00:07, 06:07, 12:07, 18:07 UTC

            RecurringJob.AddOrUpdate<CampaignAttributionJob>("campaign-attribution",
                job => job.RunAsync(), "0 4 * * *");  // 04:00 UTC daily (after receipts/earns settle)

            RecurringJob.AddOrUpdate<SmsDeliveryReportJob>("sms-delivery-reports",
                job => job.RunAsync(), "*/10 * * * *"); // every 10 minutes; EasySMS cursor is incremental

            // Offset 5 min from the delivery-report poll so it sees that run's "delivered" heartbeat.
            // Emails Alerts:Emails when EasySMS is down, not delivering, or low on balance.
            RecurringJob.AddOrUpdate<SmsHealthMonitorJob>("sms-health-monitor",
                job => job.RunAsync(), "5-59/10 * * * *");

            RecurringJob.AddOrUpdate<CampaignDispatchJob>("campaign-dispatch",
                job => job.RunAsync(), "* * * * *"); // every minute; due Scheduled campaigns only

            RecurringJob.AddOrUpdate<SpecialOfferCouponExpiryJob>("special-offer-coupon-expiry",
                job => job.RunAsync(), "15 * * * *"); // hourly; housekeeping only, engine already ignores expired coupons
        }
        catch (PostgreSqlDistributedLockException ex)
        {
            Log.Warning(ex, "Could not register recurring jobs due to lock contention; they will be registered on the next start.");
        }
    }

    app.MapControllers();
    app.MapDefaultEndpoints();

    app.MapGet("/", () => "UdoWcl API is running.");

    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "UdoWcl API terminated unexpectedly");
    Environment.ExitCode = 1;
}
finally
{
    Log.CloseAndFlush();
}
