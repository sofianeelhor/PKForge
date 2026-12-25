using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>
/// The save page as it is with buttons and as it is by touch, painted small enough to choose between them:
/// cut in halves by "How do you play?", or each whole on a screen of its own in the setup.
/// </summary>
internal sealed class PlayStylePage(ISpriteService sprites, Action arrived)
{
    /// <summary>
    /// Where things are, in art units: the page is 640 × 360 on a 16:9 screen, wider on a longer one.
    /// The line leans one across for five down.
    /// </summary>
    internal sealed class Places
    {
        // From 0 on a 16:9 screen to 1 on a 20:9 one.
        private readonly float _long;

        /// <param name="whole">The page alone, on the whole of its screen; null when the two share it.</param>
        public Places(ChipPage page, PlayStyle? whole = null)
        {
            (Page, Whole) = (page, whole);
            _long = MathF.Max(0, page.Extra) / 160;
            Question = ChipArt.Round(ChipArt.Measure(PlayStyleScreen.Question, 24));
            QuestionX = ChipArt.Round(Cut(20) - Question / 2 - 22);
        }

        public ChipPage Page { get; }
        public PlayStyle? Whole { get; }
        public float Top => -Page.Spare - 1;
        public float Bottom => 361 + Page.Spare;
        public float Foot => 331 + Page.Spare;
        public float Question { get; }
        public float QuestionX { get; }

        /// <summary>The line both halves meet on.</summary>
        public float Cut(float y) => Whole switch { PlayStyle.Handheld => Page.Width + 60, PlayStyle.Touch => -60, _ => Line(y) };
        private float Line(float y) => 309 + 123 * _long - y * 0.2f;

        /// <summary>The left half's panel and box, which bend as they do on the save page.</summary>
        public float Panel => Whole is null ? ChipArt.Round(Cut(185) * 0.28f) : ChipArt.Round(Page.Width - 327);
        /// <summary>The right half's.</summary>
        public float Sheet => ChipArt.Round(Line(185) + 59);

        /// <summary>The actions stand on a wheel whose middle is past the right edge.</summary>
        public DialWheel Wheel => new(Page.Width + 168 + 20 * MathF.Max(0, 1 - _long), 180);

        public (float Middle, float Width) Plate(PlayStyle half)
        {
            var width = MathF.Max(ChipArt.Round(ChipArt.Measure(PlayStyleScreen.NameOf(half), 24)), 130) + 44;
            if (half == PlayStyle.Handheld) return (ChipArt.Round(Cut(185) * 0.496f), width);
            // In the middle of its room, between the line and the wheel.
            var wheel = Wheel;
            return (ChipArt.Round((Cut(150) + wheel.X - 300 + 4) / 2), width);
        }
    }

    // ── What both halves show: one save page ───────────────────────────────

    private static readonly SpriteLook Shown = new(487, 0, true);
    /// <summary>A full box, for a page shown whole.</summary>
    private static readonly (int Column, int Row, SpriteLook Look)[] Everyone =
        [.. new[] { 443, 468, 25, 133, 282, 448, 1, 94, 143, 196, 212, 330, 186, 359, 197, 230, 445, 6, 487, 350, 131, 373, 149, 260, 511, 9, 376, 3, 254, 134 }
            .Select((species, i) => (i % 6, i / 6, new SpriteLook((ushort)species, 0, species is 443 or 468 or 487 or 350)))];
    private const int Ghost = 7, Dragon = 15, Fighting = 1;
    private static readonly (string Name, int Type, string Power)[] Moves =
        [("Dragon Pulse", Dragon, "10"), ("Dragon Claw", Dragon, "15"), ("Aura Sphere", Fighting, "20"), ("Shadow Force", Ghost, "5")];
    private static readonly (string Cap, string Value, string Iv)[] Stats =
        [("HP", "431", "21"), ("Atk", "218", "13"), ("Def", "267", "22"), ("SpA", "209", "4"), ("SpD", "275", "30"), ("Spe", "193", "8")];
    private static readonly (string Art, string Name)[] Tabs =
        [("tab_info", "Info"), ("tab_stats", "Stats"), ("tab_moves", "Moves"), ("tab_origin", "Origin"), ("tab_legality", "Check")];

    private static SKColor[] Colors => [InfoKit.TypeColor(Ghost).ToSKColor(), InfoKit.TypeColor(Dragon).ToSKColor()];

    /// <summary>The right end of a box and its Pokémon, two columns of them.</summary>
    private void Box(ChipArt a, float right, float bottom, float first, (int Column, int Row, SpriteLook Look)[] mons, bool whole)
    {
        var t = DialTone.Current;
        using (var body = DialArt.Path(Dial.Arc(right - 290, right, Dial.BoxTop, bottom, 6, 6, 6, 6)))
        {
            a.Plate(body, DialPlate.Flat(t.Panel), shadow: true);
            SaveDial.Wallpaper(a, BoxWalls.Of("box_wp12dp", arrived, out _), body);
            a.Outline(body, t.Rim, 1.2f);
        }
        foreach (var (column, row, look) in whole ? Everyone : mons)
        {
            var y = first + 57 * row;
            if (y > bottom - 24) continue;
            var x = right - 30 - 46 * column + Dial.E(y) * 0.92f;
            BankChip.Icon(a, look, null, false, x, y + 23, 5, sprites, arrived);
            if (look.Shiny) a.Glyph(DialArt.Star, x + 14, y - 24, Pksm.ShinyGold);
        }
    }

    /// <summary>The panel, its left edge bent like the box's, and what stands on it.</summary>
    private static void Panel(ChipArt a, float left, float top, float right, float bottom, Action paint)
    {
        var t = DialTone.Current;
        var edge = new List<DialPoint>();
        for (var y = bottom; y > top; y -= 8) edge.Add(new(left + Dial.E(y), y));
        edge.Add(new(left + Dial.E(top), top));
        edge.Add(new(right, top));
        edge.Add(new(right, bottom));
        using var panel = DialArt.Path(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(edge));
        a.Plate(panel, DialPlate.Flat(t.Panel));
        a.Inside(panel, paint);
        a.Outline(panel, t.Edge, 1.2f);
    }

    private static void Row(ChipArt a, float x, float value, float y, string label, string text, bool faint = false)
    {
        a.Say(label, x, y, DialTone.Current.Label);
        a.Say(text, value, y, faint ? DialTone.Current.Faint : DialTone.Current.Value);
    }

    private static void Move(ChipArt a, int index, float x, float y, float width)
    {
        var t = DialTone.Current;
        var (name, type, pp) = Moves[index];
        var c = InfoKit.TypeColor(type).ToSKColor();
        a.Plate([new(x, y - 8, 2), new(x + width - 4, y - 8, 2), new(x + width - 1, y + 8, 2), new(x + 3, y + 8, 2)], DialPlate.Flat(PksmPaint.Mix(c, t.Panel, 0.6f)));
        a.Plate([new(x, y - 8), new(x + 4, y - 8), new(x + 7, y + 8), new(x + 3, y + 8)], DialPlate.Flat(c));
        a.Say(name, x + 9, y, t.Rim);
        if (width > 140) a.Say(pp, x + width - 6, y, t.Rim, SKTextAlign.Right);
    }

    /// <summary>The Pokémon standing, its feet and its right end on the points given.</summary>
    private void Front(ChipArt a, float right, float foot, float width, float height)
    {
        if (!sprites.TryGetShowdownFront(Shown, arrived, out var sprite)) return;
        sprite ??= sprites.GetSprite(Shown);
        if (sprite is null) { sprites.Warm(Shown, arrived); return; }
        var body = new DialBody(SpriteImages.Of(sprite), ChipArt.Bounds(sprite));
        var step = body.Step(width, height, 5);
        a.Body(body, new(right - body.Drawn.Width * step / 6, foot), step);
    }

    private static void Cry(ChipArt a, float x, float y)
    {
        a.Icon("cry", x + 1, y + 1, DialTone.Current.Shade);
        a.Icon("cry", x, y, DialTone.Current.Rim);
    }

    // ── With buttons ───────────────────────────────────────────────────────

    public void Handheld(ChipArt a, Places at)
    {
        var t = DialTone.Current;
        var p = at.Panel;
        var wide = p + 313;
        float X(float y, float more = 0) => p + Dial.E(y) + more;

        var box = p - 41;
        if (box > 50)
        {
            a.Plate(Dial.Arc(box - 44, box - 1, 10, 36, tr: 5, br: 5), DialPlate.Cold);
            a.Say("»", box - 22 + Dial.E(23), 21, t.Rim, SKTextAlign.Center, 24);
        }
        if (at.Whole is not null)
        {
            a.Plate(DialArt.Lean(box - 214, box - 50, 8, 38, -14, 3), DialPlate.Gloss, shadow: true);
            a.Say("Box 1", box - 132, 23, t.Ink, SKTextAlign.Center, 24);
        }
        Box(a, box, Dial.BoxBottom, 66,
            [(0, 0, new(443, 0, true)), (0, 1, new(1, 0, false)), (0, 2, new(186, 0, false)), (0, 3, Shown), (0, 4, new(511, 0, false)), (1, 0, new(468, 0, true)), (1, 2, new(359, 0, false))], at.Whole is not null);

        a.HeadBeamsOf(y => X(y), at.Top - 13, 112, Colors, DialArt.AtRest);
        // Whole before the line, however little of the page is left of it.
        Front(a, MathF.Min(wide - 5, at.Cut(60) - 6), 107, 110, 110);

        var name = ChipArt.Measure("Giratina", 24);
        a.Plate([new(X(6, 4), 8, 4), new(X(34, 16) + name, 8, 4), new(X(34, 25) + name, 36, 4), new(X(36, 4), 36, 4)], DialPlate.Gloss, shadow: true);
        a.Say("Giratina", X(34, 10), 22, t.Ink, size: 24);
        a.Plate([new(X(37, 6), 38, 3), new(X(37, 88), 38, 3), new(X(37, 94), 58, 3), new(X(58, 6), 58, 3)], DialPlate.Cold);
        a.Say("Lv. 100", X(48, 14), 48, t.ColdInk);
        Cry(a, X(37, 102), 40);
        a.Glyph(DialArt.Star, X(37, 124), 44, Pksm.ShinyGold);
        a.TypeTag(Dragon, a.TypeTag(Ghost, X(70, 8), 63) + 4, 63);
        a.Say("Max level", X(88, 8), 87, t.Value);

        Panel(a, p, 112, wide, at.Foot, () =>
        {
            foreach (var (y, height, color) in new[] { (122f, 18f, t.Dark), (158f, 18f, t.Dark), (177f, 16f, t.Page), (234f, 16f, t.Page) })
                a.Rect(X(y), y, wide, y + height, color);
            Row(a, X(131, 10), p + 72, 131, "Nature", "Serious");
            Row(a, X(149, 10), p + 72, 149, "Ability", "Pressure");
            Row(a, X(167, 10), p + 72, 167, "Item", "None", faint: true);
            a.Say("-- Moves --", p + 154, 185, t.Rim, SKTextAlign.Center);
            for (var i = 0; i < 4; i++)
            {
                var y = 204 + i / 2 * 18;
                Move(a, i, X(y, 4) + i % 2 * 159, y, 156);
            }
            a.Say("Total", X(242, 8), 242, t.Label);
            a.Say("1593", X(242, 14) + ChipArt.Measure("Total"), 242, t.Rim);
            a.Say("-- Stats --", p + 151, 242, t.Rim, SKTextAlign.Center);
            a.Stars(p + 261, 237, 2);
            for (var i = 0; i < 6; i++)
            {
                var x = X(270, 33) + i * 53.5f;
                a.Say(Stats[i].Cap, x, 261, t.Label, SKTextAlign.Center);
                a.Say(Stats[i].Value, x, 276, t.Rim, SKTextAlign.Center);
                a.Say(Stats[i].Iv, x, 291, t.Label, SKTextAlign.Center);
            }
        });
        for (var i = 0; i < 3; i++)
        {
            var x = X(312, 8) + i * 113;
            a.Plate([new(x, 303, 3), new(x + 106, 303, 3), new(x + 110, 323, 3), new(x, 323, 3)], DialPlate.Cold);
            a.Say(((string[])["Legalize", "Make mine", "Edit"])[i], x + 54, 313, t.ColdInk, SKTextAlign.Center);
        }
        for (var pass = 1; pass >= 0; pass--)
            for (var i = 0; i < 5; i++)
            {
                if ((i == 0) != (pass == 0)) continue;
                var x = X(104, 2) + i * 32;
                a.Plate(DialArt.Lean(x, x + 32, 98, 120, 6, 2.5f), i == 0 ? DialPlate.Gloss : DialPlate.Cold, shadow: i == 0);
                Picture(a, Tabs[i].Art, x + 19, 109, i == 0 ? t.Rim : i == 4 ? Pksm.Legal : t.ColdInk);
            }
        var legal = MathF.Min(wide - 50, at.Cut(104) - 40);
        a.Plate([new(legal, 96, 3), new(wide, 96), new(wide, 112), new(legal + 6, 112)], DialShapes.Good);
        a.Say("Legal", legal + 14, 104, DialShapes.GoodInk);
    }

    private static readonly (string Key, string Text)[] Bar = [("−", "Boxes"), ("+", "Menu"), ("Y", "Select"), ("X", "Actions"), ("A", "Grab")];

    /// <summary>The key bar, up to the line: the keys nearest to it, as many as there is room for.</summary>
    public static void Keys(ChipArt a, Places at)
    {
        var t = DialTone.Current;
        var y = at.Foot;
        a.Rect(0, y, at.Cut(y) + 1, at.Bottom, t.Foot);
        a.Rect(0, y, at.Cut(y) + 1, y + 1, t.FootLine);
        var x = ChipArt.Round(MathF.Min(at.Cut(y + 15) - 11, at.Page.Width - 12));
        for (var i = Bar.Length - 1; i >= 0; i--)
        {
            var words = ChipArt.Round(ChipArt.Measure(Bar[i].Text));
            if (x - words - 26 < 4) break;
            a.Text(Bar[i].Text, x -= words, y + 15, t.Value);
            a.Key(Bar[i].Key, x -= 14, y + 14, t.Key);
            x -= 18;
        }
    }

    // ── By touch ───────────────────────────────────────────────────────────

    public void Touched(ChipArt a, Places at)
    {
        var t = DialTone.Current;
        var p = at.Sheet;
        var wheel = at.Wheel;
        // Where the wheel's rim stands at a height.
        float Rim(float y) => wheel.X - MathF.Sqrt(MathF.Max(0, 303 * 303 - (y - wheel.Y) * (y - wheel.Y)));
        float X(float y, float more = 0) => p + Dial.E(y) + more;

        a.HeadBeamsOf(y => X(y), at.Top - 13, 112, Colors, DialArt.AtRest);
        Box(a, p - 10, 350, 139, [(0, 0, new(1, 0, false)), (0, 1, new(186, 0, false)), (0, 2, Shown)], at.Whole is not null);
        if (at.Whole is not null)
        {
            // The names, which the question stands over when both pages share the screen.
            a.Plate(DialArt.Lean(p - 218, p - 62, 8, 38, -14, 3), DialPlate.Gloss, shadow: true);
            a.Say("Box 1", p - 140, 23, t.Ink, SKTextAlign.Center, 24);
            a.Plate(DialArt.Lean(p - 30, p + 82, 8, 36, -10, 3), DialPlate.Gloss, shadow: true);
            a.Say("Giratina", p + 26, 22, t.Ink, SKTextAlign.Center, 24);
        }
        Cry(a, Rim(26) - 27, 10);
        Front(a, Rim(80) - 2, 108, 90, 90);
        a.Glyph(DialArt.Star, a.TypeTag(Dragon, a.TypeTag(Ghost, X(50, 16), 42) + 4, 42) + 8, 45, Pksm.ShinyGold);
        a.Plate(DialArt.Lean(p + 1, p + 60, 64, 96, 5), DialPlate.Cold);
        a.Say("Lv. 100", p + 33, 81, t.ColdInk, SKTextAlign.Center);
        a.Plate(DialArt.Lean(p + 64, p + 126, 64, 96, 5), DialShapes.Good);
        a.Say("Legal", p + 98, 81, DialShapes.GoodInk, SKTextAlign.Center);

        Panel(a, p, 112, at.Page.Width + 20, at.Bottom, () =>
        {
            Row(a, X(126, 14), p + 64, 126, "Nature", "Serious");
            Row(a, X(144, 14), p + 67, 144, "Ability", "Pressure");
            Row(a, X(162, 14), p + 67, 162, "Item", "None", faint: true);
            for (var i = 0; i < 4; i++) Move(a, i, X(204, 14) + i % 2 * 97, 206 + i / 2 * 20, 95);
            // To the wheel's own bend, as everything on this side.
            var end = Rim(248);
            a.Rect(X(248), 240, at.Page.Width, 256, t.Page);
            a.Say("Stats", X(248, 18), 248, t.Value);
            a.Stars(end - 48, 243, 2);
            a.Say("1593", end - 54, 248, t.Value, SKTextAlign.Right);
            a.Say("IVs", X(297, 20), 297, t.Label);
            var step = (Rim(282) - X(282, 45)) / 6;
            for (var i = 0; i < 6; i++)
            {
                var x = X(282, 42) + (i + 0.5f) * step;
                a.Say(Stats[i].Cap, x, 266, t.Label, SKTextAlign.Center);
                a.Say(Stats[i].Value, x, 282, t.Value, SKTextAlign.Center);
                a.Say(Stats[i].Iv, x, 297, t.Label, SKTextAlign.Center);
            }
        });
        var first = p - 32;
        var pitch = ChipArt.Round(MathF.Min(55, (Rim(333) - first) / 5));
        for (var i = 0; i < 5; i++)
        {
            var x = first + 3 + i * pitch;
            a.Plate(DialArt.Lean(x, x + pitch - 5, 312, 354, -3), i == 0 ? DialPlate.Gloss : DialPlate.Cold, shadow: i == 0);
            Picture(a, Tabs[i].Art, x + pitch / 2 - 3, 326, i == 0 ? t.Rim : t.ColdInk);
            a.Say(Tabs[i].Name, x + pitch / 2 - 4, 344, i == 0 ? t.Ink : t.ColdInk, SKTextAlign.Center);
        }
    }

    private static readonly (string Icon, string Text)[] Slices =
        [("editor", "Edit"), ("info", "Summary"), ("move", "Move"), ("send", "Send"), ("select", "Select"), ("all", "More")];

    public static void Actions(ChipArt a, Places at)
    {
        var t = DialTone.Current;
        var wheel = at.Wheel;
        a.Plate(wheel.Slice(0, 303, 90, 270, 0), new(t.Dark, t.Dark, t.Edge, 1));
        for (var i = 0; i < Slices.Length; i++)
        {
            var from = 213 - 11 * i;
            a.Plate(wheel.Slice(213.5f, 300, from - 0.32f, from - 10.68f, 2.5f), DialPlate.Cold);
            var middle = from - 5.5f;
            // The words lie across their slice, upright from the page's side.
            a.Around(wheel.At(258, middle), middle - 180, () =>
            {
                a.IconAt(Slices[i].Icon, new(0, -8), 0, t.ColdInk);
                a.Say(Slices[i].Text, 0, 10, t.ColdInk, SKTextAlign.Center);
            });
        }
    }

    private static void Picture(ChipArt a, string name, float x, float y, SKColor ink)
    {
        if (TabImage(name) is not { } image) return;
        using var tint = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(ink, SKBlendMode.SrcIn) };
        a.Canvas.DrawImage(image, SKRect.Create(ChipArt.Round(x) - 8, y - 8, 16, 16), ChipArt.Nearest, tint);
    }

    private static readonly Dictionary<string, SKImage?> TabImages = new(StringComparer.Ordinal);

    private static SKImage? TabImage(string name)
    {
        if (TabImages.TryGetValue(name, out var known)) return known;
        SKImage? image = null;
        try
        {
            using var stream = FileSystem.OpenAppPackageFileAsync($"ui/design/{name}.png").GetAwaiter().GetResult();
            using var bitmap = SKBitmap.Decode(stream);
            image = bitmap is null ? null : SKImage.FromBitmap(bitmap);
        }
        catch (Exception error) when (error is IOException or Java.IO.IOException) { }
        return TabImages[name] = image;
    }
}
