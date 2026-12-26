using PKForge.App.Services;
using PKForge.App.Theme;
using PKForge.App.ViewModels;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>
/// Home in pieces, for the setup that puts it together behind its voice: the ground, what stands along the
/// top, each game. Painted in the color scheme and the look of the moment, so both change at once
/// while the player looks through them; the real page waits underneath and takes over at the end.
/// </summary>
public sealed partial class HomePage
{
    private Grid _shelfArea = null!, _headerRow = null!, _placesRow = null!;
    private TouchBoard? _stage;
    private bool _placesHeld;
    // Where the pad's page stood when it was last laid out: a Home that takes another's place has the same places.
    private static (SKRect Shelf, SKRect Header, SKRect[] Cards, SKRect[] Tops, SKSizeI Size) _measured;

    /// <summary>The page's own windows open over this.</summary>
    internal Grid SetupHost => _hostGrid;
    internal SavePickerViewModel Shelf => _viewModel;

    /// <summary>The places along the foot are not shown yet: the setup brings them.</summary>
    internal void HoldPlaces(bool held)
    {
        _placesHeld = held;
        _placesRow.Opacity = held ? 0 : 1;
        RedrawTouch();
    }

    /// <summary>The setup is over: what waited behind it comes now.</summary>
    internal void SetupOver()
    {
        _updateCheckQueued = true;
        _crashOffer = OfferCrashOnceAsync();
        Dispatcher.Dispatch(async () =>
        {
            // Nobody awaits this: an escaping exception would close the app.
            try
            {
                await _crashOffer;
                await CheckForUpdateAsync(automatic: true);
            }
            catch (Exception error) when (error is not OutOfMemoryException) { AppLog.Error("update", "The update could not be offered", error); }
        });
    }

    private Task OfferCrashOnceAsync()
    {
        if (_crashOffered) return Task.CompletedTask;
        _crashOffered = true;
        return OfferCrashReportAsync();
    }

    /// <summary>The cursor comes down on the first game.</summary>
    internal void LandOnShelf()
    {
        if (_viewModel.Groups.Count > 0) MoveShelf(0);
    }

    private static float Density => (float)Math.Max(1, DeviceDisplay.MainDisplayInfo.Density);

    /// <summary>Reads where the pad's page stands, from the views themselves. True when it is not where it was.</summary>
    internal bool MeasureStage(SKImageInfo info, SKPointI origin)
    {
        if (TouchMode.On)
        {
            // Covers first asked for by the setup told only the setup that they came: the shelf is painted with them.
            _artChanges++;
            RedrawTouch();
            return false;
        }
        SKRect Of(IView view)
        {
            if (view.Handler?.PlatformView is not Android.Views.View { Width: > 0, IsAttachedToWindow: true } platform) return SKRect.Empty;
            var at = new int[2];
            platform.GetLocationInWindow(at);
            return SKRect.Create(at[0] - origin.X, at[1] - origin.Y, platform.Width, platform.Height);
        }
        var (area, header, cards) = (Of(_shelfArea), Of(_headerRow), _cards.Select(Of).ToArray());
        if (area.IsEmpty || header.IsEmpty || cards.Any(card => card.IsEmpty)) return false;
        var was = _measured;
        _measured = (area, header, cards, [Of(_achievementsButton), .. _headerRow.Children.Skip(3).Select(Of)], new(info.Width, info.Height));
        return was.Size != _measured.Size || was.Shelf != area || was.Header != header || !was.Tops.SequenceEqual(_measured.Tops);
    }

    /// <summary>The page's measures, or those a screen of this size has before anything was laid out.</summary>
    private static (SKRect Shelf, SKRect Header, SKRect[] Cards, SKRect[] Tops) StageOf(SKImageInfo info)
    {
        if (_measured.Size == new SKSizeI(info.Width, info.Height)) return (_measured.Shelf, _measured.Header, _measured.Cards, _measured.Tops);
        var (d, w, h) = (Density, (float)info.Width, (float)info.Height);
        var foot = h - 137 * d;
        var step = (w - 28 * d + 10 * d) / 6;
        var cards = Enumerable.Range(0, 6).Select(i => SKRect.Create(14 * d + i * step, foot - 1 * d, step - 10 * d, 87 * d)).ToArray();
        return (new(0, 63 * d, w, foot - 11 * d), SKRect.Create(14 * d, 63 * d, w - 28 * d, 29 * d), cards, []);
    }

    // ── The ground ──

    /// <summary>How the pad's ground goes on beside a phone's camera; said at each picture, the ground itself is kept.</summary>
    internal static void StageEdge()
    {
        if (TouchMode.On) return;
        // The grid's lines: three pixels thick, thirty-two apart, the first in the middle of the page's side.
        ScreenEdge.Outline(3);
        ScreenEdge.Grid(3, -1 / 3f, 32 / 3f, Pksm.Housing, Pksm.HousingLine.WithAlpha(0xD0));
    }

    internal void StageGround(SKCanvas c, SKImageInfo info)
    {
        if (TouchMode.On)
        {
            OnStage(c, info, a => a.Ground());
            return;
        }
        var body = new SKRect(0, 53.5f * Density, info.Width, info.Height);
        PksmPaint.LogoGrid(c, new SKRect(0, 0, info.Width, info.Height));
        if (DsChrome.ThemeArt(ColorTheme.Current.BackdropIn(DateTime.Now.Month)) is { } art)
            // The page's own body ends where its key bar begins.
            PksmPaint.Backdrop(c, body with { Bottom = info.Height - 41 * Density }, art, ColorTheme.Current.Sky);
        else PaintGridFrom(c, body);
    }

    // The page's grid counts from its body's corner.
    private static void PaintGridFrom(SKCanvas c, SKRect body)
    {
        c.Save();
        c.Translate(0, MathF.Round(body.Top));
        PksmPaint.LogoGrid(c, new SKRect(0, -MathF.Ceiling(body.Top / 32) * 32, body.Width, body.Height));
        c.Restore();
    }

    private void OnStage(SKCanvas c, SKImageInfo info, Action<TouchArt> paint) =>
        (_stage ??= new TouchBoard(null, () => StageChanged?.Invoke())).Paint(c, info, paint);

    /// <summary>A picture one of the pieces waited for came in, from whichever thread.</summary>
    internal Action? StageChanged { get; set; }

    internal void FreeStage()
    {
        StageChanged = null;
        _stage?.Free();
        _stage = null;
    }

    // ── Along the top ──

    /// <summary>How far down what stands along the top goes, in screen pixels.</summary>
    internal static float StageTopHeight(SKImageInfo info) => TouchMode.On ? 56 * ChipPage.Touch(info).Unit : StageOf(info).Header.Bottom + 6 * Density;

    internal void StageTop(SKCanvas c, SKImageInfo info)
    {
        if (TouchMode.On)
        {
            OnStage(c, info, PaintTop);
            return;
        }
        var d = Density;
        var w = info.Width / d;
        c.Save();
        c.Scale(d);
        // The caption, and the strip with the time under it.
        Fill(new(0, 0, w, 28), UiTokens.MaroonDeep);
        Fill(new(14, 26, w - 14, 28), UiTokens.ShellEdge);
        Word(c, "PKForge", w / 2, 14.5f, 16, UiTokens.OnVoidBright, SKTextAlign.Center);
        Fill(new(0, 28, w, 53.5f), UiTokens.Paper);
        Word(c, "PKForge", 12, 41, 14, UiTokens.Ink0);
        Word(c, StatusClock.Format(DateTime.Now), w - 12 - 26 - 12, 41, (float)UiTokens.TextBody, UiTokens.Ink0, SKTextAlign.Right);
        c.Translate(w - 38, 34.5f);
        BatteryGauge.PaintNow(c);
        c.Translate(38 - w, -34.5f);

        var at = StageOf(info);
        var y = at.Header.MidY / d;
        var x = at.Header.Left / d;
        Word(c, "Games", x, y, (float)UiTokens.TextTitle, UiTokens.Ink0);
        Word(c, _viewModel.Groups.Count == 0 ? "" : $"{_viewModel.Groups.Count}", x + SummaryInk.Width("Games", (float)UiTokens.TextTitle) + 12, y, (float)UiTokens.TextTitle, UiTokens.InkSoft);
        if (at.Tops.Length == 5)
        {
            var label = (float)UiTokens.TextLabel;
            var plate = Tab(at.Tops[0]);
            if (ChipArt.IconImage("achievements") is { } badge)
            {
                using var ink = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(UiTokens.Ink0.ToSKColor(), SKBlendMode.SrcIn) };
                c.DrawImage(badge, SKRect.Create(plate.Left + 17, plate.MidY - 8, 16, 16), ChipArt.Nearest, ink);
            }
            Word(c, "Achievements", plate.Left + 42, plate.MidY, label, UiTokens.Ink0);
            Word(c, _achievementsCount.Text ?? "", plate.Right - 13, plate.MidY, label, UiTokens.InkSoft, SKTextAlign.Right);
            Key("-", at.Tops[1]);
            Word(c, $"Filter · {_viewModel.Filter.Caption}", Tab(at.Tops[2]).MidX, y, label, UiTokens.Ink0, SKTextAlign.Center);
            Key("R", at.Tops[3]);
            Word(c, "Restore points", Tab(at.Tops[4]).MidX, y, label, UiTokens.Ink0, SKTextAlign.Center);
        }
        c.Restore();

        SKRect Dp(SKRect r) => new(r.Left / d, r.Top / d, r.Right / d, r.Bottom / d);
        void Fill(SKRect r, Color color)
        {
            using var paint = new SKPaint { Color = color.ToSKColor() };
            c.DrawRect(r, paint);
        }
        void Key(string glyph, SKRect r)
        {
            r = Dp(r);
            Kit.PaintKey(c, glyph, SKRect.Create(r.MidX - 11, r.MidY - 11, 22, 22));
        }
        // A resting tab, slanted as Kit's are.
        SKRect Tab(SKRect r)
        {
            r = SKRect.Inflate(Dp(r), -1, -1);
            var slant = MathF.Min(r.Height * 0.25f, r.Width / 5);
            using var path = DialArt.Path([new(r.Left + slant, r.Top), new(r.Right, r.Top), new(r.Right - slant, r.Bottom), new(r.Left, r.Bottom)]);
            var (top, bottom, rim) = Kit.RestingTab;
            using var fill = new SKPaint { IsAntialias = true, Shader = PixelArt.LinearGradient(new(0, r.Top), new(0, r.Bottom), [top, bottom], SKShaderTileMode.Clamp) };
            c.DrawPathPx(path, fill);
            fill.Shader.Dispose();
            using var line = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f, Color = rim };
            c.DrawPathPx(path, line);
            return r;
        }
    }

    /// <summary>A line of the page's font, centred on a height.</summary>
    private static void Word(SKCanvas c, string text, float x, float y, float size, Color color, SKTextAlign align = SKTextAlign.Left)
    {
        if (align != SKTextAlign.Left)
        {
            var wide = SummaryInk.Width(text, size);
            x -= align == SKTextAlign.Center ? wide / 2 : wide;
        }
        SummaryInk.Draw(c, text, x, y + size * 0.34f, size, color.ToSKColor());
    }

    // ── A game ──

    /// <summary>Where the game at a place of the shelf stands, in screen pixels.</summary>
    internal SKRect StageTile(int index, int count, SKImageInfo info)
    {
        if (TouchMode.On)
        {
            var (page, tall) = (new TouchPage(info), 0f);
            var more = page.Height - TouchPage.Tall;
            tall = 102 + more * .25f;
            var (wide, bottom) = (124 + more * .3f, page.Height - 8 - tall - 10);
            var step = wide + 19;
            var room = page.Width - 28 + 19;
            var x = 14 + MathF.Max(0, (room - count * step) / 2) + index * step;
            var u = page.Unit;
            return new(x * u, 54 * u, (x + wide) * u, bottom * u);
        }
        var d = Density;
        var area = StageOf(info).Shelf;
        var top = StageOf(info).Header.Bottom + 6 * d;
        const float Wide = (float)(TileInnerWidth + 2 * TilePadding);
        var high = MathF.Min((float)CartridgeTileHeight * d, area.Bottom - top);
        var shelf = area.Width / d - 28;
        var row = count * (Wide + 12) - 12;
        var left = (14 + MathF.Max(0, MathF.Floor((shelf - row) / 2)) + index * (Wide + 12)) * d + area.Left;
        return SKRect.Create(left, top + (area.Bottom - top - high) / 2, Wide * d, high);
    }

    /// <summary>A game's plate and cartridge. Its cover comes when it is read: <see cref="StageChanged"/> says so.</summary>
    internal void StageGame(SKCanvas c, SKImageInfo info, SaveCard card, SKRect at)
    {
        if (TouchMode.On)
        {
            OnStage(c, info, a =>
            {
                var u = a.P.Unit;
                PaintGame(a, card, false, at.Left / u, at.Top / u, at.Bottom / u, at.Width / u);
            });
            // The page reads its covers itself: this one is only asked for to know when they are here.
            _ = StageCover(card.Save, out _);
            return;
        }
        var cover = StageCover(card.Save, out var none);
        var d = Density;
        c.Save();
        c.Translate(at.Left, at.Top);
        c.Scale(d);
        var (w, h) = (at.Width / d, at.Height / d);
        var shortBy = MathF.Max(0, (float)CartridgeTileHeight - h);
        var plate = new SKRect(1, 1, w - 1, h - 1);
        var (wellTop, well, rim) = Kit.PanelColors;
        using (var fill = new SKPaint { IsAntialias = true, Shader = PixelArt.LinearGradient(new(0, 0), new(0, h), [wellTop, well, well], [0, .12f, 1], SKShaderTileMode.Clamp) })
        {
            using var dark = new SKPaint { IsAntialias = true, Color = SKColors.Black.WithAlpha(ColorTheme.Current.Light ? (byte)0x28 : (byte)0x60) };
            var under = plate;
            under.Offset(1.5f, 2);
            c.DrawRoundRectPx(under, 12, 12, dark);
            c.DrawRoundRectPx(plate, 12, 12, fill);
            fill.Shader.Dispose();
        }
        using (var line = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2, Color = rim }) c.DrawRoundRectPx(plate, 12, 12, line);

        var carts = shortBy <= 0 ? 84 : MathF.Max(40, 84 - MathF.Max(0, shortBy - 18));
        var (middle, top) = (w / 2, 14f);
        var plastic = SaveColors.For(card.ColorKey, card.Generation);
        var (body, edge, strip) = (plastic.ToSKColor(), plastic.AddLuminosity(-0.15f).ToSKColor(), UiTokens.MaroonDeep.ToSKColor());
        if (card.HasManySaves) Cart(-9, -13, 0);
        if (card.HasSeveralSaves) Cart(8, 13, -1);
        Cart(0, 0, 0);
        var label = new SKRect(middle - 38 + 8.5f, top + 15.5f, middle + 38 - 8.5f, top + carts - 8.5f);
        using (var paper = new SKPaint { IsAntialias = true, Color = UiTokens.ShellPress.ToSKColor() }) c.DrawRoundRectPx(label, 4, 4, paper);
        using (var line = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1, Color = UiTokens.Outline.ToSKColor() }) c.DrawRoundRectPx(label, 4, 4, line);
        if (cover is not null)
        {
            var room = SKRect.Inflate(label, -3.5f, -3.5f);
            var k = MathF.Min(room.Width / cover.Width, room.Height / cover.Height);
            c.DrawImage(cover, SKRect.Create(room.MidX - cover.Width * k / 2, room.MidY - cover.Height * k / 2, cover.Width * k, cover.Height * k), ChipArt.Soft);
        }
        else if (none) Word(c, HowToGetPaint.Roman(card.Generation), label.MidX, label.MidY, 24, UiTokens.Ink0, SKTextAlign.Center);
        var line1 = top + carts + 11.5f;
        Word(c, SummaryInk.Fit(card.ShelfTitle, (float)UiTokens.TextLabel, 122), middle, line1, (float)UiTokens.TextLabel, UiTokens.Ink0, SKTextAlign.Center);
        Word(c, SummaryInk.Fit(card.TrainerLine, (float)UiTokens.TextSmall, 122), middle, line1 + 19, (float)UiTokens.TextSmall, UiTokens.Ink1, SKTextAlign.Center);
        if (shortBy <= 0) Word(c, SummaryInk.Fit(card.DetailLine, 12, 122), middle, line1 + 37, 12, UiTokens.InkSoft, SKTextAlign.Center);
        if (card.HasSeveralSaves)
        {
            var wide = MathF.Max(28, SummaryInk.Width(card.CountBadge, (float)UiTokens.TextSmall) + 10);
            var badge = SKRect.Create(middle + 64 - wide, top + carts - 24, wide, 21);
            using var fill = new SKPaint { IsAntialias = true, Color = strip };
            c.DrawRoundRectPx(badge, 3, 3, fill);
            Word(c, card.CountBadge, badge.MidX, badge.MidY, (float)UiTokens.TextSmall, UiTokens.OnVoid, SKTextAlign.Center);
        }
        c.Restore();

        void Cart(float degrees, float aside, float down)
        {
            c.Save();
            c.Translate(aside, down);
            c.RotateDegrees(degrees, middle, top + carts / 2);
            var shell = new SKRect(middle - 37.25f, top + .75f, middle + 37.25f, top + carts - .75f);
            using var fill = new SKPaint { IsAntialias = true, Color = body };
            c.DrawRoundRectPx(shell, 7, 7, fill);
            c.Save();
            c.ClipRect(new SKRect(shell.Left, shell.Top, shell.Right, shell.Top + 9));
            fill.Color = strip;
            c.DrawRoundRectPx(shell, 7, 7, fill);
            c.Restore();
            using var line = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f, Color = edge };
            c.DrawRoundRectPx(shell, 7, 7, line);
            c.Restore();
        }
    }

    private static readonly Dictionary<string, (SKImage? Image, bool Known)> _stageCovers = new(StringComparer.Ordinal);

    private SKImage? StageCover(DetectedSave save, out bool none)
    {
        if (!_stageCovers.TryGetValue(save.DocumentId, out var known))
        {
            _stageCovers[save.DocumentId] = known = (null, false);
            _ = ReadAsync();
        }
        none = known is { Known: true, Image: null };
        return known.Image;

        async Task ReadAsync()
        {
            SKImage? image = null;
            try { image = await GameIcons.OfAsync(save); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { AppLog.Warn("art", $"A cover could not be read: {error.Message}"); }
            _stageCovers[save.DocumentId] = (image, true);
            StageChanged?.Invoke();
        }
    }

    // ── The places ──

    /// <summary>The places along the foot, each by its four corners from the top left round, in screen pixels.</summary>
    internal static SKPoint[][] StagePlaces(SKImageInfo info)
    {
        if (!TouchMode.On)
            return [.. StageOf(info).Cards.Select(r => new SKPoint[] { new(r.Left, r.Top), new(r.Right, r.Top), new(r.Right, r.Bottom), new(r.Left, r.Bottom) })];
        var page = new TouchPage(info);
        var u = page.Unit;
        var tall = 102 + (page.Height - TouchPage.Tall) * .25f;
        var (top, slant, step) = (page.Height - 8 - tall, -tall * .12f, (page.Width - 15) / 5);
        return [.. Enumerable.Range(0, 5).Select(i =>
        {
            var x = 2 - slant + i * step;
            return new SKPoint[] { new(x * u, top * u), new((x + step - 8) * u, top * u), new((x + step - 8 + slant) * u, (top + tall) * u), new((x + slant) * u, (top + tall) * u) };
        })];
    }
}
