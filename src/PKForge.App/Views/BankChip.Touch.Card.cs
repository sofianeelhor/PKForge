using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>What a touch on the Pokémon's file does; null where it does nothing now.</summary>
internal sealed record BankCardActs(Action? Cry = null, Action? Check = null, Action<int>? Tab = null, Action? Shiny = null, Action? Female = null, Action<int>? Wear = null);

/// <summary>The boxes on the map: by group when there are some, the open one, and the one a hand is over.</summary>
internal sealed record BankMap(IReadOnlyList<BankBoxSection> Runs, IReadOnlyList<ChipBox> Boxes, IReadOnlySet<int> Locked, int Open, int Hot, int Held, bool Adds);

// The Pokémon's file on the page for two thumbs, and what else takes its place: those chosen, the boxes, a menu.
internal sealed partial class BankChip
{
    // ── Its grounds ────────────────────────────────────────────────────────

    /// <summary>The card down to the screen's foot, its lower part darker from a height on.</summary>
    private static void Grounds(ChipArt a, BankLean l, float? split, IReadOnlyList<SKColor>? types = null, float volume = 0)
    {
        var all = l.Filed(0, l.Width, -4, l.Height + 4, 0);
        a.Plate(all, DialPlate.Flat(High));
        var foot = split ?? l.Height + 4;
        if (types is { Count: > 0 })
        {
            a.Canvas.Save();
            using (var sight = DialArt.Path(l.Filed(0, l.Width, -4, foot, 0))) a.Canvas.ClipPath(sight);
            a.HeadBeamsOf(l.E, -14, foot, types, MathF.Max(DialArt.AtRest, volume));
            a.Canvas.Restore();
        }
        if (split is { } line)
        {
            a.Plate(l.Filed(0, l.Width, line, l.Height + 4, 0), DialPlate.Flat(Low));
        }
        a.Plate(l.Filed(-4, 0, -4, l.Height + 4, 0), DialPlate.Flat(D.Light ? D.Edge : new SKColor(150, 178, 222)));
    }

    /// <summary>A line across the card.</summary>
    private static void Line(ChipArt a, BankLean l, float y) => a.Rect(l.E(y), y, l.Width, y + 1, D.Light ? D.Edge : new SKColor(150, 178, 222));

    /// <summary>How far right a plate between two heights may reach at its foot: clear of the column all the way up.</summary>
    private static float Room(BankLean l, float top, float bottom)
    {
        float Column(float y)
        {
            var i = Math.Clamp((int)(y / l.ColumnPitch), 0, 5);
            var (from, foot) = (4 + i * l.ColumnPitch, (i + 1) * l.ColumnPitch);
            return l.Width - 94 + 18 * Math.Clamp((foot - y) / (foot - from), 0, 1);
        }
        var most = Column(bottom);
        for (var i = 1; i <= 6; i++)
            if (i * l.ColumnPitch is var foot && foot > top && foot < bottom) most = MathF.Min(most, Column(foot - 0.1f) - (bottom - foot) * l.Slope);
        return most - 4;
    }

    /// <summary>The name of what the card holds, on its iced plate.</summary>
    private static void Heading(ChipArt a, BankLean l, string text, float less = 0)
    {
        var room = Room(l, 4, 40) - l.E(40) - 10 - 30 - less;
        var size = ChipArt.Measure(text, 24) <= room ? 24 : 12;
        text = ChipArt.Fit(text, room, size);
        a.Plate(l.Filed(10, 10 + ChipArt.Measure(text, size) + 28, 4, 40), DialPlate.Gloss, shadow: true);
        a.Text(text, l.E(22) + 23, 23, D.Ink, size, shade: SaveDial.Under);
    }

    private static SKRect Whole(BankLean l) => new(l.E(l.Height) - 6, 0, l.Width + 1, l.Height + 1);

    // ── The Pokémon ────────────────────────────────────────────────────────

    /// <summary>The Pokémon before its types' colours, and what is said of it.</summary>
    /// <param name="said">What letting go does, in place of its name.</param>
    /// <param name="cry">Seconds since its cry began, or null.</param>
    /// <param name="aimed">A pad's cursor is in the file: the sprite it is on is ringed.</param>
    internal void TouchFile(TouchArt a, BankLean l, BankScene s, BankSaid? said, float? cry, BankCardActs acts, RowSheet sheet, bool aimed)
    {
        if (s.Shown is not { } shown) return;
        var summary = shown.Summary;
        void Head(TouchArt b, Roar roar) => With(b, () => Crown(b, l, s, shown, said, roar, acts));
        if (cry is null) a.Layer("head", (shown.Entry, summary, StageLook(s), s.HasCry, said, acts.Check is null, acts.Cry is null), b => Head(b, default), new(l.E(l.Split) - 6, 0, l.Width + 1, l.Split + 1));
        else Head(a, new Roar(cry));
        a.Layer("body", (shown.Entry, summary, shown.Dex.Lines, s.Tab, acts.Tab is null), b => With(b, () =>
        {
            b.A.Plate(l.Filed(0, l.Width, l.Split, l.Height + 4, 0), DialPlate.Flat(Low));
            b.A.Plate(l.Filed(-4, 0, l.Split, l.Height + 4, 0), DialPlate.Flat(D.Light ? D.Edge : new SKColor(150, 178, 222)));
            Tabs(b, l, s.Tab, acts.Tab);
            switch (s.Tab)
            {
                case 0: Facts(b.A, l, summary, BankMonCard.GameOf(shown.Entry.Info), shown.Dex); break;
                case 1 when summary is not null: Numbers(b.A, l, summary); break;
                case 2 when summary is not null: Moves(b.A, l, summary); break;
            }
        }), new(l.E(l.Height) - 6, l.Split, l.Width + 1, l.Height + 1));
        if (s is { Tab: BankMonCard.SpritesTab, Picker: { } picker }) Wardrobe(a, l, s, shown, picker, acts, sheet, aimed);
    }

    private void Crown(TouchArt b, BankLean l, BankScene s, BankMonCard.Shown shown, BankSaid? said, Roar roar, BankCardActs acts)
    {
        var a = b.A;
        var (info, mon) = (shown.Entry.Info, shown.Summary);
        var egg = mon?.IsEgg == true;
        SKColor[] types = mon is null || egg ? [] : [.. mon.Types.Where(TypeFacts.IsValid).Select(x => InfoKit.TypeColor(x).ToSKColor())];
        Grounds(a, l, l.Split, types, roar.Volume);

        // ── Itself ──
        var tall = MathF.Min(1.6f, l.Split / 196);
        var (cx, feet) = StandOf(l);
        if (egg) EggSprite.Draw(a.Canvas, SKRect.Create(cx - 36 * tall, feet - 84 * tall, 72 * tall, 84 * tall));
        else if (HeroArt(shown, s, out var wears) is not { } sprite) _missing = true;
        else
        {
            var from = ChipArt.Bounds(sprite);
            var step = StepOf(l, from, sprite.Width > 180 || sprite.Height > 180) * (1 + 0.28f * roar.Near);
            a.Canvas.Save();
            a.Canvas.ClipRect(new SKRect(0, 0, l.Width + 1, l.Split));
            a.Picture(SpriteImages.Of(sprite), from, cx + roar.Shake * 1.3f, feet, step, standing: true);
            a.Canvas.Restore();
            if (wears.Shiny && roar.Quiet) a.Glyph(DialArt.Star, cx + from.Width * step / 6 + 4, MathF.Max(60, feet - from.Height * step / 3 + 4), Pksm.ShinyGold);
        }

        if (s.HasCry && acts.Cry is not null)
        {
            Mark(a, l.Width - 116, 22, roar);
            b.Hit(new SKRect(l.Width - 132, 0, l.Width - 82, 46), acts.Cry);
        }

        // ── Who it is ──
        var (no, kind, tags, check) = said is null ? (20f, 36f, 48f, 76f) : (63f, 78f, 88f, 110f);
        if (said is { } tells)
        {
            var one = tells.Small.Length == 0;
            var (top, foot) = (4f, one ? 40f : 50f);
            var room = Room(l, top, foot) - l.E(foot) - 40;
            var size = ChipArt.Measure(tells.Big, 24) <= room ? 24 : 12;
            var big = ChipArt.Fit(tells.Big, room, size);
            var wide = MathF.Max(ChipArt.Measure(big, size), ChipArt.Measure(tells.Small) + 12 * l.Slope * 2);
            a.Plate(l.Filed(6, 6 + wide + 26, top, foot), DialPlate.Gloss, shadow: true);
            if (!one) a.Text(tells.Small, l.E(14) + 16, 14, D.Light ? D.Ink : D.ColdInk, shade: SaveDial.Under);
            a.Text(big, l.E(one ? 22 : 34) + 18, one ? 23 : 35, D.Ink, size, shade: SaveDial.Under);
        }
        if (!egg && info.Species > 0)
        {
            var form = mon?.FormName ?? "";
            var own = BankFilter.IsDefaultNamed(info.Nickname, shown.SpeciesName);
            var species = own && (said is null || said.Value.Big == shown.SpeciesName) ? form.Length > 0 ? $" {form}" : "" : form.Length > 0 ? $" {shown.SpeciesName} ({form})" : $" {shown.SpeciesName}";
            // Clear of the cry's mark.
            a.Text(ChipArt.Fit($"No. {info.Species:000}{species}", l.Width - 134 - l.E(no) - 12), l.E(no) + 12, no, D.Rim, shade: D.Shade);
            if (DexFacts.Default.Genus(info.Species) is { } genus) a.Text(ChipArt.Fit(genus, l.Width - 134 - l.E(kind) - 12), l.E(kind) + 12, kind, Tint, shade: D.Shade);
        }
        if (!egg && mon is not null)
        {
            var tx = l.E(tags + 16) + 12;
            foreach (var type in mon.Types.Where(TypeFacts.IsValid).Take(2)) tx = Tag(a, l, type, tx, tags) + 3;
        }
        // Read a moment after the rest: its place is kept for it.
        if (!egg && mon is not null)
        {
            var tallest = said is null ? 32f : 40f;
            var shape = l.Filed(12, 74, check, check + tallest);
            var plate = mon.Legal switch { true => TouchArt.Fine, false => TouchArt.Danger, _ => DialPlate.Rest };
            a.Plate(shape, acts.Check is null ? plate with { Line = null, Width = 0 } : plate);
            a.Text(mon.Legal switch { true => "Legal", false => "Illegal", _ => "..." }, l.E(check + tallest / 2) + 43, check + tallest / 2 + 1,
                mon.Legal switch { true => TouchArt.FineInk, false => TouchArt.DangerInk, _ => D.Faint }, align: SKTextAlign.Center, shade: D.Shade);
            if (acts.Check is not null) b.Hit(l.Filed(8, 78, check - 5, check + 38, 0), acts.Check);
        }

        // ── Its name and its level, at its feet ──
        var (ny, ly) = (l.Split - 50, l.Split - 22);
        if (said is null)
        {
            var name = egg ? "Egg" : info.Nickname is { Length: > 0 } called ? called : shown.SpeciesName;
            var room = cx - 34 - l.E(ny) - 14;
            var size = ChipArt.Measure(name, 24) <= room ? 24 : 12;
            a.Text(ChipArt.Fit(name, room, size), l.E(ny) + 14, ny + (size > 12 ? 0 : 8), D.Rim, size, shade: D.Shade);
        }
        if (egg) return;
        var level = $"Lv. {mon?.Level ?? info.Level}";
        a.Text(level, l.E(ly) + 14, ly, D.Rim, 24, shade: D.Shade);
        if (mon is not null && MonSummaryView.GenderSign(mon) is { Sign: { } sign } gender)
        {
            var gx = ChipArt.Round(l.E(ly) + 14 + ChipArt.Measure(level, 24)) + 11;
            SymbolArt.Draw(a.Canvas, sign[0], gx + 1, ly + 2, 15, D.Shade);
            SymbolArt.Draw(a.Canvas, sign[0], gx, ly + 1, 15, gender.Ink);
        }
    }

    /// <summary>Where the Pokémon stands in its file: the middle of it, and its feet.</summary>
    private static (float X, float Feet) StandOf(BankLean l) => (l.Width - 147 - (l.Box - 266) * 0.4f, l.Split - 2);

    /// <summary>How large it stands there: whole screen pixels to one of its own; a recent game's model is fitted.</summary>
    private static float StepOf(BankLean l, SKRectI from, bool model)
    {
        var most = MathF.Min(8, MathF.Floor(4 * MathF.Min(1.6f, l.Split / 196) * l.P.Unit / 3));
        var fit = MathF.Min(2 * (l.Width - 80 - StandOf(l).X) * l.P.Unit / from.Width, (l.Split - 40) * l.P.Unit / from.Height);
        return (model ? MathF.Min(fit, most) * 0.9f : Math.Clamp(MathF.Floor(fit), 1, most)) * 3 / l.P.Unit;
    }

    /// <summary>A type's name on its colour, leaning like the page; returns where it ends.</summary>
    private static float Tag(ChipArt a, BankLean l, int type, float x, float y, float wide = 0)
    {
        var (name, c) = (ChipArt.TypeName(type), InfoKit.TypeColor(type).ToSKColor());
        wide = MathF.Max(wide, ChipArt.Measure(name) + 16);
        var lean = 16 * l.Slope;
        a.Plate(DialArt.Lean(x + lean, x + lean + wide, y, y + 16, -lean, 0), DialPlate.Flat(c));
        a.Text(name, x + lean / 2 + wide / 2, y + 8.5f, SKColors.White, align: SKTextAlign.Center, shade: PksmPaint.Mix(c, SKColors.Black, 0.55f));
        return x + wide;
    }

    /// <summary>The artist's sound mark; while it cries its strokes come out one after the other.</summary>
    private static void Mark(ChipArt a, float x, float y, Roar roar)
    {
        if (ChipArt.IconImage("cry") is not { } cry) return;
        var grid = cry.Width / 16;
        var shown = (roar.Quiet ? 3 : roar.Frame / 2 % 4) switch { 0 => 0, 1 => 4, 2 => 8, _ => 13 };
        if (shown == 0) return;
        x = ChipArt.Round(x);
        foreach (var (o, color) in new[] { (1f, D.Shade), (0f, D.Light ? D.ColdInk : SKColors.White) })
        {
            using var tint = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(color, SKBlendMode.SrcIn) };
            a.Canvas.DrawImage(cry, SKRect.Create(2 * grid, 0, shown * grid, 16 * grid), SKRect.Create(x + o, ChipArt.Round(y - 8) + o, shown, 16), ChipArt.Nearest, tint);
        }
    }

    private static void Tabs(TouchArt b, BankLean l, int on, Action<int>? turn)
    {
        var (top, foot) = (l.Split + 1, l.Split + 41);
        var wide = MathF.Min(86, (Room(l, top, foot) - l.E(foot) - 6) / 4);
        for (var i = 0; i < 4; i++)
        {
            var tab = i;
            var shape = l.Filed(6 + i * wide, 3 + (i + 1) * wide, top, foot);
            var look = i == on ? TouchLook.Lit : turn is null ? TouchLook.Off : TouchLook.Cold;
            b.A.Plate(shape, TouchArt.PlateOf(look), shadow: look == TouchLook.Lit);
            b.A.Text(BankMonCard.TabNames[i], l.E((top + foot) / 2) + 4.5f + (i + 0.5f) * wide, (top + foot) / 2 + 1, TouchArt.InkOf(look), align: SKTextAlign.Center, shade: look == TouchLook.Lit ? SaveDial.Under : D.Shade);
            if (turn is not null && i != on) b.Hit(l.Filed(6 + i * wide, 6 + (i + 1) * wide, top - 1, foot + 3, 0), () => turn(tab));
        }
        Line(b.A, l, l.Split + 42);
    }

    /// <summary>What it came with: who caught it, its nature, its ability, what it holds, its ball, its game.</summary>
    /// <param name="written">How much of a line is written yet, 0 to 1, by its name.</param>
    private static void Facts(ChipArt a, BankLean l, MonSummary? mon, string game, (IReadOnlyList<string> Lines, string Version) dex, Func<string, float>? written = null)
    {
        var facts = new List<(string Name, string Value)>();
        if (mon is not null)
        {
            var id = mon.Met?.Ids.TidText ?? (mon.TrainerId is { } number ? $"{number:00000}" : null);
            if (mon.OriginalTrainer.Length > 0 || id is not null) facts.Add(("Trainer", id is null ? mon.OriginalTrainer : $"{mon.OriginalTrainer}   ID {id}"));
            if (mon.NatureName is { } nature) facts.Add(("Nature", nature));
            if (mon.AbilityName is { } ability) facts.Add(("Ability", ability));
            if (mon is { HeldItem: > 0, HeldItemName: { } item }) facts.Add(("Holds", item));
            if (mon.BallName.Length > 0) facts.Add(("Ball", mon.BallName));
        }
        facts.Add(("From", game));
        var top = l.Split + 60;
        var room = l.Height - 20 - top;
        // A taller screen has room for the words of its Pokédex under them.
        var tells = dex.Lines.Count > 0 && room - facts.Count * 21 >= dex.Lines.Count * 14 + 16;
        var pitch = facts.Count > 5 && !tells ? MathF.Min(21, room / (facts.Count - 1)) : 21;
        for (var i = 0; i < facts.Count; i++)
        {
            var y = top + pitch * i;
            var share = written?.Invoke(facts[i].Name) ?? 1;
            if (share <= 0) continue;
            a.Canvas.Save();
            if (share < 1) a.Canvas.ClipRect(new SKRect(0, y - 12, l.E(y) + (l.Width - l.E(y)) * share, y + 12));
            a.Text(facts[i].Name, l.E(y) + 14, y, Tint, shade: D.Shade);
            a.Text(ChipArt.Fit(facts[i].Value, l.Limit - l.E(y) - 72), l.E(y) + 72, y, D.Value, shade: D.Shade);
            a.Canvas.Restore();
        }
        if (!tells || written?.Invoke("From") is < 1) return;
        var at = top + pitch * facts.Count + 10;
        for (var i = 0; i < dex.Lines.Count; i++, at += 14)
        {
            a.Text(dex.Lines[i], l.E(at) + 14, at, TouchArt.Soft, shade: D.Shade);
            if (i == dex.Lines.Count - 1) a.Text(dex.Version, l.Limit, at, D.Faint, align: SKTextAlign.Right, shade: D.Shade);
        }
    }

    private static void Numbers(ChipArt a, BankLean l, MonSummary mon)
    {
        if (mon.Stats.Count < 6) return;
        var known = mon.EVs.Count >= 6 && mon.IVs.Count >= 6;
        var first = l.Split + 52f;
        var y = first;
        var total = $"Total {mon.Stats.Take(6).Sum()}";
        a.Text(total, l.E(y) + 14, y, D.Rim, shade: D.Shade);
        if (known && !mon.ClassicTraining) a.Stars(l.E(y) + 24 + ChipArt.Measure(total), y - 5, IvRank.Stars(mon.IVs));
        if (known)
        {
            a.Text(mon.ClassicTraining ? "DV" : "IV", l.Limit - 34, y, Tint, align: SKTextAlign.Right, shade: D.Shade);
            a.Text(mon.ClassicTraining ? "Exp" : "EV", l.Limit, y, Tint, align: SKTextAlign.Right, shade: D.Shade);
        }
        var best = MathF.Max(1, mon.Stats.Take(6).Max());
        var pitch = MathF.Min(24, (l.Height - 10 - y) / 7);
        for (var i = 0; i < 6; i++)
        {
            y = ChipArt.Round(first + pitch * (i + 1));
            var x = l.E(y);
            var (up, down) = (mon.NatureUp == i && mon.NatureUp != mon.NatureDown, mon.NatureDown == i && mon.NatureUp != mon.NatureDown);
            a.Text(StatNames[i], x + 14, y, up ? D.Rim : Tint, shade: D.Shade);
            if (up || down)
                for (var j = 0; j < 4; j++)
                {
                    // The nature's arrow beside its name.
                    var row = y - 2 + (up ? j : 3 - j);
                    a.Rect(ChipArt.Round(x) + 62 - j, row, ChipArt.Round(x) + 63 + j, row + 1, up ? D.Rim : D.Faint);
                }
            a.Text($"{mon.Stats[i]}", x + 92, y, D.Value, align: SKTextAlign.Right, shade: D.Shade);
            var (from, wide) = (x + 100, l.Limit - 62 - (x + 100));
            var lean = 5 * l.Slope;
            a.Plate(DialArt.Lean(from + lean, from + lean + wide, y - 3, y + 2, -lean, 0), DialPlate.Flat(PksmPaint.Mix(Low, D.Line, 0.8f)));
            a.Plate(DialArt.Lean(from + lean, from + lean + MathF.Max(2, wide * mon.Stats[i] / best), y - 3, y + 2, -lean, 0), DialPlate.Flat(up ? D.Rim : D.Edge));
            if (!known) continue;
            a.Text($"{mon.IVs[i]}", l.Limit - 34, y, mon.IVs[i] >= mon.Caps.IvMax ? D.Best : D.Value, align: SKTextAlign.Right, shade: D.Shade);
            a.Text($"{mon.EVs[i]}", l.Limit, y, mon.EVs[i] > 0 ? D.Value : D.Faint, align: SKTextAlign.Right, shade: D.Shade);
        }
        // Under them: its Hidden Power, and what its columns come to.
        y = ChipArt.Round(first + pitch * 7);
        if (mon.HiddenPowerType is { } hidden)
        {
            a.Text("Hidden Power", l.E(y) + 14, y, Tint, shade: D.Shade);
            a.TypeTag(hidden, l.E(y) + 22 + ChipArt.Measure("Hidden Power"), y - 8);
        }
        if (!known) return;
        a.Text($"{mon.IvTotal}", l.Limit - 34, y, D.Rim, align: SKTextAlign.Right, shade: D.Shade);
        if (mon.EvTotal <= 9999) a.Text($"{mon.EvTotal}", l.Limit, y, D.Rim, align: SKTextAlign.Right, shade: D.Shade);
    }

    private static void Moves(ChipArt a, BankLean l, MonSummary mon)
    {
        var top = l.Split + 47;
        var pitch = MathF.Min(40, (l.Height - 8 - top) / 4);
        for (var i = 0; i < 4; i++)
        {
            var y = top + pitch * i;
            var middle = y + pitch / 2 - 1;
            a.Plate(l.Filed(8, l.Limit - l.E(y + pitch - 3) + 2, y, y + pitch - 3, 1), DialPlate.Flat(D.Light ? D.Panel : PksmPaint.Mix(Low, High, 0.7f)));
            if (i >= mon.Moves.Count || mon.Moves[i] is not { Id: > 0 } move) continue;
            Tag(a, l, move.Type, l.E(middle) + 12, middle - 8, 60);
            var pp = $"PP {move.PP}/{move.MaxPP}";
            a.Text(pp, l.Limit - 6, middle, Tint, align: SKTextAlign.Right, shade: D.Shade);
            a.Text(ChipArt.Fit(move.Name, l.Limit - 14 - ChipArt.Measure(pp) - l.E(middle) - 82), l.E(middle) + 82, middle, D.Value, shade: D.Shade);
        }
    }

    // ── The sprites it can wear ────────────────────────────────────────────

    private void Wardrobe(TouchArt a, BankLean l, BankScene s, BankMonCard.Shown shown, BankMonCard.Picker p, BankCardActs acts, RowSheet sheet, bool aimed)
    {
        var (top, bottom) = (l.Split + 45, l.Height - 6);
        var look = shown.Summary?.Look ?? shown.Entry.Info.Look;
        var tall = MathF.Min(54, (bottom - top - 3) / 2);
        void Way(int i, string word, string icon, bool on, Action? flip) =>
            a.Button(l.Filed(10, 66, top + i * (tall + 3), top + i * (tall + 3) + tall), word, icon, flip, on ? TouchLook.Lit : flip is null ? TouchLook.Off : TouchLook.Cold, stacked: true);
        Way(0, "Shiny", "icon_shiny", p.Shiny, acts.Shiny);
        if (p.HasFemale) Way(1, "Female", "art_female", p.Female, acts.Female);
        if (p.Games.Count == 0)
        {
            a.A.Text(look.Traits.Own is null ? "No game drew this one yet." : "Only its ROM hack drew this one.", l.E(top + 28) + 74, top + 28, TouchArt.Soft, shade: D.Shade);
            return;
        }
        const float first = 70;
        var row = MathF.Max(56, tall + 3);
        var right = Clear(l, top, bottom, row - 3) - 6;
        var columns = Math.Max(3, (int)((right - first + 3) / 74));
        var wide = (right - first + 3) / columns;
        var rows = (p.Games.Count + columns - 1) / columns;
        var from = sheet.Lay(a, ("sprites", shown.Entry.Id), top, bottom, rows * row - 3, y => l.E(y) + right + 1);
        var variant = look with { Shiny = p.Shiny, Traits = look.Traits with { Female = p.Female } };
        a.Layer("sprites", (shown.Entry.Id, PickerKey(p), from, aimed), b => RowSheet.Within(b, top, bottom, c => With(c, () =>
        {
            for (var i = 0; i < p.Games.Count; i++)
            {
                var (y, game, at) = (from + i / columns * row, p.Games[i], i);
                var foot = y + row - 3;
                if (foot < top || y > bottom) continue;
                var x = first + i % columns * wide;
                var on = p.InUse?.Key == game.Key && p.InUseShiny == p.Shiny && p.InUseFemale == p.Female;
                var shape = l.Filed(x, x + wide - 3, y, foot);
                c.A.Plate(shape, on ? DialPlate.Gloss : DialPlate.Cold);
                if (aimed && i == p.Cursor) Aim(c.A, shape);
                var (mx, room) = (l.E(y + (row - 17) / 2) + x + (wide - 3) / 2, row - 19);
                if (!sprites.TryGetVersionSprite(game, variant, Redraw, out var art)) _missing = true;
                else if (art is null) c.A.Text("—", mx, y + 20, on ? D.Ink : D.Faint, align: SKTextAlign.Center);
                else
                {
                    var drawn = ChipArt.Bounds(art);
                    var fit = MathF.Min((wide - 12) * l.P.Unit / drawn.Width, room * l.P.Unit / drawn.Height);
                    c.A.Picture(SpriteImages.Of(art), drawn, mx, y + 3 + room, (fit < 1 ? fit : MathF.Floor(MathF.Min(fit, 4))) * 3 / l.P.Unit, standing: true);
                }
                var label = ChipArt.Measure(game.Name) <= wide - 8 ? game.Name : ChipArt.Measure(game.Name.Replace(" / ", "/")) <= wide - 8 ? game.Name.Replace(" / ", "/") : game.Short;
                c.A.Text(ChipArt.Fit(label, wide - 6), l.E(foot - 8) + x + (wide - 3) / 2, foot - 8, on ? D.Ink : D.ColdInk, align: SKTextAlign.Center, shade: on ? SaveDial.Under : D.Shade);
                if (acts.Wear is { } wear) c.Hit(l.Filed(x, x + wide, y, foot + 3, 0), () => wear(at));
            }
        })), new(l.E(bottom) + 60, top, l.Width - 74, bottom));
        sheet.Rail(a, l.Filed(first, right + 8, top, bottom, 0));
    }

    /// <summary>How far from the file's edge rows that slide between two heights may reach, wherever they stand.</summary>
    private static float Clear(BankLean l, float top, float bottom, float row)
    {
        var most = float.MaxValue;
        for (var y = top; y <= MathF.Max(top, bottom - row); y += 6) most = MathF.Min(most, Room(l, y, y + row) - l.E(y + row));
        return most;
    }

    // ── Nobody there ───────────────────────────────────────────────────────

    /// <summary>An empty place: which one, and what the rest of its box holds.</summary>
    internal static void TouchEmpty(TouchArt a, BankLean l, BankScene s) => a.Layer("empty", (s.Cursor, s.Box, s.Title, s.Slots.Count(x => x is not null), s.Slots.Count(x => x?.IsShiny == true)), b =>
    {
        Grounds(b.A, l, l.Split);
        var (ny, ly) = (l.Split - 50, l.Split - 22);
        b.A.Text("Empty", l.E(ny) + 14, ny, D.Rim, 24, shade: D.Shade);
        b.A.Text($"Row {s.Cursor / 6 + 1}, slot {s.Cursor % 6 + 1}", l.E(ly) + 14, ly - 2, Tint, shade: D.Shade);
        Line(b.A, l, l.Split);
        var held = s.Slots.Count(x => x is not null);
        (string Name, string Value)[] facts = [("Box", s.Title == "Box" ? $"{s.Box + 1:00}" : s.Title), ("Pokémon", $"{held}"), ("Free", $"{IBankService.SlotsPerBox - held}"), ("Shiny", $"{s.Slots.Count(x => x?.IsShiny == true)}")];
        for (var i = 0; i < facts.Length; i++)
        {
            var y = l.Split + 24 + 21 * i;
            b.A.Text(facts[i].Name, l.E(y) + 14, y, Tint, shade: D.Shade);
            b.A.Text(ChipArt.Fit(facts[i].Value, l.Limit - l.E(y) - 72), l.E(y) + 72, y, D.Value, shade: D.Shade);
        }
    }, Whole(l));

    // ── Several of them ────────────────────────────────────────────────────

    /// <summary>Those chosen, and four ways to choose more at once. In hand, only they and what letting go does.</summary>
    internal void TouchMany(TouchArt a, BankLean l, IReadOnlyList<SlotSummary> who, int count, string title, (Action? Box, Action? Bank, Action? Invert, Action None)? ways, bool whole)
    {
        var tall = l.Height - TouchPage.Tall;
        var line = ways is null ? l.Height : 213 + ChipArt.Round(tall * 0.55f);
        a.Layer("many", (string.Join(',', who.Select(x => (x.Look.CacheKey, x.IsEgg, x.IsShiny))), count, title, ways is null), b => With(b, () =>
        {
            Grounds(b.A, l, ways is null ? null : line);
            Heading(b.A, l, title);
            if (ways is not null) Line(b.A, l, line);
            const float pitch = 66;
            var rows = Math.Max(1, (int)((line - 52) / pitch));
            var room = rows * 4;
            var shown = count > room ? room - 1 : Math.Min(count, who.Count);
            for (var i = 0; i < shown && i < who.Count; i++)
            {
                var at = Spot(i);
                Body(b.A, who[i], at.X, at.Y, l.Grain);
                if (who[i].IsShiny) b.A.Glyph(DialArt.Star, at.X + 14, at.Y - 22, Pksm.ShinyGold);
            }
            // In the last row, while nobody needs it.
            if (ways is not null && count <= Math.Max(0, room - 4)) b.A.Text(TouchArt.SlideHint, l.E(line - 14) + 14, line - 14, D.Rim, shade: D.Shade);
            if (count > shown) b.A.Text($"+{count - shown}", Spot(shown).X, Spot(shown).Y, D.Rim, 24, SKTextAlign.Center, D.Shade);

            SKPoint Spot(int i)
            {
                var y = 84 + i / 4 * pitch;
                var (left, right) = (l.E(y) + 14, l.Limit + 4);
                return new(left + (right - left) * (i % 4 + 0.5f) / 4, y);
            }
        }), Whole(l));
        if (ways is not { } way) return;
        var high = MathF.Min(70, (l.Height - 8 - line - 13 - 3) / 2);
        Way(0, "Whole box", "select", way.Box, way.Box is null ? TouchLook.Off : whole ? TouchLook.Lit : TouchLook.Cold);
        Way(1, "All boxes", "px_selectall", way.Bank, way.Bank is null ? TouchLook.Off : TouchLook.Cold);
        Way(2, "Invert", "px_invert", way.Invert, way.Invert is null ? TouchLook.Off : TouchLook.Cold);
        Way(3, "None", "px_deselect", way.None, count == 0 ? TouchLook.Off : TouchLook.Cold);

        void Way(int i, string word, string icon, Action? act, TouchLook look)
        {
            var y = line + 13 + i / 2 * (high + 3);
            var wide = (Room(l, y, y + high) - l.E(y + high) - 10 + 3) / 2;
            a.Button(l.Filed(10 + i % 2 * wide, 7 + (i % 2 + 1) * wide, y, y + high), word, icon, act, look);
        }
    }

    /// <summary>Who makes room for the group that is held, and where each one goes.</summary>
    /// <param name="swap">Puts the group there; null while a finger holds it.</param>
    internal void TouchTrades(TouchArt a, BankLean l, IReadOnlyList<BankTrade> trades, string title, Action? swap)
    {
        var foot = l.Height - 8 - (swap is null ? 0 : 56);
        a.Layer("trades", (string.Join(',', trades.Select(x => (x.Who.Look.CacheKey, x.Name, x.To))), title, swap is null), b => With(b, () =>
        {
            Grounds(b.A, l, null);
            Heading(b.A, l, title);
            const float pitch = 44;
            var most = Math.Max(1, (int)((foot - 50) / pitch));
            var rows = trades.Count <= most ? trades.Count : most - 1;
            for (var i = 0; i < rows; i++)
            {
                var y = 72 + i * pitch;
                var x = l.E(y) + 14;
                Body(b.A, trades[i].Who, x + 22, y, l.Grain);
                b.A.Text(ChipArt.Fit(trades[i].Name, l.Limit - x - 52), x + 52, y - 8, D.Rim, shade: D.Shade);
                b.A.Text(ChipArt.Fit(trades[i].To, l.Limit - x - 52), x + 49, y + 8, Tint, shade: D.Shade);
            }
            if (rows < trades.Count) b.A.Text($"And {trades.Count - rows} more", l.E(72 + rows * pitch) + 66, 72 + rows * pitch, Tint, shade: D.Shade);
        }), Whole(l));
        if (swap is not null) a.Button(l.Filed(10, Room(l, l.Height - 60, l.Height - 10) - l.E(l.Height - 10), l.Height - 60, l.Height - 10), "Swap", null, swap, TouchLook.Lit, 24);
    }

    // ── A menu ─────────────────────────────────────────────────────────────

    private static readonly Dictionary<string, string> MenuIcons = new(StringComparer.Ordinal)
    {
        ["Edit"] = "art_edit", ["Evolve…"] = "px_evolve", ["Summary"] = "art_info", [CompareFlow.Choice] = "px_range", ["Send to game…"] = "px_game", ["Copy to game…"] = "px_copy",
        ["Send to Poképark"] = "art_park", ["Duplicate"] = "px_copy", ["Export .pk file"] = "art_export", ["Save .pk file to a folder"] = "art_folder", ["Set as widget partner"] = "px_compact",
        ["Release from bank"] = "art_release", ["Release to the Wilds"] = "art_tree", ["Mark range to here"] = "px_range", ["Mark everything in this box"] = "select", ["Mark the whole bank"] = "px_selectall",
        ["Mark by filter…"] = "px_filter", ["Invert marks in this box"] = "px_invert", ["Clear marks"] = "px_deselect", ["Move to another box…"] = "px_box", ["Move to a position…"] = "px_move",
        ["Send to a game…"] = "px_game", ["Export"] = "art_export", ["Release from bank…"] = "art_release", ["Sort box"] = "art_sort", ["Sort the whole bank…"] = "art_sort", ["Sort the marked into boxes…"] = "art_sort",
        ["Close the gaps in the bank"] = "px_fill", ["Rename box"] = "px_rename", ["Wallpaper for box"] = "px_palette", ["Lock box"] = "art_lock", ["Save box"] = "art_export", ["Delete box"] = "px_delete",
        ["Create a Pokémon"] = "px_create", ["Paste a Showdown set"] = "art_showdown", ["Import .pk file"] = "px_file", ["Scan a .pk QR"] = "px_qr", ["pksm"] = "art_bank", ["folder"] = "art_folder",
        ["group:new"] = "px_create", ["group:out"] = "px_unlink", ["group:rename"] = "px_rename", ["group:delete"] = "px_delete", ["group:all"] = "px_selectall",
    };

    private static bool Throws(string id) => id is "Release from bank" or "Release to the Wilds" or "Release from bank…" or "Delete box" or "group:delete";

    /// <summary>A menu in the file's place: each kind under its name, every choice a plate.</summary>
    /// <param name="aimed">A pad's cursor shows.</param>
    internal static void TouchMenu(TouchArt a, BankLean l, ChipMenu menu, string title, bool aimed, Action<int, int> take, RowSheet sheet)
    {
        const float top = 47;
        var bottom = l.Height - 8;
        if (menu.Rows is not null) { Crossing(a, l, menu, title, aimed, take); return; }
        var headed = menu.Columns.Count(c => c.Items.Count > 0) > 1;
        var rows = menu.Columns.Sum(c => (c.Items.Count + 1) / 2);
        const float head = 19;
        var heads = headed ? head * menu.Columns.Count : 0;
        var noted = menu.Note is { Length: > 0 } ? 16 : 0;
        var tall = Math.Clamp((bottom - noted - top - heads) / rows - 3, 43, 56);
        var all = heads + rows * (tall + 3) - 3;
        var scrolls = all > bottom - noted - top;
        var clear = Clear(l, top, bottom - noted, tall) - 6;
        a.Layer("menu under", (title, menu.Note), b =>
        {
            Grounds(b.A, l, null);
            Heading(b.A, l, title);
            if (menu.Note is { Length: > 0 } note) b.A.Text(ChipArt.Fit(note, l.Limit - l.E(bottom - 6) - 14), l.E(bottom - 6) + 14, bottom - 6, Tint, shade: D.Shade);
        }, Whole(l));
        var from = sheet.Lay(a, menu, top, bottom - noted, all, y => l.E(y) + clear + 2);
        a.Layer("menu", (menu, menu.Version, aimed, from), b => RowSheet.Within(b, top - 1, bottom - noted + 1, c =>
        {
            var y = from;
            for (var i = 0; i < menu.Columns.Count; i++)
            {
                var column = menu.Columns[i];
                if (headed)
                {
                    c.A.Text(column.Head, l.E(y + 9) + 14, y + 9, Tint, shade: D.Shade);
                    y += head;
                }
                for (var r = 0; r < column.Items.Count; r++)
                {
                    var (item, at, line) = (column.Items[r], (i, r), y + r / 2 * (tall + 3));
                    if (line + tall < top - 1 || line > bottom) continue;
                    var right = scrolls ? clear : Room(l, line, line + tall) - l.E(line + tall);
                    var wide = (right - 10 + 3) / 2;
                    // The last of an odd number stays as wide as the others: its place says as much as its word.
                    var shape = l.Filed(10 + r % 2 * wide, 7 + (r % 2 + 1) * wide, line, line + tall);
                    var label = item.Id == "Duplicate" ? "Copy" : item.Label;
                    // What it says beside its name is said whole or not at all.
                    var small = item.Note is { } more && ChipArt.Measure(more) <= wide - 44 ? more.TrimEnd('.') : "";
                    c.Button(shape, label, MenuIcons.GetValueOrDefault(item.Id, item.Id.StartsWith("group:", StringComparison.Ordinal) ? "px_box" : "px_next"), () => take(at.i, at.r),
                        Throws(item.Id) ? TouchLook.Red : TouchLook.Cold, small: small);
                    if (aimed && at == (menu.Column, menu.Row)) Aim(c.A, shape);
                }
                y += (column.Items.Count + 1) / 2 * (tall + 3);
            }
        }), new(l.E(bottom) - 2, top - 1, l.Width - 70, bottom - noted + 1));
        sheet.Rail(a, l.Filed(4, clear + 8, top, bottom - noted, 0));
    }

    /// <summary>What on one side, as what along the top: the number on a plate is how many it makes.</summary>
    private static void Crossing(TouchArt a, BankLean l, ChipMenu menu, string title, bool aimed, Action<int, int> take)
    {
        a.Layer("menu under", (menu, title), b =>
        {
            Grounds(b.A, l, null);
            Heading(b.A, l, title);
            for (var r = 0; r < menu.Rows!.Count; r++) b.A.Text(ChipArt.Fit(menu.Rows[r], 80), l.E(Top(r) + 27) + 14, Top(r) + 27, D.Rim, shade: D.Shade);
        }, Whole(l));
        for (var c = 0; c < menu.Columns.Count; c++)
            for (var r = 0; r < menu.Rows!.Count; r++)
            {
                var (y, column, row) = (Top(r), c, r);
                var wide = (Room(l, y, y + 54) - l.E(y + 54) - 100 + 3) / menu.Columns.Count;
                var shape = l.Filed(100 + c * wide, 97 + (c + 1) * wide, y, y + 54);
                var none = menu.Columns[c].Items[r].Label == "0";
                if (r == 0)
                {
                    var x = l.E(y - 22) + 100 + (c + 0.5f) * wide;
                    a.A.Text(menu.Columns[c].Head, x, y - 24, D.Rim, align: SKTextAlign.Center, shade: D.Shade);
                    if (menu.Columns[c].Under is { } under) a.A.Text(under, x - 4, y - 10, Tint, align: SKTextAlign.Center, shade: D.Shade);
                }
                a.Button(shape, menu.Columns[c].Items[r].Label, null, none ? null : () => take(column, row), none ? TouchLook.Off : TouchLook.Cold, 24);
                if (aimed && (c, r) == (menu.Column, menu.Row)) Aim(a.A, shape);
            }

        static float Top(int r) => 84 + r * 57;
    }

    // ── The map of the boxes ───────────────────────────────────────────────

    private float TileTall(BankLean l) => ChipArt.Round(72 * MathF.Min(1.3f, l.Height / TouchPage.Tall));

    /// <summary>Where the map ends when what can be done with many boxes stands under it.</summary>
    internal static float MapFoot(BankLean l, bool whole) => whole ? l.Height - 6 : 199 + ChipArt.Round((l.Height - TouchPage.Tall) * 0.6f);

    internal const float MapTop = 46;
    private const float MapHead = 19;

    /// <summary>Every box on its wallpaper, by group; the open one, and the one a hand is over, ringed.</summary>
    /// <param name="whole">It takes the whole card.</param>
    /// <param name="side">A plate beside its name.</param>
    internal void TouchMap(TouchArt a, BankLean l, BankMap map, string title, bool whole, Action<int> go, Action? add, Func<int, Func<SKPoint, ITouchGrip?>?>? hold, RowSheet sheet, TouchSlice? side)
    {
        var (top, bottom) = (MapTop, MapFoot(l, whole));
        a.Layer("map under", (title, whole, side is null), b =>
        {
            Grounds(b.A, l, whole ? null : bottom + 1);
            Heading(b.A, l, title, side is null ? 0 : 74);
            if (!whole) Line(b.A, l, bottom + 1);
        }, Whole(l));
        if (side is not null) a.Button(l.Filed(Room(l, 1, 43) - l.E(43) - 72, Room(l, 1, 43) - l.E(43), 1, 43), side.Word, side.Icon, side.Act, side.Look);
        var tall = TileTall(l);
        var row = tall + 4;
        var tiles = new List<(int Box, int Column, float Y)>();
        var heads = new List<(string Name, float Y)>();
        var clear = Clear(l, top, bottom, tall) - 6;
        var columns = Math.Max(4, (int)((clear - 14) / 58));
        var headed = map.Runs.Count > 1;
        var y0 = 0f;
        for (var r = 0; r < map.Runs.Count; r++)
        {
            var run = map.Runs[r];
            var last = r == map.Runs.Count - 1 && map.Adds;
            if (run.Boxes.Count == 0 && !last) continue;
            if (headed) { heads.Add((run.Name ?? "No group", y0)); y0 += MapHead; }
            var n = run.Boxes.Count + (last ? 1 : 0);
            for (var i = 0; i < n; i++) tiles.Add((i < run.Boxes.Count ? run.Boxes[i] : -1, i % columns, y0 + i / columns * row));
            y0 += (n + columns - 1) / columns * row;
        }
        if (sheet.Wanted is float.NegativeInfinity)
            sheet.Wanted = MathF.Max(0, tiles.FirstOrDefault(t => t.Box == map.Open).Y - (bottom - top - tall) / 2);
        var scrolls = y0 - 4 > bottom - top;
        var from = sheet.Lay(a, "map", top, bottom, y0 - 4, y => l.E(y) + clear + 2);
        var walls = string.Join(',', tiles.Select(t => t.Box < 0 ? "" : $"{BankBoxArt.Of(t.Box).Id}{(BankBoxArt.IsReady(t.Box) ? "" : "?")}"));
        a.Layer("map", (map with { Runs = [], Boxes = [] }, string.Join(',', map.Boxes.Select(b => b.Count)), string.Join(',', tiles.Select(t => t.Box)), string.Join(',', heads.Select(h => h.Name)), walls, (from, whole, BoxBackground.Style, string.Join(',', map.Locked), hold is null)), b => RowSheet.Within(b, top - 1, bottom + (whole ? 7 : 0), c => With(c, () =>
        {
            foreach (var (name, y) in heads)
                if (from + y + MapHead > top && from + y < bottom) c.A.Text(ChipArt.Fit(name, clear - 14), l.E(from + y + 9) + 14, from + y + 9, Tint, shade: D.Shade);
            foreach (var (box, column, y) in tiles)
            {
                var (up, foot) = (from + y, from + y + tall);
                if (foot < top || up > bottom + 7) continue;
                var right = scrolls ? clear : Room(l, up, foot) - l.E(foot);
                var wide = (right - 14 + 3) / columns;
                var x = 14 + column * wide;
                var shape = l.Filed(x, x + wide - 3, up, foot, 1);
                if (box < 0)
                {
                    c.Button(shape, "New", "px_create", add, add is null ? TouchLook.Off : TouchLook.Cold, stacked: true);
                    continue;
                }
                var on = box == (map.Hot >= 0 ? map.Hot : map.Open);
                using var dim = box == map.Held ? new SKPaint { Color = SKColors.White.WithAlpha(90) } : null;
                Tile(c.A, l, box, l.E(foot) + x, up, wide - 3, tall, dim);
                c.A.Plate(l.Filed(x, x + wide - 3, foot - 19, foot, 1), on ? DialPlate.Gloss with { Line = null } : DialPlate.Flat(D.Light ? D.Panel : D.ColdBottom));
                using (var edge = DialArt.Path(shape)) c.A.Outline(edge, on ? D.Rim : D.Edge, on ? 2 : 1);
                var (ty, shade) = (foot - 9, on ? SaveDial.Under : D.Shade);
                c.A.Text($"{box + 1:00}", l.E(ty) + x + 5, ty, on ? D.Ink : D.Rim, shade: shade);
                c.A.Text($"{(box < map.Boxes.Count ? map.Boxes[box].Count : 0)}", l.E(ty) + x + wide - 8, ty, on ? D.Ink : Tint, align: SKTextAlign.Right, shade: shade);
                if (map.Locked.Contains(box)) BoxGridRenderer.DrawPadlock(c.A.Canvas, SKRect.Create(ChipArt.Round(l.E(up + 8) + x + wide - 15), ChipArt.Round(up + 5), 9, 9));
                var to = box;
                c.Hit(l.Filed(x - 1, x + wide - 1, up - 2, foot + 2, 0), () => go(to), new TouchSpot(TouchOver.Box, box), hold?.Invoke(box));
            }
        })), new(l.E(bottom + 7) - 2, top - 1, l.Width - 70, bottom + (whole ? 7 : 0)));
        sheet.Rail(a, l.Filed(0, clear + 8, top, bottom, 0));
    }

    /// <summary>A box's wallpaper in little, leaning like the page; kept, the map being painted anew at every step of a scroll.</summary>
    private void Tile(ChipArt a, BankLean l, int box, float foot, float top, float wide, float tall, SKPaint? shade)
    {
        var wall = BankBoxArt.Art(box, Redraw);
        if (!BankBoxArt.IsReady(box)) _missing = true;
        var tone = BankBoxArt.Tone(box);
        var u = l.P.Unit;
        var lean = tall * l.Slope;
        var key = (wall?.Art, tone, BoxBackground.Style, MathF.Round(wide * u), tall, u, ColorTheme.Version, PixelArt.On, l.Slope);
        if (!_tiles.TryGetValue(key, out var made))
        {
            if (_tiles.Count > 160) { foreach (var old in _tiles.Values) old.Dispose(); _tiles.Clear(); }
            using var surface = SKSurface.Create(new SKImageInfo((int)MathF.Ceiling((wide + lean + 3) * u), (int)MathF.Ceiling(tall * u)));
            if (surface is null) return;
            surface.Canvas.Clear(SKColors.Transparent);
            surface.Canvas.Scale(u);
            using (var edge = DialArt.Path([new(lean, 0, 1), new(lean + wide, 0, 1), new(wide, tall, 1), new(0, tall, 1)])) surface.Canvas.ClipPath(edge, SKClipOperation.Intersect, !PixelArt.On);
            Wallpaper(new ChipArt(surface.Canvas, l.P.Chip), wall, tone, y => (tall - y) * l.Slope, wide, 0, tall, l.Slope);
            _tiles[key] = made = surface.Snapshot();
        }
        a.Canvas.DrawImage(made, SKRect.Create(MathF.Round(foot * u) / u, MathF.Round(top * u) / u, made.Width / u, made.Height / u), ChipArt.Nearest, shade);
    }

    /// <summary>A box that is being carried to another place of the map, over the finger.</summary>
    internal void TouchBoxHeld(TouchArt a, BankLean l, int box, SKPoint at) => With(a, () =>
    {
        const float wide = 48, tall = 56;
        var (x, y) = (at.X - wide / 2 - 6, MathF.Max(MapTop + 2, at.Y - tall - 6));
        Tile(a.A, l, box, x, y, wide, tall, null);
        var lean = tall * l.Slope;
        DialPoint[] shape = [new(x + lean, y, 1), new(x + lean + wide, y, 1), new(x + wide, y + tall, 1), new(x, y + tall, 1)];
        var band = 19 * l.Slope;
        a.A.Plate([new(x + band, y + tall - 19), new(x + wide + band, y + tall - 19), new(x + wide, y + tall), new(x, y + tall)], DialPlate.Gloss with { Line = null });
        a.A.Text($"{box + 1:00}", x + 8, y + tall - 9, D.Ink, shade: SaveDial.Under);
        using var edge = DialArt.Path(shape);
        a.A.Outline(edge, D.Rim, 2);
    });

    /// <summary>What can be done with many at once, under the map.</summary>
    internal static void TouchSorts(TouchArt a, BankLean l, IReadOnlyList<TouchSlice> select, IReadOnlyList<TouchSlice> sort)
    {
        var top = MapFoot(l, false) + 8;
        var tall = MathF.Min(58, (l.Height - 9 - top) / 3 - 3);
        Lines("Select", select, 0, (select.Count + 1) / 2, 54);
        Lines("Sort", sort, (select.Count + 1) / 2, 1, 48);

        void Lines(string name, IReadOnlyList<TouchSlice> plates, int from, int rows, float left)
        {
            var y0 = top + from * (tall + 3);
            a.A.Text(name, l.E(y0 + tall / 2) + 10, y0 + tall / 2 + 1, Tint, shade: D.Shade);
            var each = (plates.Count + rows - 1) / rows;
            for (var r = 0; r < rows; r++)
            {
                var y = y0 + r * (tall + 3);
                var row = plates.Skip(r * each).Take(each).ToList();
                var room = Room(l, y, y + tall) - l.E(y + tall) - left + 3;
                // Side by side as wide as their words ask, what is left shared; two are the same.
                var asks = row.Select(p => rows > 1 ? 0 : ChipArt.Measure(p.Word)).ToList();
                var more = (room - asks.Sum()) / row.Count;
                var x = left;
                for (var i = 0; i < row.Count; i++)
                {
                    var wide = asks[i] + more;
                    a.Button(l.Filed(x, x + wide - 3, y, y + tall), row[i].Word, row[i].Icon, row[i].Act, row[i].Look);
                    x += wide;
                }
            }
        }
    }

    // ── One waits to be compared ───────────────────────────────────────────

    private static readonly (float, float, float, int)[] LeafBands = [(22, 44, 1.2f, 0), (76, 9, 0.9f, 0), (96, 38, 1.05f, 1), (144, 9, 0.8f, 1), (162, 40, 1, 0)];

    /// <summary>The poster before it has its other half, over the file and the column: <see cref="CompareLeaf"/>, leaning like the Bank. False: nobody waits.</summary>
    internal bool TouchLeaf(TouchArt a, BankLean l)
    {
        if (CompareFlow.Picked is not { Count: > 0 } picked) return false;
        var first = picked[^1];
        a.Layer("leaf", (first, picked.Count), b =>
        {
            var (d, p, mon) = (b.A, b.P, first.Summary);
            var half = (l.Width - l.E(p.Height / 2)) / 2 + 4;
            float Cut(float y) => l.E(y) + half;
            var types = mon.IsEgg ? [] : mon.Types.Where(TypeFacts.IsValid).Select(x => InfoKit.TypeColor(x).ToSKColor()).ToArray();
            d.Plate(l.Filed(0, l.Width, -4, l.Height + 4, 0), DialPlate.Flat(D.Dark));
            var side = l.Filed(0, half, -4, l.Height + 4, 0);
            var other = l.Filed(half, half + l.Width, -4, l.Height + 4, 0);
            d.Inside(side, () =>
            {
                d.Rect(l.E(l.Height) - 8, 0, l.Width + 1, l.Height + 1, D.Panel);
                if (types.Length > 0) d.Beams(l.E, 0, l.Height, LeafBands, types, 0.62f, 0, half / 178);
            });
            var (foot, middle) = (l.Height - 6, l.E(l.Height - 60) + half - 6);
            if (LeafBody(b, mon) is { } body)
            {
                var step = Trips.Fit(b, body, 420, l.Height + 20, (mon.IsEgg ? 8 : 12) * MathF.Min(1.5f, l.Height / TouchPage.Tall));
                // Its shape goes on past the line, where the other one will stand.
                using (var shape = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(PksmPaint.Mix(D.Dark, D.Panel, 0.75f), SKBlendMode.SrcIn) })
                    d.Inside(other, () => d.Picture(body.Image, body.Drawn, middle, foot, step, true, shape));
                d.Inside(side, () => d.Picture(body.Image, body.Drawn, middle, foot, step, true));
            }
            d.Plate(l.Filed(half - 2.7f, half + 2.7f, -4, l.Height + 4, 0), DialPlate.Flat(D.Shade));
            d.Plate(l.Filed(half - 1.4f, half + 1.4f, -4, l.Height + 4, 0), DialPlate.Flat(D.Rim));
            d.Plate(l.Filed(-4, 0, -4, l.Height + 4, 0), DialPlate.Flat(D.Light ? D.Edge : new SKColor(150, 178, 222)));

            var room = half - 40;
            var size = ChipArt.Measure(first.Name, 24) <= room ? 24 : 12;
            var name = ChipArt.Fit(first.Name, room, size);
            d.Plate(l.Filed(8, 8 + ChipArt.Measure(name, size) + 26, 4, 38), DialPlate.Gloss, shadow: true);
            d.Text(name, l.E(21) + 20, 22, D.Ink, size, shade: SaveDial.Under);
            var level = mon.IsEgg ? "" : $"Lv. {mon.Level}";
            var after = level.Length > 0 ? ChipArt.Measure(level) + 7 : 0;
            var most = half - 34 - after;
            var where = ChipArt.Measure(first.Where) <= most || first.Where.LastIndexOf(", ", StringComparison.Ordinal) is not (>= 0 and var comma) ? first.Where : first.Where[(comma + 2)..];
            where = ChipArt.Fit(where, most);
            d.Plate(l.Filed(12, 12 + after + ChipArt.Measure(where) + 16, 42, 58), DialPlate.Flat(D.Dark));
            d.Text(level, l.E(50) + 20, 51, D.Best, shade: D.Shade);
            d.Text(where, l.E(50) + 20 + after, 51, D.Value, shade: D.Shade);

            var (x, y0) = ((Cut(l.Height / 2) + l.Width) / 2, l.Height / 2 - 10);
            d.Text("Choose", x + 4, y0 - 12, D.Rim, 24, SKTextAlign.Center, D.Shade);
            d.Text(picked.Count > 1 ? "another" : "the other", x - 4, y0 + 12, D.Rim, 24, SKTextAlign.Center, D.Shade);
        }, Whole(l));
        return true;
    }

    private DialBody? LeafBody(TouchArt a, MonSummary mon)
    {
        if (mon.IsEgg) return EggSprite.Get() is { } egg ? new(egg, new SKRectI(0, 0, egg.Width, egg.Height)) : null;
        if (!sprites.TryGetShowdownFront(mon.Look, a.Board.Arrived, out var front)) return null;
        return front is null ? Trips.Icon(a, sprites, mon.Look) : new(SpriteImages.Of(front), ChipArt.Bounds(front));
    }
}
