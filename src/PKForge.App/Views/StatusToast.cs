using PKForge.App.Theme;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>
/// A short notice for a screen that has no readout: a line or two in a small flat plate, dropped
/// into the status strip at the top of the screen. That band only holds the screen's name and
/// the battery, so the notice never covers the cursor, the grid, a menu's rows or the footer
/// hints, and the eye finds it where a handheld puts its system messages. Green for a write that
/// happened, red for a refusal (which stays longer), the house blue for the rest. A newer notice
/// replaces the one on screen in place: a burst never stacks. It never takes input.
/// </summary>
internal sealed class StatusToast : Border
{
    private readonly Label _text;
    private readonly BoxView _lamp;
    private int _showing;
    private readonly (LayoutOptions Across, LayoutOptions Down, Thickness Margin) _place;
    private readonly bool _foot;
    private bool _high;

    /// <param name="top">Where the plate sits from the top of its host, in dp: by default just
    /// under the 28 dp title bar, inside the status strip.</param>
    /// <param name="foot">On the page's key bar, at its left, instead of over the title: nothing on the page is covered.</param>
    public StatusToast(double top = 31, bool foot = false)
    {
        _lamp = new BoxView { WidthRequest = 8, HeightRequest = 8, CornerRadius = 1, VerticalOptions = LayoutOptions.Center };
        _text = new Label
        {
            FontFamily = DsChrome.PixelFont,
            FontSize = UiTokens.TextBody,
            TextColor = EditorPaint.ChipInk.ToMauiColor(),
            // A refusal says what happened and what to do: three lines hold the longest one.
            MaxLines = 3,
            LineBreakMode = LineBreakMode.TailTruncation,
            VerticalTextAlignment = TextAlignment.Center,
        };
        var row = new Grid
        {
            ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)],
            ColumnSpacing = 8,
            Children = { _lamp, _text },
        };
        Grid.SetColumn(_text, 1);

        Content = row;
        Padding = new Thickness(10, 3, 12, 3);
        StrokeThickness = 1.5;
        StrokeShape = new PixelRoundRectangle { CornerRadius = 3 };
        BackgroundColor = EditorPaint.ChipBottom.ToMauiColor();
        HorizontalOptions = foot ? LayoutOptions.Start : LayoutOptions.Center;
        VerticalOptions = foot ? LayoutOptions.End : LayoutOptions.Start;
        Margin = foot ? new Thickness(6, 0, 16, 4) : new Thickness(16, top, 16, 0);
        // On the key bar it stops before the keys.
        MaximumWidthRequest = foot ? 400 : 480;
        _foot = foot;
        _place = (HorizontalOptions, VerticalOptions, Margin);
        InputTransparent = true;
        ZIndex = 40;
        Opacity = 0;
        IsVisible = false;
    }

    /// <summary>Shows <paramref name="status"/> unless its tone is quiet; a newer notice replaces the one on screen.</summary>
    public void Show(string? status) => Show(status, StatusNotice.ToneOf(status));

    /// <summary>Shows <paramref name="status"/> in a tone the caller already knows (a write it reported).</summary>
    public void Show(string? status, NoticeTone tone)
    {
        if (tone == NoticeTone.Quiet) return;
        if (tone == NoticeTone.Problem) Services.MenuSounds.Play(Services.MenuSound.Error);
        var text = Kit.Tidy(status);
        var accent = tone switch
        {
            NoticeTone.Success => UiTokens.Green,
            NoticeTone.Problem => UiTokens.Bad,
            _ => EditorPaint.Cyan.ToMauiColor(),
        };
        _text.Text = text;
        _lamp.Color = accent;
        Stroke = accent;
        // One at the foot is placed by its page.
        if (!_foot && _high != Services.TouchMode.On)
        {
            // On a page made for the fingers it crosses the title, over nothing that is touched often.
            _high = Services.TouchMode.On;
            (HorizontalOptions, VerticalOptions, Margin) = _high ? (LayoutOptions.Center, LayoutOptions.Start, new Thickness(60, 6, 16, 0)) : _place;
        }
        if (Parent is Grid host) RaiseIn(host);
        _ = RunAsync(++_showing, StatusNotice.HoldMs(text, tone));
    }

    /// <summary>
    /// Puts the host's toast (and an award on screen) back on top of every overlay. ZIndex alone does not hold on Android
    /// once a menu is attached after the toast, so the toast is moved to the end of the host's children.
    /// </summary>
    public static void RaiseIn(Grid host)
    {
        var toasts = host.Children.Where(child => child is StatusToast or AchievementAwardView).ToList();
        if (host.Children.TakeLast(toasts.Count).SequenceEqual(toasts)) return;
        foreach (var toast in toasts)
        {
            host.Children.Remove(toast);
            host.Children.Add(toast);
        }
    }

    /// <summary>Takes the notice on screen away at once: something else says it now.</summary>
    public void Dismiss()
    {
        _showing++;
        this.CancelAnimations();
        Opacity = 0;
        IsVisible = false;
    }

    private async Task RunAsync(int turn, int holdMs)
    {
        this.CancelAnimations();
        // Full: it drops in as it fades in. Reduced: it only fades. Off: it is simply there, then gone.
        // A notice that replaces one still on screen swaps its words in place, without a second entrance.
        var motion = Services.MotionSetting.Level;
        if (!IsVisible || Opacity < 0.5)
        {
            IsVisible = true;
            TranslationY = motion == Services.MotionLevel.Full ? -8 : 0;
            if (motion == Services.MotionLevel.Off) Opacity = 1;
            else await Task.WhenAll(this.FadeToAsync(1, 120, Easing.CubicOut), this.TranslateToAsync(0, 0, 120, Easing.CubicOut));
        }
        else
        {
            Opacity = 1;
            TranslationY = 0;
        }
        await Task.Delay(holdMs);
        if (turn != _showing) return;
        if (motion == Services.MotionLevel.Off) Opacity = 0;
        else await this.FadeToAsync(0, 200, Easing.CubicIn);
        if (turn == _showing) IsVisible = false;
    }
}
