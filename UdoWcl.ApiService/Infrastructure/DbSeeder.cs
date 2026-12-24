using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.Options;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Infrastructure;

public static class DbSeeder
{
    public static readonly string[] Roles = ["PlatformAdmin", "Operator", "CashierPos", "Member", "Accounts"];

    /// <summary>
    /// Ensures all required roles exist and creates the default PlatformAdmin account
    /// if no PlatformAdmin exists yet.
    /// Safe to call on every startup — all operations are idempotent.
    /// </summary>
    public static async Task SeedAsync(
        AppDbContext db,
        RoleManager<IdentityRole> roleManager,
        UserManager<AppUser> userManager,
        IConfiguration configuration,
        ReviewerOptions reviewerOptions,
        ILogger logger)
    {
        // ── 1. Seed roles ────────────────────────────────────────────────────
        foreach (var role in Roles)
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                var result = await roleManager.CreateAsync(new IdentityRole(role));
                if (result.Succeeded)
                    logger.LogInformation("Role '{Role}' created", role);
                else
                    logger.LogWarning("Failed to create role '{Role}': {Errors}",
                        role, string.Join(", ", result.Errors.Select(e => e.Description)));
            }
        }

        // ── 2. Seed default PlatformAdmin ────────────────────────────────────
        var adminEmail    = configuration["Seed:AdminEmail"]    ?? "admin@udowcl.local";

        var existing = await userManager.FindByEmailAsync(adminEmail);
        if (existing is not null)
        {
            logger.LogInformation("Default PlatformAdmin already exists — skipping seed");
        }


        if (existing is null)
        {
            // Only needed on an empty database; never fall back to a well-known password.
            var adminPassword = configuration["Seed:AdminPassword"];
            if (string.IsNullOrWhiteSpace(adminPassword))
                throw new InvalidOperationException(
                    $"PlatformAdmin '{adminEmail}' does not exist and Seed:AdminPassword " +
                    "(environment variable Seed__AdminPassword) is not set, so it cannot be created.");

            var admin = new AppUser
            {
                UserName  = adminEmail,
                Email     = adminEmail,
                FirstName = "Platform",
                LastName  = "Admin",
                UserType  = "PlatformAdmin",
                IsActive  = true
            };

            var createResult = await userManager.CreateAsync(admin, adminPassword);
            if (!createResult.Succeeded)
            {
                logger.LogError("Failed to create default PlatformAdmin: {Errors}",
                    string.Join(", ", createResult.Errors.Select(e => e.Description)));
                return;
            }

            await userManager.AddToRoleAsync(admin, "PlatformAdmin");
            logger.LogInformation("Default PlatformAdmin created: {Email}", adminEmail);
        }


    // ── 3. Optional: seed reviewer member when configured ─────────────────
    if (reviewerOptions.IsEnabled)
    {
        var reviewerCompanyId = reviewerOptions.CompanyId;

        var company = await db.Companies.FindAsync(reviewerCompanyId);
        if (company is null)
        {
            logger.LogWarning("Reviewer member seed skipped: company {CompanyId} not found", reviewerCompanyId);
        }
        else
        {
            var existingMember = await db.Members
                .FirstOrDefaultAsync(m => m.CompanyId == reviewerCompanyId && m.MobileNumber == reviewerOptions.Mobile);
            if (existingMember is not null)
            {
                if (!existingMember.IsActive)
                {
                    existingMember.IsActive = true;
                    existingMember.IsPendingDeletion = false;
                    existingMember.DeletionRequestedAt = null;
                    existingMember.DeletionScheduledFor = null;
                    existingMember.ProfileCompleted = true;
                    await db.SaveChangesAsync();
                    logger.LogInformation("Reviewer member reactivated: {Mobile}", reviewerOptions.Mobile);
                }
                else
                {
                    logger.LogInformation("Reviewer member already exists: {Mobile}", reviewerOptions.Mobile);
                }
            }
            else
            {
                var member = new Member
                {
                    CompanyId = reviewerCompanyId,
                    MobileNumber = reviewerOptions.Mobile!,
                    FirstName = reviewerOptions.FirstName,
                    LastName = reviewerOptions.LastName,
                    RegSource = "AppReview",
                    IsActive = true,
                    ProfileCompleted = true,
                    RegDate = DateTime.UtcNow
                };
                db.Members.Add(member);
                await db.SaveChangesAsync();
                logger.LogInformation("Reviewer member created: {Mobile} (company {CompanyId})", reviewerOptions.Mobile, reviewerCompanyId);
            }
        }
    }

        await SeedAccountsUserAsync(db, userManager, configuration, logger);
    }

    /// <summary>
    /// Creates the single accounting user when Seed:AccountsPassword is configured
    /// (environment variable Seed__AccountsPassword on the server). Never overwrites
    /// an existing user, and never falls back to a hard-coded password.
    /// </summary>
    private static async Task SeedAccountsUserAsync(
        AppDbContext db,
        UserManager<AppUser> userManager,
        IConfiguration configuration,
        ILogger logger)
    {
        const string role = "Accounts";
        var email = configuration["Seed:AccountsEmail"];
        if (string.IsNullOrWhiteSpace(email))
            email = "accounts@udo.gr";

        var password = configuration["Seed:AccountsPassword"];
        if (string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning(
                "Accounts user seed skipped: Seed:AccountsPassword is not configured. Set Seed__AccountsPassword.");
            return;
        }

        var companyId = 1;
        if (int.TryParse(configuration["Seed:AccountsCompanyId"], out var configured) && configured > 0)
            companyId = configured;

        if (!await db.Companies.AnyAsync(c => c.Id == companyId))
        {
            logger.LogWarning("Accounts user seed skipped: company {CompanyId} not found", companyId);
            return;
        }

        var existing = await userManager.FindByEmailAsync(email);
        if (existing is not null)
        {
            if (!string.Equals(existing.UserType, role, StringComparison.Ordinal))
            {
                logger.LogWarning(
                    "Accounts user seed skipped: {Email} already exists as {UserType}", email, existing.UserType);
                return;
            }

            if (!await userManager.IsInRoleAsync(existing, role))
                await userManager.AddToRoleAsync(existing, role);

            logger.LogInformation("Accounts user already exists — skipping seed");
            return;
        }

        var user = new AppUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FirstName = "Accounts",
            LastName = "User",
            UserType = role,
            CompanyId = companyId,
            IsActive = true
        };

        var created = await userManager.CreateAsync(user, password);
        if (!created.Succeeded)
        {
            logger.LogError("Failed to create Accounts user: {Errors}",
                string.Join(", ", created.Errors.Select(e => e.Description)));
            return;
        }

        await userManager.AddToRoleAsync(user, role);
        logger.LogInformation("Accounts user created: {Email} (company {CompanyId})", email, companyId);
    }
}
