using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The two files for two thumbs: a column each, with what only that one holds in a grid as long as it needs, and
/// who is chosen at its foot. The left thumb goes from one file to the other, the right one acts.
/// </summary>
internal sealed partial class SaveCompareScreen
{
    private const float HeadFoot = 43, CountTop = 80, GridTop = 100, CellPitch = 45;

    private readonly TouchWheel _files = new("files", false);
    private DeedWheel? _deeds;
    private DeedWheel Deeds => _deeds ??= new(Redraw);
    // One list for each file, and one for what both hold.
    private readonly TouchList?[] _lists = new TouchList?[3];
    private readonly (int Serial, int Place)[] _shown = new (int, int)[2];

    private bool PressTouch(PadButton button)
    {
        _rows = null;
        return _here && Deeds.Press(button, DeedsNow());
    }

    protected override void Swiped(int way)
    {
        if (_here) Turn(way);
    }

    private IReadOnlyList<Deed> DeedsNow()
    {
        if (!_here || _pair.Shape == Shape.Reading) return [new("Summary", "art_info", null), new("Compare", "px_range", null), new("Bring it over", "px_send", null), new("Open", "px_game", null), new("Snapshot", "px_preset", null), Deeds.Rest(false)];
        var rows = RowsNow();
        Deed Of(string name, string icon, string? shown = null) => rows.Find(row => row.Name == name) is { } found
            ? new(name, shown ?? found.Icon, () => Grant(name), false) : new(name, icon, null);
        if (Deeds.More)
        {
            var shelf = rows.Find(row => row.Icon is "hide" or "show")!;
            return [Of("Restore points", "art_reset", "art_reset"), new(shelf.Name, shelf.Icon == "hide" ? "px_hide" : "px_show", () => Grant(shelf.Name)), Deeds.Rest(true)];
        }
        var look = _pair.Shape != Shape.One && _pair[_focus].Mon is not null;
        return [new("Summary", "art_info", look ? () => Run(LookAsync) : null), Of("Compare", "px_range", "px_range"), Of("Bring it over", "px_send", "px_send"),
            Of("Open", "px_game", "px_game"), Of("Snapshot", "px_preset", "px_preset"), Deeds.Rest(true)];
    }

    /// <summary>Does what a row says, or tells why it can't be; what stands there is read again first.</summary>
    private void Grant(string name)
    {
        if (_pair.Shape == Shape.Reading || RowsNow().Find(row => row.Name == name) is not { } chosen) return;
        if (chosen.Can) chosen.Act();
        else if (chosen.Why is { } why) Run(() => PadMenu.ShowAsync(Host, chosen.Note!, why, "OK"));
        else Tell(chosen.Note!, NoticeTone.Problem);
    }

    // ── The page ───────────────────────────────────────────────────────────

    /// <summary>A column's sides, as on the wheels' middle line.</summary>
    private static (float Left, float Right) Column(TouchPage p, int side)
    {
        var (from, to) = (143f, p.Width - p.Rim - 7);
        var middle = MathF.Round((from + to) / 2);
        return side == 0 ? (from, middle - 3) : (middle + 3, to);
    }

    protected override bool PaintTouch(TouchArt a)
    {
        a.Ground();
        var p = a.P;
        for (var side = 0; side < 2; side++) TouchFile(a, side);
        TouchTie(a);
        if (_pair.Shape == Shape.One) TouchBoth(a);

        _files.Paint(a, [.. Enumerable.Range(0, 2).Select(i => new TouchSlice(_pair[i].Name, "px_file", () => { if (_here) Focus(i); }, i == _focus ? TouchLook.Lit : TouchLook.Cold))], "files");
        Deeds.Paint(a, DeedsNow());
        var rider = _pair[_focus];
        if (_pair.Shape != Shape.One && rider.Mon is { } mon) Trips.Crown(a, NameOf(mon), mon.Slot.Look, () => Small(mon.Slot.Look), () => { if (_here) Step(1); });
        else Trips.Crown(a, rider.Name, (_icon is null, _pair.Serial), () => _icon is { } icon ? new DialBody(icon, new(0, 0, icon.Width, icon.Height)) : null, () => { if (_here) Focus(1 - _focus); });
        a.Back(() => { if (Deeds.More) Deeds.Show(false); else Leave(new SaveCompareAnswer(null, _wrote)); });
        return true;
    }

    /// <summary>A file: its name, what it is and how far it is, and those only it holds.</summary>
    private void TouchFile(TouchArt a, int side)
    {
        var (t, p, rider, on) = (DialTone.Current, a.P, _pair[side], side == _focus);
        var (left, right) = Column(p, side);
        var turns = side == 1 && _others.Count > 1;
        a.Layer("file" + side, (_pair.Serial, on, rider.Row.Entry.OnShelf, _index), b =>
        {
            var d = b.A;
            var (from, to) = turns ? (left + 49, right - 49) : (left, right);
            d.Plate(p.Bent(from, to, 1, HeadFoot), on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
            var x = from + p.E(20) + 12;
            var room = to - from - 24;
            var count = turns ? $"{_index + 1}/{_others.Count}" : "";
            if (count.Length > 0) { d.Text(count, x + room, 23, on ? t.Ink : t.Value, align: SKTextAlign.Right, shade: on ? SaveDial.Under : t.Shade); room -= ChipArt.Measure(count) + 8; }
            var size = DialShapes.SizeFor(rider.Name, room, 24);
            d.Text(Fitted(rider.Name, _pair[1 - side].Name, room, size), x, 22, t.Ink, size, shade: on ? SaveDial.Under : t.Shade);

            d.Plate(p.Bent(left, right, 46, 77), DialPlate.Flat(t.Dark));
            x = left + p.E(61) + 12;
            room = right - left - 24;
            var when = new List<string>();
            if (rider.Save.LastModified is { } modified) when.Add(RestorePoints.When(modified, DateTimeOffset.Now) is { Length: > 0 } said ? char.ToUpperInvariant(said[0]) + said[1..] : "");
            if (_pair.Shape == Shape.One && Age(side) is { Length: > 0 } age) when.Add(age);
            if (rider.Save.IsCopy && rider.Name != SaveTargets.Backup) when.Add("backup copy");
            if (_pair is { Shape: Shape.Apart, Met: not null } && rider.Read is { } read) when.Add($"ID {read.Facts.Insight.Ids.TidText}");
            var played = MinutesOf(rider) is { } minutes ? $"{minutes / 60}:{minutes % 60:00}" : "";
            d.Text(played, x + room, 54, t.Best, align: SKTextAlign.Right, shade: t.Shade);
            d.Text(ChipArt.Fit(string.Join(", ", when), room - ChipArt.Measure(played) - 8), x, 54, t.Value, shade: t.Shade);
            // The one that is ahead stands out.
            foreach (var (label, value, ahead) in Facts(rider, _pair[1 - side]))
            {
                if (x + ChipArt.Measure(label) + ChipArt.Measure(value) + 5 > left + p.E(61) + 12 + room) break;
                d.Text(label, x, 70, TouchArt.Soft, shade: t.Shade);
                x += ChipArt.Measure(label) + 5;
                d.Text(value, x, 70, ahead ? t.Rim : t.Faint, shade: t.Shade);
                x += ChipArt.Measure(value) + 12;
            }
        }, new(left + p.E(0) - 4, 0, right + 4, CountTop));
        a.Hit(p.Bent(left, right, 0, 77, 0), () => { if (_here) Focus(side); });
        if (turns)
            foreach (var way in (int[])[-1, 1])
            {
                var shape = way < 0 ? p.Bent(left, left + 46, 1, HeadFoot) : p.Bent(right - 46, right, 1, HeadFoot);
                a.A.Plate(shape, DialPlate.Cold);
                TouchArt.Chevron(a.A, (way < 0 ? left + 23 : right - 23) + p.E(22), 21, way, t.ColdInk);
                a.Hit(shape, () => Turn(way));
            }

        if (rider.Lost)
        {
            var (x, y) = ((left + right) / 2 + p.E(p.Height / 2), p.Height / 2 + 20);
            SaveDial.Icon(a.A, "px_warning", x, y - 26, t.Ink, 2);
            a.A.Text("Can't be read", x, y + 6, t.Ink, 16, SKTextAlign.Center, t.Shade);
            return;
        }
        if (_pair.Shape is Shape.One || rider.Words.Length == 0) return;
        TouchRim(a, side, left, right);
    }

    /// <summary>What ties the two files, over the grids: how many only the first holds, what they are to each other, how many only the other.</summary>
    private void TouchTie(TouchArt a)
    {
        var (t, d, p) = (DialTone.Current, a.A, a.P);
        const float y = CountTop + 9;
        var both = _pair.Met?.InBoth.Count ?? 0;
        string Many(int side) => _pair.Shape == Shape.Linked ? $"{_pair[side].Rim.Count} only here" : $"{_pair[side].Rim.Count} Pokémon";
        for (var side = 0; side < 2; side++)
        {
            if (_pair.Shape == Shape.One || _pair[side].Words.Length == 0) continue;
            var (left, right) = Column(p, side);
            if (side == 0) d.Text(Many(0), left + p.E(y) + 12, y, t.Ink, shade: t.Shade);
            else d.Text(Many(1), right + p.E(y) - 12, y, t.Ink, align: SKTextAlign.Right, shade: t.Shade);
        }
        var said = _pair.Shape switch
        {
            Shape.Reading => _here ? "Reading the save…" : "",
            Shape.Linked => both == 0 ? "The same adventure" : $"The same adventure, {both} in both",
            Shape.Apart when _pair.Met is not null => both == 0 ? "Two adventures" : $"Two adventures, {both} in both",
            Shape.One => _pair.Same ? "The same save" : "The same Pokémon",
            _ => "",
        };
        if (said.Length > 0) Trips.Said(a, said, Column(p, 1).Left - 3 + p.E(y), y);
    }

    /// <summary>Everybody one file holds and the other doesn't, and the chosen one at the foot.</summary>
    private void TouchRim(TouchArt a, int side, float left, float right)
    {
        var (t, p, pair, rider) = (DialTone.Current, a.P, _pair, _pair[side]);
        // A taller screen gives the chosen one some of its height.
        var tallest = 78 + (p.Height - TouchPage.Tall) * 0.3f;
        var foot = p.Height - tallest;
        var count = rider.Rim.Count;
        var across = Math.Max(1, (int)((right - left - TouchList.ThumbRoom + 3) / CellPitch));
        var pitch = (right - left - TouchList.ThumbRoom + 3) / across;
        var at = count == 0 ? -1 : rider.At.Index(count);
        var list = _lists[side] ??= new(Host.Dispatcher);
        var rows = new TouchRows(left, right, GridTop, foot - 4, (count + across - 1) / across, CellPitch,
            r => (pair.Serial, r, at / across == r ? at : -1, side == _focus, across), (b, r, y) =>
            {
                for (var i = r * across; i < Math.Min(count, (r + 1) * across); i++)
                {
                    var (which, mon) = (i, rider.Rim[i]);
                    var x = left + (i - r * across) * pitch;
                    var shape = b.P.Bent(x, x + pitch - 3, y, y + CellPitch - 3);
                    var chosen = i == at;
                    b.A.Plate(shape, chosen ? side == _focus ? DialPlate.Gloss : DialPlate.Cold with { Line = t.Rim } : new DialPlate(t.PlaceTop, t.Panel, t.Line, 1), shadow: chosen);
                    var middle = new SKPoint(x + (pitch - 3) / 2 + b.P.E(y + 20), y + 20);
                    if (Trips.Icon(b, Sprites, mon.Slot.Look) is { } icon) b.A.Picture(icon.Image, icon.Drawn, middle.X, middle.Y, Trips.Fit(b, icon, 38, 36, 3), false);
                    if (mon.Slot.IsShiny) b.A.Glyph(DialArt.Star, x + pitch - 15 + b.P.E(y + 8), y + 5, Pksm.ShinyGold);
                    b.Hit(shape, () => { if (ReferenceEquals(pair, _pair)) Go(side, rider.At.To(which, count, RoomOf(pair, side))); });
                }
            });
        // The buttons and the other file move it too: it comes in sight.
        if (_shown[side] != (pair.Serial, at) && at >= 0)
        {
            var known = _shown[side].Serial == pair.Serial;
            _shown[side] = (pair.Serial, at);
            if (!known) list.Set(0);
            list.Reveal(rows, at / across);
        }
        list.Paint(a, rows);

        var shape = p.Bent(left, right, foot, p.Height + 4);
        a.Layer("who" + side, (pair.Serial, at, side == _focus, rider.Mon is { } one ? LevelOf(rider, one) : null, Bring(side)), b =>
        {
            var d = b.A;
            d.Plate(shape, new(t.Panel, t.Panel, side == _focus ? t.Rim : t.Edge, side == _focus ? 1.5f : 1));
            if (rider.Mon is not { } mon)
            {
                d.Text("Nobody", (left + right) / 2 + p.E(foot + 40), foot + 40, t.Faint, 16, SKTextAlign.Center, t.Shade);
                return;
            }
            var types = TypesOf(mon);
            d.Inside(shape, () =>
            {
                if (types.Length > 0) d.Beams(y => right - 112 + p.E(y), foot, p.Height, [(0, 34, 1.1f, 1), (42, 7, .9f, 1), (56, 30, 1.2f, 2), (92, 6, .8f, 2)], [.. types.Select(x => SkiaSharp.Views.Maui.Extensions.ToSKColor(InfoKit.TypeColor(x)))], 0.6f, 0, 1);
                if (Front(mon.Slot.Look) is { } body) d.Body(body, new(right - 56 + p.E(p.Height - 6), p.Height - 2), Trips.Fit(b, body, 116, tallest + 26, 5 + (p.Height - TouchPage.Tall) / 90));
            });
            var room = right - left - 134;
            float X(float y) => left + p.E(y) + 14;
            var size = DialShapes.SizeFor(NameOf(mon), room, 24);
            d.Text(ChipArt.Fit(NameOf(mon), room, size), X(foot + 15), foot + 15, t.Rim, size, shade: t.Shade);
            var level = LevelOf(rider, mon) is { } known ? $"Lv. {known}" : "";
            d.Text(level, X(foot + 34), foot + 34, t.Best, shade: t.Shade);
            var next = level.Length > 0 ? ChipArt.Measure(level) + 7 : 0;
            if (NickOf(mon) is not null) d.Text(ChipArt.Fit(SpeciesOf(mon), room - next), X(foot + 34) + next, foot + 34, t.Value, shade: t.Shade);
            var place = PlaceOf(rider, mon);
            d.Text(ChipArt.Fit(char.ToUpperInvariant(place[0]) + place[1..], room), X(foot + 49), foot + 49, t.Value, shade: t.Shade);
            if (Bring(side) is { } note) d.Text(ChipArt.Fit(note, right - left - 40), X(foot + 65), foot + 65, TouchArt.Soft, shade: t.Shade);
        }, new(left + p.E(p.Height) - 4, foot - 2, right + 4, p.Height + 1));
        a.Hit(shape, () => { if (side != _focus) Focus(side); else if (rider.Mon is not null) Run(LookAsync); });
    }

    /// <summary>What bringing the chosen one over would do, when there is something to know first.</summary>
    private string? Bring(int side)
    {
        if (side != _focus || _pair[side] is not { Mon: { } mon } || _pair[1 - side].Read is not { } target) return null;
        var row = BringRow(mon, target, _pair[1 - side].Name);
        return row.Can && !row.Note!.StartsWith("A copy", StringComparison.Ordinal) || !row.Can ? row.Note : null;
    }

    /// <summary>One save twice: all it holds, over both columns.</summary>
    private void TouchBoth(TouchArt a)
    {
        var (p, pair) = (a.P, _pair);
        if (pair.Met is not { InBoth: { Count: > 0 } both }) return;
        var (left, right) = (Column(p, 0).Left, Column(p, 1).Right);
        const float pitch = 38;
        var across = (int)((right - left - TouchList.ThumbRoom) / pitch);
        (_lists[2] ??= new(Host.Dispatcher)).Paint(a, new(left, right, GridTop, p.Height, (both.Count + across - 1) / across, 36, r => (pair.Serial, r, across), (b, r, y) =>
        {
            for (var i = r * across; i < Math.Min(both.Count, (r + 1) * across); i++)
                if (Trips.Icon(b, Sprites, both[i].First.Slot.Look) is { } icon)
                    b.A.Picture(icon.Image, icon.Drawn, left + 22 + (i - r * across) * pitch + b.P.E(y + 18), y + 18, Trips.Fit(b, icon, 36, 34, 3), false);
        }));
    }
}
