using UdoWcl.MobileApp.Helpers;
using static UdoWcl.MobileApp.Helpers.PopupLifecycleGuard;

namespace UdoWcl.Tests;

public class MobilePopupLifecycleGuardTests
{
    private string? _token = "token-A";

    private PopupLifecycleGuard CreateSut() => new(() => Task.FromResult(_token));

    /// <summary>Simulates Shell: showing a popup fires Disappearing on the host; closing fires Appearing.</summary>
    private static Func<Task> ShellPopup(PopupLifecycleGuard guard, List<bool> disappearResults, List<ReturnKind> appearResults, Func<Task>? whileOpen = null) =>
        async () =>
        {
            disappearResults.Add(guard.OnHostDisappearing());
            if (whileOpen is not null) await whileOpen();
            appearResults.Add(await guard.OnHostAppearing());
        };

    [Fact]
    public async Task Popup_open_and_close_is_not_a_navigation()
    {
        var guard = CreateSut();
        var disappeared = new List<bool>();
        var appeared = new List<ReturnKind>();

        await guard.ShowAsync(ShellPopup(guard, disappeared, appeared));

        Assert.Equal([true], disappeared);
        Assert.Equal([ReturnKind.SameSession], appeared);
    }

    [Fact]
    public async Task Session_change_while_popup_open_forces_reload()
    {
        var guard = CreateSut();
        var disappeared = new List<bool>();
        var appeared = new List<ReturnKind>();

        // e.g. 401 -> //login -> re-login while the popup was on screen
        await guard.ShowAsync(ShellPopup(guard, disappeared, appeared, () => { _token = "token-B"; return Task.CompletedTask; }));

        Assert.Equal([ReturnKind.SessionChanged], appeared);
    }

    [Fact]
    public async Task Navigation_after_popup_closes_is_a_real_exit()
    {
        var guard = CreateSut();
        var disappeared = new List<bool>();
        var appeared = new List<ReturnKind>();

        // Promo CTA: popup closes, host reappears, then the action navigates to //map
        // before the ShowAsync continuation has run.
        await guard.ShowAsync(async () =>
        {
            await ShellPopup(guard, disappeared, appeared)();
            Assert.False(guard.OnHostDisappearing());
        });

        Assert.Equal(ReturnKind.NotFromPopup, await guard.OnHostAppearing());
    }

    [Fact]
    public async Task Normal_navigation_is_unaffected()
    {
        var guard = CreateSut();

        Assert.False(guard.OnHostDisappearing());
        Assert.Equal(ReturnKind.NotFromPopup, await guard.OnHostAppearing());
    }

    [Fact]
    public async Task Failed_show_does_not_leave_the_guard_armed()
    {
        var guard = CreateSut();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            guard.ShowAsync(() => throw new InvalidOperationException()));

        Assert.False(guard.OnHostDisappearing());
    }

    [Fact]
    public async Task Completing_popup_does_not_disarm_a_follow_up_popup()
    {
        var guard = CreateSut();
        var followUpOpened = new TaskCompletionSource();
        var releaseFollowUp = new TaskCompletionSource();
        Task? followUp = null;

        // Reward popup closes and its callback immediately opens an alert popup, which arms the
        // guard before the first ShowAsync's finally runs.
        await guard.ShowAsync(async () =>
        {
            guard.OnHostDisappearing();
            await guard.OnHostAppearing();
            followUp = guard.ShowAsync(async () =>
            {
                followUpOpened.SetResult();
                await releaseFollowUp.Task;
            });
            await followUpOpened.Task;
        });

        Assert.True(guard.OnHostDisappearing());
        releaseFollowUp.SetResult();
        await followUp!;
    }
}
