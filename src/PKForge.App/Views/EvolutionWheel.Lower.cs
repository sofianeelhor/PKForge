using PKForge.Domain;
using PKForge.Domain.Strategy;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The lower screen. Several ways stand side by side, a column each, and a finger on one turns the
/// wheel; with a single way, or while a move is asked about, it tells what hits the evolved one.
/// </summary>
internal sealed partial class EvolutionWheel
{
    protected override void PaintLower(ChipArt a)
    {
        if (_ways.Count > 1 && _lesson is null) PaintTable(a);
        else Keep(a, "one", (_cursor, _lesson?.Asked?.Move), PaintHits);
    }

    // ── Several ways, side by side ─────────────────────────────────────────

    // Where the plate of the Pokémon as it is now ends.
    private float _meEnd;
    private const float TableTop = 122, HeadTop = 74, TableX = 121;

    private float ColumnWide(ChipArt a) => (a.Page.Width - TableX - 7) / _ways.Count;

    /// <summary>The left end of a column at a height, on the app's curve.</summary>
    private static float ColumnAt(float x, float y) => TableX + Dial.E(y - 14) + x;

    /// <summary>A piece of the table between two heights and two places across it.</summary>
    private static DialPoint[] Piece(float left, float right, float top, float bottom, float round = 3)
    {
        const int n = 10;
        var points = new DialPoint[(n + 1) * 2];
        for (var i = 0; i <= n; i++)
        {
            var corner = i is 0 or n ? round : 0;
            var y = top + (bottom - top) * i / n;
            points[i] = new(ColumnAt(right, y), y, corner);
            y = bottom - (bottom - top) * i / n;
            points[n + 1 + i] = new(ColumnAt(left, y), y, corner);
        }
        return points;
    }

    /// <summary>A row's own plate: it comes from the screen's edge to the first column.</summary>
    private static DialPoint[] Label(float top, float bottom)
    {
        var points = Piece(0, -4, top, bottom);
        return [new(-12, top), .. points[..11], new(-12, bottom)];
    }

    private void PaintTable(ChipArt a)
    {
        Keep(a, "table", 0, PaintRows);
        Keep(a, "column", _cursor, PaintColumn);
        for (var i = 0; i < _ways.Count; i++)
        {
            var way = i;
            Tap(Piece(i * ColumnWide(a), (i + 1) * ColumnWide(a), HeadTop, 346, 0), () => TurnTo(way));
        }
    }

    private void PaintRows(ChipArt a)
    {
        var t = DialTone.Current;
        var (numbers, wide) = (Numbers(), ColumnWide(a));
        var pitch = 189f / numbers.Count;
        var whole = wide * _ways.Count;
        for (var i = 0; i < _ways.Count; i++)
        {
            var way = _ways[i].Best;
            a.Plate(Piece(i * wide + 1, (i + 1) * wide - 1, HeadTop, TableTop - 4), way.CanGo ? Tinted(InkOf(way.Types), 0.22f, 0.5f, 0.3f) : DialShapes.Dark);
            PaintHead(a, way, i * wide + wide / 2, wide);
        }
        for (var j = 0; j <= numbers.Count; j++)
        {
            var (y0, y1) = j < numbers.Count ? (TableTop + j * pitch, TableTop + (j + 1) * pitch - 3) : (TableTop + 189, TableTop + 220f);
            a.Plate(Piece(1, whole - 1, y0, y1), DialPlate.Rest);
            a.Plate(Label(y0, y1), DialPlate.Cold);
            var y = (y0 + y1) / 2;
            var edge = ColumnAt(-4, y);
            if (j == numbers.Count) { a.Say("It takes", edge - 9, y, t.ColdInk, SKTextAlign.Right); break; }
            Chip(a, edge - 90, y, 17, numbers[j].Ink);
            a.Say(numbers[j].Label, edge - 84, y, t.ColdInk);
            a.Say(_ways[0].Best.StatsBefore[numbers[j].Index].ToString(), edge - 9, y, t.Rim, SKTextAlign.Right, 16);
        }
        for (var i = 0; i < _ways.Count; i++) PaintNumbers(a, i, false);

        // The Pokémon as it is now, over its own numbers. Where the first column's one stands close to
        // its plate, the level goes under the name.
        if (Front(_plan.Look(_plan.Species, _plan.Form)) is { } me) a.Body(me, new(46, TableTop - 1), me.Step(84, 78, 5));
        var level = $"Lv. {_plan.Level}";
        var free = ColumnAt(wide / 2, 60) - 38;
        var line = ChipArt.Measure(_plan.Called, 16) + ChipArt.Measure(level) + 26;
        var under = line > free;
        var size = under ? DialShapes.SizeFor(_plan.Called, free - 18, 16) : 16;
        var name = under ? ChipArt.Fit(_plan.Called, free - 18, size) : _plan.Called;
        var end = under ? MathF.Max(ChipArt.Measure(name, size), ChipArt.Measure(level)) + 16 : line;
        _meEnd = end;
        a.Plate(DialArt.Lean(-9, end, 8, under ? 42 : 28, (under ? 34 : 20) * DialShapes.BannerLean), DialPlate.Cold);
        a.Say(name, 8, under ? 17 : 18, t.Ink, size: size);
        a.Say(level, under ? 9 : end - 5, under ? 33 : 18, t.Best, under ? SKTextAlign.Left : SKTextAlign.Right);
    }

    /// <summary>The evolved one on its own colour: its box picture, or its icon where the columns are narrow.</summary>
    private void PaintHead(ChipArt a, EvolutionOption way, float x, float wide)
    {
        var look = _plan.Look(way.Species, way.Form);
        var y = (HeadTop + TableTop - 4) / 2;
        if (wide < 54) BankChip.Icon(a, look, null, false, ColumnAt(x, y), y + 11, 2, Sprites, Arrived);
        else if (Small(look) is { } body) a.Body(body, new(ColumnAt(x, y), y), body.Step(wide - 4, 48, 3), standing: false);
    }

    private void PaintNumbers(ChipArt a, int column, bool on)
    {
        var t = DialTone.Current;
        var (numbers, wide, way) = (Numbers(), ColumnWide(a), _ways[column].Best);
        var pitch = 189f / numbers.Count;
        // One size for the whole table: the one its longest number fits in.
        var large = _ways.SelectMany(other => other.Best.StatsAfter).Max() < 100 || ChipArt.Measure("000", 16) < wide - 8;
        for (var j = 0; j < numbers.Count; j++)
        {
            var (y0, y1, index) = (TableTop + j * pitch, TableTop + (j + 1) * pitch - 3, numbers[j].Index);
            var y = (y0 + y1) / 2;
            var value = way.StatsAfter[index];
            var most = _ways.Max(other => other.Best.StatsAfter[index]);
            // The best of them all is lit; where they are all the same there is none.
            var best = value == most && _ways.Any(other => other.Best.StatsAfter[index] != most);
            var c = numbers[j].Ink;
            var x = ColumnAt(column * wide + wide / 2, y);
            var lit = new DialPlate(Mix(c, SKColors.White, 0.2f), Mix(c, SKColors.Black, 0.15f), on ? t.Rim : Mix(c, SKColors.White, 0.45f), 1);
            if (best)
            {
                var aside = MathF.Max(4, (wide - 46) / 2);
                a.Plate(Piece(column * wide + aside, (column + 1) * wide - aside, y0 + 5, y1 - 5, 2.5f), lit);
            }
            var size = !large ? 12f : best && ChipArt.Measure(value.ToString(), 20) < wide - 10 ? 20 : 16;
            a.Say(value.ToString(), x, y, best ? On(c) : on ? t.Ink : Soft, SKTextAlign.Center, size, !best ? t.Shade : On(c) == SKColors.White ? Mix(c, SKColors.Black, 0.6f) : lit.Top);
        }
        var foot = TableTop + 204.5f;
        var at = new SKPoint(ColumnAt(column * wide + wide / 2, foot), foot);
        if (!way.CanGo) a.IconAt("padlock", at, 0, on ? t.Ink : t.Label);
        else if (PictureOf(way.Ask) is { } item) a.Picture(item.Image, item.Drawn, at.X, at.Y, ItemStep(item.Drawn, 3, 24), false);
        else if (!HasPicture(way.Ask)) a.IconAt(IconOf(way.Ask.Kind), at, 0, on ? t.Ink : t.Rim);
    }

    /// <summary>The chosen way: its column iced from its feet to the table's foot, and itself standing on it.</summary>
    private void PaintColumn(ChipArt a)
    {
        var (way, wide) = (Chosen, ColumnWide(a));
        a.Plate(Piece(_cursor * wide - 2, (_cursor + 1) * wide + 2, 60, 346, 4), DialPlate.Gloss, shadow: true);
        PaintNumbers(a, _cursor, true);
        var body = Front(_plan.Look(way.Species, way.Form));
        var step = body?.Step(120, 72, 4) ?? 1;
        var half = (body?.Drawn.Width ?? 0) * step / 6;
        var x = Math.Clamp(ColumnAt((_cursor + 0.5f) * wide, 60), half + 4, a.Page.Width - 4 - half);
        // Its name stands at the side it leaves free.
        var (before, after) = (x - half - _meEnd, a.Page.Width - x - half);
        var look = way.CanGo ? DialPlate.Gloss : DialPlate.Cold;
        if (after >= before || ChipArt.Measure(way.SpeciesName, 28) + 26 < after) a.Banner(way.SpeciesName, a.Page.Width + 9, 8, 40, look, 28, SKTextAlign.Right, MathF.Min(130, after - 20));
        else a.Banner(way.SpeciesName, x - half - 5, 8, 40, look, 28, SKTextAlign.Right, MathF.Min(130, before - 36));
        if (body is not null) a.Body(body, new(x, 78), step);
    }

    // ── One way: what hits it ──────────────────────────────────────────────

    private static readonly DialWheel LowHub = new(206, 202);
    private const float LowDeep = 76;

    private static readonly (float, float, float, int)[] LowBeams = [(-82, 26, 1.2f, 1), (-46, 6, .9f, 2), (-30, 36, 1.2f, 2), (16, 7, 1, 1), (32, 40, 1.2f, 1)];

    /// <summary>How long a slice is: the more it hurts, the longer.</summary>
    private static float Reach(double factor, bool harder) => factor switch
    {
        0 => 146, <= 0.25 => 148, < 1 => 150, <= 1.25 => 160, < 2 => 166, 2 => harder ? 168 : 180, < 4 => 175, _ => 182,
    };

    /// <summary>The evolved one is the hub, and the types that do more or less to it are its slices. What evolving changed is iced.</summary>
    private void PaintHits(ChipArt a) => PaintHits(a, 0);

    /// <param name="left">Where its name starts.</param>
    private void PaintHits(ChipArt a, float left)
    {
        var (t, way) = (DialTone.Current, Chosen);
        var hub = LowHub with { X = LowHub.X + a.Page.Extra / 2 + 113.5f };
        var before = Matchup.Defense(_plan.Generation, _plan.Types, _plan.Ability is { Id: > 0 } had ? had.Id : null, _plan.Ability?.Name);
        var after = Matchup.Defense(_plan.Generation, way.Types, way.Ability is { Id: > 0 } has ? has.Id : null, way.Ability?.Name);
        // Another type changes nearly all of them: nothing stands out then.
        var changed = Matchup.Changes(before, after).Select(change => change.Type).ToHashSet();
        if (changed.Count > 4) changed = [];

        for (var angle = 15f; angle < 165; angle += 25)
            a.Plate(hub.Slice(LowDeep + 4, 146, angle + 0.6f, angle + 24.4f, 3.5f), new(t.PlaceTop, t.Panel, t.Line, 1));
        using (var disc = new SKPath())
        {
            disc.AddCircle(hub.X, hub.Y, LowDeep - 1);
            a.Plate(disc, DialPlate.Flat(t.Panel));
            a.Inside(disc, () => a.Beams(y => hub.X + Dial.E(y - 36), hub.Y - LowDeep, hub.Y + LowDeep, LowBeams, Beams(way.Types), 0.6f, 0, 1));
        }
        PaintSlices(a, hub, after, changed);
        if (Front(_plan.Look(way.Species, way.Form)) is { } body) a.Body(body, new(hub.X, hub.Y - 3), body.Step(148, 142, 8), standing: false);
        a.Banner(way.SpeciesName, left - 9, 8, 40, DialPlate.Gloss, 28, room: 130);
        var x = left + 9;
        foreach (var type in way.Types) x = a.TypeTag(type, x, 46) + 4;
        PaintBars(a, Matchup.Said(before, after));
    }

    private static void PaintSlices(ChipArt a, DialWheel hub, DefenseCard card, HashSet<int> changed)
    {
        var t = DialTone.Current;
        var hits = card.Relations.OrderBy(relation => relation.Factor).ThenByDescending(relation => changed.Contains(relation.Type)).ThenBy(relation => relation.Type).ToArray();
        if (hits.Length == 0) return;
        float Weight(TypeRelation hit) => hit.Factor == 0 ? 18 : hit.Factor < 1 ? 23 : 20.5f;
        var share = 210 / hits.Sum(Weight);
        var harder = hits[^1].Factor > 2;
        // Few of them leave each room for its words; many are told along the slice.
        var along = hits.Length > 10;
        var places = new (float From, float To)[hits.Length];
        var angle = 165f;
        for (var i = 0; i < hits.Length; i++) (places[i], angle) = ((angle, angle + Weight(hits[i]) * share), angle + Weight(hits[i]) * share);
        for (var pass = 0; pass < 2; pass++)
            for (var i = 0; i < hits.Length; i++)
            {
                var (hit, fresh) = (hits[i], changed.Contains(hits[i].Type));
                if (fresh != (pass == 1)) continue;
                var (c, none) = (TypeInk(hit.Type), hit.Factor == 0);
                var far = Reach(hit.Factor, harder) + (fresh ? 7 : 0);
                var look = fresh ? DialPlate.Gloss : none ? new(Mix(c, t.Dark, 0.72f), Mix(c, t.Dark, 0.84f), Mix(c, t.Panel, 0.35f), 1) : Tinted(c, 0.12f, 0.46f, 0.3f);
                var gap = fresh ? -0.4f : 0.6f;
                a.Plate(hub.Slice(LowDeep + 4, far, places[i].From + gap, places[i].To - gap, 4), look, shadow: fresh);
                var middle = (places[i].From + places[i].To) / 2;
                var ground = Mix(look.Top!.Value, look.Bottom!.Value, 0.4f);
                var (ink, shade) = fresh ? (t.Ink, t.Shade) : (none ? Soft : On(ground), none ? t.Shade : ShadeOn(ground));
                var (name, factor) = (TypeFacts.Name(hit.Type), Matchup.FactorLabel(hit.Factor));
                if (along)
                {
                    var left = Math.Cos(middle * Math.PI / 180) < 0;
                    a.Around(hub.At(far - 6, middle), left ? middle + 180 : middle, () =>
                    {
                        var side = left ? SKTextAlign.Left : SKTextAlign.Right;
                        a.Say(name, 0, -5, ink, side, shade: shade);
                        a.Say(factor, 0, 7, ink, side, shade: shade);
                    });
                    continue;
                }
                var strong = hit.Factor > 1;
                var at = hub.At(far - (strong ? 31 : 25) - 6 * MathF.Abs(MathF.Cos(middle * MathF.PI / 180)), middle);
                a.Say(name, at.X, at.Y - 6, ink, SKTextAlign.Center, shade: shade);
                a.Say(factor, at.X, at.Y + 7, ink, SKTextAlign.Center, strong ? 16 : 12, shade);
            }
    }

    /// <summary>Its ability and the move it can learn, with what they do.</summary>
    private void PaintBars(ChipArt a, string? said)
    {
        var (t, way) = (DialTone.Current, Chosen);
        var right = a.Page.Width;
        var offer = _lesson?.Asked ?? way.Moves.FirstOrDefault();
        if (way.Ability is { } ability)
        {
            var told = Wrapped(ability.Effect, right - 41 - 14 - Beside("Ability", ability.Name), 2);
            if (said is not null) told.Add(said);
            // Without a move under it, it stands at the foot and the whole wheel is seen.
            var foot = offer is null ? 353 : 313;
            var top = foot - (told.Count > 2 ? 42 : 37);
            a.Plate(DialArt.Lean(-9, right - 41, top, foot, (foot - top) * DialShapes.BannerLean, 4), DialPlate.Rest);
            Words(11, "Ability", ability.Name, told, said is not null, t.Label, t.Rim, foot - 37);
        }
        if (offer?.Fact is not { } fact) return;
        var c = TypeInk(fact.Type);
        var look = Tinted(c, 0.45f, 0.68f, 0.2f);
        a.Plate(DialArt.Lean(40, right + 11, 316, 353, 37 * DialShapes.BannerLean, 4), look);
        var ink = On(look.Top!.Value);
        var numbers = fact.Category == MoveCategory.Status ? $"No damage   {fact.PP} PP" : $"Power {(fact.Power > 1 ? fact.Power : "varies")}   {fact.PP} PP";
        var how = _lesson is null ? "Can learn" : offer.EvolutionMove ? "On evolving" : $"At Lv. {way.LevelThen}";
        var does = Wrapped(fact.Effect, right - 59 - 8 - Beside(how, offer.Name), 2);
        // The window tells its numbers once it is asked about; here they come after what it does.
        if (does.Count < 2) does.Add(numbers);
        Words(59, how, offer.Name, does, false, Mix(ink, look.Top!.Value, 0.25f), ink, 316);

        // What is told starts after the name, at one place for all but the longest ones.
        float Beside(string label, string name) => Math.Clamp(MathF.Max(ChipArt.Measure(label), ChipArt.Measure(name, DialShapes.SizeFor(name, 114, 16))) + 14, 104, 128);

        void Words(float x, string label, string name, IReadOnlyList<string> told, bool lit, SKColor quiet, SKColor ink, float y)
        {
            a.Say(label, x, y + 9, quiet);
            var size = DialShapes.SizeFor(name, 114, 16);
            a.Say(ChipArt.Fit(name, 114, size), x + 1, y + 25, ink, size: size);
            var (first, pitch) = told.Count switch { 1 => (18f, 0f), 2 => (11, 14), _ => (3, 12.5f) };
            for (var i = 0; i < told.Count; i++)
                a.Say(told[i], x + Beside(label, name) + i * 3, y + first + i * pitch, i == told.Count - 1 && lit ? t.Best : quiet == t.Label ? Mix(t.Label, t.Value, 0.8f) : ink);
        }
    }
}
