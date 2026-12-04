using PKForge.App.Services;
using PKForge.App.Theme;

namespace PKForge.App.Views;

/// <summary>Home's way to the achievements: a button above the shelf, with how many are earned.</summary>
public sealed partial class HomePage
{
    private Border _achievementsButton = null!;
    private Label _achievementsCount = null!;

    private Border BuildAchievementsButton()
    {
        Label Text(string text, Color color) => new()
        {
            Text = text, FontFamily = DsChrome.PixelFont, FontSize = UiTokens.TextLabel,
            TextColor = color, VerticalOptions = LayoutOptions.Center,
        };
        _achievementsCount = Text("", UiTokens.InkSoft);
        _achievementsButton = Kit.Tab("Achievements");
        _achievementsButton.Content = new HorizontalStackLayout
        {
            Spacing = 8,
            Children = { PksmIcons.Icon("achievements", 22, PksmIcons.Ink), Text("Achievements", UiTokens.Ink0), _achievementsCount },
        };
        // No taller than the Filter button: on a 20:9 phone the shelf needs every line.
        _achievementsButton.Padding = new Thickness(10, 1, 12, 1);
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => _ = ShowAchievementsAsync();
        _achievementsButton.GestureRecognizers.Add(tap);
        return _achievementsButton;
    }

    private void FocusAchievements(bool on)
    {
        _zone = on ? 2 : 0;
        Kit.SetTab(_achievementsButton, on);
        _achievementsCount.TextColor = on ? UiTokens.Ink0 : UiTokens.InkSoft;
        if (on) AchievementsScreen.Prewarm(); // the page opens on its stamps
    }

    private bool _achievementsOpen;

    private async Task ShowAchievementsAsync()
    {
        if (_achievementsOpen) return;
        _achievementsOpen = true;
        try { await AchievementsScreen.ShowAsync(_hostGrid); }
        finally { _achievementsOpen = false; }
    }

    /// <summary>Reads the book off the UI thread: Home's first frame never waits for it.</summary>
    private void CountAchievements() => _ = Task.Run(() =>
    {
        try
        {
            var text = AchievementsScreen.Count();
            MainThread.BeginInvokeOnMainThread(() => _achievementsCount.Text = text);
        }
        catch (Exception error) { AppLog.Warn("achievements", $"The count could not be read: {error.Message}"); }
    });
}
