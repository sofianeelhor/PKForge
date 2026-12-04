using System.Diagnostics;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using PKForge.Domain.Achievements;
using SkiaSharp;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// One award over the page in front (<see cref="AchievementAwardPaint"/>), under its status strip.
/// It takes no input and covers nothing that can be pressed for longer than it takes to read it.
/// Full motion plays the badge's turn; Reduced fades the finished award in and out; Off shows it
/// and takes it away. Its sound (<see cref="GameSound.Achievement"/>) starts with it.
/// </summary>
internal sealed class AchievementAwardView : SKCanvasView
{
    /// <summary>The art pixels across a screen of the handheld's proportions, and where the award starts down it.</summary>
    private const float ScreenWidth = 320f, ScreenHeight = 180f, TopArt = 14f;

    private readonly AchievementAward _award;
    private readonly int _step;
    private int _frame = AchievementAwardPaint.Settled;

    private AchievementAwardView(AchievementAward award, string words, double width, double height)
    {
        _award = award;
        var density = Math.Max(0.5, DeviceDisplay.MainDisplayInfo.Density);
        _step = Math.Max(1, (int)Math.Round(Math.Min(width / ScreenWidth, height / ScreenHeight) * density));
        var art = _step / density;
        HeightRequest = AchievementAwardPaint.ArtHeight * art;
        Margin = new Thickness(0, TopArt * art, 0, 0);
        HorizontalOptions = LayoutOptions.Fill;
        VerticalOptions = LayoutOptions.Start;
        InputTransparent = true;
        ZIndex = 41;
        SemanticProperties.SetDescription(this, words);
        PaintSurface += PaintGuard.Wrap("Achievement award", (_, a) =>
            AchievementAwardPaint.Paint(a.Surface.Canvas, a.Info, _award, _frame, _step, PixelFont.Face));
    }

    /// <summary>Shows <paramref name="line"/> over <paramref name="host"/> and returns once it has gone.</summary>
    public static async Task ShowAsync(Grid host, AchievementNoticeLine line, AchievementAward award)
    {
        var view = new AchievementAwardView(award, line.Text, host.Width, host.Height);
        Grid.SetRowSpan(view, Math.Max(1, host.RowDefinitions.Count));
        Grid.SetColumnSpan(view, Math.Max(1, host.ColumnDefinitions.Count));
        // The award stays as long as its sound, so the next one never cuts it.
        var sound = GameSound.Achievement.PlayAsync();
        var hold = StatusNotice.HoldMs(line.Text, NoticeTone.Achievement);
        Task HoldAsync() => Task.WhenAll(Task.Delay(hold), sound);
        try
        {
            switch (MotionSetting.Level)
            {
                case MotionLevel.Full:
                    view._frame = 0;
                    host.Add(view);
                    await view.PlayAsync(AchievementAwardPaint.Settled, f => f);
                    await HoldAsync();
                    await view.PlayAsync(AchievementAwardPaint.ExitFrames, AchievementAwardPaint.ExitFrame);
                    break;
                case MotionLevel.Reduced:
                    view.Opacity = 0;
                    host.Add(view);
                    await view.FadeToAsync(1, 120, Easing.CubicOut);
                    await HoldAsync();
                    await view.FadeToAsync(0, 200, Easing.CubicIn);
                    break;
                default:
                    host.Add(view);
                    await HoldAsync();
                    break;
            }
        }
        finally { host.Remove(view); }
    }

    /// <summary>Plays <paramref name="frames"/> frames by the clock: a slow device skips frames, it does not play slower.</summary>
    private async Task PlayAsync(int frames, Func<int, int> at)
    {
        var started = Stopwatch.GetTimestamp();
        for (var shown = -1; shown < frames;)
        {
            var now = Math.Min(frames, (int)(Stopwatch.GetElapsedTime(started).TotalSeconds * AchievementAwardPaint.FramesPerSecond) + 1);
            if (now != shown)
            {
                shown = now;
                _frame = at(now);
                InvalidateSurface();
            }
            await Task.Delay(1000 / AchievementAwardPaint.FramesPerSecond / 2);
        }
    }
}
