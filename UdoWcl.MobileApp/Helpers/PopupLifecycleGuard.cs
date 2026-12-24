namespace UdoWcl.MobileApp.Helpers;

/// <summary>
/// CommunityToolkit.Maui popups are pushed by Shell as modal pages, so showing one fires the
/// host page's <c>OnDisappearing</c> and closing it fires <c>OnAppearing</c>. Without this guard
/// the host treats every popup as a real navigation: it tears down (cancels loads, stops timers)
/// and then does a full reload on return, recycling views whose remote images are still
/// downloading (MAUI "PlatformView cannot be null here" in ImageHandler.MapSourceAsync).
/// <para>
/// Usage: route every popup through <see cref="ShowAsync"/>, call <see cref="OnHostDisappearing"/>
/// first in <c>OnDisappearing</c> (skip teardown when true) and <see cref="OnHostAppearing"/>
/// first in <c>OnAppearing</c> (skip the reload when it returns <see cref="ReturnKind.SameSession"/>).
/// </para>
/// MAUI-free on purpose so it can be unit tested.
/// </summary>
public sealed class PopupLifecycleGuard(Func<Task<string?>> getSessionKey)
{
    public enum ReturnKind
    {
        /// <summary>Normal appearance — not returning from a popup.</summary>
        NotFromPopup,
        /// <summary>Returning from a popup and the session is unchanged; skip the reload.</summary>
        SameSession,
        /// <summary>Returning from a popup but the session changed meanwhile (logout/401/re-login); reload.</summary>
        SessionChanged,
    }

    // Set just before a popup is shown; consumed by the very next host Disappearing. Consuming it
    // there (rather than clearing it when the popup task completes) means a navigation triggered
    // by a popup action after it closes (e.g. promo CTA -> //map) is still seen as a real exit.
    private bool _pending;
    private int _generation;

    // The host is currently covered by a popup.
    private bool _covered;
    private string? _sessionKeyAtOpen;

    public async Task ShowAsync(Func<Task> showPopup)
    {
        _sessionKeyAtOpen = await getSessionKey();
        var generation = ++_generation;
        _pending = true;
        try
        {
            await showPopup();
        }
        finally
        {
            // Covers a show that failed before the host disappeared. The generation check stops a
            // completing popup from clearing the flag of a follow-up popup that is already opening.
            if (generation == _generation)
                _pending = false;
        }
    }

    /// <returns><c>true</c> when the host is only being covered by a popup — skip teardown.</returns>
    public bool OnHostDisappearing()
    {
        if (!_pending)
            return false;

        _pending = false;
        _covered = true;
        return true;
    }

    public async Task<ReturnKind> OnHostAppearing()
    {
        if (!_covered)
            return ReturnKind.NotFromPopup;

        _covered = false;
        var current = await getSessionKey();
        return string.Equals(current, _sessionKeyAtOpen, StringComparison.Ordinal)
            ? ReturnKind.SameSession
            : ReturnKind.SessionChanged;
    }
}
