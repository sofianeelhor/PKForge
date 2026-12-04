using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain.Achievements;

namespace PKForge.App.Views;

/// <summary>
/// Shows the achievements just earned (<see cref="AchievementNotice"/>) as awards over whatever
/// page is in front, one after the other (<see cref="AchievementAwardView"/>). Never modal: an
/// award takes no input, so it never interrupts the pad or a tap.
/// </summary>
internal static class AchievementNotices
{
    private static readonly Queue<AchievementNoticeLine> Waiting = new();
    private static bool _attached, _showing;

    /// <summary>Listens to <paramref name="service"/>'s unlocks for the rest of the run.</summary>
    public static void Attach(AchievementService service)
    {
        if (_attached) return;
        _attached = true;
        service.Unlocked += evaluation =>
        {
            // Raised on the achievements queue: the words are made and the badges' sprites read
            // here, shown on the main thread.
            var lines = AchievementNotice.Lines(evaluation);
            if (lines.Count == 0) return;
            foreach (var line in lines) AchievementsScreen.Sprite(line.Icon);
            MainThread.BeginInvokeOnMainThread(() => _ = ShowAsync(lines));
        };
    }

    /// <summary>Main thread only: one award at a time, the next once it has gone.</summary>
    private static async Task ShowAsync(IReadOnlyList<AchievementNoticeLine> lines)
    {
        foreach (var line in lines) Waiting.Enqueue(line);
        if (_showing) return;
        _showing = true;
        try
        {
            while (Waiting.TryDequeue(out var line))
            {
                // Never over a scene: the evolution's has a fanfare of its own.
                await StageOverlay.WhenEnded;
                // An award is a nicety: whatever goes wrong with one must not stop the next.
                try { if (Host() is { } host) await AchievementAwardView.ShowAsync(host, line, Award(line)); }
                catch (Exception error) { AppLog.Error("achievements", "An award could not be shown", error); }
            }
        }
        finally { _showing = false; }
    }

    private static AchievementAward Award(AchievementNoticeLine line)
    {
        // A single colour scheme shows itself on the tag.
        var scheme = line.Rewards is [{ Kind: RewardKind.Theme } reward]
            ? ColorThemes.All.FirstOrDefault(t => t.RewardKey == reward.Key)
            : null;
        return new AchievementAward(line.Tier, line.Caption, line.Title, AchievementsScreen.Sprite(line.Icon), line.RewardTag,
            scheme, scheme is null ? null : DsChrome.ThemeArt(scheme.BackdropIn(DateTime.Now.Month)));
    }

    /// <summary>The root grid of the page in front.</summary>
    private static Grid? Host()
    {
        var windows = Application.Current?.Windows;
        if (windows is not { Count: > 0 } || windows[0].Page is not { } root) return null;
        var page = root.Navigation.ModalStack.LastOrDefault() ?? (root as NavigationPage)?.CurrentPage ?? root;
        return page is ContentPage { Content: Grid { Width: > 0, Height: > 0 } host } ? host : null;
    }
}
