using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using System.Globalization;
using UdoWcl.MobileApp.Helpers;
using UdoWcl.MobileApp.Pages;
using UdoWcl.MobileApp.Resources.Strings;
using UdoWcl.MobileApp.Services;

namespace UdoWcl.MobileApp.ViewModels;

/// <summary>Home promotions carousel card, including optional tap action.</summary>
public record PromoItem(
    int Id,
    string Title,
    string Subtitle,
    string? BadgeLabel = null,
    string ActionType = "None",
    int? ActionRewardTypeId = null,
    string? ActionRewardTypeName = null,
    string? ActionRewardKind = null,
    int? ActionRewardPointsCost = null,
    string? ActionRewardThumbnailUrl = null,
    string? ActionUrl = null,
    string? ImageUrl = null,
    string? ThumbnailUrl = null,
    /// <summary>"Promotion" or "SpecialOffer" — the ContentType recorded by <see cref="IInteractionTracker"/>.</summary>
    string ContentType = "Promotion",
    /// <summary>Body text shown in the detail popup above the subtitle (special offers: product description).</summary>
    string? Description = null,
    /// <summary>Optional terms shown collapsed in the detail popup (special offers).</summary>
    string? TermsAndConditions = null)
{
    public bool IsSpecialOffer =>
        string.Equals(ContentType, "SpecialOffer", StringComparison.OrdinalIgnoreCase);

    /// <summary>Carousel thumbnail falls back to the full image URL.</summary>
    public string? ThumbnailOrImageUrl =>
        !string.IsNullOrWhiteSpace(ThumbnailUrl) ? ThumbnailUrl : ImageUrl;

    public bool HasImage => !string.IsNullOrWhiteSpace(ThumbnailOrImageUrl);
    public bool ShowTextCard => !HasImage;
    public bool HasAction =>
        !string.Equals(ActionType, "None", StringComparison.OrdinalIgnoreCase);
}

public partial class HomeViewModel(
    UdoWclMobileApiClient api,
    TokenService tokenService,
    SessionService sessionService,
    RewardCatalogStore catalogStore,
    IInteractionTracker tracker) : ObservableObject
{
    private System.Threading.CancellationTokenSource _cts = new();

    /// <summary>How long a network-loaded catalog is reused before refetching.</summary>
    private static readonly TimeSpan CatalogFreshness = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Dedupes Impression events so a quiet background refresh of an already-shown carousel
    /// doesn't re-record impressions for cards the member has already seen this session.
    /// Cleared on <see cref="Reset"/> (e.g. logout).
    /// </summary>
    private readonly HashSet<(string ContentType, int Id)> _impressedContent = [];

    public void CancelLoad()
    {
        try
        {
            _cts?.Cancel();
            _cts?.Dispose();
        }
        catch { }
    }
    [ObservableProperty] private string  memberName  = "Καλωσόρισες!";
    [ObservableProperty] private int     totalPoints;
    [ObservableProperty] private bool    isBusy;
    [ObservableProperty] private bool    isRefreshing;
    /// <summary>True while a background network refresh runs over already-painted cache.</summary>
    [ObservableProperty] private bool    isQuietRefreshing;
    /// <summary>True while network content is still loading (used for section skeletons).</summary>
    [ObservableProperty] private bool    isContentLoading;
    [ObservableProperty] private bool    showActiveRewardsSkeleton;
    [ObservableProperty] private bool    showPromotionsSkeleton;
    [ObservableProperty] private bool    showActivitySkeleton;
    /// <summary>Skeleton for the "For everyone" catalog grid while it is still loading.</summary>
    [ObservableProperty] private bool    showForEveryoneSkeleton;
    /// <summary>"No rewards" empty state - only after loading finished with an empty catalog.</summary>
    [ObservableProperty] private bool    showNoRewardsMessage;
    [ObservableProperty] private string? errorMessage;

    /// <summary>
    /// True when the last "For everyone" catalog refresh failed and the grid is showing
    /// stale/cached data rather than a confirmed-fresh (possibly empty) result.
    /// </summary>
    [ObservableProperty] private bool forEveryoneLoadFailed;

    /// <summary>
    /// True when the last category-rewards batch refresh failed and the category sections
    /// are showing stale/cached data rather than a confirmed-fresh (possibly empty) result.
    /// </summary>
    [ObservableProperty] private bool categoryRewardsLoadFailed;

    /// <summary>Convenience flag for a "showing saved data" banner: either partition is stale.</summary>
    public bool CatalogPartiallyStale => ForEveryoneLoadFailed || CategoryRewardsLoadFailed;

    partial void OnForEveryoneLoadFailedChanged(bool value) => OnPropertyChanged(nameof(CatalogPartiallyStale));
    partial void OnCategoryRewardsLoadFailedChanged(bool value) => OnPropertyChanged(nameof(CatalogPartiallyStale));

    /// <summary>Badge label on the points card. Null means the member has no tier.</summary>
    [ObservableProperty] private string? memberTierName;

    [ObservableProperty] private ObservableCollection<RewardTypeResult>      forEveryoneRewards = [];
    [ObservableProperty] private ObservableCollection<CategoryRewardSection> categorySections   = [];

    /// <summary>
    /// Flattened, ordered source for the grouped (virtualized) Rewards CollectionView:
    /// the "For everyone" block plus one group per member category.
    /// </summary>
    [ObservableProperty] private ObservableCollection<CategoryRewardSection> rewardGroups = [];

    /// <summary>When true the category groups render above "For everyone" (Rewards quick action).</summary>
    [ObservableProperty] private bool categoriesFirst;

    /// <summary>Stable instance for the "For everyone" group so the CollectionView can reuse it.</summary>
    private readonly CategoryRewardSection _everyoneGroup = new()
    {
        CategoryId   = 0,
        CategoryName = AppResources.Home_Tab_ForEveryone
    };

    // ── Home engagement surfaces (curated subsets of the loaded catalog) ──────────
    /// <summary>Rewards the member can redeem right now (active + affordable).</summary>
    [ObservableProperty] private ObservableCollection<RewardTypeResult> activeRewards = [];
    /// <summary>Current promotions/campaigns. Empty until a Campaigns API exists (section auto-hides).</summary>
    [ObservableProperty] private ObservableCollection<PromoItem> promotions = [];
    /// <summary>Latest 3 transactions for the compact Home activity list.</summary>
    [ObservableProperty] private ObservableCollection<TransactionResult> recentActivity = [];

    // ── Progress-to-next-reward (the primary retention hook) ──────────────────────
    [ObservableProperty] private string? nextRewardName;
    [ObservableProperty] private int     pointsToNextReward;
    [ObservableProperty] private double  nextRewardProgress; // 0..1 for the ProgressBar

    public bool HasActiveRewards  => ActiveRewards.Count  > 0;
    public bool HasPromotions     => Promotions.Count     > 0;
    public bool HasRecentActivity => RecentActivity.Count > 0;
    public bool HasNextReward     => NextRewardName is { Length: > 0 };

    // ── Special offer cycle (unlocked entitlement, redeemed by the cashier) ─────────────
    /// <summary>
    /// The member's soonest-expiring open cycle, or null when there is none. Null keeps the
    /// entire Home banner collapsed — this surface must have no footprint when inactive.
    /// </summary>
    [ObservableProperty] private SpecialOfferCycleResult? specialOfferCycle;

    /// <summary>Ticks once a second while a cycle with a deadline is on screen.</summary>
    [ObservableProperty] private string? specialOfferCountdown;

    public bool HasSpecialOffer => SpecialOfferCycle is not null;

    /// <summary>Headline shown on the banner: the single product, or a "choose one" prompt.</summary>
    public string SpecialOfferHeadline
    {
        get
        {
            var options = SpecialOfferCycle?.Options;
            if (options is null || options.Count == 0) return string.Empty;
            return options.Count == 1
                ? options[0].ProductName
                : string.Format(AppResources.SpecialOffer_OptionsCount, options.Count);
        }
    }

    /// <summary>Cash price of the single option; blank when the member must choose.</summary>
    public string SpecialOfferPrice
    {
        get
        {
            var options = SpecialOfferCycle?.Options;
            if (options is null || options.Count != 1) return string.Empty;
            return options[0].CashPrice.ToString("N2", CultureInfo.CurrentCulture) + "€";
        }
    }

    /// <summary>Compact banner image; first option with a thumbnail, else the first option's image.</summary>
    public string? SpecialOfferThumbnailUrl
    {
        get
        {
            var options = SpecialOfferCycle?.Options;
            if (options is null || options.Count == 0) return null;
            return options
                .Select(o => o.ThumbnailOrImageUrl)
                .FirstOrDefault(url => !string.IsNullOrWhiteSpace(url));
        }
    }

    public bool HasSpecialOfferThumbnail => !string.IsNullOrWhiteSpace(SpecialOfferThumbnailUrl);

    partial void OnSpecialOfferCycleChanged(SpecialOfferCycleResult? value)
    {
        OnPropertyChanged(nameof(HasSpecialOffer));
        OnPropertyChanged(nameof(SpecialOfferHeadline));
        OnPropertyChanged(nameof(SpecialOfferPrice));
        OnPropertyChanged(nameof(SpecialOfferThumbnailUrl));
        OnPropertyChanged(nameof(HasSpecialOfferThumbnail));
        UpdateSpecialOfferCountdown();
    }

    /// <summary>Used for empty-state labels when BindableLayout has no items.</summary>
    public bool HasForEveryoneRewards => ForEveryoneRewards.Count > 0;

    private MemberInfo? _member;
    private int?        _memberCategoryId;
    private readonly SemaphoreSlim _loadLock = new(1, 1);
    /// <summary>
    /// Latest full catalog used for surface recompute + disk persistence. Backed by the
    /// singleton <see cref="RewardCatalogStore"/> so transient view models (HomePage and
    /// RewardsPage each get their own) share the already-loaded catalog.
    /// </summary>
    private List<RewardTypeResult> _latestCatalog
    {
        get => catalogStore.Catalog;
        set => catalogStore.Catalog = value;
    }

    /// <summary>Set by the page; called when a ForEveryone reward card is tapped.
    /// int? param is the member's current tier/category id, needed to evaluate tier
    /// restrictions in the popup (see MOB-015).</summary>
    public Func<RewardTypeResult, int, int?, Task>? ShowRewardDetailFunc { get; set; }

    /// <summary>Set by the page; opens the premium promotion detail popup.</summary>
    public Func<PromoItem, Task>? ShowPromotionDetailFunc { get; set; }

    private static string Ts => DateTime.Now.ToString("HH:mm:ss.fff");

    // ── Main load entry point ─────────────────────────────────────────────────

        /// <summary>
        /// Paints from local state, then refreshes over it. The reward catalog fetch is
        /// skipped while <see cref="RewardCatalogStore"/> is still fresh (quick actions
        /// opened seconds after Home loaded do not re-download the whole catalog);
        /// <paramref name="forceRefresh"/> bypasses that (pull-to-refresh).
        /// </summary>
        public async Task LoadAsync(bool forceRefresh = false)
        {
            if (!await _loadLock.WaitAsync(0))
            {
                // Already loading — drop duplicate call but clear pull-to-refresh chrome.
                await MainThread.InvokeOnMainThreadAsync(() => IsRefreshing = false);
                return;
            }

            // Reset CTS now that we hold the lock, so a dropped concurrent call can't cancel us.
            try
            {
                _cts?.Cancel();
                _cts?.Dispose();
            }
            catch { }
            _cts = new System.Threading.CancellationTokenSource();
            var ct = _cts.Token;

            try
            {
                await MainThread.InvokeOnMainThreadAsync(() => ErrorMessage = null);

                // ── 1. Instant first paint from local state (member + catalog + home snapshot)
                var paintedFromCache = await ApplyLocalSnapshotAsync();
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    IsBusy = !paintedFromCache;
                    SetLoadingUi(contentLoading: true, quietRefreshing: paintedFromCache);
                });

                if (_member is null)
                {
                    await MainThread.InvokeOnMainThreadAsync(() =>
                        ErrorMessage = AppResources.Session_Expired);
                    return;
                }

                // ── 2. Parallel network refresh (stale-while-revalidate) ───────────
                var categoryIdBefore = _memberCategoryId;

                var memberTask   = RefreshMemberFromApiAsync(ct);
                var catalogTask  = !forceRefresh && catalogStore.IsFresh(CatalogFreshness)
                    ? Task.CompletedTask
                    : RefreshCatalogFromApiAsync(ct);
                var activityTask = LoadRecentActivityAsync(ct);
                var offerTask    = LoadSpecialOfferCycleAsync(ct);
                var availableOffersTask = LoadAvailableSpecialOffersAsync(ct);

                await Task.WhenAll(memberTask, catalogTask, activityTask, offerTask, availableOffersTask);
                await LoadPromotionsAsync(ct);
                ct.ThrowIfCancellationRequested();

                // Category can change after member refresh — reload promos once if needed.
                if (_memberCategoryId != categoryIdBefore)
                    await LoadPromotionsAsync(ct);

                // Surfaces depend on latest points + catalog.
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    if (_latestCatalog.Count > 0)
                        RecomputeHomeSurfaces(_latestCatalog);
                    UpdateSkeletonFlags();
                });

                // ── 3. Persist composed home snapshot for the next cold open ───────
                if (!ct.IsCancellationRequested)
                    await PersistHomeScreenCacheAsync();
            }
            catch (OperationCanceledException)
            {
                // Navigation cancelled the load — not an error.
            }
            catch (AggregateException ex) when (ex.InnerExceptions.All(e => e is OperationCanceledException))
            {
                // Parallel refresh cancelled — not an error.
            }
            catch (Exception ex)
            {
                Sentry.SentrySdk.CaptureException(ex);
                await MainThread.InvokeOnMainThreadAsync(() =>
                    ErrorMessage = AppResources.ApiError_Generic);
            }
            finally
            {
                _loadLock.Release();
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    IsBusy       = false;
                    IsRefreshing = false;
                    SetLoadingUi(contentLoading: false, quietRefreshing: false);
                });
            }
        }

        /// <summary>
        /// Paints member header, reward catalog, and home engagement surfaces from
        /// local cache/memory so the first frame is a complete Home when possible.
        /// </summary>
        private async Task<bool> ApplyLocalSnapshotAsync()
        {
            _member = await tokenService.GetMemberInfoAsync();
            if (_member is null)
                return false;

            _memberCategoryId = _member.CategoryId;
            var name = _member.FirstName ?? _member.MobileNumber;

            var homeCache = await tokenService.GetHomeScreenCacheAsync();
            List<RewardTypeResult>? diskCatalog = null;
            if (_latestCatalog.Count == 0 && ForEveryoneRewards.Count == 0 && CategorySections.Count == 0)
                diskCatalog = await LoadRewardsFromCacheAsync();

            var painted = false;
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                MemberName  = string.Format(AppResources.Home_Welcome, name);
                TotalPoints = _member.TotalUsablePoints;

                var catalog = _latestCatalog.Count > 0
                    ? _latestCatalog
                    : diskCatalog is { Count: > 0 }
                        ? diskCatalog
                        : BuildCatalogFromMemory();

                if (catalog.Count > 0)
                    _latestCatalog = catalog;

                // A freshly created view model (e.g. RewardsPage opened from a Home quick
                // action) has empty collections even though the catalog is already in
                // memory - hydrate them now so the page paints before any network call.
                if (catalog.Count > 0 && ForEveryoneRewards.Count == 0 && CategorySections.Count == 0)
                    PopulateCatalogCollections(catalog);

                if (homeCache is not null)
                    ApplyHomeScreenCache(homeCache);

                // Prefer live recompute for points-dependent surfaces once catalog is known.
                if (catalog.Count > 0)
                    RecomputeHomeSurfaces(catalog);

                painted = HasActiveRewards
                          || HasPromotions
                          || HasRecentActivity
                          || HasForEveryoneRewards
                          || CategorySections.Count > 0
                          || catalog.Count > 0
                          || homeCache is not null;
            });

            return painted;
        }

        private List<RewardTypeResult> BuildCatalogFromMemory()
        {
            if (_latestCatalog.Count > 0)
                return _latestCatalog;

            var list = new List<RewardTypeResult>();
            list.AddRange(ForEveryoneRewards);
            foreach (var section in CategorySections)
                list.AddRange(section.Rewards);
            return list;
        }

        private void SetLoadingUi(bool contentLoading, bool quietRefreshing)
        {
            IsContentLoading   = contentLoading;
            IsQuietRefreshing  = quietRefreshing;
            UpdateSkeletonFlags();
        }

        private void UpdateSkeletonFlags()
            {
                // Skeletons only on cold start. Quiet refresh keeps the current layout stable
                // (including legitimately empty sections) while network data streams in.
                var showSkeletons = IsContentLoading && !IsQuietRefreshing;
                ShowActiveRewardsSkeleton = showSkeletons && !HasActiveRewards;
                ShowPromotionsSkeleton    = showSkeletons && !HasPromotions;
                ShowActivitySkeleton      = showSkeletons && !HasRecentActivity;

                // Catalog grid: skeleton while loading, empty message only once loading
                // finished and the catalog really is empty.
                ShowForEveryoneSkeleton = IsContentLoading && !HasForEveryoneRewards;
                ShowNoRewardsMessage    = !IsContentLoading && !HasForEveryoneRewards;
            }

        private async Task RefreshMemberFromApiAsync(System.Threading.CancellationToken ct)
        {
            if (_member is null) return;
            try
            {
                var detail = await api.GetMemberByIdAsync(AuthService.CompanyId, _member.MemberId, ct);
                if (!detail.IsSuccess || detail.Data is null) return;

                _memberCategoryId = detail.Data.CategoryId;
                var firstName     = detail.Data.FirstName ?? _member.MobileNumber;
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    TotalPoints = detail.Data.TotalUsablePoints;
                    MemberName  = string.Format(AppResources.Home_Welcome, firstName);
                });
                _member = _member with
                {
                    TotalUsablePoints = detail.Data.TotalUsablePoints,
                    CategoryId        = _memberCategoryId
                };
                await tokenService.SetMemberInfoAsync(_member);
            }
            catch (OperationCanceledException) { /* cancelled */ }
                    catch { /* keep cached member */ }
                }

                private async Task RefreshCatalogFromApiAsync(System.Threading.CancellationToken ct)
                {
            // Each partition is reconciled independently: a partition that succeeds - even
            // with an empty/zero-count result - replaces its own slice of the persisted
            // catalog (including pruning removed categories). A partition that fails leaves
            // its previous slice untouched rather than being folded into a fresh snapshot.
            List<RewardTypeResult>? forEveryoneList     = null;
            List<RewardTypeResult>? categoryRewardsAll  = null;
            var forEveryoneOk = false;
            var batchOk       = false;

            try
            {
                var forEveryoneTask = api.GetRewardTypesAsync(AuthService.CompanyId, tier: null, ct);
                var batchTask       = api.GetCategoryRewardsBatchAsync(AuthService.CompanyId, ct);
                await Task.WhenAll(forEveryoneTask, batchTask);

                var forEveryoneResult = await forEveryoneTask;
                if (forEveryoneResult.IsSuccess && forEveryoneResult.Data is not null)
                {
                    var list = forEveryoneResult.Data.Where(x => x.IsActive).OrderBy(x => x.PointsCost).ToList();
                    forEveryoneList = list;
                    forEveryoneOk   = true;
                    await MainThread.InvokeOnMainThreadAsync(() =>
                    {
                        SyncCollection(ForEveryoneRewards, list);
                        ForEveryoneLoadFailed = false;
                        OnPropertyChanged(nameof(HasForEveryoneRewards));
                        UpdateSkeletonFlags();
                        RebuildRewardGroups();
                        IsBusy = false;
                    });
                }
                else
                {
                    await MainThread.InvokeOnMainThreadAsync(() => ForEveryoneLoadFailed = true);
                }

                var batchResult = await batchTask;
                if (batchResult.IsSuccess)
                {
                    var categoryRewards = batchResult.Data ?? [];
                    var flattened       = new List<RewardTypeResult>();
                    var memberCat       = categoryRewards.FirstOrDefault(c => c.CategoryId == _memberCategoryId);
                    await MainThread.InvokeOnMainThreadAsync(() =>
                    {
                        if (!string.IsNullOrWhiteSpace(memberCat?.CategoryName))
                            MemberTierName = memberCat.CategoryName;
                    });

                    foreach (var cat in categoryRewards)
                    {
                        var category = new MemberCategoryResult(cat.CategoryId, cat.CategoryName, null, null, 0);
                        var rewards  = cat.Rewards ?? [];
                        await MainThread.InvokeOnMainThreadAsync(() => UpsertCategorySection(category, rewards));
                        flattened.AddRange(rewards);
                    }

                    // Authoritative response for this round - prune sections whose category
                    // is no longer present (this also handles a legitimately empty response,
                    // which must clear all stale sections rather than being ignored).
                    var keepIds = categoryRewards.Select(c => c.CategoryId).ToHashSet();
                    await MainThread.InvokeOnMainThreadAsync(() =>
                    {
                        for (int i = CategorySections.Count - 1; i >= 0; i--)
                            if (!keepIds.Contains(CategorySections[i].CategoryId))
                                CategorySections.RemoveAt(i);

                        CategoryRewardsLoadFailed = false;
                        RebuildRewardGroups();
                    });

                    categoryRewardsAll = flattened;
                    batchOk            = true;
                }
                else
                {
                    await MainThread.InvokeOnMainThreadAsync(() => CategoryRewardsLoadFailed = true);
                }
            }
            catch (OperationCanceledException) { return; }
            catch
            {
                // An exception here means whichever partition hadn't fully committed above is
                // unreliable this round - mark only that partition stale and keep its previous
                // data, rather than treating the other partition's success as a full refresh.
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    if (!forEveryoneOk) ForEveryoneLoadFailed     = true;
                    if (!batchOk)       CategoryRewardsLoadFailed = true;
                    IsBusy = false;
                });
            }

            if (!forEveryoneOk && !batchOk)
                return; // both partitions failed - keep previous in-memory/cached catalog untouched

            // Merge: a partition that succeeded this round replaces its slice; a partition that
            // failed keeps whatever was already persisted from the last successful refresh.
            var previousForEveryone     = _latestCatalog.Where(r => r.MemberCategoryId == null).ToList();
            var previousCategoryRewards = _latestCatalog.Where(r => r.MemberCategoryId != null).ToList();

            var mergedForEveryone     = forEveryoneOk ? forEveryoneList!    : previousForEveryone;
            var mergedCategoryReward  = batchOk       ? categoryRewardsAll! : previousCategoryRewards;

            _latestCatalog = mergedForEveryone
                .Concat(mergedCategoryReward)
                .DistinctBy(r => r.Id)
                .ToList();
            catalogStore.LastRefreshedUtc = DateTimeOffset.UtcNow;

            try
            {
                await tokenService.SetRewardCacheAsync(
                    _latestCatalog.Select(ToRewardCache).ToList());
            }
            catch { /* cache write is best-effort */ }

            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                RecomputeHomeSurfaces(_latestCatalog);
                RebuildRewardGroups();
                UpdateSkeletonFlags();
            });
        }

        private static RewardTypeCache ToRewardCache(RewardTypeResult r) => new(
            r.Id, r.Name, r.ShortDescription, r.PointsCost,
            r.ImageUrl, r.BadgeLabel,
            r.RewardKind, r.MemberCategoryId, r.IsActive,
            r.MemberCategoryName, r.ThumbnailUrl,
            r.Description, r.TermsAndConditions, r.ValidFrom, r.ValidTo);

        private void ApplyHomeScreenCache(HomeScreenCache cache)
        {
            if (!string.IsNullOrWhiteSpace(cache.MemberTierName))
                MemberTierName = cache.MemberTierName;

            // Progress fields are applied only when catalog recompute is unavailable.
            if (_latestCatalog.Count == 0)
            {
                NextRewardName     = cache.NextRewardName;
                PointsToNextReward = cache.PointsToNextReward;
                NextRewardProgress = cache.NextRewardProgress;
                OnPropertyChanged(nameof(HasNextReward));

                if (cache.ActiveRewards is { Count: > 0 })
                {
                    SyncCollection(ActiveRewards, cache.ActiveRewards.Select(CacheToResult).ToList());
                    OnPropertyChanged(nameof(HasActiveRewards));
                }
            }

            if (cache.Promotions is { Count: > 0 } && Promotions.Count == 0)
            {
                Promotions = new ObservableCollection<PromoItem>(
                    cache.Promotions.Select(p => new PromoItem(
                        p.Id, p.Title, p.Subtitle ?? string.Empty, p.BadgeLabel,
                        string.IsNullOrWhiteSpace(p.ActionType) ? "None" : p.ActionType,
                        p.ActionRewardTypeId, p.ActionRewardTypeName, p.ActionRewardKind,
                        p.ActionRewardPointsCost, p.ActionRewardThumbnailUrl,
                        p.ActionUrl, p.ImageUrl, p.ThumbnailUrl)));
                OnPropertyChanged(nameof(HasPromotions));
            }

            // RecentActivity is intentionally never restored from the disk cache — it is
            // member-linked financial/loyalty history and is always re-fetched from the API.
        }

        private async Task PersistHomeScreenCacheAsync()
            {
                try
                {
                    HomeScreenCache? snapshot = null;
                    await MainThread.InvokeOnMainThreadAsync(() =>
                    {
                        var active = ActiveRewards.Select(ToRewardCache).ToList();
                        var promos = Promotions.Select(p => new PromoCacheItem(
                            p.Id, p.Title, p.Subtitle, p.BadgeLabel, p.ActionType,
                            p.ActionRewardTypeId, p.ActionRewardTypeName, p.ActionRewardKind,
                            p.ActionRewardPointsCost, p.ActionRewardThumbnailUrl,
                            p.ActionUrl, p.ImageUrl, p.ThumbnailUrl)).ToList();

                        // RecentActivity (transaction IDs/values/timestamps/Notes) is intentionally
                        // never written to this disk cache — see HomeScreenCache remarks.
                        if (active.Count == 0 && promos.Count == 0
                            && string.IsNullOrWhiteSpace(NextRewardName)
                            && string.IsNullOrWhiteSpace(MemberTierName))
                            return;

                        snapshot = new HomeScreenCache(
                            MemberTierName,
                            NextRewardName,
                            PointsToNextReward,
                            NextRewardProgress,
                            active,
                            promos,
                            DateTime.UtcNow);
                    });

                    if (snapshot is not null)
                        await tokenService.SetHomeScreenCacheAsync(snapshot);
                }
                catch { /* best-effort */ }
            }

    /// <summary>Adds a new section or updates existing one in-place. Must be called on the main thread.</summary>
    private void UpsertCategorySection(MemberCategoryResult category, List<RewardTypeResult> rewards)
    {
        var section = CategorySections.FirstOrDefault(s => s.CategoryId == category.Id);
        if (section is null)
        {
            section = new CategoryRewardSection
            {
                CategoryId       = category.Id,
                CategoryName     = category.Name,
                IsMemberEligible = _memberCategoryId == category.Id
            };
            SyncCollection(section.Rewards, rewards);
            CategorySections.Add(section);
        }
        else
        {
            section.IsMemberEligible = _memberCategoryId == category.Id;
            SyncCollection(section.Rewards, rewards);
        }
    }

    // ── Cache helpers ─────────────────────────────────────────────────────────

        /// <summary>
        /// Loads the reward catalog from disk into the VM collections.
        /// Returns the flattened catalog (empty when cache is missing/corrupt).
        /// </summary>
        private async Task<List<RewardTypeResult>> LoadRewardsFromCacheAsync()
        {
            var cached = await tokenService.GetRewardCacheAsync();
            if (cached.Count == 0) return [];

            var catalog = cached.Select(CacheToResult).ToList();
            await MainThread.InvokeOnMainThreadAsync(() => PopulateCatalogCollections(catalog));
            return catalog;
        }

    /// <summary>
    /// Fills <see cref="ForEveryoneRewards"/> and <see cref="CategorySections"/> from an
    /// already-materialised catalog (in-memory store or disk cache) with no I/O, so a
    /// freshly created view model paints a complete Rewards page on its first frame.
    /// Must be called on the main thread.
    /// </summary>
    private void PopulateCatalogCollections(List<RewardTypeResult> catalog)
    {
        var forEveryone = catalog
            .Where(r => r.MemberCategoryId == null)
            .OrderBy(r => r.PointsCost)
            .ToList();

        var categoryGroups = catalog
            .Where(r => r.MemberCategoryId != null)
            .GroupBy(r => (Id: r.MemberCategoryId!.Value, Name: r.MemberCategoryName))
            .ToList();

        SyncCollection(ForEveryoneRewards, forEveryone);
        OnPropertyChanged(nameof(HasForEveryoneRewards));
        UpdateSkeletonFlags();
        // Rebuild category sections without wiping binding targets that already match.
        var keepIds = categoryGroups.Select(g => g.Key.Id).ToHashSet();
        for (int i = CategorySections.Count - 1; i >= 0; i--)
        {
            if (!keepIds.Contains(CategorySections[i].CategoryId))
                CategorySections.RemoveAt(i);
        }

        foreach (var group in categoryGroups)
        {
            var category = new MemberCategoryResult(
                group.Key.Id,
                group.Key.Name ?? $"Category {group.Key.Id}",
                null, null, 0);
            UpsertCategorySection(category, [.. group]);
        }

        // Set tier badge from cached category names when not already known.
        if (string.IsNullOrWhiteSpace(MemberTierName))
        {
            var memberGroup = categoryGroups.FirstOrDefault(g => g.Key.Id == _memberCategoryId);
            MemberTierName  = memberGroup?.Key.Name;
        }

        RebuildRewardGroups();
    }

    partial void OnCategoriesFirstChanged(bool value) => RebuildRewardGroups();

    /// <summary>
    /// Rebuilds the grouped CollectionView source from the current collections, honouring
    /// <see cref="CategoriesFirst"/>. Must be called on the main thread.
    /// <para>
    /// Builds a fresh, fully-populated snapshot off to the side and swaps the whole
    /// <see cref="RewardGroups"/> ItemsSource in a single atomic assignment. Granular
    /// Insert/Move/RemoveAt notifications on a *bound* grouped CollectionView — or in-place
    /// mutation of an already-bound group's items — race with Android's
    /// GridLayoutSpanSizeLookup span-index cache and throw ArgumentOutOfRangeException from
    /// ObservableGroupedSource.GetGroupAndIndex when the catalog is edited on the server
    /// while the page is refreshing. A single ItemsSource replacement forces a clean
    /// relayout and sidesteps that race. The source-of-truth collections
    /// (<see cref="ForEveryoneRewards"/>, <see cref="CategorySections"/>) keep being synced
    /// in place elsewhere; only these detached snapshots are ever bound to the view.
    /// </para>
    /// </summary>
    private void RebuildRewardGroups()
    {
        static CategoryRewardSection Snapshot(CategoryRewardSection source)
        {
            var copy = new CategoryRewardSection
            {
                CategoryId       = source.CategoryId,
                CategoryName     = source.CategoryName,
                IsMemberEligible = source.IsMemberEligible
            };
            foreach (var reward in source)
                copy.Add(reward);
            return copy;
        }

        var everyone = new CategoryRewardSection
        {
            CategoryId   = _everyoneGroup.CategoryId,
            CategoryName = _everyoneGroup.CategoryName
        };
        foreach (var reward in ForEveryoneRewards)
            everyone.Add(reward);

        var categories = CategorySections.Where(s => s.Count > 0).Select(Snapshot);

        var ordered = new List<CategoryRewardSection>(CategorySections.Count + 1);
        if (CategoriesFirst)
        {
            ordered.AddRange(categories);
            if (everyone.Count > 0) ordered.Add(everyone);
        }
        else
        {
            if (everyone.Count > 0) ordered.Add(everyone);
            ordered.AddRange(categories);
        }

        // Atomic swap of the entire ItemsSource — never mutate the bound grouped
        // collection (or its child item collections) in place. See remarks above.
        RewardGroups = new ObservableCollection<CategoryRewardSection>(ordered);
    }

    private static RewardTypeResult CacheToResult(RewardTypeCache c) => new(
        c.Id, c.Name, c.Description, c.PointsCost, 0,
        c.IsActive, c.RewardKind,
        c.MemberCategoryId, c.MemberCategoryName,
        c.ImageUrl, c.ShortDescription, c.BadgeLabel,
        c.ValidFrom, c.ValidTo,
        ThumbnailUrl: c.ThumbnailUrl,
        TermsAndConditions: c.TermsAndConditions,
        // Reconstructed from disk — details may be stale/incomplete relative to a live
        // fetch; RewardDetailViewModel refreshes before allowing redemption. See MOB-015.
        IsFromCache: true);

    /// <summary>
    /// Syncs <paramref name="target"/> in-place to match <paramref name="source"/> by ID.
    /// Only fires CollectionChanged for genuinely changed items.
    /// Must be called on the main thread.
    /// </summary>
    private static void SyncCollection(ObservableCollection<RewardTypeResult> target, List<RewardTypeResult> source)
    {
        var sourceIds = new HashSet<int>(source.Select(r => r.Id));
        for (int i = target.Count - 1; i >= 0; i--)
            if (!sourceIds.Contains(target[i].Id))
                target.RemoveAt(i);

        for (int i = 0; i < source.Count; i++)
        {
            var item        = source[i];
            var existingIdx = -1;
            for (int j = i; j < target.Count; j++)
                if (target[j].Id == item.Id) { existingIdx = j; break; }

            if (existingIdx < 0)
                target.Insert(i, item);
            else
            {
                if (!target[existingIdx].Equals(item)) target[existingIdx] = item;
                if (existingIdx != i) target.Move(existingIdx, i);
            }
        }
    }

    // ── Home surface builders ─────────────────────────────────────────────────

    /// <summary>
    /// Derives the curated Home surfaces (active/redeemable rewards + progress to the
    /// next reward) from the full loaded catalog. Must run on the main thread.
    /// </summary>
    private void RecomputeHomeSurfaces(List<RewardTypeResult> fullCatalog)
    {
        var active = fullCatalog
            .Where(r => r.IsActive)
            .DistinctBy(r => r.Id)
            .ToList();

        // Provisional eligibility combines points, tier restriction and validity window —
        // a tier-locked or not-yet-valid/expired reward must never surface as "ready to
        // redeem", even if the member can afford it in points alone. See MOB-015.
        var nowUtc = DateTime.UtcNow;

        // Redeemable right now: fully eligible, cheapest first (well, most expensive first —
        // preserves prior ordering behaviour).
        var redeemable = active
            .Where(r => r.GetEligibility(TotalPoints, _memberCategoryId, nowUtc) == RewardEligibility.Eligible)
            .OrderByDescending(r => r.PointsCost)
            .Take(8)
            .ToList();
        SyncCollection(ActiveRewards, redeemable);
        OnPropertyChanged(nameof(HasActiveRewards));

        // Next reward (the progress goal): cheapest reward blocked ONLY by points — a
        // tier-locked or expired reward must never become the displayed goal, since the
        // member cannot reach it by earning more points.
        var next = active
            .Where(r => r.GetEligibility(TotalPoints, _memberCategoryId, nowUtc) == RewardEligibility.InsufficientPoints)
            .OrderBy(r => r.PointsCost)
            .FirstOrDefault();

        if (next is not null)
        {
            NextRewardName     = next.Name;
            PointsToNextReward = Math.Max(0, next.PointsCost - TotalPoints);
            NextRewardProgress = next.PointsCost > 0
                ? Math.Clamp((double)TotalPoints / next.PointsCost, 0, 1)
                : 0;
        }
        else
        {
            NextRewardName     = null;
            PointsToNextReward = 0;
            NextRewardProgress = active.Count > 0 ? 1 : 0;
        }
        OnPropertyChanged(nameof(HasNextReward));
        UpdateSkeletonFlags();
    }

    private async Task LoadRecentActivityAsync(System.Threading.CancellationToken ct)
    {
        try
        {
            if (_member is null) return;
            var result = await api.GetTransactionsAsync(AuthService.CompanyId, _member.MemberId, 1, 3, ct);
            if (result.IsSuccess && result.Data is not null)
            {
                var top = result.Data.Items.Take(3).ToList();
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    RecentActivity = new ObservableCollection<TransactionResult>(top);
                    OnPropertyChanged(nameof(HasRecentActivity));
                    UpdateSkeletonFlags();
                });
            }
        }
        catch (OperationCanceledException) { /* cancelled */ }
        catch { /* best-effort surface */ }
    }

    private async Task LoadPromotionsAsync(System.Threading.CancellationToken ct)
    {
        try
        {
            var result = await api.GetActivePromotionsAsync(AuthService.CompanyId, _memberCategoryId, ct);
            var items = new List<PromoItem>();

            if (result.IsSuccess && result.Data is not null)
            {
                items.AddRange(result.Data.Select(p => new PromoItem(
                    p.Id,
                    p.Title,
                    p.Subtitle ?? string.Empty,
                    p.BadgeLabel,
                    string.IsNullOrWhiteSpace(p.ActionType) ? "None" : p.ActionType,
                    p.ActionRewardTypeId,
                    p.ActionRewardTypeName,
                    p.ActionRewardKind,
                    p.ActionRewardPointsCost,
                    p.ActionRewardThumbnailUrl,
                    p.ActionUrl,
                    p.ImageUrl,
                    p.ThumbnailUrl)));
            }

            // Special offers the member could still unlock are appended to the same row,
            // rendered through the shared PromoCardTemplate alongside regular promotions.
            items.AddRange(_availableSpecialOfferItems);

            if (items.Count == 0 && !(result.IsSuccess && result.Data is not null)) return;

            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                Promotions = new ObservableCollection<PromoItem>(items);
                OnPropertyChanged(nameof(HasPromotions));
                UpdateSkeletonFlags();
            });

            TrackNewImpressions(items);
        }
        catch (OperationCanceledException) { /* cancelled */ }
        catch { /* best-effort surface */ }
    }

    // ── Special offer cycle ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Loads the member's open cycle. Deliberately never cached to disk: this is volatile,
    /// expiring, per-member state and a stale banner would send the member to a till with a
    /// coupon that no longer exists.
    /// </summary>
    public async Task LoadSpecialOfferCycleAsync(System.Threading.CancellationToken ct = default)
    {
        try
        {
            var result = await api.GetMyOpenSpecialOfferCyclesAsync(AuthService.CompanyId, ct);
            if (!result.IsSuccess) return;

            // Server already orders by soonest deadline; the most urgent cycle is the one to show.
            var cycle = result.Data?.FirstOrDefault();

            await MainThread.InvokeOnMainThreadAsync(() => SpecialOfferCycle = cycle);
        }
        catch (OperationCanceledException) { /* cancelled */ }
        catch { /* best-effort surface — never block Home on this */ }
    }

    /// <summary>
    /// Backing store for special offers the member could still unlock, mapped to <see cref="PromoItem"/>
    /// so they can be appended to the Promotions row and render through the shared PromoCardTemplate.
    /// </summary>
    private List<PromoItem> _availableSpecialOfferItems = [];

    /// <summary>
    /// Loads the special offers the member could still unlock. Best-effort and non-blocking:
    /// any failure simply leaves them out of the Promotions row.
    /// </summary>
    public async Task LoadAvailableSpecialOffersAsync(System.Threading.CancellationToken ct = default)
    {
        try
        {
            var result = await api.GetAvailableSpecialOffersAsync(AuthService.CompanyId, ct: ct);
            if (!result.IsSuccess) return;

            _availableSpecialOfferItems = (result.Data ?? []).Select(o => new PromoItem(
                Id: o.Id,
                Title: o.ProductName,
                Subtitle: $"{o.TriggerText} \u00b7 \u20ac{o.CashPrice:0.##}",
                ActionType: "None",
                ImageUrl: o.ImageUrl,
                ThumbnailUrl: o.ThumbnailUrl,
                ContentType: "SpecialOffer",
                Description: o.ProductDescription,
                TermsAndConditions: o.TermsAndConditions)).ToList();
        }
        catch (OperationCanceledException) { /* cancelled */ }
        catch { /* best-effort surface — never block Home on this */ }
    }

    /// <summary>
    /// Recomputes the countdown label and self-clears the banner the moment the cycle expires,
    /// so the member can never be shown an offer they can no longer use.
    /// </summary>
    public void UpdateSpecialOfferCountdown()
    {
        var cycle = SpecialOfferCycle;
        if (cycle is null)
        {
            SpecialOfferCountdown = null;
            return;
        }

        if (cycle.ExpiresAt is not { } expiresAt)
        {
            SpecialOfferCountdown = AppResources.SpecialOffer_NoExpiry;
            return;
        }

        var remaining = expiresAt - DateTime.UtcNow;
        if (remaining <= TimeSpan.Zero)
        {
            SpecialOfferCycle = null;
            return;
        }

        var value = remaining.TotalHours >= 1
            ? $"{(int)remaining.TotalHours}h {remaining.Minutes}m"
            : remaining.TotalMinutes >= 1
                ? $"{remaining.Minutes}m"
                : $"{remaining.Seconds}s";

        SpecialOfferCountdown = string.Format(AppResources.SpecialOffer_ExpiresIn, value);
    }

    // ── Navigation commands ─────

    [RelayCommand] private static Task ShowQrAsync()   => Shell.Current.GoToAsync("//scan");
    [RelayCommand] private static Task OpenStoresAsync() => Shell.Current.GoToAsync("//map");
    // Gifts -> Rewards catalog with the tier/category blocks rendered first.
    [RelayCommand] private static Task OpenRewardsAsync() =>
        Shell.Current.GoToAsync($"{nameof(RewardsPage)}?section=categories");
    // Coupons -> same page, default order ("For everyone" first).
    [RelayCommand] private static Task OpenCouponsAsync() => Shell.Current.GoToAsync(nameof(RewardsPage));
    [RelayCommand] private static Task OpenActivityAsync() => Shell.Current.GoToAsync(nameof(TransactionsPage));

    /// <summary>Opens the read-only detail page for the current cycle.</summary>
    [RelayCommand]
    private async Task OpenSpecialOfferAsync()
    {
        if (SpecialOfferCycle is null) return;
        await Shell.Current.GoToAsync(nameof(SpecialOfferDetailPage), new Dictionary<string, object>
        {
            ["cycle"] = SpecialOfferCycle
        });
    }

    [RelayCommand]
    private async Task OpenPromotionAsync(PromoItem? promo)
    {
        if (promo is null) return;

        tracker.TrackClick(promo.ContentType, promo.Id);

        // Always open the detail popup first (image or text hero).
        // Primary CTA inside the popup executes the configured action.
        if (ShowPromotionDetailFunc is not null)
        {
            await ShowPromotionDetailFunc(promo);
            return;
        }

        await ExecutePromotionActionAsync(promo);
    }

    /// <summary>
    /// Records one Impression per card the first time it appears this session — a quiet
    /// background refresh that re-renders the same cards must not inflate impression counts.
    /// </summary>
    private void TrackNewImpressions(IEnumerable<PromoItem> items)
    {
        foreach (var item in items)
        {
            var key = (item.ContentType, item.Id);
            if (!_impressedContent.Add(key)) continue;
            tracker.TrackImpression(item.ContentType, item.Id);
        }
    }

    /// <summary>Runs the configured promotion action (used by the detail popup CTA).</summary>
    public async Task ExecutePromotionActionAsync(PromoItem promo)
    {
        switch (promo.ActionType)
        {
            case "OpenReward" when promo.ActionRewardTypeId is int rewardId:
                var reward =
                    ForEveryoneRewards.FirstOrDefault(r => r.Id == rewardId)
                    ?? CategorySections.SelectMany(s => s.Rewards).FirstOrDefault(r => r.Id == rewardId)
                    ?? new RewardTypeResult(
                        rewardId,
                        promo.ActionRewardTypeName ?? promo.Title,
                        promo.Subtitle,
                        promo.ActionRewardPointsCost ?? 0,
                        0,
                        true,
                        promo.ActionRewardKind ?? "Coupon",
                        null,
                        null,
                        promo.ImageUrl,
                        promo.Subtitle,
                        promo.BadgeLabel,
                        ThumbnailUrl: promo.ActionRewardThumbnailUrl ?? promo.ThumbnailUrl);

                if (ShowRewardDetailFunc is not null)
                    await ShowRewardDetailFunc(reward, TotalPoints, _memberCategoryId);
                break;

            case "OpenRewards":
                await Shell.Current.GoToAsync(nameof(RewardsPage));
                break;

            case "OpenStores":
                await Shell.Current.GoToAsync("//map");
                break;

            case "OpenUrl" when !string.IsNullOrWhiteSpace(promo.ActionUrl):
                await UdoWcl.MobileApp.Helpers.SafeUrlLauncher.OpenPromotionUrlAsync(promo.ActionUrl);
                break;
        }
    }

    // ── Commands

    [RelayCommand]
    private async Task RefreshAsync()
    {
        // Keep painted content visible; LoadAsync performs a quiet network refresh
        // and replaces sections in place when fresh data arrives.
        await LoadAsync(forceRefresh: true);
    }

    [RelayCommand]
    private async Task ShowRewardDetailAsync(RewardTypeResult reward)
    {
        if (ShowRewardDetailFunc is not null)
            await ShowRewardDetailFunc(reward, TotalPoints, _memberCategoryId);
    }

    [RelayCommand]
    private Task LogoutAsync() => sessionService.SignOutAsync();

    /// <summary>
    /// Clears all per-member state, including the shared <see cref="RewardCatalogStore"/>.
    /// The view model itself is transient and dies with its page, so this exists for callers
    /// that hold a live instance while the session ends (user logout or a forced 401) and
    /// must not flash the previous member's name/points/rewards.
    /// Must be called on/synchronized with the main thread by the caller.
    /// </summary>
    public void Reset()
    {
        try { _cts?.Cancel(); _cts?.Dispose(); } catch { }
        _cts = new System.Threading.CancellationTokenSource();

        _member = null;
        _memberCategoryId = null;
        _impressedContent.Clear();

        MemberName = AppResources.Home_WelcomeGeneric;
        TotalPoints = 0;
        IsBusy = false;
        IsRefreshing = false;
        IsQuietRefreshing = false;
        IsContentLoading = false;
        ShowActiveRewardsSkeleton = false;
        ShowPromotionsSkeleton = false;
        ShowActivitySkeleton = false;
        ErrorMessage = null;
        ForEveryoneLoadFailed = false;
        CategoryRewardsLoadFailed = false;
        MemberTierName = null;
        catalogStore.Clear();
        RewardGroups.Clear();
        _everyoneGroup.Clear();
        ForEveryoneRewards.Clear();
        OnPropertyChanged(nameof(HasForEveryoneRewards));
        CategorySections.Clear();
        ActiveRewards.Clear();
        Promotions.Clear();
        RecentActivity.Clear();
        NextRewardName = null;
        PointsToNextReward = 0;
        NextRewardProgress = 0;
        OnPropertyChanged(nameof(HasActiveRewards));
        OnPropertyChanged(nameof(HasPromotions));
        OnPropertyChanged(nameof(HasRecentActivity));
        OnPropertyChanged(nameof(HasNextReward));
    }
}
