using PKForge.Chrome;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>Several at once, each a slice of the wheel; and the game that takes none, with those that would.</summary>
internal sealed partial class SendScreen
{
    // ── Several ────────────────────────────────────────────────────────────

    /// <summary>What a slice of the group says over there: two short lines at most.</summary>
    private (How How, IReadOnlyList<string> Says) Fate(Arrival one, string game) => one.Bar is { } bar
        ? (_copy ? How.Miss : How.Lost, [bar.Kind switch
        {
            // An egg keeps its secret.
            TransferBarKind.SpeciesTooNew or TransferBarKind.SpeciesAbsent when _before[one.Index]?.IsEgg != true => $"Not in {game}",
            TransferBarKind.OnlyItsOwn => "Only takes its own",
            TransferBarKind.NoRoom => "No room",
            TransferBarKind.Unreadable => "Can't be read",
            _ => "Can't go in",
        }])
        : (one.Lines.All(line => line.Kept || line.Topic is CrossingTopic.Met or CrossingTopic.MetDate or CrossingTopic.Origin) ? How.Kept : How.New, CrossingWords.Pair(one.Lines, _copy, Count > 6));

    /// <summary>The slices in sight. With more of them past an end, the last one there shows only half of itself.</summary>
    private List<(int At, float From, float To, bool Half)> InSight()
    {
        var n = Math.Min(Count, MostSlices);
        var (above, below) = (_first > 0, _first + n < Count);
        var step = (Open1 - Open0 - 1) / (n - (above ? 0.5f : 0) - (below ? 0.5f : 0));
        var from = Open0 + 0.5f;
        var all = new List<(int, float, float, bool)>(n);
        for (var i = 0; i < n; i++)
        {
            var half = (i == 0 && above) || (i == n - 1 && below);
            var to = from + (half ? step / 2 : step);
            all.Add((_first + i, from + 0.28f, to - 0.28f, half));
            from = to;
        }
        return all;
    }

    private void Group(ChipArt a, Sight there, Func<int, float> @out)
    {
        var rows = InSight();
        var fates = rows.Select(row => there.Read is { } read ? Fate(read.Each[_order[row.At]], there.Place.Name) : (How.New, [])).ToArray();
        for (var i = 0; i + 1 < rows.Count; i++)
            if (fates[i].Item1 == How.Kept && fates[i + 1].Item1 == How.Kept && MathF.Min(@out(i), @out(i + 1)) > 0.2f)
                a.Plate(Wheel.Slice(Rim - 12, Rim + 12, rows[i].To, rows[i + 1].From, 0), DialPlate.Flat(T.Dark));
        // The one under the cursor last, over its neighbours.
        foreach (var i in Enumerable.Range(0, rows.Count).OrderBy(i => rows[i].At == _who))
            Member(a, rows[i], fates[i], @out(i), rows.Count);
        // How many are past an end, on the empty slice next to it: half a slice is thinner than words.
        foreach (var row in rows.Where(row => row.Half))
        {
            var (at, past) = row.At == _first ? (Open0 - 2.6f, row.At + 1) : (Open1 + 2.6f, Count - row.At);
            a.SayAt($"{past} more", Wheel.At(Rim - 14, at), at, T.Value, SKTextAlign.Right);
        }
    }

    private static DialPlate Chosen => T.Light ? DialPlate.Gloss
        : new(PksmPaint.Mix(T.GlossTop, T.ColdTop, 0.6f), PksmPaint.Mix(T.GlossBottom, T.ColdTop, 0.35f), T.Rim, 1.5f);

    private void Member(ChipArt a, (int At, float From, float To, bool Half) row, (How How, IReadOnlyList<string> Says) fate, float come, int n)
    {
        var one = _order[row.At];
        var on = row.At == _who;
        var middle = (row.From + row.To) / 2;
        var (lost, kept) = (fate.How == How.Lost && come > 0, fate.How == How.Kept && come > 0);
        var pulled = on ? 8 : 0;
        var edge = Rim - (lost ? 14 : 5);
        var back = (Outer - Rim - 8) * (1 - come);
        if (kept) a.Plate(Wheel.Slice(Inner, edge + (Outer + pulled - edge) * come, row.From, row.To, 4), on ? Chosen : DialPlate.Cold, shadow: on);
        else
        {
            a.Plate(Wheel.Slice(Inner, edge, row.From, row.To, 4), lost ? DialShapes.Bad : on ? Chosen : DialPlate.Rest, shadow: on);
            if (lost && on) { using var ring = DialArt.Path(Wheel.Slice(Inner, edge, row.From, row.To, 4)); a.Outline(ring, T.Rim, 1.5f); }
            if (come > 0)
            {
                Beyond(a, come, () => a.Plate(Wheel.Slice(Rim + 8 - back, Outer + pulled - back, row.From, row.To, 4),
                    fate.How is How.Lost or How.Miss ? DialShapes.Dark with { Line = on ? T.Rim : T.Line } : on ? Chosen : DialPlate.Cold, shadow: on));
            }
        }
        Tap(Wheel.Slice(Inner, Outer + pulled, row.From, row.To, 0), () => Choose(row.At));

        // Those past an end are counted, not one more name cut in two.
        if (row.Half) return;
        var x = Rim - (lost ? 20 : 8);
        if (Portrait(one) is { } body)
        {
            var step = body.Drawn.Height > 34 * 3 ? body.Step(40, 34) : n > 3 ? 2 : 3;
            var half = body.Drawn.Width * step / 6;
            a.Body(body, Wheel.At(x - half, middle), step, standing: false);
            x -= half * 2 + 5;
        }
        var ink = lost || fate.How != How.Miss ? T.Ink : Soft;
        a.SayAt(Short(KindOf(one), x - 168, 12), Wheel.At(x, middle), middle, ink, SKTextAlign.Right);
        if (come <= 0.5f || fate.Says.Count == 0) return;
        var said = fate.How switch { How.Lost => DialShapes.BadInk, How.Miss => Soft, How.New => T.Ink, _ => T.Value };
        var room = Outer - Rim - 30;
        if (n > 6 || fate.Says.Count == 1)
        {
            var text = ChipArt.Fit(fate.Says[0], room, 12);
            a.SayAt(text, Wheel.At(Rim + 20, middle), middle, said, size: n > 6 ? 12 : DialShapes.SizeFor(text, room - 4, 16));
            return;
        }
        for (var j = 0; j < 2; j++)
        {
            var at = middle + (j == 0 ? -1.15f : 1.25f);
            a.SayAt(ChipArt.Fit(fate.Says[j], room), Wheel.At(Rim + 20, at), at, j == 0 ? T.Ink : on ? T.Value : Soft);
        }
    }

    private DialBody? Portrait(int one) => _before[one] is not { } mon ? null
        : !mon.IsEgg ? Small(mon.Look) : EggSprite.Get() is { } egg ? new DialBody(egg, new SKRectI(0, 0, egg.Width, egg.Height)) : null;

    // ── A game that takes none ─────────────────────────────────────────────

    /// <summary>Why the game on screen takes none of them: on the red plate, in the list of games, and in the key bar's two halves.</summary>
    private (string Plate, string Listed, string First, string Second) Refusal(Sight sight)
    {
        var name = sight.Place.Name;
        if (sight.Check is { Unreadable: { } broken }) return ("It can't be read", "Can't be read", broken, "");
        if (sight.Check is { ReadOnly: not null }) return ("Read-only", "PKForge can only read it", name, "can only be read.");
        if (!One && sight.Read is { } read && read.Each.Select(one => one.Bar?.Kind).Distinct().Count() > 1)
            return (Count == 2 ? "Neither can go" : "None of them can go", Count == 2 ? "Neither can go" : "None of them can go", name, Count == 2 ? "takes neither of them." : "takes none of them.");
        var bar = sight.Read?.Each[Who].Bar;
        var (kind, it) = (KindOf(Who), One ? "it" : "them");
        // An egg keeps its secret.
        if (_before[Who] is { IsEgg: true } && bar?.Kind is TransferBarKind.SpeciesTooNew or TransferBarKind.SpeciesAbsent)
            return ("It can't go in", "Can't take this egg", name, "can't take what's in this egg.");
        if (!One && bar?.Kind is TransferBarKind.SpeciesTooNew or TransferBarKind.SpeciesAbsent)
            return (Count == 2 ? "It has neither" : "It has none of them", $"Has none of {it}", name, Count == 2 ? "has neither of them." : "has none of them.");
        return bar?.Kind switch
        {
            TransferBarKind.SpeciesTooNew => ($"No {kind} here", $"No {kind} there", $"{name} ends at No. {bar.LastSpecies}", $"and {kind} is No. {_before[Who]?.Species}."),
            TransferBarKind.SpeciesAbsent => ($"No {kind} here", $"No {kind} there", name, $"doesn't have {kind}."),
            TransferBarKind.OnlyItsOwn => ("Only its own Pokémon", "Only takes its own Pokémon", name, "only takes its own Pokémon."),
            TransferBarKind.NoRoom => ("No free slot", "No free slot", name, "has no free slot."),
            TransferBarKind.Unreadable => ("It can't be read", "Can't be read", NameOf(Who), "can't be read."),
            _ => (One ? "It can't go in" : "They can't go in", "Can't go there", bar?.Reason is { Length: > 0 } why ? why : name, bar?.Reason is { Length: > 0 } ? "" : "can't take it."),
        };
    }

    private void Refused(ChipArt a)
    {
        var w = a.Page.Width;
        using (var rim = DialArt.Path(Wheel.Slice(Rim - 2, Rim + 2, Open0, Open1, 2))) a.Plate(rim, DialPlate.Flat(DialShapes.Bad.Line ?? T.Edge));
        var plate = Refusal(Here).Plate;
        var (from, to) = (Open0 + 0.7f, -11.6f);
        var middle = (from + to) / 2;
        var size = DialShapes.SizeFor(plate, 200, 20);
        a.Plate(Wheel.Slice(Rim + 10, MathF.Max(486, Rim + 44 + ChipArt.Measure(plate, size)), from, to, 4), DialShapes.Bad);
        a.SayAt(ChipArt.Fit(plate, 250, size), Wheel.At(Rim + 22, middle), middle, T.Ink, size: size);

        var takers = Takers();
        if (takers.Count == 0)
        {
            var (none0, none1) = (-9.9f, -3.2f);
            var said = Unread ? "Reading your other games" : _sights.Length == 1 ? "There's no other game" : One ? "None of your games can take it" : "None of your games can take them";
            a.Plate(Wheel.Slice(Rim + 10, w + 80, none0, none1, 4), DialPlate.Rest);
            a.SayAt(said, Wheel.At(Rim + 22, (none0 + none1) / 2), (none0 + none1) / 2, Soft, size: 16);
            return;
        }
        a.SayAt(One ? "These can take it" : "These can take them", Wheel.At(Rim + 16, -9.6f), -9.6f, T.Best);
        var top = Math.Clamp(_taker - 3, 0, Math.Max(0, takers.Count - 4));
        var step = (Open1 + 7.6f - 0.5f) / (takers.Count > 4 ? 4.5f : 4);
        using var open = DialArt.Path(Wheel.Slice(Rim, w + 300, Open0, Open1 - 0.4f, 0));
        a.Inside(open, () =>
        {
            for (var pass = 0; pass < 2; pass++)
                for (var i = top; i < Math.Min(takers.Count, top + 5); i++)
                    if ((i == _taker) == (pass == 1)) Taker(a, takers[i], i, -7.6f + (i - top) * step + 0.28f, -7.6f + (i - top + 1) * step - 0.28f, w);
        });
    }

    private void Taker(ChipArt a, int place, int i, float from, float to, float w)
    {
        var sight = _sights[place];
        var on = i == _taker;
        var middle = (from + to) / 2;
        var shape = Wheel.Slice(Rim + (on ? 5 : 10), w + 80, from, to, 4);
        a.Plate(shape, on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
        Tap(shape, () => Go(place, 1));
        if (sight.Icon is { } icon) a.PictureAt(icon, Wheel.At(Rim + 33, middle), middle, 28);
        var going = sight.Read!.Going.Count;
        var who = going < Count ? $"Takes {going} of {Count}" : sight.Place.Who;
        var size = DialShapes.SizeFor(sight.Place.Name, 122, 20);
        var name = Short(sight.Place.Name, 122, size);
        a.SayAt(name, Wheel.At(Rim + 55, middle), middle, T.Ink, size: size);
        // On the last rows the Pokémon stands nearer, above the key bar, or not at all.
        var far = middle <= 0 ? w - 32 : MathF.Min(w - 32, (312 - 166) / MathF.Sin(middle * MathF.PI / 180));
        var (after, wide) = (Rim + 63 + ChipArt.Measure(name, size), ChipArt.Measure(who));
        var stands = on && after + wide < far - 28;
        var column = MathF.Max(after, MathF.Min(484, (stands ? far - 28 : w - 60) - wide));
        a.SayAt(ChipArt.Fit(who, w - 8 - column), Wheel.At(column, middle), middle, on ? T.Value : Soft);
        if (stands && Portrait(Who) is { } body) a.Body(body, Wheel.At(far, middle), body.Step(52, 44, 6), standing: false);
    }

    // ── The key bar's words ────────────────────────────────────────────────

    protected override (string Who, string More, bool Bad) Told
    {
        get
        {
            if (_face == Face.Slot) return ToldSlot();
            var sight = _face == Face.Games ? _sights[_row] : Here;
            if (sight.Check is null) return ($"Reading {sight.Place.Name}", "", false);
            if (sight.Barred) { var (_, _, first, second) = Refusal(sight); return (first, second, false); }
            var (one, read) = (sight.Read!.Each[Who], sight.Read);
            var caution = _go && _face == Face.Trip ? sight.Place.Caution : null;
            if (One)
            {
                var (first, second) = CrossingWords.Bar(NameOf(0), _r.From, one.Lines, Before?.Legal, one.After?.Legal, _copy);
                if (!_copy && read is { Judged: false, Judges: true }) second = "Checking if it's legal.";
                // What to do first is said first: the end of the line is what a narrow bar cuts.
                return caution is null ? (first, second, false) : ($"{caution}.", first, false);
            }
            if (caution is not null) return ($"{caution}.", _copy ? "They stay here too" : $"{read.Going.Count} of {Count} go", false);
            var name = NameOf(Who);
            if (one.Bar is not null) return (name, $"stays in {_r.From}.", false);
            if (one.After?.Legal == false) return (name, Before?.Legal == false ? "was illegal already." : "is illegal there.", false);
            var (what, how) = CrossingWords.Bar(name, _r.From, one.Lines, Before?.Legal, one.After?.Legal, false);
            return (name, one.Lines.Any(line => line.Kind == CrossingKind.Lost) ? "loses something." : what == "Nothing is lost" ? "loses nothing." : read.Judged || !read.Judges ? how : "changes a little.", false);
        }
    }
}
