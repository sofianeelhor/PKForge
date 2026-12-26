using Microsoft.Maui.Controls.Shapes;
using PKForge.App.Services;
using PKForge.App.Theme;
using PKForge.Chrome;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The themed component kit. Every screen composes these primitives — panels, buttons,
/// hint bars, chips — in the PKSM/DS-era language rebuilt from the PKForge logo:
/// dark grid fields, layered navy surfaces, cobalt structure, and cyan focus light.
/// Views take colors from UiTokens (mapped from PKForge.Chrome Pksm), never literals.
/// </summary>
public static class Kit
{
    /// <summary>
    /// The page housing backdrop: the logo's crisp navy/cobalt grid.
    /// Prerendered once per size and color theme — no per-frame paint storms.
    /// </summary>
    public static SKCanvasView DeviceBackground()
    {
        var canvasView = new SKCanvasView { InputTransparent = true };
        SKBitmap? prerendered = null;
        var prerenderedSize = new SKSizeI(-1, -1);
        var prerenderedTheme = -1;

        canvasView.PaintSurface += PaintGuard.Wrap("Kit canvasView", (_, args) =>
        {
            var info = args.Info;
            if (info.Width <= 0 || info.Height <= 0) return;
            if (prerendered is null || prerenderedSize != info.Size || prerenderedTheme != ColorTheme.Version)
            {
                prerendered?.Dispose();
                prerendered = RenderBackdrop(info);
                prerenderedSize = info.Size;
                prerenderedTheme = ColorTheme.Version;
            }
            args.Surface.Canvas.DrawBitmap(prerendered, 0, 0);
        });
        canvasView.Unloaded += (_, _) =>
        {
            prerendered?.Dispose();
            prerendered = null;
            prerenderedSize = new SKSizeI(-1, -1);
        };
        return canvasView;
    }

    /// <summary>Bakes the shared logo grid into one bitmap.</summary>
    private static SKBitmap RenderBackdrop(SKImageInfo info)
    {
        var bitmap = new SKBitmap(info.Width, info.Height);
        using var canvas = new SKCanvas(bitmap);
        PksmPaint.LogoGrid(canvas, new SKRect(0, 0, info.Width, info.Height));
        return bitmap;
    }

    /// <summary>The hard pixel drop shadow every floating panel wears (3 dp, no blur, no glow).</summary>
    private static Shadow FloatShadow => ColorTheme.Current.Light
        // A light theme drops its own pale shadow, crisp, instead of a smudge of the void.
        ? new() { Brush = new SolidColorBrush(UiTokens.DropShadow), Opacity = 1f, Radius = 0, Offset = new Point(3, 3) }
        : new() { Brush = new SolidColorBrush(UiTokens.PanelShadow), Opacity = 0.55f, Radius = 1, Offset = new Point(3, 3) };

    /// <summary>The hard pixel drop shadow, for surfaces built outside <see cref="Panel"/>.</summary>
    public static Shadow HardShadow() => FloatShadow;

    /// <summary>Navy body with the faint light along the top edge (the summary panel).</summary>
    // The storage well's navy, a touch lighter at the top.
    private static Color WellTop => PksmPaint.Mix(StoragePaint.Well, StoragePaint.FrameEdge, 0.25f).ToMauiColor();
    private static Color WellBody => StoragePaint.Well.ToMauiColor();
    private static Color WellRim => StoragePaint.FrameEdge.ToMauiColor();

    /// <summary>What a panel is painted with, for a page that paints one itself: its top light, its body, its bezel.</summary>
    internal static (SKColor Top, SKColor Body, SKColor Rim) PanelColors =>
        (PksmPaint.Mix(StoragePaint.Well, StoragePaint.FrameEdge, 0.25f), StoragePaint.Well, StoragePaint.FrameEdge);

    private static Brush PanelBrush() => new LinearGradientBrush(
        [new GradientStop(WellTop, 0f), new GradientStop(WellBody, 0.12f)],
        new Point(0, 0), new Point(0, 1));

    /// <summary>
    /// THE panel: navy body, faint top light, 2 dp cobalt bezel, 6 dp corners, hard pixel
    /// drop shadow. One per region - panels never nest; group inside with rows and dividers.
    /// </summary>
    public static Border Panel(View content, double padding = 12) => new()
    {
        Background = PanelBrush(),
        Stroke = WellRim,
        StrokeThickness = UiTokens.PanelEdge,
        StrokeShape = new PixelRoundRectangle { CornerRadius = 12 },
        Shadow = FloatShadow,
        Padding = padding,
        Content = content,
    };

    /// <summary>A layered navy device window (alias of <see cref="Panel"/>).</summary>
    public static Border DevicePanel(View content, double padding = 12) => Panel(content, padding);

    /// <summary>A 1 dp cobalt hairline between groups inside a panel.</summary>
    public static BoxView Divider(double verticalMargin = 4) => new()
    {
        Color = UiTokens.Divider,
        HeightRequest = 1,
        Margin = new Thickness(0, verticalMargin),
        InputTransparent = true,
    };

    // ---------- Text ----------

    private static readonly HashSet<string> KeepCaps = new(StringComparer.Ordinal)
    {
        "PK", "PKM", "PKX", "QR", "IV", "EV", "OT", "TID", "SID", "RNG", "HP", "PP", "TM", "TR", "HM", "EXP",
        "ID", "GB", "GBC", "GBA", "NDS", "DS", "3DS", "NS", "SAV", "PKSM", "HOME", "OK", "ROM", "PC", "NPC",
        "SAE", "RTC", "USB", "SD", "BST", "JP", "EN", "FR", "DE", "IT", "ES", "KO", "CHS", "CHT", "HGSS", "BW",
        "B2W2", "XY", "ORAS", "SM", "USUM", "LGPE", "SWSH", "BDSP", "PLA", "SV", "FRLG", "RSE", "CFRU", "DPP",
        "UI", "GTS", "PID", "EC", "II", "III", "VI", "XD", "URL", "CSV", "JSON", "HEX",
    };

    private static readonly Dictionary<string, string> Proper = new(StringComparer.Ordinal)
    {
        ["PKFORGE"] = "PKForge", ["SHOWDOWN"] = "Showdown", ["POKÉMON"] = "Pokémon", ["POKéMON"] = "Pokémon",
        ["POKEMON"] = "Pokémon", ["POKÉPARK"] = "Poképark", ["POKéPARK"] = "Poképark", ["POKÉDEX"] = "Pokédex",
        ["POKéDEX"] = "Pokédex", ["PKHEX"] = "PKHeX", ["NUZLOCKE"] = "Nuzlocke", ["POKÉRUS"] = "Pokérus", ["POKéRUS"] = "Pokérus",
    };

    /// <summary>
    /// Normal case for labels that arrive SHOUTED ("SAVE CHANGES" → "Save changes"), keeping
    /// real acronyms (QR, IVs, .PK, OT, TID...). Text with any lowercase is left untouched.
    /// Display only: callers keep matching on their original caption strings.
    /// </summary>
    public static string Tidy(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        var letters = 0;
        foreach (var ch in text)
        {
            if (char.IsLower(ch)) return text;
            if (char.IsLetter(ch)) letters++;
        }
        if (letters < 3) return text;
        var sb = new System.Text.StringBuilder(text.Length);
        var first = true;
        var i = 0;
        while (i < text.Length)
        {
            if (!char.IsLetterOrDigit(text[i])) { sb.Append(text[i]); i++; continue; }
            var start = i;
            while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '\'')) i++;
            var word = text[start..i];
            string outWord;
            // "PASTE A SET": the article follows a word; "A USE · B BACK": the button letter follows a separator.
            var prev = sb.ToString();
            var trimmed = prev.TrimEnd();
            var afterWord = trimmed.Length > 0 && trimmed.Length < prev.Length && char.IsLetter(trimmed[^1]);
            if (word == "A" && afterWord) outWord = "a";
            else if (KeepCaps.Contains(word) || word.Length == 1) outWord = word;
            else if (Proper.TryGetValue(word, out var proper)) outWord = proper;
            else if (word.Length > 2 && word.EndsWith('S') && KeepCaps.Contains(word[..^1])) outWord = word[..^1] + "s";
            else if (word.Any(char.IsDigit) && word.Length <= 4) outWord = word;
            else
            {
                var lower = word.ToLowerInvariant();
                outWord = first ? char.ToUpperInvariant(lower[0]) + lower[1..] : lower;
            }
            if (word.Any(char.IsLetter)) first = false;
            sb.Append(outWord);
        }
        return sb.ToString();
    }

    /// <summary>
    /// The ‹ L / R › pager button (the summary's corner buttons): void body, pale 1.5 dp
    /// edge, pixel glyph. Bare "&lt;" / "&gt;" become the typographic chevrons.
    /// </summary>
    public static Button MiniCapsule(string glyph, Color accent) => new()
    {
        Text = glyph switch { "<" => "‹", ">" => "›", _ => glyph },
        FontFamily = "Rounded",
        BackgroundColor = UiTokens.MenuBlueDeep,
        BorderColor = UiTokens.OnVoid.WithAlpha(0.85f),
        BorderWidth = UiTokens.ControlEdge,
        TextColor = UiTokens.OnVoid,
        FontAttributes = FontAttributes.Bold,
        FontSize = 16,
        CornerRadius = (int)UiTokens.PanelRadius,
        WidthRequest = 44,
        HeightRequest = 36,
        Padding = 0,
    };

    // The pixel-drawn keys, by footer glyph; the others keep the drawn disc.
    private static readonly Dictionary<string, string> KeyArt = new()
    {
        ["A"] = "key_a", ["B"] = "key_b", ["X"] = "key_x", ["Y"] = "key_y",
        ["L"] = "key_l", ["R"] = "key_r", ["LR"] = "key_lr",
        ["+"] = "key_plus", ["-"] = "key_minus", ["−"] = "key_minus",
        ["▲"] = "key_up", ["▼"] = "key_down", ["◀"] = "key_left", ["▶"] = "key_right",
        ["↑"] = "key_up", ["↓"] = "key_down",
    };

    /// <summary>The drawn keys of a footer glyph, side by side for a pair ("◀▶", "▲▼"); empty when one has no art.</summary>
    private static SKImage[] KeysOf(string glyph)
    {
        if (KeyArt.TryGetValue(glyph, out var art)) return KeyImage(art) is { } image ? [image] : [];
        var keys = glyph.Select(ch => ch is '▲' or '▼' or '◀' or '▶' or '↑' or '↓' ? KeyImage(KeyArt[ch.ToString()]) : null).ToArray();
        return keys.Any(k => k is null) ? [] : [.. keys.OfType<SKImage>()];
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SKImage?> KeyImages = new(StringComparer.Ordinal);

    /// <summary>A pad key's art in a canvas, tinted like the footer keys, for keys shown in a painted panel.</summary>
    internal static void PaintKey(SKCanvas c, string glyph, SKRect dest, SKColor? color = null)
    {
        if (!KeyArt.TryGetValue(glyph, out var art) || KeyImage(art) is not { } image) return;
        using var tint = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(color ?? UiTokens.BagCyanEdge.ToSKColor(), SKBlendMode.SrcIn) };
        c.DrawImage(image, dest, new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None), tint);
    }

    /// <summary>Loads the art of these keys ahead of the drawing that shows them. Any thread.</summary>
    internal static void WarmKeys(params ReadOnlySpan<string> glyphs)
    {
        foreach (var glyph in glyphs)
            if (KeyArt.TryGetValue(glyph, out var art)) KeyImage(art);
    }

    private static SKImage? KeyImage(string name)
    {
        if (KeyImages.TryGetValue(name, out var image)) return image;
        try
        {
            using var stream = FileSystem.OpenAppPackageFileAsync($"ui/design/{name}.png").GetAwaiter().GetResult();
            using var bitmap = SKBitmap.Decode(stream);
            image = bitmap is null ? null : SKImage.FromBitmap(bitmap);
        }
        catch (Exception error) when (error is IOException or FileNotFoundException) { image = null; }
        return KeyImages.GetOrAdd(name, image);
    }

    /// <summary>
    /// A footer key: the pixel button tinted cyan for the console's buttons, and a
    /// round cyan disc with the glyph for the rest (TAP, R3 ...).
    /// </summary>
    public static Border GlyphKey(string glyph, Action? onTap = null)
    {
        View face;
        var images = KeysOf(glyph);
        if (images.Length > 0)
        {
            var canvas = new SKCanvasView { InputTransparent = true };
            canvas.PaintSurface += PaintGuard.Wrap("Kit canvas", (_, args) =>
            {
                var c = args.Surface.Canvas;
                c.Clear(SKColors.Transparent);
                using var tint = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(UiTokens.BagCyanEdge.ToSKColor(), SKBlendMode.SrcIn) };
                // A pair stands apart by the 6 of its width request, so the two crosses never touch.
                var gap = args.Info.Width * 6f / (22 * images.Length + 6 * (images.Length - 1)) * (images.Length > 1 ? 1 : 0);
                var room = (args.Info.Width - gap * (images.Length - 1)) / images.Length;
                var side = Math.Min(room, args.Info.Height);
                for (var i = 0; i < images.Length; i++)
                    c.DrawImage(images[i], SKRect.Create((room + gap) * i + (room - side) / 2f, (args.Info.Height - side) / 2f, side, side),
                        new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None), tint);
            });
            face = canvas;
        }
        else face = new Label
        {
            Text = glyph, FontFamily = DsChrome.PixelFont, TextColor = UiTokens.OnAccent, FontSize = UiTokens.TextLabel,
            VerticalTextAlignment = TextAlignment.Center, HorizontalTextAlignment = TextAlignment.Center,
        };
        var drawn = face is SKCanvasView;
        var key = new Border
        {
            StrokeThickness = 0,
            // The key art is pixel art already: a stepped clip on top of it would chip its edge.
            StrokeShape = drawn ? new Microsoft.Maui.Controls.Shapes.Rectangle() : new PixelRoundRectangle { CornerRadius = 11 },
            BackgroundColor = drawn ? Colors.Transparent : UiTokens.BagCyanEdge,
            Padding = new Thickness(!drawn && glyph.Length > 1 ? 7 : 0, 0),
            MinimumWidthRequest = 22,
            WidthRequest = drawn ? 22 * images.Length + 6 * (images.Length - 1) : -1,
            HeightRequest = 22,
            VerticalOptions = LayoutOptions.Center,
            Content = face,
        };
        if (onTap is not null)
        {
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => TouchGuard.Run("Kit.Key", onTap);
            key.GestureRecognizers.Add(tap);
        }
        return key;
    }

    /// <summary>
    /// A tab / segment in the menu-button language: resting navy + cobalt edge, active =
    /// the context accent with the pale rim. Re-point with <see cref="SetTab"/>.
    /// </summary>
    public static Border Tab(string text, bool active = false, Color? accent = null)
    {
        // The Bank's slanted tab, one at a time: a parallelogram in the theme's tab colours.
        var tab = new Border
        {
            Padding = new Thickness(14, 5),
            Content = new Label
            {
                Text = Tidy(text), FontFamily = DsChrome.PixelFont, FontSize = UiTokens.TextLabel,
                HorizontalTextAlignment = TextAlignment.Center, VerticalTextAlignment = TextAlignment.Center,
                LineBreakMode = LineBreakMode.NoWrap,
            },
        };
        tab.SizeChanged += (_, _) => Slant(tab);
        SetTab(tab, active, accent);
        return tab;
    }

    private static void Slant(Border tab)
    {
        var w = tab.Width;
        var h = tab.Height;
        if (w <= 0 || h <= 0) return;
        var slant = Math.Min(h * 0.25, w / 5);
        // Inset by half the rim, so the sharp corners aren't cut at the edge of the view.
        var e = tab.StrokeThickness;
        var figure = new PathFigure { StartPoint = new Point(slant + e, e), IsClosed = true };
        figure.Segments.Add(new LineSegment(new Point(w - e, e)));
        if (PixelArt.On)
        {
            // The slanted sides step by whole art pixels, as the painted strips draw them.
            var density = DeviceDisplay.MainDisplayInfo.Density * UiScaleSetting.AppliedLayoutFactor;
            var cell = PixelArt.Grid / (density > 0 ? density : 1);
            var rows = Math.Max(1, (int)Math.Round((h - 2 * e) / cell));
            double Run(int row) => Math.Round(slant * row / rows / cell) * cell;
            for (var row = 1; row <= rows; row++)
            {
                var y = e + (h - 2 * e) * row / rows;
                figure.Segments.Add(new LineSegment(new Point(w - e - Run(row - 1), y)));
                figure.Segments.Add(new LineSegment(new Point(w - e - Run(row), y)));
            }
            for (var row = rows - 1; row >= 0; row--)
            {
                var y = e + (h - 2 * e) * (row + 1) / rows;
                figure.Segments.Add(new LineSegment(new Point(e + slant - Run(row + 1), y)));
                figure.Segments.Add(new LineSegment(new Point(e + slant - Run(row + 1), e + (h - 2 * e) * row / rows)));
            }
        }
        else
        {
            figure.Segments.Add(new LineSegment(new Point(w - slant - e, h - e)));
            figure.Segments.Add(new LineSegment(new Point(e, h - e)));
        }
        tab.StrokeShape = new Microsoft.Maui.Controls.Shapes.Path { Data = new PathGeometry { Figures = { figure } } };
    }

    /// <summary>A tab at rest, for a page that paints one itself.</summary>
    internal static (SKColor Top, SKColor Bottom, SKColor Rim) RestingTab =>
        (ColorTheme.Current.TabTop, ColorTheme.Current.TabBottom, ColorTheme.Current.Rim);

    /// <summary>Lit (the open tab, an active filter) or resting, in the current theme. The
    /// accent is kept for callers; the theme decides the colours, as on the painted strips.</summary>
    public static void SetTab(Border tab, bool active, Color? accent = null)
    {
        var t = ColorTheme.Current;
        static Color C(SkiaSharp.SKColor c) => Color.FromRgba(c.Red, c.Green, c.Blue, c.Alpha);
        var top = active ? t.TabActiveTop : t.TabTop;
        var bottom = active ? t.TabActiveBottom : t.TabBottom;
        var stops = new GradientStopCollection();
        if (PixelArt.On)
        {
            // Flat bands instead of a smooth ramp, like PixelArt.LinearGradient.
            const int bands = 4;
            for (var b = 0; b < bands; b++)
            {
                var color = C(Lerp(top, bottom, b / (float)(bands - 1)));
                stops.Add(new GradientStop(color, b / (float)bands));
                stops.Add(new GradientStop(color, (b + 1) / (float)bands));
            }
        }
        else
        {
            stops.Add(new GradientStop(C(top), 0));
            stops.Add(new GradientStop(C(bottom), 1));
        }
        tab.Background = new LinearGradientBrush(stops, new Point(0, 0), new Point(0, 1));
        tab.Stroke = C(active ? Pksm.Ink : t.Rim);
        tab.StrokeThickness = 2;
        tab.Shadow = null!;
        if (tab.Content is Label label) label.TextColor = C(t.TabIcon);
    }

    private static SkiaSharp.SKColor Lerp(SkiaSharp.SKColor a, SkiaSharp.SKColor b, float k) => new(
        (byte)(a.Red + (b.Red - a.Red) * k), (byte)(a.Green + (b.Green - a.Green) * k), (byte)(a.Blue + (b.Blue - a.Blue) * k), (byte)(a.Alpha + (b.Alpha - a.Alpha) * k));

    /// <summary>
    /// The header strip (the summary's): accent body (cobalt by default) with a soft top
    /// light, dark outline, white pixel caption with a 1 dp drop. Content is the Label.
    /// </summary>
    public static View HeaderBar(string title, Color? accent = null)
    {
        // The app's banner (the box name, the editor's name tab): a blue
        // gradient under a white rim. An accent tints it instead.
        var top = accent is { } tint ? tint.WithLuminosity(Math.Min(1, tint.GetLuminosity() + 0.12f)) : StoragePaint.BannerTop.ToMauiColor();
        var bottom = accent is { } shade ? shade.WithLuminosity(Math.Max(0, shade.GetLuminosity() - 0.08f)) : StoragePaint.BannerBottom.ToMauiColor();
        return new Border
        {
            Background = new LinearGradientBrush([new GradientStop(top, 0f), new GradientStop(bottom, 1f)], new Point(0, 0), new Point(0, 1)),
            Stroke = Pksm.Ink.ToMauiColor(),
            StrokeThickness = 1.5,
            StrokeShape = new PixelRoundRectangle { CornerRadius = new CornerRadius(10, 3, 10, 3) },
            Padding = new Thickness(10, 5),
            HorizontalOptions = LayoutOptions.Fill,
            Content = new Label
            {
                Text = title,
                TextColor = UiTokens.Bright,
                FontFamily = DsChrome.PixelFont,
                FontSize = UiTokens.TextTitle + 1,
                VerticalTextAlignment = TextAlignment.Center,
                LineBreakMode = LineBreakMode.TailTruncation,
                Shadow = new Shadow { Brush = new SolidColorBrush(UiTokens.TextShadow(UiTokens.Bright)), Opacity = 0.56f, Radius = 0, Offset = new Point(1, 1) },
            },
        };
    }

    /// <summary>
    /// The console-style bottom hint bar: round cyan key discs + pale pixel labels on the
    /// panel, tappable for touch parity. This is where the app declares itself gamepad-first.
    /// </summary>
    public static Border HintBar(params (string Glyph, string Label, Action? OnTap)[] hints) => new()
    {
        Background = PanelBrush(),
        Stroke = UiTokens.ShellEdge,
        StrokeThickness = UiTokens.PanelEdge,
        StrokeShape = new PixelRoundRectangle { CornerRadius = UiTokens.PanelRadius },
        Padding = new Thickness(5, 0),
        Content = HintRow(hints, 7),
    };

    /// <summary>
    /// The hint row inside a window: the same key discs on the window's own panel, set off
    /// by a hairline - never a second bordered panel nested in the first.
    /// </summary>
    public static Border WindowHints(params (string Glyph, string Label, Action? OnTap)[] hints) => new()
    {
        BackgroundColor = Colors.Transparent,
        StrokeThickness = 0,
        Content = new VerticalStackLayout { Children = { Divider(0), HintRow(hints, 2) } },
    };

    /// <summary>The keys touch each other and fill the bar's height: a finger beside the words still presses its key.</summary>
    private static HorizontalStackLayout HintRow((string Glyph, string Label, Action? OnTap)[] hints, double below)
    {
        var row = new HorizontalStackLayout { HorizontalOptions = LayoutOptions.Center };
        if (Services.TouchMode.On)
        {
            // Under a finger a key is only its word, on a plate of its own.
            foreach (var (_, label, onTap) in hints)
                if (onTap is not null) row.Children.Add(TouchPlate(Tidy(label), onTap));
            return row;
        }
        foreach (var (glyph, label, onTap) in hints)
        {
            var item = new HorizontalStackLayout
            {
                Spacing = 7,
                Padding = new Thickness(11, 7, 11, below),
                Children =
                {
                    GlyphKey(glyph),
                    new Label { Text = Tidy(label), FontFamily = DsChrome.PixelFont, TextColor = UiTokens.Ink0, FontSize = UiTokens.TextTitle, VerticalTextAlignment = TextAlignment.Center },
                },
            };
            if (onTap is not null)
            {
                var tap = new TapGestureRecognizer();
                tap.Tapped += (_, _) => TouchGuard.Run("Kit.Key", onTap);
                item.GestureRecognizers.Add(tap);
            }
            row.Children.Add(item);
        }
        return row;
    }

    /// <summary>What a key bar holds when the app is held as a phone: a word on a plate wide enough for a finger.</summary>
    private static Border TouchPlate(string word, Action act)
    {
        var plate = new Border
        {
            BackgroundColor = UiTokens.MenuBlueDeep,
            Stroke = UiTokens.BagCyanEdge,
            StrokeThickness = UiTokens.ControlEdge,
            StrokeShape = new PixelRoundRectangle { CornerRadius = UiTokens.PanelRadius },
            Padding = new Thickness(18, 0),
            Margin = new Thickness(3, 4),
            MinimumWidthRequest = 84,
            HeightRequest = 44,
            Content = new Label { Text = word, FontFamily = DsChrome.PixelFont, TextColor = UiTokens.OnVoid, FontSize = UiTokens.TextTitle, HorizontalTextAlignment = TextAlignment.Center, VerticalTextAlignment = TextAlignment.Center },
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => TouchGuard.Run("Kit.Plate", act);
        plate.GestureRecognizers.Add(tap);
        return plate;
    }

    /// <summary>Era color per generation (Game Boy gray through Paldea purple).</summary>
    public static Color EraColor(int generation) => generation switch
    {
        1 or 2 => Color.FromArgb("#9AA6B2"),
        3 => Color.FromArgb("#8B7BD8"),
        4 => Color.FromArgb("#5E86D4"),
        5 => Color.FromArgb("#4E5A68"),
        6 => Color.FromArgb("#4FB6DB"),
        7 => Color.FromArgb("#EE9A4A"),
        8 => Color.FromArgb("#D45C6D"),
        9 => Color.FromArgb("#9A6AD8"),
        _ => UiTokens.Ink1,
    };

    /// <summary>Pop-in entrance for floating windows: quick fade + settle.</summary>
    public static void AnimateIn(View window)
    {
        // Full: fade and settle. Reduced: fade only. Off: the window is simply there.
        var motion = Services.MotionSetting.Level;
        if (motion == Services.MotionLevel.Off) return;
        window.Opacity = 0;
        _ = window.FadeToAsync(1, 130, Easing.CubicOut);
        if (motion != Services.MotionLevel.Full) return;
        window.Scale = 0.92;
        _ = window.ScaleToAsync(1, 160, Easing.SpringOut);
    }

    /// <summary>
    /// The shared fit-to-host rule for every overlay window (the Thor logical screen is
    /// about 640x360 dp, so fixed pixel requests overflow). The window is a device panel
    /// capped at host size minus margins, centered; content scrolls when it cannot shrink.
    /// </summary>
    public static Border OverlayWindow(Grid host, View content, double preferredMaxWidth = 520, double padding = 14, bool scroll = true)
    {
        var maxWidth = host.Width > 0 ? host.Width - 24 : 616;
        var maxHeight = host.Height > 0 ? host.Height - 16 : 344;
        var window = DevicePanel(
            scroll ? new ScrollView { Content = content } : content,
            padding: padding);
        window.MaximumWidthRequest = Math.Min(maxWidth, preferredMaxWidth);
        window.MaximumHeightRequest = maxHeight;
        window.HorizontalOptions = LayoutOptions.Center;
        window.VerticalOptions = LayoutOptions.Center;
        return window;
    }

    /// <summary>
    /// A crop of <paramref name="whole"/> that stays valid once <paramref name="whole"/> is
    /// disposed. Skia answers a crop covering the whole image with the image itself, and
    /// SkiaSharp hands back the same managed object: <c>using var whole … whole.Subset(…)</c>
    /// would dispose the result too, and the next paint would crash natively in
    /// sk_image_get_width (an icon with no transparent border).
    /// </summary>
    public static SKImage SubsetOf(SKImage whole, SKRectI rect)
    {
        var cut = whole.Subset(rect);
        if (cut is not null && !ReferenceEquals(cut, whole)) return cut;
        using var pixels = whole.PeekPixels();
        return (pixels is null ? null : SKImage.FromPixelCopy(pixels)) ?? whole.ToRasterImage(true);
    }

    /// <summary>
    /// The dimmed layer under a modal window. It always carries a tap recognizer, even when a
    /// tap does nothing: on Android a view without one lets the touch fall through to the page
    /// underneath (an empty spot of the Tools hub's footer would open the box page's
    /// slot menu).
    /// </summary>
    public static BoxView Scrim(Action? onTap = null, Color? color = null)
    {
        var scrim = new BoxView { Color = color ?? UiTokens.Scrim };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => { if (onTap is not null) TouchGuard.Run("Kit.Scrim", onTap); };
        scrim.GestureRecognizers.Add(tap);
        scrim.SizeChanged += (_, _) => scrim.Dispatcher.Dispatch(() => ScreenEdge.Reach(scrim));
        return scrim;
    }

    /// <summary>
    /// Layers scrim + window over the whole host grid (spanning every row/column) and
    /// plays the pop-in. Returns the overlay grid so the caller can remove it on close.
    /// </summary>
    public static Grid AttachOverlay(Grid host, View window, Action? onScrimTap = null)
    {
        var scrim = Scrim(onScrimTap);
        var overlay = new Grid { Children = { scrim, window } };
        host.Add(overlay);
        Grid.SetRowSpan(overlay, Math.Max(1, host.RowDefinitions.Count));
        Grid.SetColumnSpan(overlay, Math.Max(1, host.ColumnDefinitions.Count));
        StatusToast.RaiseIn(host); // a notice stays readable over the menu it announces
        AnimateIn(window);
        return overlay;
    }

}
