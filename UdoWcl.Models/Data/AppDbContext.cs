using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using UdoWcl.Models.Entities;
using UdoWcl.Models.Entities.Base;
using UdoWcl.Models.Enums;

namespace UdoWcl.Models.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser>(options)
{
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<Store> Stores => Set<Store>();
    public DbSet<StoreGroup> StoreGroups => Set<StoreGroup>();
    public DbSet<StoreStoreGroup> StoreStoreGroups => Set<StoreStoreGroup>();
    public DbSet<TaxMachine> TaxMachines => Set<TaxMachine>();
    public DbSet<MemberCategory> MemberCategories => Set<MemberCategory>();
    public DbSet<Member> Members => Set<Member>();
    public DbSet<OtpRequest> OtpRequests => Set<OtpRequest>();
    public DbSet<ProductCategory> ProductCategories => Set<ProductCategory>();
    public DbSet<PointsRule> PointsRules => Set<PointsRule>();
    public DbSet<Receipt> Receipts => Set<Receipt>();
    public DbSet<ReceiptLine> ReceiptLines => Set<ReceiptLine>();
    public DbSet<CompanyProduct> CompanyProducts => Set<CompanyProduct>();
    public DbSet<PendingReceipt> PendingReceipts => Set<PendingReceipt>();
    public DbSet<BannedVat> BannedVats => Set<BannedVat>();
    public DbSet<RewardType> RewardTypes => Set<RewardType>();
    public DbSet<MemberTransaction> MemberTransactions => Set<MemberTransaction>();
    public DbSet<PointsExpiry> PointsExpiries => Set<PointsExpiry>();
    public DbSet<Campaign> Campaigns => Set<Campaign>();
    public DbSet<CampaignAudience> CampaignAudiences => Set<CampaignAudience>();
    public DbSet<CampaignResult> CampaignResults => Set<CampaignResult>();
    public DbSet<CampaignGroupMeasure> CampaignGroupMeasures => Set<CampaignGroupMeasure>();
    public DbSet<CampaignResultSnapshot> CampaignResultSnapshots => Set<CampaignResultSnapshot>();
    public DbSet<CampaignCouponLink> CampaignCouponLinks => Set<CampaignCouponLink>();
    public DbSet<CampaignAssignment> CampaignAssignments => Set<CampaignAssignment>();
    public DbSet<NotificationLog> NotificationLogs => Set<NotificationLog>();
    public DbSet<Promotion> Promotions => Set<Promotion>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<RewardScheme> RewardSchemes => Set<RewardScheme>();
    public DbSet<Redemption> Redemptions => Set<Redemption>();
    public DbSet<RedemptionConfirmation> RedemptionConfirmations => Set<RedemptionConfirmation>();
    public DbSet<TierNotificationRecipient> TierNotificationRecipients => Set<TierNotificationRecipient>();
    public DbSet<PointsRuleFuelCode> PointsRuleFuelCodes => Set<PointsRuleFuelCode>();
    public DbSet<PointsRuleExcludedStore> PointsRuleExcludedStores => Set<PointsRuleExcludedStore>();
    public DbSet<CompanyFuelCode> CompanyFuelCodes => Set<CompanyFuelCode>();
    public DbSet<CouponOrderTracking> CouponOrderTrackings => Set<CouponOrderTracking>();
    public DbSet<GreekPostalCode> GreekPostalCodes => Set<GreekPostalCode>();
    public DbSet<MemberProfileToken> MemberProfileTokens => Set<MemberProfileToken>();
    public DbSet<LegalDocument> LegalDocuments => Set<LegalDocument>();
    public DbSet<IdempotencyKey> IdempotencyKeys => Set<IdempotencyKey>();
    public DbSet<FaqItem> FaqItems => Set<FaqItem>();
    public DbSet<MemberRefreshToken> MemberRefreshTokens => Set<MemberRefreshToken>();
    public DbSet<AppUserRefreshToken> AppUserRefreshTokens => Set<AppUserRefreshToken>();
    public DbSet<SpecialOffer> SpecialOffers => Set<SpecialOffer>();
    public DbSet<SpecialOfferPackage> SpecialOfferPackages => Set<SpecialOfferPackage>();
    public DbSet<SpecialOfferFuelCode> SpecialOfferFuelCodes => Set<SpecialOfferFuelCode>();
    public DbSet<SpecialOfferStore> SpecialOfferStores => Set<SpecialOfferStore>();
    public DbSet<SpecialOfferCoupon> SpecialOfferCoupons => Set<SpecialOfferCoupon>();
    public DbSet<MemberConsentEvent> MemberConsentEvents => Set<MemberConsentEvent>();
    public DbSet<MemberTierHistory> MemberTierHistories => Set<MemberTierHistory>();
    public DbSet<ContentInteraction> ContentInteractions => Set<ContentInteraction>();
    public DbSet<ReceiptScanAttempt> ReceiptScanAttempts => Set<ReceiptScanAttempt>();
    public DbSet<SystemAlertState> SystemAlertStates => Set<SystemAlertState>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Currency uses fixed-point numeric columns. Rates retain additional fractional precision.
        builder.Entity<Receipt>().Property(r => r.TotalValue).HasPrecision(18, 2);
        builder.Entity<MemberTransaction>().Property(t => t.Value).HasPrecision(18, 2);
        builder.Entity<RewardType>().Property(r => r.Value).HasPrecision(18, 2);
        builder.Entity<RewardType>().Property(r => r.FundedCost).HasPrecision(18, 2);
        builder.Entity<RewardType>().Property(r => r.EstimatedCost).HasPrecision(18, 2);
        builder.Entity<Redemption>().Property(r => r.Value).HasPrecision(18, 2);
        builder.Entity<Redemption>().Property(r => r.FundedCost).HasPrecision(18, 2);
        builder.Entity<Redemption>().Property(r => r.EstimatedCost).HasPrecision(18, 2);
        builder.Entity<CampaignResult>().Property(r => r.IncrementalRevenue).HasPrecision(18, 2);
        builder.Entity<CampaignResult>().Property(r => r.PointsCostEuro).HasPrecision(18, 2);
        builder.Entity<CampaignResult>().Property(r => r.NetValue).HasPrecision(18, 2);
        builder.Entity<CampaignResult>().Property(r => r.SpendDifferenceLow).HasPrecision(18, 2);
        builder.Entity<CampaignResult>().Property(r => r.SpendDifferenceHigh).HasPrecision(18, 2);
        builder.Entity<CampaignResult>().Property(r => r.NetValueEstimate).HasPrecision(18, 2);
        builder.Entity<RewardScheme>().Property(s => s.MinReceiptValueEuro).HasPrecision(18, 2);
        builder.Entity<RewardScheme>().Property(s => s.AadeSmallReceiptThresholdEuro).HasPrecision(18, 2);
        builder.Entity<RewardScheme>().Property(s => s.EuroPerPoint).HasPrecision(18, 6);
        builder.Entity<RewardScheme>().Property(s => s.DefaultPointsPerEuro).HasPrecision(18, 6);
        builder.Entity<RewardScheme>().Property(s => s.DefaultPointsPerLitre).HasPrecision(18, 6);
        builder.Entity<PointsRule>().Property(r => r.BasePointsPerUnit).HasPrecision(18, 6);
        builder.Entity<PointsRule>().Property(r => r.Multiplier).HasPrecision(18, 6);
        builder.Entity<NotificationLog>().Property(n => n.SnapshotTotalSpend).HasPrecision(18, 2);
        builder.Entity<CouponOrderTracking>().Property(c => c.Price).HasPrecision(18, 2);
        builder.Entity<SpecialOffer>().Property(o => o.CashPrice).HasPrecision(18, 2);
        builder.Entity<SpecialOffer>().Property(o => o.TriggerThreshold).HasPrecision(18, 3);
        builder.Entity<SpecialOfferCoupon>().Property(c => c.CashPriceSnapshot).HasPrecision(18, 2);
        builder.Entity<SpecialOfferCoupon>().Property(c => c.UnitCostSnapshot).HasPrecision(18, 2);

        // Package snapshot at issue. Restrict: a package that issued coupons cannot be ungrouped.
        builder.Entity<SpecialOfferCoupon>()
            .HasOne<SpecialOfferPackage>()
            .WithMany()
            .HasForeignKey(c => c.SpecialOfferPackageId)
            .OnDelete(DeleteBehavior.Restrict);

        // GreekPostalCode — string PK (postal code)
        builder.Entity<GreekPostalCode>()
            .HasKey(p => p.Code);
        builder.Entity<GreekPostalCode>()
            .ToTable("greek_postal_codes");

        // TaxMachine — string PK
        builder.Entity<TaxMachine>()
            .HasKey(t => t.SerialNumber);

        // Receipt — string PK + explicit FK to TaxMachine
        builder.Entity<Receipt>()
            .HasKey(r => r.Id);

        builder.Entity<Receipt>()
            .HasOne(r => r.TaxMachine)
            .WithMany()
            .HasForeignKey(r => r.TaxMachineSerial)
            .OnDelete(DeleteBehavior.Restrict);

        // Receipt — explicit FK to Store
        builder.Entity<Receipt>()
            .HasOne(r => r.Store)
            .WithMany()
            .HasForeignKey(r => r.StoreId)
            .OnDelete(DeleteBehavior.Restrict);

        // Covering indexes for the operator-facing company-wide receipt browser
        // (filter by store/member within a date range, newest first).
        builder.Entity<Receipt>()
            .HasIndex(r => new { r.StoreId, r.ReceiptDateTime });

        builder.Entity<Receipt>()
            .HasIndex(r => new { r.MemberId, r.ReceiptDateTime });

        builder.Entity<Receipt>().Property(r => r.DocumentType).HasMaxLength(64);
        builder.Entity<Receipt>().Property(r => r.LinesStatus)
            .HasConversion<string>().HasMaxLength(16).HasDefaultValue(ReceiptLinesStatus.None);

        builder.Entity<RewardScheme>().Property(s => s.LineCaptureMode)
            .HasConversion<string>().HasMaxLength(32).HasDefaultValue(LineCaptureMode.Off);

        // ReceiptLine — deleted with its receipt (HardDeleteAsync relies on the database cascade)
        builder.Entity<ReceiptLine>(e =>
        {
            e.HasOne(l => l.Receipt).WithMany(r => r.Lines)
                .HasForeignKey(l => l.ReceiptId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(l => l.Product).WithMany()
                .HasForeignKey(l => l.ProductId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(l => new { l.ReceiptId, l.LineNumber }).IsUnique();
            e.Property(l => l.UnitCode).HasMaxLength(16);
            e.Property(l => l.Quantity).HasPrecision(18, 4);
            e.Property(l => l.NetAmount).HasPrecision(18, 4);
            e.Property(l => l.VatPercent).HasPrecision(7, 4);
            e.Property(l => l.VatAmount).HasPrecision(18, 4);
            e.Property(l => l.GrossAmount).HasPrecision(18, 4);
        });

        // CompanyProduct — the unique index is what lets two simultaneous scans share one new name
        builder.Entity<CompanyProduct>(e =>
        {
            e.HasIndex(p => new { p.CompanyId, p.NameHash }).IsUnique();
            e.Property(p => p.NameHash).HasMaxLength(64).IsRequired();
            e.Property(p => p.Name).HasMaxLength(256);
            e.Property(p => p.NormalizedName).HasMaxLength(256);
        });

        // PendingReceipt — explicit FK to TaxMachine + unique QrUrl (prevents duplicate queuing)
        builder.Entity<PendingReceipt>()
            .HasOne(p => p.TaxMachine)
            .WithMany()
            .HasForeignKey(p => p.TaxMachineSerial)
            .OnDelete(DeleteBehavior.SetNull);

        builder.Entity<PendingReceipt>()
            .HasIndex(p => p.QrUrl)
            .IsUnique();

        // Member — unique mobile per company
        builder.Entity<Member>()
            .HasIndex(m => new { m.CompanyId, m.MobileNumber })
            .IsUnique();

        // Member — use PostgreSQL's built-in xmin system column as an optimistic concurrency
        // token to prevent lost updates on concurrent point balance changes (e.g. redemptions).
        // No migration required: xmin already exists on every row.
        builder.Entity<Member>()
            .Property(m => m.Version)
            .HasColumnName("xmin")
            .HasColumnType("xid")
            .ValueGeneratedOnAddOrUpdate()
            .IsRowVersion();

        // PointsExpiry — prevent duplicate expiry rows for same member/date/points
        builder.Entity<PointsExpiry>()
            .HasIndex(e => new { e.MemberId, e.ExpiresAt, e.Points })
            .IsUnique();

        // Open lots for a member, soonest-expiring first (FIFO consumption on spend)
        builder.Entity<PointsExpiry>()
            .HasIndex(e => new { e.MemberId, e.IsExpired, e.ExpiresAt });

        // MemberProfileToken — Guid PK, FK to Member (cascade delete)
        builder.Entity<MemberProfileToken>()
            .HasKey(t => t.Token);
        builder.Entity<MemberProfileToken>()
            .HasOne(t => t.Member)
            .WithMany()
            .HasForeignKey(t => t.MemberId)
            .OnDelete(DeleteBehavior.Cascade);

        // MemberRefreshToken — FK to Member, store hashed token, allow revocation
        builder.Entity<MemberRefreshToken>()
            .HasOne(t => t.Member)
            .WithMany()
            .HasForeignKey(t => t.MemberId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<MemberRefreshToken>()
            .HasIndex(t => t.TokenHash)
            .IsUnique();

        builder.Entity<MemberRefreshToken>()
            .HasIndex(t => new { t.MemberId, t.RevokedAt, t.ExpiresAt });

        // AppUserRefreshToken — FK to AppUser (IdentityUser), store hashed token, allow revocation
        builder.Entity<AppUserRefreshToken>()
            .HasOne(t => t.AppUser)
            .WithMany()
            .HasForeignKey(t => t.AppUserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<AppUserRefreshToken>()
            .HasIndex(t => t.TokenHash)
            .IsUnique();

        builder.Entity<AppUserRefreshToken>()
            .HasIndex(t => new { t.AppUserId, t.RevokedAt, t.ExpiresAt });

        // Member — self-referential referral FK
        builder.Entity<Member>()
            .HasOne(m => m.ReferredBy)
            .WithMany()
            .HasForeignKey(m => m.ReferredByMemberId)
            .OnDelete(DeleteBehavior.SetNull);

        // Member — RegStore FK (avoid cascade conflict)
        builder.Entity<Member>()
            .HasOne(m => m.RegStore)
            .WithMany(s => s.RegisteredMembers)
            .HasForeignKey(m => m.RegStoreId)
            .OnDelete(DeleteBehavior.SetNull);

        // MemberTransaction — CreatedBy AppUser FK (no cascade)
        builder.Entity<MemberTransaction>()
            .HasOne(t => t.CreatedBy)
            .WithMany()
            .HasForeignKey(t => t.CreatedByUserId)
            .OnDelete(DeleteBehavior.SetNull);

        // MemberTransaction — Campaign FK (attribution stamp, nullable, no cascade)
        builder.Entity<MemberTransaction>()
            .HasOne(t => t.Campaign)
            .WithMany()
            .HasForeignKey(t => t.CampaignId)
            .OnDelete(DeleteBehavior.SetNull);

        // Campaign — promoted PointsRule FK (nullable, restrict to keep rule if campaign kept)
        builder.Entity<Campaign>()
            .HasOne(c => c.PointsRule)
            .WithMany()
            .HasForeignKey(c => c.PointsRuleId)
            .OnDelete(DeleteBehavior.Restrict);

        // Campaign — promoted SpecialOffer FK (nullable). SetNull so the existing offer delete
        // endpoint (hard-deletes offers that never issued a coupon) is never blocked by a campaign.
        builder.Entity<Campaign>()
            .HasOne(c => c.SpecialOffer)
            .WithMany()
            .HasForeignKey(c => c.SpecialOfferId)
            .OnDelete(DeleteBehavior.SetNull);

        // Campaign — promoted choice package FK (nullable). Restrict: a measured campaign must
        // keep its package, so a package with campaigns can be deactivated but not ungrouped.
        builder.Entity<Campaign>()
            .HasOne(c => c.SpecialOfferPackage)
            .WithMany()
            .HasForeignKey(c => c.SpecialOfferPackageId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<Campaign>()
            .Property(c => c.Kind)
            .HasMaxLength(32)
            .HasDefaultValue(Campaign.KindOffer);

        // CampaignResult — one summary row per campaign
        builder.Entity<CampaignResult>()
            .HasOne(r => r.Campaign)
            .WithMany()
            .HasForeignKey(r => r.CampaignId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<CampaignResult>()
            .HasIndex(r => r.CampaignId)
            .IsUnique();

        builder.Entity<CampaignResult>().Property(r => r.Status).HasMaxLength(16);
        builder.Entity<CampaignResult>().Property(r => r.EvidenceLabel).HasMaxLength(32);
        builder.Entity<CampaignResult>().Property(r => r.OutcomeKind).HasMaxLength(16);

        builder.Entity<CampaignGroupMeasure>(e =>
        {
            e.HasOne(g => g.Campaign)
                .WithMany()
                .HasForeignKey(g => g.CampaignId)
                .OnDelete(DeleteBehavior.Cascade);
            e.Property(g => g.Group).HasMaxLength(16).IsRequired();
            e.Property(g => g.CashCollected).HasPrecision(18, 2);
            e.Property(g => g.ProductCost).HasPrecision(18, 2);
            e.Property(g => g.Spend).HasPrecision(18, 2);
            e.Property(g => g.Litres).HasPrecision(18, 3);
            e.Property(g => g.BeforeSpend).HasPrecision(18, 2);
            e.Property(g => g.BeforeLitres).HasPrecision(18, 3);
            e.HasIndex(g => new { g.CampaignId, g.Group }).IsUnique();
        });

        builder.Entity<CampaignResultSnapshot>(e =>
        {
            e.HasOne(s => s.Campaign)
                .WithMany()
                .HasForeignKey(s => s.CampaignId)
                .OnDelete(DeleteBehavior.Cascade);
            e.Property(s => s.Status).HasMaxLength(16).IsRequired();
            e.Property(s => s.EvidenceLabel).HasMaxLength(32);
            e.Property(s => s.OutcomeKind).HasMaxLength(16);
            e.Property(s => s.SpendDifferenceLow).HasPrecision(18, 2);
            e.Property(s => s.SpendDifferenceHigh).HasPrecision(18, 2);
            e.Property(s => s.NetValueEstimate).HasPrecision(18, 2);
            e.Property(s => s.IncrementalRevenue).HasPrecision(18, 2);
            e.Property(s => s.NetValue).HasPrecision(18, 2);
            e.HasIndex(s => new { s.CampaignId, s.ComputedAt });
        });

        builder.Entity<CampaignCouponLink>(e =>
        {
            e.HasOne(l => l.Campaign)
                .WithMany()
                .HasForeignKey(l => l.CampaignId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(l => l.Coupon)
                .WithMany()
                .HasForeignKey(l => l.SpecialOfferCouponId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(l => l.SpecialOfferCouponId).IsUnique();
            e.HasIndex(l => l.CampaignId);
        });

        builder.Entity<NotificationLog>()
            .HasIndex(n => n.ProviderMessageId);

        // CampaignAssignment — one immutable experiment-group row per (campaign, member).
        builder.Entity<CampaignAssignment>(e =>
        {
            e.HasOne(a => a.Campaign)
                .WithMany()
                .HasForeignKey(a => a.CampaignId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(a => a.Member)
                .WithMany()
                .HasForeignKey(a => a.MemberId)
                .OnDelete(DeleteBehavior.Cascade);

            e.Property(a => a.Group).HasMaxLength(16).IsRequired();
            e.HasIndex(a => new { a.CampaignId, a.MemberId }).IsUnique();
            e.HasIndex(a => new { a.CampaignId, a.Group });
        });

        // MemberConsentEvent — append-only consent history.
        // Enums are stored as strings so the trail stays readable if the enum is reordered.
        builder.Entity<MemberConsentEvent>(e =>
        {
            e.HasOne(c => c.Member)
                .WithMany(m => m.ConsentEvents)
                .HasForeignKey(c => c.MemberId)
                .OnDelete(DeleteBehavior.Cascade);

            e.Property(c => c.Channel).HasConversion<string>().HasMaxLength(16);
            e.Property(c => c.Source).HasConversion<string>().HasMaxLength(32);
            e.Property(c => c.ActorType).HasConversion<string>().HasMaxLength(16);
            e.Property(c => c.PolicyDocumentSlug).HasMaxLength(64);
            e.Property(c => c.PolicyVersion).HasMaxLength(64);
            e.Property(c => c.IpAddress).HasMaxLength(64);
            e.Property(c => c.Notes).HasMaxLength(512);

            // Serves both "latest decision per channel" and chronological history reads.
            e.HasIndex(c => new { c.MemberId, c.Channel, c.OccurredAt });
            e.HasIndex(c => new { c.CompanyId, c.OccurredAt });
        });

        // ContentInteraction — append-only Promotion/SpecialOffer funnel events (Impression/Click/Dismiss).
        // Enums stored as strings so the trail stays readable if the enum is reordered.
        builder.Entity<ContentInteraction>(e =>
        {
            e.HasOne(c => c.Member)
                .WithMany()
                .HasForeignKey(c => c.MemberId)
                .OnDelete(DeleteBehavior.Cascade);

            e.Property(c => c.ContentType).HasConversion<string>().HasMaxLength(16);
            e.Property(c => c.EventType).HasConversion<string>().HasMaxLength(16);

            e.HasIndex(c => new { c.CompanyId, c.ContentType, c.ContentId, c.EventType, c.OccurredAt });
            e.HasIndex(c => new { c.MemberId, c.OccurredAt });
        });

        // ReceiptScanAttempt — append-only audit of every scan attempt (accepted or rejected).
        // No FK relations to Member/Store/Receipt: those may legitimately be unresolved for a
        // rejected attempt, and the row must survive even if the member is later hard-deleted.
        builder.Entity<ReceiptScanAttempt>(e =>
        {
            e.Property(a => a.Outcome).HasConversion<string>().HasMaxLength(16);
            e.Property(a => a.ReasonCode).HasMaxLength(64);
            e.Property(a => a.Provider).HasMaxLength(32);

            e.HasIndex(a => new { a.CompanyId, a.IngestedAtUtc });
            e.HasIndex(a => new { a.ReasonCode, a.IngestedAtUtc });
            e.HasIndex(a => a.MemberId);
        });

        // MemberTierHistory — append-only tier-change history.
        builder.Entity<MemberTierHistory>(e =>
        {
            e.HasOne(h => h.Member)
                .WithMany(m => m.TierHistory)
                .HasForeignKey(h => h.MemberId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(h => h.PreviousCategory)
                .WithMany()
                .HasForeignKey(h => h.PreviousCategoryId)
                .OnDelete(DeleteBehavior.SetNull);

            e.HasOne(h => h.NewCategory)
                .WithMany()
                .HasForeignKey(h => h.NewCategoryId)
                .OnDelete(DeleteBehavior.SetNull);

            e.Property(h => h.Reason).HasMaxLength(64);

            e.HasIndex(h => new { h.MemberId, h.ChangedAt });
            e.HasIndex(h => new { h.CompanyId, h.ChangedAt });
        });

        // AppUser — Company FK
        builder.Entity<AppUser>()
            .HasOne(u => u.Company)
            .WithMany()
            .HasForeignKey(u => u.CompanyId)
            .OnDelete(DeleteBehavior.SetNull);

        // AppUser — Store FK (CashierPos)
        builder.Entity<AppUser>()
            .HasOne(u => u.Store)
            .WithMany()
            .HasForeignKey(u => u.StoreId)
            .OnDelete(DeleteBehavior.SetNull);

        // RewardScheme — one per company (optional, company can have many schemes)
        builder.Entity<RewardScheme>()
            .HasOne(s => s.Company)
            .WithMany()
            .HasForeignKey(s => s.CompanyId)
            .OnDelete(DeleteBehavior.Cascade);

        // Redemption — FK to MemberTransaction (no cascade to avoid multiple paths)
        builder.Entity<Redemption>()
            .HasOne(r => r.Transaction)
            .WithOne(t => t.Redemption)
            .HasForeignKey<Redemption>(r => r.MemberTransactionId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<Redemption>()
            .HasOne(r => r.RedeemedBy)
            .WithMany()
            .HasForeignKey(r => r.RedeemedByUserId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.Entity<Redemption>()
            .HasOne(r => r.RedeemedAtStore)
            .WithMany()
            .HasForeignKey(r => r.RedeemedAtStoreId)
            .OnDelete(DeleteBehavior.SetNull);

        // RedemptionConfirmation — append-only OTP tax-audit evidence for tiered-coupon redemptions.
        // No cascade from Company/Member: this row must survive as audit evidence even if the
        // member is later hard-deleted (mirrors ReceiptScanAttempt's philosophy), so FKs are Restrict/SetNull.
        builder.Entity<RedemptionConfirmation>(e =>
        {
            e.Property(c => c.MobileNumber).HasMaxLength(32);
            e.Property(c => c.Status).HasMaxLength(16);
            e.Property(c => c.ProviderMessageId).HasMaxLength(64);

            e.HasOne(c => c.Company)
                .WithMany()
                .HasForeignKey(c => c.CompanyId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(c => c.Member)
                .WithMany()
                .HasForeignKey(c => c.MemberId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(c => c.RewardType)
                .WithMany()
                .HasForeignKey(c => c.RewardTypeId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(c => c.Redemption)
                .WithOne()
                .HasForeignKey<RedemptionConfirmation>(c => c.RedemptionId)
                .OnDelete(DeleteBehavior.SetNull);

            e.HasIndex(c => new { c.CompanyId, c.MemberId, c.CreatedAt });
            e.HasIndex(c => c.RedemptionId).IsUnique();
        });

        // TierNotificationRecipient — staff/partner emails notified on confirmed tiered-coupon redemptions.
        builder.Entity<TierNotificationRecipient>(e =>
        {
            e.Property(r => r.Email).HasMaxLength(256);
            e.Property(r => r.Name).HasMaxLength(128);

            e.HasOne(r => r.Company)
                .WithMany()
                .HasForeignKey(r => r.CompanyId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(r => r.MemberCategory)
                .WithMany(c => c.NotificationRecipients)
                .HasForeignKey(r => r.MemberCategoryId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasIndex(r => new { r.MemberCategoryId, r.Email }).IsUnique();
        });

        // MemberTransaction — ReceiptId FK (string PK on Receipt)
        builder.Entity<MemberTransaction>()
            .HasOne(t => t.Receipt)
            .WithMany()
            .HasForeignKey(t => t.ReceiptId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.Entity<MemberTransaction>()
            .HasOne(t => t.PointsRule)
            .WithMany()
            .HasForeignKey(t => t.PointsRuleId)
            .OnDelete(DeleteBehavior.SetNull);

        // PointsRule — SchemeId FK
        builder.Entity<PointsRule>()
            .HasOne(p => p.Scheme)
            .WithMany()
            .HasForeignKey(p => p.SchemeId)
            .OnDelete(DeleteBehavior.SetNull);

        // PointsRuleFuelCode — child of PointsRule
        builder.Entity<PointsRuleFuelCode>()
            .HasOne(f => f.Rule)
            .WithMany(r => r.FuelCodes)
            .HasForeignKey(f => f.PointsRuleId)
            .OnDelete(DeleteBehavior.Cascade);

        // PointsRuleExcludedStore — stores where the rule must not match. Empty = all stores.
        builder.Entity<PointsRuleExcludedStore>()
            .HasOne(e => e.Rule)
            .WithMany(r => r.ExcludedStores)
            .HasForeignKey(e => e.PointsRuleId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<PointsRuleExcludedStore>()
            .HasOne(e => e.Store)
            .WithMany()
            .HasForeignKey(e => e.StoreId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<PointsRuleExcludedStore>()
            .HasIndex(e => new { e.PointsRuleId, e.StoreId })
            .IsUnique();

        // CompanyFuelCode — company-level fuel code registry
        builder.Entity<CompanyFuelCode>()
            .HasOne(f => f.Company)
            .WithMany()
            .HasForeignKey(f => f.CompanyId)
            .OnDelete(DeleteBehavior.Cascade);

        // Store-specific fuel codes (StoreId set) cascade when the store is deleted;
        // generic codes (StoreId null) are unaffected.
        builder.Entity<CompanyFuelCode>()
            .HasOne(f => f.Store)
            .WithMany()
            .HasForeignKey(f => f.StoreId)
            .OnDelete(DeleteBehavior.Cascade);

        // Generic codes: unique per company+code (one AADE entry per code).
        builder.Entity<CompanyFuelCode>()
            .HasIndex(f => new { f.CompanyId, f.FuelCode })
            .IsUnique()
            .HasFilter("\"StoreId\" IS NULL")
            .HasDatabaseName("IX_companyfuelcodes_Company_FuelCode_Generic");

        // Store-specific codes: unique per company+store+code.
        builder.Entity<CompanyFuelCode>()
            .HasIndex(f => new { f.CompanyId, f.StoreId, f.FuelCode })
            .IsUnique()
            .HasFilter("\"StoreId\" IS NOT NULL")
            .HasDatabaseName("IX_companyfuelcodes_Company_Store_FuelCode");

        // CouponOrderTracking — string PK (same as coupon code), 1:1 with Redemption
        builder.Entity<CouponOrderTracking>()
            .HasKey(c => c.CouponCode);

        builder.Entity<CouponOrderTracking>()
            .HasOne(c => c.Redemption)
            .WithOne(r => r.OrderTracking)
            .HasForeignKey<CouponOrderTracking>(c => c.CouponCode)
            .HasPrincipalKey<Redemption>(r => r.CouponCode)
            .OnDelete(DeleteBehavior.Cascade);

        // BannedVat — one row per store + customer VAT. Company cascade stays;
        // store delete is Restrict so PostgreSQL does not see two cascade paths
        // (company → ban and company → store → ban).
        builder.Entity<BannedVat>()
            .HasOne(b => b.Company)
            .WithMany()
            .HasForeignKey(b => b.CompanyId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<BannedVat>()
            .HasOne(b => b.Store)
            .WithMany()
            .HasForeignKey(b => b.StoreId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<BannedVat>()
            .HasIndex(b => new { b.StoreId, b.VatNumber })
            .IsUnique();

        // StoreGroup — unique name per company
        builder.Entity<StoreGroup>()
            .HasOne(g => g.Company)
            .WithMany()
            .HasForeignKey(g => g.CompanyId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<StoreGroup>()
            .HasIndex(g => new { g.CompanyId, g.Name })
            .IsUnique();

        // StoreStoreGroup — many-to-many join table, unique store-group pair
        builder.Entity<StoreStoreGroup>()
            .HasOne(sg => sg.Store)
            .WithMany(s => s.StoreStoreGroups)
            .HasForeignKey(sg => sg.StoreId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<StoreStoreGroup>()
            .HasOne(sg => sg.StoreGroup)
            .WithMany(g => g.StoreStoreGroups)
            .HasForeignKey(sg => sg.StoreGroupId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<StoreStoreGroup>()
            .HasIndex(sg => new { sg.StoreId, sg.StoreGroupId })
            .IsUnique();

        // LegalDocument — unique slug index
        builder.Entity<LegalDocument>()
            .HasIndex(l => l.Slug)
            .IsUnique();

        // FaqItem — per-company FAQs
        builder.Entity<FaqItem>()
            .HasKey(f => f.Id);

        builder.Entity<FaqItem>()
            .HasOne(f => f.Company)
            .WithMany()
            .HasForeignKey(f => f.CompanyId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<FaqItem>()
            .HasIndex(f => new { f.CompanyId, f.SortOrder });

        // Promotion — in-app Home cards (separate from messaging Campaign)
        builder.Entity<Promotion>()
            .HasOne(p => p.Company)
            .WithMany()
            .HasForeignKey(p => p.CompanyId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<Promotion>()
            .HasOne(p => p.MemberCategory)
            .WithMany()
            .HasForeignKey(p => p.MemberCategoryId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.Entity<Promotion>()
            .HasOne(p => p.ActionRewardType)
            .WithMany()
            .HasForeignKey(p => p.ActionRewardTypeId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.Entity<Promotion>()
            .HasIndex(p => new { p.CompanyId, p.IsActive, p.SortOrder });

        builder.Entity<Promotion>()
            .HasIndex(p => new { p.CompanyId, p.StartsAt, p.EndsAt });

        // Idempotency keys — unique per (Scope, Key)
        builder.Entity<IdempotencyKey>()
            .HasIndex(i => new { i.Scope, i.Key })
            .IsUnique();

        // Platform health-check alert state (SMS provider monitor)
        builder.Entity<SystemAlertState>(e =>
        {
            e.HasKey(s => s.Key);
            e.Property(s => s.Key).HasMaxLength(64);
            e.Property(s => s.Detail).HasMaxLength(1000);
        });

        // ── Special Offers ───────────────────────────────────────────────────────────
        // Conditional, store-limited cash offers. Same-store only: a coupon is usable
        // only at the store that sold the qualifying fuel.

        builder.Entity<SpecialOffer>()
            .HasOne(o => o.Company)
            .WithMany()
            .HasForeignKey(o => o.CompanyId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<SpecialOffer>()
            .HasOne(o => o.MemberCategory)
            .WithMany()
            .HasForeignKey(o => o.MemberCategoryId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.Entity<SpecialOffer>()
            .Property(o => o.Version)
            .HasColumnName("xmin")
            .HasColumnType("xid")
            .ValueGeneratedOnAddOrUpdate()
            .IsRowVersion();

        builder.Entity<SpecialOffer>()
            .HasIndex(o => new { o.CompanyId, o.IsActive });

        builder.Entity<SpecialOffer>()
            .HasIndex(o => new { o.CompanyId, o.ValidFrom, o.ValidTo });

        builder.Entity<SpecialOffer>().Property(o => o.UnitCost).HasPrecision(18, 2);

        // Choice package: ungrouping (deleting the package) leaves the options as standalone offers.
        builder.Entity<SpecialOffer>()
            .HasOne(o => o.Package)
            .WithMany(p => p.Options)
            .HasForeignKey(o => o.PackageId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.Entity<SpecialOfferPackage>(e =>
        {
            e.Property(p => p.Name).HasMaxLength(200);
            e.Property(p => p.TriggerType).HasMaxLength(32);
            e.Property(p => p.TriggerThreshold).HasPrecision(18, 3);

            e.HasOne(p => p.Company)
                .WithMany()
                .HasForeignKey(p => p.CompanyId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasOne(p => p.MemberCategory)
                .WithMany()
                .HasForeignKey(p => p.MemberCategoryId)
                .OnDelete(DeleteBehavior.SetNull);

            e.Property(p => p.Version)
                .HasColumnName("xmin")
                .HasColumnType("xid")
                .ValueGeneratedOnAddOrUpdate()
                .IsRowVersion();

            e.HasIndex(p => new { p.CompanyId, p.IsActive });
        });

        // Fuel code restrictions — empty set means "all fuel types"
        builder.Entity<SpecialOfferFuelCode>()
            .HasOne(f => f.Offer)
            .WithMany(o => o.FuelCodes)
            .HasForeignKey(f => f.SpecialOfferId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<SpecialOfferFuelCode>()
            .HasIndex(f => new { f.SpecialOfferId, f.FuelCode })
            .IsUnique();

        // Store participation + per-store stock
        builder.Entity<SpecialOfferStore>()
            .HasOne(s => s.Offer)
            .WithMany(o => o.Stores)
            .HasForeignKey(s => s.SpecialOfferId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<SpecialOfferStore>()
            .HasOne(s => s.Store)
            .WithMany()
            .HasForeignKey(s => s.StoreId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<SpecialOfferStore>()
            .HasIndex(s => new { s.SpecialOfferId, s.StoreId })
            .IsUnique();

        // Stock counters are guarded by xmin so two cashiers cannot sell the last unit twice.
        builder.Entity<SpecialOfferStore>()
            .Property(s => s.Version)
            .HasColumnName("xmin")
            .HasColumnType("xid")
            .ValueGeneratedOnAddOrUpdate()
            .IsRowVersion();

        builder.Entity<SpecialOfferStore>().Ignore(s => s.EffectiveMaxIssued);
        builder.Entity<SpecialOfferStore>().Ignore(s => s.RemainingStock);

        // Coupons
        builder.Entity<SpecialOfferCoupon>()
            .HasOne(c => c.Offer)
            .WithMany(o => o.Coupons)
            .HasForeignKey(c => c.SpecialOfferId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<SpecialOfferCoupon>()
            .HasOne(c => c.Member)
            .WithMany()
            .HasForeignKey(c => c.MemberId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<SpecialOfferCoupon>()
            .HasOne(c => c.Store)
            .WithMany()
            .HasForeignKey(c => c.StoreId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<SpecialOfferCoupon>()
            .HasOne(c => c.QualifyingReceipt)
            .WithMany()
            .HasForeignKey(c => c.QualifyingReceiptId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<SpecialOfferCoupon>()
            .HasOne(c => c.RedeemedBy)
            .WithMany()
            .HasForeignKey(c => c.RedeemedByUserId)
            .OnDelete(DeleteBehavior.SetNull);

        // Issue idempotency: a receipt can never produce two coupons for the same offer,
        // so an AADE retry / re-scan cannot open a duplicate cycle.
        builder.Entity<SpecialOfferCoupon>()
            .HasIndex(c => new { c.SpecialOfferId, c.QualifyingReceiptId, c.MemberId })
            .IsUnique();

        // POS open-cycle lookup
        builder.Entity<SpecialOfferCoupon>()
            .HasIndex(c => new { c.MemberId, c.StoreId, c.Status });

        // Sibling grouping / lazy cycle close
        builder.Entity<SpecialOfferCoupon>()
            .HasIndex(c => c.CycleKey);

        // Soft-cap live count + reporting
        builder.Entity<SpecialOfferCoupon>()
            .HasIndex(c => new { c.SpecialOfferId, c.Status });

        // Expiry sweep
        builder.Entity<SpecialOfferCoupon>()
            .HasIndex(c => new { c.Status, c.ExpiresAt });

        builder.Entity<SpecialOfferCoupon>()
            .Property(c => c.Version)
            .HasColumnName("xmin")
            .HasColumnType("xid")
            .ValueGeneratedOnAddOrUpdate()
            .IsRowVersion();

        // Audit trail lookups: "what changed for this company, newest first"
        // and "history of this specific record".
        builder.Entity<AuditLog>()
            .HasIndex(a => new { a.CompanyId, a.CreatedAt });

        builder.Entity<AuditLog>()
            .HasIndex(a => new { a.EntityName, a.EntityId });

        // PostgreSQL: lowercase table names
        foreach (var entity in builder.Model.GetEntityTypes())
        {
            entity.SetTableName(entity.GetTableName()!.ToLower());
        }
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        foreach (var entry in ChangeTracker.Entries<BaseEntity>())
        {
            if (entry.State == EntityState.Modified)
                entry.Entity.UpdatedAt = DateTime.UtcNow;
        }
        return base.SaveChangesAsync(cancellationToken);
    }

    public override int SaveChanges()
    {
        foreach (var entry in ChangeTracker.Entries<BaseEntity>())
        {
            if (entry.State == EntityState.Modified)
                entry.Entity.UpdatedAt = DateTime.UtcNow;
        }
        return base.SaveChanges();
    }
}
