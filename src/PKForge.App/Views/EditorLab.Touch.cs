using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>What the page for two thumbs does, and how it stands.</summary>
/// <param name="Made">Another number whenever the page was laid out again.</param>
/// <param name="Cursor">A pad's cursor; empty while the fingers play.</param>
/// <param name="Undo">Null: there is nothing to take back. So is <paramref name="Save"/>.</param>
/// <param name="Stops">Takes where everything landed, in art units: a pad walks it.</param>
internal sealed record LabTouch(int Made, string Cursor, int Gender, Action<string> Do, Action<int> Page, Action Back, Action? Check, Action Cry, Action? Undo, Action? Save,
    Action<int> Sex, ISpriteService Sprites, SlantList Ribbons, bool Reveal, Dictionary<string, SKRect> Stops);

// The lab for two thumbs: the same screen of light and its hexagon, on the art's own grid.
internal static partial class EditorLab
{
    public const int TouchRibbons = 2;
    private const float X0 = 126, Gap = 3;
    private static readonly string[] PageIcons = ["art_info", "art_stats", "art_moves", "art_origin", "px_train", "art_achievements", "px_palette", "art_card"];

    private static SKColor Rim2 => Tone(-10, 68, 87);
    private static SKColor SoftCold => PksmPaint.Mix(Lit, Ink, 0.35f);

    /// <summary>Where a cell of the page stands: its sides are upright, its top and foot follow the screen's own slant.</summary>
    private readonly record struct Spot(float Left, float Right, Func<float, float> Top, Func<float, float> Foot)
    {
        public float X => (Left + Right) / 2;
        public float Y => (Top(X) + Foot(X)) / 2;
        public float Tall => Foot(X) - Top(X);
        public DialPoint[] Shape => [new(Left, Top(Left), 1), new(Right, Top(Right), 1), new(Right, Foot(Right), 1), new(Left, Foot(Left), 1)];
        public SKRect Bounds => new(Left, MathF.Min(Top(Left), Top(Right)), Right, MathF.Max(Foot(Left), Foot(Right)));
        /// <summary>From one share of its width to another.</summary>
        public Spot Part(float from, float to) => this with { Left = from <= 0 ? Left : Left + (Right - Left) * from + Gap / 2, Right = to >= 1 ? Right : Left + (Right - Left) * to - Gap / 2 };
    }

    private static float Extra(TouchPage p) => p.Height - TouchPage.Tall;
    private static float EndOf(TouchPage p) => 404 + (p.Width - TouchPage.Wide) * 0.5f;

    public static void PaintTouch(TouchArt a, LabScene s, LabTouch on)
    {
        var p = a.P;
        var end = EndOf(p);
        Around(a, s, on);
        var tabs = new SKRect(0, 36, X0 - 4, p.Height);
        a.Layer("tabs", s.Page, b => PageTabs(b, s, on), tabs);
        a.Layer("who", (on.Made, s.Legal, s.CryPlaying, on.Check is null), b => Who(b, s, on, end), new(X0 - 4, 10, end + 52, 68));
        var lines = Lines(s, on, end, p);
        var area = new SKRect(X0 - 5, 56, end + 5, p.Height);
        if (s.Content is LabStats stats) a.Layer("shape", on.Made, b => Shape(b, stats, MidOf(p)), new(MidOf(p) - 70, 24, MidOf(p) + 70, 142));
        a.Layer("facts", on.Made, b => { foreach (var (spot, paint, _) in lines) paint(b, spot); }, area);
        foreach (var (spot, _, key) in lines) if (key.Length > 0) on.Stops[key] = spot.Bounds;
        if (s.Content is LabAwards { Ribbons.Count: > 0 } awards) Ribbons(a, awards, on, end, lines.Count == 0 ? p.Height - 8 : lines.Min(l => l.Item1.Bounds.Top) - 3);
        Deeds(a, s, on);
        a.Layer("back", 0, b =>
        {
            DialPoint[] shape = [new(-4, -4), new(50, -4, 2), new(44, 38, 2), new(-4, 38)];
            b.A.Plate(shape, Dark2);
            TouchArt.Arrow(b.A, 12, 19, 21, Ink);
        }, new(0, 0, 54, 42));
        a.Hit(new SKRect(0, 0, 50, 42), on.Back);
        // Where the pad is.
        if (on.Cursor.Length > 0 && on.Stops.TryGetValue(on.Cursor, out var at))
            a.A.Plate([new(at.Left - 1, at.Top - 1, 2), new(at.Right + 1, at.Top - 1, 2), new(at.Right + 1, at.Bottom + 1, 2), new(at.Left - 1, at.Bottom + 1, 2)], new(null, null, Yel, 2));
    }

    private static DialPlate Dark2 => new(Dark, Dark, Rim2, 1);
    /// <summary>A part of the screen that answers: a little brighter, with a lit rim.</summary>
    private static DialPlate Pane => new(Lit.WithAlpha(0x30), Lit.WithAlpha(0x22), Rim2, 1);
    private static DialPlate Read => new(Lit.WithAlpha(0x14), Lit.WithAlpha(0x14), null, 0);

    // ── The room ───────────────────────────────────────────────────────────

    private static void Around(TouchArt a, LabScene s, LabTouch on)
    {
        var p = a.P;
        var (w, down) = (p.Width, Extra(p));
        float Top(float x) => 3 + x * 0.034f * 800 / w;
        float Foot(float x) => 364 + down - x * 0.055f * 800 / w;
        a.Layer("lab", s.Look, b =>
        {
            var c = b.A.Canvas;
            c.Save();
            c.Scale(w / W);
            Room(c, p.Height * W / w);
            c.Restore();
            using var sheet = new SKPath();
            sheet.AddPoly([new(0, Top(0)), new(w, Top(w)), new(w, Foot(w)), new(0, Foot(0))], true);
            using (var light = new SKPaint { Shader = PixelArt.LinearGradient(new(0, 0), new(w, 0), [Sheet.WithAlpha(0xD2), Sheet.WithAlpha(0x8C), Sheet.WithAlpha(0x5A)], [0, 0.55f, 1], SKShaderTileMode.Clamp, steps: 64) })
                c.DrawPath(sheet, light);
            c.Save();
            c.ClipPath(sheet);
            var sprite = Sprite(s.Look, on.Sprites, b.Board.Arrived);
            var (cx, floor) = (MidOf(p), 335 + down);
            if (sprite is not null)
            {
                using var ghost = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(Lit, SKBlendMode.SrcIn), Color = SKColors.White.WithAlpha(0x34) };
                var from = ChipArt.Bounds(sprite);
                var step = MathF.Max(1, MathF.Floor(MathF.Min(5, 330f / MathF.Max(from.Width, from.Height))));
                var (gw, gh) = (from.Width * step, from.Height * step);
                c.DrawImage(SpriteImages.Of(sprite), from, SKRect.Create(MathF.Round(cx + 85 - gw / 2), MathF.Round(186 + down / 2 - gh / 2), gw, gh), ChipArt.Nearest, ghost);
            }
            // Scanlines over all of it: a lit line, then a darker gap.
            for (var y = 2f; y < p.Height; y += 3)
            {
                b.A.Rect(0, y, w, y + 1, Lit.WithAlpha(0x16));
                b.A.Rect(0, y + 1, w, y + 3, ShadowInk.WithAlpha(0x28));
            }
            c.Restore();
            foreach (var edge in (Func<float, float>[])[Top, Foot])
            {
                using var halo = new SKPaint { Color = Lit.WithAlpha(0x30), StrokeWidth = 5, Style = SKPaintStyle.Stroke, IsAntialias = !PixelArt.On };
                using var line = new SKPaint { Color = Lit.WithAlpha(0xE6), StrokeWidth = 1, Style = SKPaintStyle.Stroke, IsAntialias = !PixelArt.On };
                c.DrawLinePx(new(0, edge(0)), new(w, edge(w)), halo);
                c.DrawLinePx(new(0, edge(0)), new(w, edge(w)), line);
            }
            c.Save();
            c.Translate(cx, floor);
            c.Scale(82f / 240);
            Platform(c, 0, 0);
            c.Restore();
            if (sprite is not null) SlantFile.Stand(b, sprite, cx, floor - 22, 184, 179 + down * 0.6f, null, 7);
        });
    }

    /// <summary>The middle of the room between the facts and what is done.</summary>
    private static float MidOf(TouchPage p) => (EndOf(p) + p.Width - 194) / 2;

    private static void PageTabs(TouchArt b, LabScene s, LabTouch on)
    {
        var foot = b.P.Height;
        float From(float x) => 43 + x * 0.02f;
        float To(float x) => foot - 6 - x * 0.03f;
        for (var i = 0; i < s.Pages.Count; i++)
        {
            var (to, r, c) = (i, i / 2, i % 2);
            var left = 3 + c * 63f;
            var spot = new Spot(left, left + (c == 0 ? 60 : 55), x => From(x) + (To(x) - From(x)) * r / 4, x => From(x) + (To(x) - From(x)) * (r + 1) / 4 - Gap);
            var open = i == s.Page;
            b.A.Plate(spot.Shape, open ? DialPlate.Gloss : Pane, shadow: open);
            var (ink, shade) = (open ? DialTone.Current.Ink : PksmPaint.Mix(Lit, Ink, 0.7f), open ? SaveDial.Under : ShadowInk);
            SaveDial.Icon(b.A, PageIcons[i], spot.X, spot.Y - 11, ink, 1);
            b.A.Text(i == 6 ? "Form" : s.Pages[i].Name, spot.X + 1, spot.Y + 15, ink, align: SKTextAlign.Center, shade: shade);
            b.Hit(spot.Shape, open ? null : () => on.Page(to));
        }
    }

    private static void Who(TouchArt b, LabScene s, LabTouch on, float end)
    {
        var a = b.A;
        a.Plate([new(X0, 17), new(X0 + 54, 17), new(X0 + 62, 26), new(X0 + 54, 35), new(X0, 35)], DialPlate.Flat(Dark));
        a.Text($"No. {s.Species:000}", X0 + 7, 27, Ink);
        var art = AutopilotArt.Game(s.Game, b.Board.Arrived);
        var until = end - 66 - (art is null ? 0 : 22);
        var (name, size) = TouchArt.Sized(s.Name, until - X0 - 70);
        a.Text(name, X0 + 70, 26, Ink, size, shade: ShadowInk);
        if (art is not null) a.Canvas.DrawImage(SpriteImages.Of(art), SKRect.Create(ChipArt.Round(X0 + 78 + ChipArt.Measure(name, size)), 16, 18, 18), ChipArt.Soft);
        var x = X0;
        foreach (var type in s.Types.Distinct())
        {
            var word = TypeFacts.Name(type).ToUpperInvariant();
            var w = ChipArt.Measure(word) + 22;
            var color = InfoKit.TypeColor(type).ToSKColor();
            a.Rect(x, 44, x + w, 58, PksmPaint.Mix(color, SKColors.Black, 0.12f));
            a.Rect(x, 44, x + 12, 58, PksmPaint.Mix(color, SKColors.White, 0.25f));
            a.Text(word, x + 17, 52, Ink, shade: ShadowInk);
            x += w + 4;
        }
        a.Text($"Lv. {s.Level}", x + 4, 52, Ink, shade: ShadowInk);
        if (on.Check is not null)
        {
            DialPoint[] verdict = [new(end - 62, 21, 1), new(end, 21, 1), new(end, 61, 1), new(end - 62, 61, 1)];
            a.Plate(verdict, s.Legal switch { true => TouchArt.Fine, false => TouchArt.Danger, _ => Read });
            a.Text(s.Legal switch { true => "Legal", false => "Illegal", _ => "..." }, end - 30, 42, s.Legal switch { true => TouchArt.FineInk, false => TouchArt.DangerInk, _ => SoftCold }, align: SKTextAlign.Center, shade: ShadowInk);
            if (s.Legal is not null) b.Hit(new SKRect(end - 63, 20, end + 1, 62), on.Check);
        }
        if (!s.CryShown) return;
        DialPoint[] cry = [new(end + 4, 21, 1), new(end + 46, 21, 1), new(end + 46, 63, 1), new(end + 4, 63, 1)];
        a.Plate(cry, s.CryPlaying ? DialPlate.Gloss : Pane);
        SaveDial.Icon(a, "art_cry", end + 25.5f, 42, s.CryPlaying ? DialTone.Current.Ink : Ink, 1);
        b.Hit(cry, on.Cry);
    }

    // ── What can be done with it ───────────────────────────────────────────

    private static void Deeds(TouchArt a, LabScene s, LabTouch on)
    {
        var (w, down) = (a.P.Width, Extra(a.P));
        var from = 58 + MathF.Round(down * 0.6f);
        a.Layer("deeds", string.Join('|', s.Tools), b =>
        {
            for (var i = 0; i < s.Tools.Count; i++)
            {
                var (key, icon, label) = s.Tools[i];
                var y = from + i * 51;
                DialPoint[] tag = [new(w - 192, y + 24), new(w - 174, y), new(w + 4, y), new(w + 4, y + 47), new(w - 174, y + 47)];
                b.A.Plate(tag, Dark2);
                SaveDial.Icon(b.A, IconOf(icon), w - 153, y + 24, Ink, 1);
                var (word, size) = TouchArt.Sized(label, 128);
                b.A.Text(word, w - 132, y + 25, Ink, size, shade: ShadowInk);
                b.Hit(new SKRect(w - 186, y - 1, w + 4, y + 49), () => on.Do(key));
            }
        }, new(w - 200, from - 6, w + 1, from + 4 * 51 + 4));
        for (var i = 0; i < s.Tools.Count; i++) on.Stops[s.Tools[i].Key] = new(w - 188, from + i * 51, w - 2, from + 47 + i * 51);
        var top = 286 + down;
        on.Stops["save"] = new(w - 106, top, w - 2, top + 60);
        a.Layer("ends", (on.Undo is null, on.Save is null), b =>
        {
            var t = DialTone.Current;
            DialPoint[] undo = [new(w - 202, top + 30), new(w - 180, top), new(w - 90, top), new(w - 112, top + 30), new(w - 90, top + 60), new(w - 180, top + 60)];
            DialPoint[] save = [new(w - 106, top + 30), new(w - 84, top), new(w + 4, top), new(w + 4, top + 60), new(w - 84, top + 60)];
            b.A.Plate(undo, on.Undo is null ? Dark2 with { Line = Rim2.WithAlpha(0x60) } : Dark2);
            b.A.Text("Undo", w - 149, top + 31, on.Undo is null ? Ink.WithAlpha(0x5A) : Ink, 24, SKTextAlign.Center, on.Undo is null ? null : ShadowInk);
            b.A.Plate(save, on.Save is null ? Dark2 with { Line = Rim2.WithAlpha(0x60) } : DialPlate.Gloss, shadow: on.Save is not null);
            b.A.Text("Save", w - 47, top + 31, on.Save is null ? Ink.WithAlpha(0x5A) : t.Ink, 24, SKTextAlign.Center, on.Save is null ? null : SaveDial.Under);
            if (on.Undo is not null) b.Hit(new SKRect(w - 198, top, w - 108, top + 60), on.Undo);
            if (on.Save is not null) b.Hit(new SKRect(w - 104, top, w + 4, top + 60), on.Save);
        }, new(w - 208, top - 4, w + 1, top + 66));
    }

    private static string IconOf(string tool) => tool switch
    {
        "profile" => "art_card", "map" => "art_origin", "records" => "art_records", "egg" => "art_egg", _ => "px_" + tool,
    };
}

// What each page of the lab says for two thumbs: cells between the pages and the Pokémon.
internal static partial class EditorLab
{
    private readonly record struct Fact(string Key, Action<TouchArt, Spot> Paint);

    /// <summary>The page's cells, laid out in rows of equal height; a row counts for more when it holds a picture.</summary>
    private static List<(Spot, Action<TouchArt, Spot>, string)> Lines(LabScene s, LabTouch on, float end, TouchPage p)
    {
        var rows = new List<(float Weight, (float From, float To, Fact Fact)[] Cells)>();
        void Row(float weight, params (float, float, Fact)[] cells) => rows.Add((weight, cells));
        void Whole(Fact fact, float weight = 1) => Row(weight, (0, 1, fact));
        void Pair(Fact left, Fact right) => Row(1, (0, 0.46f, left), (0.46f, 1, right));
        // Two by two; what is left over takes the whole row.
        void Pairs(IReadOnlyList<Fact> facts) { for (var i = 0; i < facts.Count; i += 2) { if (i + 1 < facts.Count) Pair(facts[i], facts[i + 1]); else Whole(facts[i]); } }

        Fact Field(LabField f, string note = "") => new(f.Key, (b, at) => Value(b, at, f, note, on));
        Fact Flip(string key, string label, bool lit) => new(key, (b, at) =>
        {
            b.A.Plate(at.Shape, Pane);
            b.A.Text(ChipArt.Fit(label, at.Right - at.Left - 64), at.Left + 8, at.Y + 1, SoftCold, shade: ShadowInk);
            b.Chip(at.Right - 8, at.Y, lit);
            b.Hit(at.Shape, () => on.Do(key));
        });

        if (s.Empty is { } empty) Whole(new("", (b, at) =>
        {
            var y = at.Y - 20;
            foreach (var line in TouchArt.Words(empty, at.Right - at.Left - 24, 6)) { b.A.Text(line, at.Left + 12, y, Ink, shade: ShadowInk); y += 16; }
        }), 2);

        switch (s.Content)
        {
            case LabInfo { Fields.Count: > 0 } page:
                LabField Of(string key) => page.Fields.First(f => f.Key == key);
                Pair(Field(Of("nickname")), Field(Of("ball")));
                Pair(Field(Of("species")), on.Gender == 2 ? Field(Of("gender")) : new("gender", (b, at) => Genders(b, at, on)));
                Pair(Field(Of("level")), Field(Of("friendship")));
                Whole(Field(Of("nature")));
                // Generations 1 and 2 have no abilities.
                var ability = Of("ability");
                Pair(Field(ability.Value.StartsWith("#-", StringComparison.Ordinal) ? ability with { Value = "None" } : ability), Field(Of("ot")));
                Pair(Field(Of("item")), Flip("shiny", "Shiny", Of("shiny").Gold));
                break;

            case LabStats page:
                Row(0.4f, (0, 1, new("", (b, at) => StatHeads(b, at, page))));
                for (var i = 0; i < 6; i++)
                {
                    var stat = i;
                    Row(1, (0, 0.36f, new("", (b, at) => StatName(b, at, page, stat))),
                        (0.36f, 0.58f, new($"iv{i}", (b, at) => Number(b, at, page.Iv[stat].ToString(), on, $"iv{stat}"))),
                        (0.58f, 0.82f, new($"ev{i}", (b, at) => Number(b, at, page.Ev[stat].ToString(), on, $"ev{stat}"))),
                        (0.82f, 1, new("", (b, at) => b.A.Text(page.Stat is { Count: 6 } have ? have[stat].ToString() : "-", at.Right - 4, at.Y + 1, Ink, 24, SKTextAlign.Right, ShadowInk))));
                }
                Row(0.45f, (0, 1, new("", (b, at) =>
                {
                    float At(float share) => at.Left + (at.Right - at.Left) * share;
                    b.A.Text("Total", at.Left + 8, at.Y, SoftCold, shade: ShadowInk);
                    foreach (var (sum, x, align) in ((string, float, SKTextAlign)[])[(page.Base.Sum().ToString(), At(0.345f), SKTextAlign.Right), (page.Iv.Sum().ToString(), At(0.47f), SKTextAlign.Center), (page.Ev.Sum().ToString(), At(0.70f), SKTextAlign.Center), (page.Stat is { Count: 6 } all ? all.Sum().ToString() : "-", at.Right - 4, SKTextAlign.Right)])
                        b.A.Text(sum, x, at.Y, Ink, align: align, shade: ShadowInk);
                })));
                break;

            case LabMoves page:
                foreach (var move in page.Moves) Whole(new(move.Key, (b, at) => Move(b, at, move, on)));
                break;

            case LabMet page:
                Whole(new("game", (b, at) =>
                {
                    b.A.Plate(at.Shape, Pane);
                    var x = at.Left + 8;
                    var side = MathF.Min(36, at.Tall - 6);
                    if (AutopilotArt.Game(page.Game, b.Board.Arrived) is { } art) { b.A.Canvas.DrawImage(SpriteImages.Of(art), SKRect.Create(ChipArt.Round(x), at.Y - side / 2, side, side), ChipArt.Soft); x += side + 8; }
                    Say(b, at, x, at.Right - 8, "Origin game", page.Game);
                    b.Hit(at.Shape, () => on.Do("game"));
                }), 1.1f);
                Pair(Field(new("language", "Language", page.Language)), Field(new("metlevel", "Met level", page.MetLevel.ToString())));
                Whole(Field(page.Rows.First(f => f.Key == "metloc")));
                Pair(Field(page.Rows.First(f => f.Key == "metdate")), Flip("fateful", "Fateful", page.Fateful));
                if (page.Rows.FirstOrDefault(f => f.Key == "eggloc") is { } place) Whole(Field(place));
                var egg = new List<Fact>();
                if (page.Rows.FirstOrDefault(f => f.Key == "eggdate") is { } date) egg.Add(Field(date));
                if (page.WasEgg is { } hatched) egg.Add(Flip("wasegg", "From an egg", hatched));
                Pairs(egg);
                Pair(Field(page.Rows.First(f => f.Key == "tid")), Field(page.Rows.First(f => f.Key == "sid")));
                break;

            case LabPotential page:
                if (page.Trained is { } trained)
                {
                    Pairs([.. Enumerable.Range(0, 6).Select(i => Flip($"hyper{i}", StatNames[i], trained[i]))]);
                    Row(0.5f, (0, 1, new("", (b, at) => b.A.Text("Hyper trained: counts as a perfect IV in battle.", at.Left + 8, at.Y, SoftCold, shade: ShadowInk))));
                }
                foreach (var row in page.Rows) Whole(Field(row));
                break;

            case LabAwards page:
                // The ribbons themselves have the room above.
                if (page.Rows.FirstOrDefault(f => f.Key == "title") is { } title) Whole(Field(title));
                Pairs([.. page.Rows.Where(f => f.Key != "title").Select(f => Field(f))]);
                break;

            case LabForm page:
                Row(2.2f, (0, 0.5f, new("normal", (b, at) => Look(b, at, page.Normal, "Normal", !page.IsShiny, "normal", on))), (0.5f, 1, new("shiny", (b, at) => Look(b, at, page.Shiny, page.ShinyName, page.IsShiny, "shiny", on))));
                foreach (var row in page.Rows) Whole(Field(row, row.Key switch { "mint" => "Its stats follow this nature", "pid" => "Decides whether it is shiny", _ => "" }));
                break;

            case LabTrainers page:
                Whole(Field(new("ot", "Original trainer", page.Ot)));
                Pairs([.. page.OtRows.Select(f => Field(f))]);
                if (!page.HasHandler) break;
                Whole(Field(new("handler", "Handling trainer", page.Handler.Length > 0 ? page.Handler : "Never traded")), 1.1f);
                Pairs([.. page.HandlerRows.Select(f => Field(f))]);
                break;
        }

        var made = new List<(Spot, Action<TouchArt, Spot>, string)>();
        if (rows.Count == 0) return made;
        var down = Extra(p);
        var whole = 293 + down;
        var total = rows.Sum(r => r.Weight);
        // A few facts don't stretch over the whole screen.
        var pitch = MathF.Min(whole / total, s.Content is LabMoves ? 80 : MathF.Max(64, whole / 6));
        var foot = s.Content is LabAwards { Ribbons.Count: > 0 };
        var start = foot ? whole - pitch * total : 0;
        float Edge(float x, float at) => 61 + x * 0.012f + (293 + down - x * 0.042f) * (start + at) / whole;
        var y = 0f;
        foreach (var (weight, cells) in rows)
        {
            var (from, to) = (y, y + weight * pitch);
            var line = new Spot(X0, end, x => Edge(x, from), x => Edge(x, to) - Gap);
            foreach (var (left, right, fact) in cells) made.Add((line.Part(left, right), fact.Paint, fact.Key));
            y = to;
        }
        return made;
    }

    // ── The cells ──────────────────────────────────────────────────────────

    /// <summary>A name over what it says.</summary>
    private static void Say(TouchArt b, Spot at, float left, float right, string label, string value, bool gold = false)
    {
        // On a full page the rows are low.
        var low = at.Tall < 42;
        var (text, size) = TouchArt.Sized(value, right - left, low ? 16 : 24);
        b.A.Text(ChipArt.Fit(label, right - left), left, at.Y - (low ? 10 : 14), SoftCold, shade: ShadowInk);
        b.A.Text(text, left, at.Y + (low ? 7 : 6), gold ? Yel : Ink, size, shade: ShadowInk);
    }

    private static void Value(TouchArt b, Spot at, LabField f, string note, LabTouch on)
    {
        b.A.Plate(at.Shape, Pane);
        var right = at.Right - 6;
        // The nature's two stats stand where the next column begins.
        if (f.Up is not null || f.Down is not null)
        {
            var x = at.Left + (at.Right - at.Left) * 0.5f;
            right = x - 6;
            foreach (var (word, up) in ((string?, bool)[])[(f.Up, true), (f.Down, false)])
            {
                if (word is null) continue;
                var ink = up ? Up : Down;
                for (var j = 0; j < 8; j++) { var half = up ? j / 2 + 1 : (7 - j) / 2 + 1; b.A.Rect(x + 5 - half, at.Y - 5 + j, x + 5 + half, at.Y - 4 + j, ink); }
                b.A.Text(word, x + 15, at.Y, ink, shade: ShadowInk);
                x += 48;
            }
        }
        if (note.Length > 0 && ChipArt.Measure(f.Label) + ChipArt.Measure(note) + 24 < at.Right - at.Left)
            b.A.Text(note, at.Right - 8, at.Y - 14, SoftCold, align: SKTextAlign.Right, shade: ShadowInk);
        if (SymbolArt.Split(f.Value) is { } sign) Say(b, at, at.Left + 8, right, f.Label, sign.Text, f.Gold);
        else Say(b, at, at.Left + 8, right, f.Label, f.Value, f.Gold);
        if (f.Key.Length > 0) b.Hit(at.Shape, () => on.Do(f.Key));
    }

    private static void Genders(TouchArt b, Spot at, LabTouch on)
    {
        b.A.Plate(at.Shape, Read);
        b.A.Text("Gender", at.Left + 8, at.Y + 1, SoftCold, shade: ShadowInk);
        for (var i = 0; i < 2; i++)
        {
            var (gender, left) = (i, at.Right - 91 + i * 47);
            var spot = at with { Left = left, Right = left + 44 };
            var lit = on.Gender == i;
            b.A.Plate(spot.Shape, lit ? DialPlate.Gloss : Pane, shadow: lit);
            SaveDial.Icon(b.A, i == 0 ? "art_male" : "art_female", spot.X, spot.Y, lit ? DialTone.Current.Ink : Ink, 1);
            b.Hit(spot.Shape, lit ? null : () => on.Sex(gender));
        }
        // On its name: all three, for a species that has none.
        b.Hit((at with { Right = at.Right - 93 }).Shape, () => on.Do("gender"));
    }

    private static void StatHeads(TouchArt b, Spot at, LabStats page)
    {
        float At(float share) => at.Left + (at.Right - at.Left) * share;
        b.A.Text("Base", At(0.345f), at.Y + 1, SoftCold, align: SKTextAlign.Right, shade: ShadowInk);
        b.A.Text(page.IvHead, At(0.47f), at.Y + 1, SoftCold, align: SKTextAlign.Center, shade: ShadowInk);
        b.A.Text(page.EvHead, At(0.70f), at.Y + 1, SoftCold, align: SKTextAlign.Center, shade: ShadowInk);
        b.A.Text("Stat", at.Right - 4, at.Y + 1, SoftCold, align: SKTextAlign.Right, shade: ShadowInk);
    }

    private static void StatName(TouchArt b, Spot at, LabStats page, int stat)
    {
        b.A.Plate((at with { Right = EndOf(b.P) }).Shape, Read);
        var number = page.Base[stat].ToString();
        b.A.Text(number, at.Right - 2, at.Y + 1, SoftCold, align: SKTextAlign.Right, shade: ShadowInk);
        var (word, size) = TouchArt.Sized(StatNames[stat], at.Right - at.Left - 14 - 26, 16);
        b.A.Text(word, at.Left + 8, at.Y + 1, page.Up == stat ? Up : page.Down == stat ? Down : Ink, size, shade: ShadowInk);
    }

    private static void Number(TouchArt b, Spot at, string value, LabTouch on, string key)
    {
        b.A.Plate(at.Shape, Pane);
        b.A.Text(value, at.X + 1, at.Y + 1, Ink, 24, SKTextAlign.Center, ShadowInk);
        b.Hit(at.Shape, () => on.Do(key));
    }

    /// <summary>The stats as a shape of light over the Pokémon: HP on top, then Attack, Defense, Speed, Sp. Def and Sp. Atk.</summary>
    private static void Shape(TouchArt b, LabStats page, float x)
    {
        const float mid = 94, reach = 33;
        int[] order = [0, 1, 2, 5, 4, 3];
        var values = page.Stat is { Count: 6 } have ? have : page.Base;
        var scale = MathF.Max(values.Max(), 160);
        SKPoint At(int corner, float r) => new(x + r * MathF.Cos(MathF.PI / 180 * (-90 + 60 * corner)), mid + r * MathF.Sin(MathF.PI / 180 * (-90 + 60 * corner)));
        var c = b.A.Canvas;
        using (var web = new SKPaint { Color = Lit.WithAlpha(0x70), Style = SKPaintStyle.Stroke, StrokeWidth = 1, IsAntialias = !PixelArt.On })
        {
            foreach (var r in (float[])[reach, reach / 2])
            {
                using var ring = Path([.. Enumerable.Range(0, 6).Select(i => At(i, r))]);
                c.DrawPathPx(ring, web);
            }
            for (var i = 0; i < 6; i++) c.DrawLinePx(new(x, mid), At(i, reach), web);
        }
        using (var shape = Path([.. order.Select((stat, corner) => At(corner, reach * Math.Clamp(values[stat] / scale, 0.08f, 1)))]))
        using (var fill = new SKPaint { Color = Lit.WithAlpha(0x96), IsAntialias = !PixelArt.On })
        using (var rim = new SKPaint { Color = Ink, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f, IsAntialias = !PixelArt.On })
        {
            c.DrawPath(shape, fill);
            c.DrawPathPx(shape, rim);
        }
        for (var corner = 0; corner < 6; corner++)
        {
            var (stat, at) = (order[corner], At(corner, reach + 7));
            b.A.Text(StatShort[stat], at.X, at.Y + (corner == 0 ? -1 : corner == 3 ? 3 : 0), page.Up == stat ? Up : page.Down == stat ? Down : SoftCold,
                align: corner is 0 or 3 ? SKTextAlign.Center : corner < 3 ? SKTextAlign.Left : SKTextAlign.Right, shade: ShadowInk);
        }
        if (page.Hidden is { } hidden) b.A.Text($"Hidden Power {hidden}", x, 35, Ink, align: SKTextAlign.Center, shade: ShadowInk);
    }

    private static void Move(TouchArt b, Spot at, LabMove move, LabTouch on)
    {
        var a = b.A;
        a.Plate(at.Shape, Pane);
        b.Hit(at.Shape, () => on.Do(move.Key));
        var x = at.Left + 8;
        if (move.Facts is not { } facts) { a.Text(move.Name, x, at.Y + 1, SoftCold, 24, shade: ShadowInk); return; }
        var y = at.Y - 24;
        x = a.TypeTag(facts.Type, x, y - 7) + 8;
        var pp = $"PP {facts.PP}";
        a.Text(pp, at.Right - 8, y + 1, Ink, align: SKTextAlign.Right, shade: ShadowInk);
        var (name, size) = TouchArt.Sized(move.Name, at.Right - 16 - ChipArt.Measure(pp) - x);
        a.Text(name, x, y + 1, Ink, size, shade: ShadowInk);
        x = at.Left + 8;
        foreach (var (label, value) in ((string, string)[])[(facts.Category.ToString(), ""), ("Power", facts.Power > 0 ? facts.Power.ToString() : "-"), ("Accuracy", facts.Accuracy > 0 ? facts.Accuracy.ToString() : "-")])
        {
            a.Text(label, x, at.Y - 5, value.Length > 0 ? SoftCold : Ink, shade: ShadowInk);
            x += ChipArt.Measure(label) + 6;
            if (value.Length > 0) a.Text(value, x, at.Y - 5, Ink, shade: ShadowInk);
            x += ChipArt.Measure(value) + 14;
        }
        var line = at.Y + 11;
        foreach (var words in TouchArt.Words(facts.Effect ?? "", at.Right - at.Left - 16, at.Tall > 62 ? 2 : 1)) { a.Text(words, at.Left + 8, line, SoftCold, shade: ShadowInk); line += 13; }
    }

    private static void Look(TouchArt b, Spot at, SpriteLook look, string name, bool lit, string key, LabTouch on)
    {
        b.A.Plate(at.Shape, lit ? DialPlate.Gloss : Pane, shadow: lit);
        if (Sprite(look, on.Sprites, b.Board.Arrived) is { } sprite) SlantFile.Stand(b, sprite, at.X, at.Y + at.Tall / 2 - 24, at.Right - at.Left - 16, at.Tall - 34, null, 3);
        b.A.Text(name, at.X, at.Y + at.Tall / 2 - 13, lit ? DialTone.Current.Ink : Ink, align: SKTextAlign.Center, shade: lit ? SaveDial.Under : ShadowInk);
        // Shiny again opens its kinds, where the format knows them.
        if (!lit || key == "shiny") b.Hit(at.Shape, () => on.Do(key));
    }

    // ── The ribbons ────────────────────────────────────────────────────────

    /// <summary>Each by its name, lit when it has it: one touch gives or takes it.</summary>
    private static void Ribbons(TouchArt a, LabAwards page, LabTouch on, float end, float foot)
    {
        const float pitch = 47;
        var right = end - SlantList.ThumbWide - 9;
        var wide = (right - X0 + Gap) / TouchRibbons;
        var upright = new SlantPage(a.P) { K = 0 };
        var rows = new SlantRows(_ => X0, _ => right, 66, foot, (page.Ribbons.Count + TouchRibbons - 1) / TouchRibbons, pitch, row => (on.Made, row), (b, row, y) =>
        {
            for (var i = row * TouchRibbons; i < Math.Min(page.Ribbons.Count, (row + 1) * TouchRibbons); i++)
            {
                var (ribbon, key) = (page.Ribbons[i], $"ribbon{i}");
                var left = X0 + i % TouchRibbons * wide;
                var spot = new Spot(left, left + wide - Gap, _ => y, _ => y + pitch - Gap);
                var has = ribbon.Value != 0;
                b.A.Plate(spot.Shape, ribbon.ReadOnly ? Read : has ? DialPlate.Gloss : Pane);
                if (Art(ribbon.Art) is { } art)
                {
                    using var dim = has ? null : new SKPaint { Color = SKColors.White.WithAlpha(0x82) };
                    var image = SpriteImages.Of(art);
                    b.A.Canvas.DrawImage(image, new SKRect(0, 0, art.Width, art.Height), SKRect.Create(ChipArt.Round(left + 4), y + 6, 32, 32), ChipArt.Soft, dim);
                }
                var (ink, shade) = has && !ribbon.ReadOnly ? (DialTone.Current.Ink, SaveDial.Under) : (has ? Ink : SoftCold, ShadowInk);
                var room = wide - Gap - 44 - (ribbon.Max > 1 && has ? 22 : 0);
                var lines = TouchArt.Words(ribbon.Name, room, 2);
                for (var j = 0; j < lines.Count; j++) b.A.Text(lines[j], left + 40, y + 23 + (j - (lines.Count - 1) / 2f) * 15, ink, shade: shade);
                if (ribbon.Max > 1 && has) b.A.Text(ribbon.Value.ToString(), spot.Right - 5, y + 23, ink, align: SKTextAlign.Right, shade: shade);
                b.Hit(spot.Shape, () => on.Do(key));
            }
        }) { Tail = 4 };
        var at = on.Cursor.StartsWith("ribbon", StringComparison.Ordinal) && int.TryParse(on.Cursor.AsSpan(6), out var index) ? index : -1;
        if (on.Reveal && at >= 0) on.Ribbons.Reveal(rows, at / TouchRibbons);
        on.Ribbons.Paint(a, upright, rows);
        // For the pad: the ribbon it is on, or the first in sight, from anywhere else.
        var there = at >= 0 ? at : Math.Min(page.Ribbons.Count - 1, (int)MathF.Ceiling(on.Ribbons.Offset / pitch) * TouchRibbons);
        var top = 66 + there / TouchRibbons * pitch - on.Ribbons.Offset;
        var x0 = X0 + there % TouchRibbons * wide;
        on.Stops[$"ribbon{there}"] = new(x0, top, x0 + wide - Gap, top + pitch - Gap);
    }
}
