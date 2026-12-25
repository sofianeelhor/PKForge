using PKForge.App.Services;
using PKForge.Chrome;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

internal sealed partial class PlayStyleScreen
{
    internal const string Question = "How do you play?";

    private readonly ChipLayer _page = new();
    private volatile bool _arrived;
    private PlayStylePage.Places? _at;
    private PlayStylePage? _show;

    internal static string NameOf(PlayStyle half) => half == PlayStyle.Handheld ? "Handheld" : "Phone or tablet";

    /// <summary>The half under a touch; the question itself is neither.</summary>
    private PlayStyle? HalfAt(SKPoint device)
    {
        if (_at is not { } at) return null;
        var p = at.Page.ToArt(device);
        if (p.Y < 44 && p.X > at.QuestionX - 12 && p.X < at.QuestionX + at.Question + 44) return null;
        return p.X < at.Cut(p.Y) ? PlayStyle.Handheld : PlayStyle.Touch;
    }

    private void Arrived()
    {
        _arrived = true;
        MainThread.BeginInvokeOnMainThread(() => { if (!_closed) _canvas.InvalidateSurface(); });
    }

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs args)
    {
        var (c, info) = (args.Surface.Canvas, args.Info);
        c.Clear(DialTone.Current.Page);
        if (_closed) return;
        if (_arrived)
        {
            _arrived = false;
            _page.Drop();
        }
        var page = new ChipPage(info);
        var at = _at = new PlayStylePage.Places(page);
        _page.Draw(c, info, page, new SKRectI(0, 0, info.Width, info.Height), BoxBackground.Style, a => PaintHalves(a, at));

        // The half under the finger answers at once.
        var lit = _finger.Pressed is { } finger && HalfAt(finger) is { } half ? half : _lit;
        c.Save();
        page.Enter(c);
        var art = new ChipArt(c, page);
        Choice(art, at, PlayStyle.Handheld, "With buttons", lit);
        Choice(art, at, PlayStyle.Touch, "With touch", lit);
        c.Restore();
    }

    private static void Choice(ChipArt a, PlayStylePage.Places at, PlayStyle half, string with, PlayStyle lit)
    {
        var t = DialTone.Current;
        var on = half == lit;
        var (middle, width) = at.Plate(half);
        var left = ChipArt.Round(middle - width / 2);
        a.Plate(DialArt.Lean(left, left + width, 150, 220, -14, 0), on ? DialPlate.Gloss : DialPlate.Cold, shadow: true);
        a.Say(NameOf(half), middle - 6, 176, t.Ink, SKTextAlign.Center, 24);
        a.Say(with, middle - 8, 201, on ? t.Ink : t.ColdInk, SKTextAlign.Center);
    }

    private void PaintHalves(ChipArt a, PlayStylePage.Places at)
    {
        var t = DialTone.Current;
        var c = a.Canvas;
        SaveDial.Ground(a, at.Page);
        var show = _show ??= new(_sprites, Arrived);
        show.Handheld(a, at);
        Veil(a, at);
        PlayStylePage.Keys(a, at);

        c.Save();
        using (var right = new SKPath())
        {
            right.MoveTo(at.Cut(at.Top), at.Top);
            right.LineTo(at.Page.Width + 1, at.Top);
            right.LineTo(at.Page.Width + 1, at.Bottom);
            right.LineTo(at.Cut(at.Bottom), at.Bottom);
            right.Close();
            c.ClipPathPx(right);
        }
        SaveDial.Ground(a, at.Page);
        show.Touched(a, at);
        Veil(a, at);
        PlayStylePage.Actions(a, at);
        c.Restore();

        void Line(float from, float to, SKColor color) =>
            a.Poly(color, new(at.Cut(at.Top) + from, at.Top), new(at.Cut(at.Top) + to, at.Top), new(at.Cut(at.Bottom) + to, at.Bottom), new(at.Cut(at.Bottom) + from, at.Bottom));
        Line(-4, 4, t.Light ? t.Dark : t.Shade);
        Line(-1, 1, t.Rim);

        a.Plate([new(at.QuestionX, 8), new(at.QuestionX + at.Question + 40, 8), new(at.QuestionX + at.Question + 32, 40), new(at.QuestionX - 8, 40)], DialPlate.Gloss with { Width = 2 }, shadow: true);
        a.Say(Question, at.QuestionX + 18, 24, t.Ink, size: 24);
    }

    /// <summary>What a half shows steps back behind its plate.</summary>
    private static void Veil(ChipArt a, PlayStylePage.Places at)
    {
        var t = DialTone.Current;
        var night = ReferenceEquals(ColorTheme.Current, ColorThemes.Default) ? new SKColor(10, 18, 44) : PksmPaint.Mix(t.Page, t.Light ? SKColors.White : SKColors.Black, 0.45f);
        a.Rect(0, at.Top, at.Page.Width + 1, at.Bottom, night.WithAlpha(158));
    }
}
