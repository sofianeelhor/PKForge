using System.Globalization;
using PKForge.Chrome;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>The lower screen: everything that changes, the box they land in, and every game that could take them.</summary>
internal sealed partial class SendScreen
{
    private static readonly string[] Tabs = ["Changes", "Box", "Games"];
    private static readonly (float X, float Width, float Height, int Type)[] FootBeams =
        [(-20, 40, .7f, 1), (30, 8, .7f, 2), (50, 34, .9f, 2), (94, 8, .8f, 1), (112, 52, 1.1f, 1), (174, 9, .8f, 2), (194, 60, 1.1f, 2)];
    private const float RowOf = 39.4f;

    // How far the changes and the games are scrolled, how far they can be, and where a finger took hold of them.
    private float _scroll, _most, _list, _listMost;
    private float? _held;
    private int _row;

    /// <summary>What a list hangs on: an arc down its middle, its two sides, and where it begins and ends.</summary>
    /// <param name="Left">Its left side at a height.</param>
    /// <param name="Inset">How far from it the words begin.</param>
    private readonly record struct Ground(Func<float, float> Rim, Func<float, float> Left, float Right, float Top, float Bottom, float Inset = 31)
    {
        public float Text(float y) => Left(y) + Inset;
    }

    private static float Edge(float y) => -20;

    protected override void PaintLower(ChipArt a)
    {
        var w = a.Page.Width;
        a.Strip(Tabs, _tab, w / 2, (i, shape) => Tap(shape, () => { _tab = i; _scroll = 0; Redraw(); }), 5, 31, 46, keys: false);
        switch (_tab)
        {
            case 0:
                var changes = new Ground(y => 176 + Dial.E(y - 10) * 0.85f, Edge, w, 38, 360 + a.Page.Spare);
                Keep(a, "changes", (_at, _stamp, Here.Version, _who, _copy, _scroll), art =>
                {
                    Disc(art, changes.Rim, T.Dark);
                    Thrown(art, changes);
                    Changes(art, changes);
                    art.Strip(Tabs, _tab, w / 2, null, 5, 31, 46, keys: false);
                });
                break;
            case 1:
                if (Here is { Barred: false, Read: { } read })
                    Keep(a, "box", (_at, Here.Version, _box, _slot), art => PaintBox(art, read, -76, 31, 351 + (w - 413), w + 20, 40, 316, PutHere));
                else
                    a.Say(Here.Check is null ? $"Reading {Here.Place.Name}" : Refusal(Here).Listed, w / 2, 180, Soft, SKTextAlign.Center, 16);
                break;
            default:
                var games = new Ground(y => 126 + Dial.E(y - 20), Edge, w, 40, 340);
                Keep(a, "games", (_at, _stamp, string.Join(',', _sights.Select(s => s.Version)), _list, _copy), art =>
                {
                    Disc(art, games.Rim, T.Panel);
                    if (Before is { } mon && Drawn(_r.Drawn(Who), mon) is { } body)
                    {
                        var step = body.Step(118, 150, 5);
                        art.Body(body, new(MathF.Max(-1 + body.Drawn.Width * step / 6, 52), 262), step);
                    }
                    Games(art, games, _at);
                    if (Here.Place.File is { } file) art.Say(ChipArt.Fit(file, w - 16), w / 2, 351, Soft, SKTextAlign.Center);
                });
                break;
        }
    }

    /// <summary>The wheel's edge down the lower screen, the game's picture in it.</summary>
    private void Disc(ChipArt a, Func<float, float> rim, SKColor ground)
    {
        var (top, foot) = (-a.Page.Spare - 10, 370 + a.Page.Spare);
        using var disc = new SKPath();
        disc.MoveTo(-20, foot);
        disc.LineTo(-20, top);
        for (var y = top; y <= foot; y += 8) disc.LineTo(rim(y), y);
        disc.Close();
        a.Plate(disc, DialPlate.Flat(ground));
        if (Heart is { } hero) Hero(a, disc, hero, 360);
        a.Outline(disc, T.Edge, 1.2f);
    }

    /// <summary>Its colours on the far side, and the Pokémon as it lands.</summary>
    private void Thrown(ChipArt a, Ground at)
    {
        if (Here.Barred) { if (Before is { } stays && Drawn(_r.Drawn(Who), stays) is { } same) AtFoot(a, same); return; }
        using var beyond = new SKPath();
        beyond.MoveTo(at.Right + 20, at.Bottom + 10);
        beyond.LineTo(at.Right + 20, -a.Page.Spare - 10);
        for (var y = -a.Page.Spare - 10; y <= at.Bottom + 10; y += 8) beyond.LineTo(at.Rim(y) + 1, y);
        beyond.Close();
        if (Here.Read is not null) a.Inside(beyond, () => a.Beams(y => at.Rim(y) + 40, -12, at.Bottom + 12, FootBeams, Types(Here), 0.62f, 0, (at.Right - 160) / 253));
        if (Now is { After: { } mon } && Drawn(Here.Drawn, mon) is { } body) AtFoot(a, body);
    }

    private static void AtFoot(ChipArt a, DialBody body)
    {
        var step = body.Step(134, 132, 6);
        a.Body(body, new(a.Page.Width - 5 - body.Drawn.Width * step / 6, 355), step);
    }

    /// <summary>A plate whose two ends follow the wheel.</summary>
    private static DialPoint[] Bent(Func<float, float> left, Func<float, float> right, float top, float bottom)
    {
        var middle = (top + bottom) / 2;
        return [new(left(bottom), bottom, 3.5f), new(left(middle), middle), new(left(top), top, 3.5f), new(right(top), top, 3.5f), new(right(middle), middle), new(right(bottom), bottom, 3.5f)];
    }

    // ── Everything that changes ────────────────────────────────────────────

    private void Changes(ChipArt a, Ground at)
    {
        var y = at.Top;
        _most = 0;
        if (Here.Check is null) Said(a, at, ref y, DialPlate.Rest, $"Reading {Here.Place.Name}", []);
        else if (Here.Barred || Now is { Goes: false }) Why(a, at, ref y);
        else if (Now is { After: { } after } now)
        {
            var lines = Crossing.InOrder(now.Lines);
            void List(ChipArt art, ref float down)
            {
                foreach (var line in lines)
                    if (!line.Kept) Moves(art, at, ref down, line, after);
                var kept = lines.Where(line => line.Kept).ToList();
                if (kept.Count == 0) return;
                if (kept.Count < lines.Count) down += 2;
                Band(art, at, ref down, kept.Count == lines.Count ? "Everything stays" : "The rest stays");
                Kept(art, at, ref down, kept, after);
            }
            // The verdict stays in sight at the foot when the list is longer than the page.
            using var nowhere = new SKNoDrawCanvas(1, 1);
            var blank = new ChipArt(nowhere, a.Page);
            var (end, tall) = (at.Top, 0f);
            List(blank, ref end);
            Judged(blank, at, ref tall, now, after);
            var foot = MathF.Min(end, at.Bottom - tall);
            _most = MathF.Max(0, end - foot);
            _scroll = MathF.Min(_scroll, _most);
            a.Canvas.Save();
            a.Canvas.ClipRect(new SKRect(-1, at.Top - 3, at.Right + 1, _most > 0 ? foot : at.Bottom));
            y -= _scroll;
            List(a, ref y);
            a.Canvas.Restore();
            Judged(a, at, ref foot, now, after);
        }
    }

    /// <summary>Why it can't go, whole.</summary>
    private void Why(ChipArt a, Ground at, ref float y)
    {
        var sight = Here;
        var (title, _, first, second) = Refusal(sight);
        var bar = sight.Read?.Each[Who].Bar;
        if (bar is not null && !sight.Barred) title = KindOf(Who) is var kind && Fate(sight.Read!.Each[Who], sight.Place.Name).Says is [var says, ..] ? says : kind;
        // Of several, the title says it all but for how far the game goes.
        var several = !One && sight.Barred && bar?.Kind is TransferBarKind.SpeciesTooNew or TransferBarKind.SpeciesAbsent;
        var why = several ? bar!.LastSpecies is > 0 and var last ? $"{sight.Place.Name} ends at No. {last}." : "" : sight.Check!.Unreadable ?? sight.Check.ReadOnly ?? (bar?.Kind is TransferBarKind.Lacks && !(_before[Who] is { IsEgg: true }) ? bar.Sentence : $"{first} {second}".Trim());
        Said(a, at, ref y, DialShapes.Bad, title, Lines(why, at.Rim(at.Top + 40) + 84));
    }

    /// <summary>A title and what it means, as many lines as that takes.</summary>
    private static void Said(ChipArt a, Ground at, ref float y, DialPlate look, string title, IReadOnlyList<string> lines)
    {
        var end = y + 18 + (title.Length > 0 ? 3 : -10) + lines.Count * 13;
        a.Plate(Bent(at.Left, v => at.Rim(v) + 104, y, end), look);
        var line = y + 11;
        if (title.Length > 0) { a.Say(title, at.Text(line), line, T.Ink, size: 16); line += 14.5f; }
        foreach (var text in lines) { a.Say(text, at.Text(line), line, title.Length > 0 && look != DialPlate.Rest ? Pale : T.Ink); line += 13; }
        y = end + 2.5f;
    }

    private static SKColor Pale => PksmPaint.Mix(T.Ink, DialShapes.BadInk, 0.25f);

    private static List<string> Lines(string text, float room)
    {
        List<string> lines = [];
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (lines.Count > 0 && ChipArt.Measure($"{lines[^1]} {word}") <= room) lines[^1] += " " + word;
            else lines.Add(word);
        // Japanese and Korean have no spaces to break at.
        for (var i = 0; i < lines.Count; i++)
        {
            var fits = lines[i].Length;
            while (fits > 1 && ChipArt.Measure(lines[i][..fits]) > room) fits--;
            if (fits == lines[i].Length) continue;
            lines.Insert(i + 1, lines[i][fits..]);
            lines[i] = lines[i][..fits];
        }
        return lines;
    }

    /// <summary>One thing that changes: what it was up to the rim, what it becomes past it.</summary>
    private void Moves(ChipArt a, Ground at, ref float y, CrossingLine line, MonSummary after)
    {
        if (line.Sentence)
        {
            // The conversion's own words, whole.
            Said(a, at, ref y, line.Kind == CrossingKind.Lost && !_copy ? DialShapes.Bad : DialPlate.Cold, "", Lines(line.After, at.Rim(y) + 84));
            return;
        }
        const float tall = 18.7f;
        var (y0, y1, middle) = (y, y + tall, y + tall / 2);
        var gone = line.Kind == CrossingKind.Lost;
        var lost = gone && !_copy;
        var off = lost ? 11 : 4;
        a.Plate(Bent(at.Left, v => at.Rim(v) - off, y0, y1), lost ? DialShapes.Bad : DialPlate.Rest);
        a.Plate(Bent(v => at.Rim(v) + 5, v => at.Rim(v) + 226, y0, y1), gone ? DialShapes.Dark : Typed(line.TypeAfter));
        var x = at.Rim(middle) - off - 8;
        var (inkOld, inkNow) = (lost ? T.Ink : Soft, lost ? DialShapes.BadInk : gone ? Soft : T.Ink);
        if (line.Topic is CrossingTopic.Ivs or CrossingTopic.Evs && Before is { } mon)
        {
            var (old, now) = line.Topic == CrossingTopic.Ivs ? (mon.IVs, after.IVs) : (mon.EVs, after.EVs);
            y += 21.2f;
            // The Game Boy games' stat experience goes to 65535: six of those don't fit on half a line.
            // Its name is the long one too: the six columns start after it, on both rows.
            float After(MonSummary one, float least) => one.ClassicTraining ? MathF.Max(least, ChipArt.Measure("Stat Exp") + 12) : least;
            var (first, then) = (After(mon, 34), After(after, 38));
            if (old.Max() > (mon.ClassicTraining ? 99 : 999)) a.Say(line.Before, x, middle + 0.5f, Soft, SKTextAlign.Right);
            else Stats(a, line.Before, old, at.Text(middle), middle, first, MathF.Min(23, (at.Rim(middle) - at.Text(middle) - first - 12) / 5), Soft);
            if (now.Max() > 999) a.Say(line.After, at.Rim(middle) + 15, middle + 0.5f, T.Ink);
            else Stats(a, line.After.StartsWith("Other ", StringComparison.Ordinal) ? line.Before : line.After, now, at.Rim(middle) + 15, middle, then, 27, T.Ink);
            return;
        }
        if (TypeFacts.IsValid(line.TypeBefore) && !lost) { Chip(a, x, middle, line.TypeBefore, false); x -= 9; }
        var start = at.Rim(middle) + 15;
        if (TypeFacts.IsValid(line.TypeAfter) && !gone) { Chip(a, start - 1, middle, line.TypeAfter, true); start += 6; }
        if (line.Topic == CrossingTopic.Item)
        {
            if (ChipItems.Of(line.Before, Arrived) is { } had) { Small(a, had, x - had.Drawn.Width / 3f, middle); x -= had.Drawn.Width * 2 / 3f + 5; }
            if (!gone && ChipItems.Of(line.After, Arrived) is { } gets) { Small(a, gets, start + gets.Drawn.Width / 3f, middle); start += gets.Drawn.Width * 2 / 3f + 5; }
        }
        a.Say(ChipArt.Fit(line.Before, x - at.Left(middle) - 8), x, middle + 0.5f, inkOld, SKTextAlign.Right);
        var room = MathF.Min(at.Rim(middle) + 216, at.Right - 6) - start;
        a.Say(ChipArt.Fit(gone && _copy ? "Not on the copy" : line.After, room), start, middle + 0.5f, inkNow);
        y += 21.2f;
    }

    private static void Small(ChipArt a, (SKImage Image, SKRectI Drawn) item, float x, float y) => a.Picture(item.Image, item.Drawn, x, y, 2, standing: false);

    private static void Chip(ChipArt a, float x, float y, int type, bool lit)
    {
        x = ChipArt.Round(x);
        a.Rect(x - 2, y - 5, x + 2, y + 5, Mark(type, lit));
    }

    private static void Stats(ChipArt a, string label, IReadOnlyList<int> values, float x, float y, float from, float step, SKColor ink)
    {
        a.Say(label, x, y + 0.5f, Soft);
        for (var i = 0; i < Math.Min(6, values.Count); i++)
        {
            var middle = ChipArt.Round(x + from + i * step);
            a.Say(values[i].ToString(CultureInfo.InvariantCulture), middle, y - 1.5f, values[i] > 0 ? ink : Quiet, SKTextAlign.Center);
            if (values[i] > 0) a.Rect(middle - 7, ChipArt.Round(y) + 5, middle + 7, ChipArt.Round(y) + 7, DialShapes.StatInks[i]);
        }
    }

    private static string Number(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private static void Band(ChipArt a, Ground at, ref float y, string text)
    {
        a.Plate(Bent(at.Left, v => at.Rim(v) + 92, y, y + 15), DialPlate.Flat(T.Page));
        a.Say($"-- {text} --", (at.Rim(y + 8) + 92 + MathF.Max(0, at.Left(y + 8))) / 2, y + 8, T.Ink, SKTextAlign.Center);
        y += 17.5f;
    }

    private static readonly CrossingTopic[] Pairs = [CrossingTopic.Nature, CrossingTopic.Ability, CrossingTopic.Form, CrossingTopic.Ball, CrossingTopic.Tera];

    private void Kept(ChipArt a, Ground at, ref float y, List<CrossingLine> kept, MonSummary after)
    {
        const float tall = 17.4f, step = tall + 2.5f;
        float Plate(DialPlate look, ref float top)
        {
            a.Plate(Bent(at.Left, v => at.Rim(v) + 92, top, top + tall), look);
            top += step;
            return top - step + tall / 2;
        }
        foreach (var line in kept.Where(line => line.Topic is CrossingTopic.Item or CrossingTopic.Move))
        {
            var middle = Plate(Typed(line.TypeAfter), ref y);
            var from = at.Text(middle);
            if (line.Topic == CrossingTopic.Item && ChipItems.Of(line.After, Arrived) is { } item) { Small(a, item, from + item.Drawn.Width / 3f, middle); from += item.Drawn.Width * 2 / 3f + 5; }
            a.Say(ChipArt.Fit(line.After, at.Rim(middle) + 74 - from), from, middle + 0.5f, T.Ink);
            if (TypeFacts.IsValid(line.TypeAfter)) Chip(a, at.Rim(middle) + 84, middle, line.TypeAfter, true);
        }
        // Two short facts to a line, when they fit side by side.
        List<(string Label, string Value)> facts = [];
        if (kept.Any(line => line.Topic == CrossingTopic.Egg)) facts.Add(("Egg", "still inside"));
        if (kept.Any(line => line.Topic == CrossingTopic.Shiny)) facts.Add(("Colors", "Shiny"));
        foreach (var topic in Pairs)
            if (kept.Find(line => line.Topic == topic) is { } fact) facts.Add((topic.ToString(), topic == CrossingTopic.Tera ? fact.After.Replace("Tera ", "", StringComparison.Ordinal) : fact.After));
        if (kept.Find(line => line.Topic == CrossingTopic.Trainer) is { } trainer) facts.Add(("Trainer", trainer.After.Length > 0 && trainer.After != trainer.Before ? $"{trainer.Before}, {trainer.After}" : trainer.Before));
        if (kept.Find(line => line.Topic == CrossingTopic.Met) is { } met) facts.Add(("Met", met.After));
        for (var i = 0; i < facts.Count; i++)
        {
            var middle = Plate(DialPlate.Cold, ref y);
            var (x, room) = (at.Text(middle), at.Rim(middle) + 84);
            Fact(facts[i], x, middle, 55, room);
            if (i + 1 >= facts.Count || facts[i + 1].Label is "Trainer" or "Met" || ChipArt.Measure(facts[i].Value) > 54 || x + 115 + 46 + ChipArt.Measure(facts[i + 1].Value) > room) continue;
            i++;
            Fact(facts[i], x + 115, middle, 46, room);
        }
        void Fact((string Label, string Value) fact, float from, float middle, float column, float room)
        {
            a.Say(fact.Label, from, middle + 0.5f, Soft);
            a.Say(ChipArt.Fit(fact.Value, room - from - column), from + column, middle + 0.5f, T.Ink);
        }
        foreach (var (topic, values) in ((CrossingTopic, IReadOnlyList<int>)[])[(CrossingTopic.Ivs, after.IVs), (CrossingTopic.Evs, after.EVs)])
        {
            if (kept.Find(line => line.Topic == topic) is not { } line) continue;
            var middle = Plate(DialPlate.Cold, ref y);
            var x = at.Text(middle);
            if (values.Max() <= 999) Stats(a, line.After, values, x, middle, 62, MathF.Min(27, (at.Rim(middle) + 10 - x) / 5), T.Ink);
            else Fact((line.After, values.All(value => value == values[0]) ? $"{Number(values[0])} each" : $"{Number(values.Sum())} in all"), x, middle, 55, at.Rim(middle) + 84);
        }
    }

    /// <summary>What the game makes of it, and why.</summary>
    private void Judged(ChipArt a, Ground at, ref float y, Arrival now, MonSummary after)
    {
        var read = Here.Read!;
        if (after.Legal == true || (!read.Judged && read.Judges)) return;
        var why = CrossingWords.Why(now.Backwards, after.Legal, after.LegalityChecks, after.LegalityLines);
        y += 1;
        if (after.Legal is null) Said(a, at, ref y, DialPlate.Rest, "", Lines(why, at.Rim(y) + 84));
        else Said(a, at, ref y, DialShapes.Bad, Before?.Legal == false ? "Illegal already" : "Illegal", Lines(why, at.Rim(y) + 84));
    }

    // ── Every game ─────────────────────────────────────────────────────────

    /// <summary>A game's answer in a few words.</summary>
    private string Answer(Sight sight, float room)
    {
        if (sight.Check is null) return "Reading…";
        if (sight.Barred) return Refusal(sight).Listed;
        var read = sight.Read!;
        string said;
        if (One) said = CrossingWords.Short(read.Each[0].Lines, read.Each[0].After?.Legal, _copy, Before?.Legal);
        else
        {
            var lose = _copy ? 0 : read.Going.Count(one => one.Lines.Any(line => line.Kind == CrossingKind.Lost));
            said = CrossingWords.Group(Count, Count - read.Going.Count, lose, read.Going.Count(one => one.After?.Legal == false && _before[one.Index]?.Legal != false));
        }
        var more = sight.Place.Backup && sight.Place.Save?.LastModified is { } from ? $"backup from {from.ToString("d MMM", CultureInfo.InvariantCulture)}"
            : sight.Place.Caution is { } caution ? char.ToLowerInvariant(caution[0]) + caution[1..] : null;
        if (more is null) return said;
        // Nothing to lose there: what is left to do says more.
        if (said == "Nothing lost") return char.ToUpperInvariant(more[0]) + more[1..];
        return ChipArt.Measure($"{said}, {more}") <= room ? $"{said}, {more}" : said;
    }

    /// <summary>One plate a game: at the rim when it takes them, standing off when it doesn't.</summary>
    private void Games(ChipArt a, Ground at, int chosen)
    {
        var tall = RowOf - 3;
        _listMost = MathF.Max(0, _sights.Length * RowOf - (at.Bottom - at.Top + 20));
        _list = Math.Clamp(_list, 0, _listMost);
        var end = MathF.Min(at.Bottom + 20, at.Top + _sights.Length * RowOf);
        a.Canvas.Save();
        a.Canvas.ClipRect(new SKRect(-1, at.Top - 3, at.Right + 1, _listMost > 0 ? at.Bottom : end + 2));
        using (var arc = new SKPath())
        {
            var foot = MathF.Min(at.Bottom + 4, end);
            for (var y = at.Top; y <= foot; y += 4) { if (y <= at.Top) arc.MoveTo(at.Rim(y), y); else arc.LineTo(at.Rim(y), y); }
            a.Outline(arc, T.Edge, 3);
        }
        for (var pass = 0; pass < 2; pass++)
            for (var i = 0; i < _sights.Length; i++)
            {
                if (i == chosen != (pass == 1)) continue;
                var y0 = at.Top + i * RowOf - _list;
                if (y0 > at.Bottom + 20 || y0 + RowOf < at.Top) continue;
                Game(a, at, i, y0, y0 + tall, pass == 1);
            }
        a.Canvas.Restore();
    }

    private void Game(ChipArt a, Ground at, int i, float y0, float y1, bool on)
    {
        var sight = _sights[i];
        var (barred, middle) = (sight.Barred, (y0 + y1) / 2);
        var off = barred ? 20 : on ? -6 : 4;
        var shape = Bent(v => at.Rim(v) + off, _ => at.Right + 20, y0, y1);
        a.Plate(shape, on ? DialPlate.Gloss : barred ? DialShapes.Dark : DialPlate.Cold, shadow: on);
        Tap(shape, () =>
        {
            // Another game has other boxes, or none that can be read: a slot being chosen is left too.
            if (_face != Face.Trip) Close();
            Go(i, i > _at ? 1 : -1);
        });
        var x = at.Rim(middle) + off + 21 + (on ? 6 : 0);
        if (sight.Icon is { } icon) Picture(a, icon, new(x, middle), 0, 28, barred);
        x += 21;
        var end = at.Right - 8;
        var quiet = on ? T.Ink : barred ? Quiet : Soft;
        var room = end - x;
        var who = sight.Place.Open ? $"{sight.Place.Who}, open now" : sight.Place.Who;
        var name = Short(sight.Place.Name, room - 60, 16);
        a.Say(name, x, middle - 7.5f, barred && !on ? Quiet : T.Ink, size: 16);
        a.Say(ChipArt.Fit(who, room - ChipArt.Measure(name, 16) - 10), end, middle - 7.5f, quiet, SKTextAlign.Right);
        a.Say(ChipArt.Fit(Answer(sight, room), room), x, middle + 8.5f, on ? T.Ink : Soft);
    }

    // ── Moving the lists ───────────────────────────────────────────────────

    private void Scroll(float by)
    {
        if (_face == Face.Trip && (_r.OneScreen || _tab != 0)) return;
        _scroll = Math.Clamp(_scroll + by, 0, _most);
        Redraw();
    }

    /// <summary>Brings a game's row into sight.</summary>
    private void Reveal(int i)
    {
        var (top, room) = (i * RowOf, _sights.Length * RowOf - _listMost);
        _list = Math.Clamp(top < _list ? top - RowOf / 2 : top + RowOf * 1.5f > _list + room ? top + RowOf * 1.5f - room : _list, 0, _listMost);
    }

    private bool DragList(float by, bool games)
    {
        var most = games ? _listMost : _most;
        var held = _held ?? (games ? _list : _scroll) + Math.Clamp(by, -Slack, Slack);
        var at = Math.Clamp(held - by, 0, most);
        // Past an end the finger does not wind up: on its way back the list follows at once.
        _held = at + by;
        if (games) _list = at;
        else _scroll = at;
        Redraw();
        return true;
    }

    protected override bool GoesOn(SKPoint from, SKPoint rest, bool low)
    {
        // Only the lists: the wheel and the box turn one at a time.
        if (_held is not { } held || (low ? _tab == 1 : _face is not (Face.Games or Face.Changes))) return false;
        var games = low ? _tab == 2 : _face == Face.Games;
        return MathF.Abs(Math.Clamp(held - (rest.Y - from.Y), 0, games ? _listMost : _most) - (games ? _list : _scroll)) > 2;
    }

    protected override void DragOver() => _held = null;

    protected override bool DragLow(SKPoint from, SKPoint to, bool ended)
    {
        if (_tab != 1) return DragList(to.Y - from.Y, _tab == 2);
        var by = to.X - from.X;
        if (MathF.Abs(by) < 40) return false;
        if (ended) TurnBox(by < 0 ? 1 : -1);
        return true;
    }

    // ── The same lists over the wheel, without a lower screen ──────────────

    private void PaintOver(ChipArt a)
    {
        var w = a.Page.Width;
        var aside = (1 - DialShapes.Settle(At("over"))) * 60;
        static float Rim(float y) => 282 + Dial.E(y);
        if (_face == Face.Games)
        {
            a.Canvas.Save();
            a.Canvas.Translate(aside, 0);
            Games(a, new(Rim, Edge, w, 13, 329), _row);
            a.Canvas.Restore();
            return;
        }
        // The lower screen's page beside the wheel, its rows between two of its arcs.
        var at = new Ground(y => Rim(y) + 121, y => Rim(y) + 5, w, 8, 329, 14);
        using var beyond = DialArt.Path(Wheel.Slice(Rim(166) + 19, w + 300, -89, 89, 0));
        a.Inside(beyond, () =>
        {
            a.Canvas.Translate(aside, 0);
            if (Here is { Barred: false, Read: not null }) a.Beams(y => at.Rim(y) + 40, -12, at.Bottom + 12, FootBeams, Types(Here), 0.62f, 0, (w - at.Rim(166)) / 253);
            if (Now is { After: { } mon } && !Here.Barred && Drawn(Here.Drawn, mon) is { } body)
            {
                var step = body.Step(134, 132, 6);
                a.Body(body, new(w - 5 - body.Drawn.Width * step / 6, 324), step);
            }
            Changes(a, at);
        });
        Whither(a);
    }
}
