using PKForge.App.Services;
using PKForge.App.Theme;

namespace PKForge.App.Views;

/// <summary>Home's way to the achievements: a button above the shelf, with how many are earned.</summary>
public sealed partial class HomePage
{
    private Border _achievementsButton = null!;
    private Label _achievementsCount = null!;
    // Hung on the button's top edge: achievements earned since the screen was last open.
    private readonly NewsTag _achievementsNews = new()
    {
        HorizontalOptions = LayoutOptions.End, TranslationY = -17, Margin = new Thickness(0, 0, 10, 0),
    };
    private bool _updateWaiting;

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
            Spacing = 10,
            // Half its 64 px art: sharp pixels, and room above and below inside the button.
            Children = { PksmIcons.Icon("achievements", 16, PksmIcons.Ink), Text("Achievements", UiTokens.Ink0), _achievementsCount },
        };
        // No taller than the Filter button: on a 20:9 phone the shelf needs every line.
        // As much room left of the badge as between the badge and the words.
        _achievementsButton.Padding = new Thickness(16, 1, 12, 1);
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => ShowAchievementsAsync().Observe("home", ReportError);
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
            MainThread.BeginInvokeOnMainThread(() =>
            {
                _achievementsCount.Text = text;
                RedrawTouch();
            });
        }
        catch (Exception error) { AppLog.Warn("achievements", $"The count could not be read: {error.Message}"); }
        RefreshNews();
    });

    private void OnNewsChanged() => RefreshNews();

    /// <summary>
    /// The tags on the tiles, read off the UI thread: Bank arrivals, achievements since the
    /// screen was open, the egg Blissey keeps, an update put off at launch.
    /// </summary>
    private void RefreshNews() => _ = Task.Run(() =>
    {
        try
        {
            var arrived = HomeNews.BankCount(() => IPlatformApplication.Current?.Services.GetService<PKForge.Domain.IBankService>());
            var earned = AchievementService.Current is { } service ? HomeNews.AchievementsCount(service.Progress()) : 0;
            var egg = PokeparkDaycareService.EggWaiting;
            MainThread.BeginInvokeOnMainThread(() =>
            {
                _cards[0].ShowNews(_bankNews = HomeNews.Text(arrived));
                _cards[3].ShowNews(_parkNews = egg ? "Egg" : null);
                _cards[5].ShowNews(_settingsNews = _updateWaiting ? "Update" : null);
                _achievementsNews.Text = HomeNews.Text(earned);
                RedrawTouch();
            });
        }
        catch (Exception error) { AppLog.Warn("home", $"The tile tags could not be read: {error.Message}"); }
    });
}
