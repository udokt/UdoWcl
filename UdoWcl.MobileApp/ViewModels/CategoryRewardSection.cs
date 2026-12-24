using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using UdoWcl.MobileApp.Services;

namespace UdoWcl.MobileApp.ViewModels;

/// <summary>
/// One titled block of reward cards ("For everyone" or a member category/tier).
/// <para>
/// Derives from <see cref="ObservableCollection{T}"/> because MAUI's grouped
/// <c>CollectionView</c> requires the group object itself to be the item collection.
/// <see cref="Rewards"/> returns <c>this</c> so existing call sites keep working.
/// </para>
/// </summary>
public class CategoryRewardSection : ObservableCollection<RewardTypeResult>
{
    public int    CategoryId   { get; init; }
    public string CategoryName { get; init; } = "";

    private bool _isMemberEligible;

    /// <summary>True when the signed-in member's CategoryId matches this section.</summary>
    public bool IsMemberEligible
    {
        get => _isMemberEligible;
        set
        {
            if (_isMemberEligible == value) return;
            _isMemberEligible = value;
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(IsMemberEligible)));
        }
    }

    /// <summary>The group's items. Same instance as the section itself.</summary>
    public ObservableCollection<RewardTypeResult> Rewards => this;

    public bool HasRewards => Count > 0;

    protected override void OnCollectionChanged(NotifyCollectionChangedEventArgs e)
    {
        base.OnCollectionChanged(e);
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(HasRewards)));
    }
}
