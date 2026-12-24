using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using UdoWcl.MobileApp.Helpers;
using UdoWcl.MobileApp.Services;

namespace UdoWcl.MobileApp.ViewModels;

public partial class TransactionsViewModel(
    UdoWclMobileApiClient api,
    TokenService tokenService) : ObservableObject
{
    private const int PageSize = 20;
    private System.Threading.CancellationTokenSource _cts = new();

    public void CancelLoad()
    {
        try
        {
            _cts?.Cancel();
            _cts?.Dispose();
        }
        catch { }
        _cts = new System.Threading.CancellationTokenSource();
    }

    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool isRefreshing;
    [ObservableProperty] private bool isLoadingMore;
    [ObservableProperty] private bool hasMore;
    [ObservableProperty] private string? errorMessage;
    [ObservableProperty] private ObservableCollection<TransactionResult> transactions = [];

    /// <summary>Scans AADE had not received yet, shown above the history.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingReceipts))]
    private ObservableCollection<PendingReceiptResult> pendingReceipts = [];

    public bool HasPendingReceipts => PendingReceipts.Count > 0;

    private int _currentPage = 1;
    private int _memberId;
    private int _companyId;

    public async Task LoadAsync()
    {
        // Only show the full-page cold-start spinner when there is nothing to display yet.
        // Pull-to-refresh uses IsRefreshing (native RefreshView spinner) instead.
        var isInitialLoad = Transactions.Count == 0;
        if (isInitialLoad) IsBusy = true;
        ErrorMessage = null;
        _currentPage = 1;
        try
        {
            var ct = _cts.Token;
            var token = await tokenService.GetTokenAsync();
            if (string.IsNullOrEmpty(token)) { ErrorMessage = "Δεν βρέθηκε συνεδρία."; return; }
            // Authorization header is attached by AuthHeaderHandler.

            var member = await tokenService.GetMemberInfoAsync();
            if (member is null) return;

            _memberId  = member.MemberId;
            _companyId = AuthService.CompanyId;

            var pendingTask = LoadPendingAsync(ct);
            var result = await api.GetTransactionsAsync(_companyId, _memberId, _currentPage, PageSize, ct);
            if (result.IsSuccess && result.Data is not null)
            {
                Transactions = new ObservableCollection<TransactionResult>(result.Data.Items);
                HasMore      = result.Data.HasMore;
            }
            else
            {
                ErrorMessage = ApiErrorLocalizer.Localize(result.Error);
            }
            PendingReceipts = new ObservableCollection<PendingReceiptResult>(await pendingTask);
        }
        catch (OperationCanceledException)
        {
            // Navigation cancelled the load — not an error.
        }
        finally { IsBusy = false; }
    }

    // Supplementary section: any failure (including an older API without the endpoint)
    // just hides it rather than surfacing an error over the history.
    private async Task<List<PendingReceiptResult>> LoadPendingAsync(CancellationToken ct)
    {
        try
        {
            var result = await api.GetPendingReceiptsAsync(_companyId, _memberId, ct);
            return result.IsSuccess && result.Data is not null ? result.Data : [];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return [];
        }
    }

    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (IsLoadingMore || !HasMore) return;

        IsLoadingMore = true;
        try
        {
            var ct = _cts.Token;
            _currentPage++;
            var result = await api.GetTransactionsAsync(_companyId, _memberId, _currentPage, PageSize, ct);
            if (result.IsSuccess && result.Data is not null)
            {
                foreach (var item in result.Data.Items)
                    Transactions.Add(item);
                HasMore = result.Data.HasMore;
            }
            else
            {
                _currentPage--; // revert on failure so next attempt retries same page
                ErrorMessage = ApiErrorLocalizer.Localize(result.Error);
            }
        }
        finally { IsLoadingMore = false; }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        IsRefreshing = true;
        try { await LoadAsync(); }
        finally { IsRefreshing = false; }
    }
}
