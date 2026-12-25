using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The restore points: the blades of the rim spread over the screen, one a point, a day at a time.
/// The open one shows the game as it was then, its team included.
/// </summary>
internal sealed partial class GameCard
{
    /// <summary>Where "Now" ends once the blades are spread.</summary>
    private const float NowEdge = 98;

    /// <summary>What the points are sifted by: all of them, the kept ones, or one kind.</summary>
    private sealed record Sift(string Name, RestorePointKind? Kind = null, bool Kept = false)
    {
        public bool Takes(BackupInfo point) => Kept ? point.Pinned : Kind is not { } kind || RestorePoints.KindOf(point.ChangeDescription) == kind;
    }

    private static readonly Sift AllPoints = new("All");

    private int _point, _pointFrom = -1;
    private Sift _sift = AllPoints, _siftBefore = AllPoints;
    private bool _sifting;
    // By the restore point's id: what the save held, and the words for its change.
    private readonly Dictionary<string, RestoreState?> _then = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RestoreTale> _tales = new(StringComparer.Ordinal);
    private RestoreState? _nowRead;
    private bool _pointsReading;

    private IReadOnlyList<BackupInfo> Points => _shelf?.Points ?? [];
    private IReadOnlyList<int> Shown() => [.. Enumerable.Range(0, Points.Count).Where(i => _sift.Takes(Points[i]))];
    private BackupInfo? Point => _point < Points.Count ? Points[_point] : null;

    /// <summary>Another save is shown: nothing known of the last one's past holds.</summary>
    private void Forget()
    {
        (_point, _pointFrom, _sift, _sifting, _nowRead, _headline, _journal) = (0, -1, AllPoints, false, null, null, null);
        _then.Clear();
        _tales.Clear();
    }

    private void OpenPoints()
    {
        (_point, _pointFrom, _sift, _sifting) = (0, -1, AllPoints, false);
        Go(GameCardFace.Points);
        ReadPoints();
    }

    // ── Reading ────────────────────────────────────────────────────────────

    private async void ReadPoints()
    {
        if (_pointsReading) return;
        _pointsReading = true;
        var cancellation = _looking.Token;
        try { await ReadPointsAsync(cancellation); }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is not OutOfMemoryException) { AppLog.Warn("card", $"The restore points could not be read: {error.Message}"); }
        finally { _pointsReading = false; }
        // The save was changed while they were read: those of the new one are asked for.
        if (cancellation.IsCancellationRequested && !Closed && Face == GameCardFace.Points) ReadPoints();
    }

    /// <summary>Reads the save at each point, the ones nearest the open blade first: its team and numbers, and who each change was about.</summary>
    private async Task ReadPointsAsync(CancellationToken cancellation)
    {
        if (_nowRead is null)
        {
            _nowRead = await _model.Points.NowAsync(_save, cancellation);
            cancellation.ThrowIfCancellationRequested();
            TellPoint(0);
        }
        while (Enumerable.Range(0, Points.Count).Where(i => !_then.ContainsKey(Points[i].BackupId)).OrderBy(i => Math.Abs(i - _point)).FirstOrDefault(-1) is >= 0 and var next)
        {
            var id = Points[next].BackupId;
            var state = await _model.Points.ThenAsync(_save, Points[next], cancellation);
            cancellation.ThrowIfCancellationRequested();
            _then[id] = state;
            TellPoint(next);
            TellPoint(next + 1);
            // Those out of sight are counted when they are opened: one that is closed shows nothing of itself.
            if (Face == GameCardFace.Points && (next == _point || Points[next].Pinned)) News();
        }
        // Who each change was about is known: the boxes themselves are not needed any more.
        foreach (var point in Points)
            if (_then.GetValueOrDefault(point.BackupId) is { Slots.Count: > 0 } state) _then[point.BackupId] = state with { Slots = [] };
    }

    /// <summary>Words a point again once the save before and after its change are both read.</summary>
    private void TellPoint(int index)
    {
        if (index >= Points.Count) return;
        var after = index > 0 ? _then.GetValueOrDefault(Points[index - 1].BackupId) : _nowRead;
        if (_then.GetValueOrDefault(Points[index].BackupId) is { Slots.Count: > 0 } then)
            _tales[Points[index].BackupId] = RestoreTales.Tell(Points[index].ChangeDescription, _model.Points.SpeciesNames, then, after is { Slots.Count: > 0 } ? after : null);
    }

    private RestoreTale TaleOf(BackupInfo point)
    {
        if (!_tales.TryGetValue(point.BackupId, out var tale)) _tales[point.BackupId] = tale = RestoreTales.Tell(point.ChangeDescription, _model.Points.SpeciesNames);
        return tale;
    }

    private static string Hour(BackupInfo point) => point.CreatedUtc.ToLocalTime().ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
    private static string Moment(BackupInfo point) => $"{RestorePoints.Day(point.CreatedUtc, DateTimeOffset.Now)}, {Hour(point)}";

    // ── Painting ───────────────────────────────────────────────────────────

    private void PaintPoints(ChipArt a, float spread, float rise)
    {
        if (spread >= 1 && rise >= 1 && !Playing("blade")) Keep(a, "wide", (_news, Face, _point, _sift, _sifting), art => DrawPoints(art, 1, 1, 1));
        else DrawPoints(a, spread, rise, DialShapes.Settle(At("blade")));
    }

    /// <summary>The blades drawn and where each begins, the last one's end after them.</summary>
    private (IReadOnlyList<int> Drawn, float[] Edges, float Now, float Wide) SpreadOf(ChipArt a, float spread, float turned)
    {
        var shown = Shown();
        // The open blade is wider when there are few others.
        var wide = (shown.Count <= 4 ? 300 : 246) + MathF.Min(50, Extra(a) * .3f);
        var room = a.Page.Width + 54 - NowEdge - wide;
        // Those sifted out are folded to a thread while there's room for them.
        var most = (int)(room / 6) + 1;
        IReadOnlyList<int> drawn = [.. Enumerable.Range(0, Points.Count)];
        if (Points.Count > most)
        {
            var (first, count) = RestoreBlades.Window(shown.Count, Math.Max(0, shown.ToList().IndexOf(_point)), most);
            drawn = [.. shown.Skip(first).Take(count)];
        }
        float Opened(int i) => i == _point ? turned : i == _pointFrom ? 1 - turned : 0;
        float Base(int i) => Points[i].Pinned ? 4 * (1 - Opened(i)) : 0;
        var folded = drawn.Count(i => !_sift.Takes(Points[i]));
        var closed = MathF.Min(72, (room - folded * 2 - drawn.Where(i => _sift.Takes(Points[i])).Sum(Base)) / MathF.Max(1, drawn.Count - folded - 1));
        var edges = new float[drawn.Count + 1];
        var now = DialShapes.Between(Window, NowEdge, spread);
        var (at, pile) = (NowEdge, _offsets.Count > 0 ? _offsets[^1] + 2 : 0);
        for (var n = 0; n <= drawn.Count; n++)
        {
            // On the rim, each has its place in the pile; those the pile has no room for come out of its end.
            var packed = n < drawn.Count ? _packed.ToList().IndexOf(drawn[n]) : -1;
            edges[n] = DialShapes.Between(Window + (packed >= 0 ? _offsets[packed] : pile), at, spread);
            if (n < drawn.Count) at += _sift.Takes(Points[drawn[n]]) ? closed + Base(drawn[n]) + (wide - closed) * Opened(drawn[n]) : 2;
        }
        return (drawn, edges, now, wide);
    }

    private void DrawPoints(ChipArt a, float spread, float rise, float turned)
    {
        if (Point is null) { PaintPicture(a, _save, a.Page.Width); return; }
        Pile();
        var (drawn, edges, now, wide) = SpreadOf(a, spread, turned);
        int At(int point) => drawn.ToList().IndexOf(point);
        float Middle(int place) => (edges[place] + edges[place + 1]) / 2 - 18;
        var (open, from) = (At(_point), At(_pointFrom));
        if (open < 0) open = 0;
        var goal = from < 0 ? Middle(open) : DialShapes.Between(Middle(from), Middle(open), turned);
        PaintPast(a, DialShapes.Between(118, goal, spread));
        Shut(a, -60, now, .24f * spread);
        var days = RestoreBlades.Days(Points, Shown(), DateTimeOffset.Now);
        int DayOf(int point) => days.ToList().FindIndex(day => day.Points.Contains(point));
        for (var n = 0; n < drawn.Count; n++)
        {
            if (n == open || n == from && turned < 1) continue;
            var (index, k0, k1) = (drawn[n], edges[n], edges[n + 1]);
            var match = _sift.Takes(Points[index]);
            Shut(a, k0, k1, match && DayOf(index) % 2 == 0 ? .64f : match ? .46f : .8f);
            if (Points[index].Pinned && match)
            {
                a.Plate(Dial.Arc(k0 + 1, k1, Roof(a), Foot(a) + 1), DialPlate.Cold);
                if (k1 - k0 > 13) Spine(a, k0, k1, 166, TaleOf(Points[index]).Text, T.ColdInk);
            }
            if (match) Tap(Dial.Arc(k0, k1, Roof(a), Foot(a)), () => OpenPoint(index));
        }
        // Past the last one there is nothing: the picture stays in shade.
        if (edges[^1] < a.Page.Width + 50) Shut(a, edges[^1], a.Page.Width + 60, .64f);
        if (from >= 0 && turned < 1) OpenBlade(a, edges[from], edges[from + 1], wide, Points[_pointFrom], _pointFrom, rise);
        OpenBlade(a, edges[open], edges[open + 1], wide, Points[_point], _point, rise);
        // Who leads now stands before the closed blades, and behind the open one.
        if (LeadOf(_save) is { } lead && Front(lead) is { } body)
            a.Inside(Dial.Arc(-60, from >= 0 && turned < 1 ? MathF.Min(edges[open], edges[from]) : edges[open], Roof(a), Foot(a) + 1), () => StandLead(a, body, DialShapes.Between(1, -3, spread)));
        if (from >= 0 && turned < 1) Rims(a, edges[from], edges[from + 1]);
        Rims(a, edges[open], edges[open + 1]);
        if (rise <= .02f) return;
        var up = ChipArt.Round((1 - rise) * -58);
        var top = up - a.Page.Spare;
        var (named, place) = turned < .5f && from >= 0 ? (_pointFrom, from) : (_point, open);
        NamePlate(a, edges[place], edges[place + 1], TaleOf(Points[named]).Text, Hour(Points[named]), 21 + top, 52 + top, full: from < 0 ? 0 : wide);
        if (_sifting) { RingOfKinds(a, up); return; }
        var hoops = new List<Hoop> { new(-60, now, "Now", Act: Back) };
        DateTimeOffset? since = null;
        foreach (var day in days)
        {
            var places = day.Points.Select(At).Where(n => n >= 0).ToList();
            if (places.Count == 0) continue;
            var next = days.Skip(DayOf(day.Points[0]) + 1).SelectMany(later => later.Points).Select(At).FirstOrDefault(n => n >= 0, drawn.Count);
            var first = day.Points[0];
            var date = Points[first].CreatedUtc.ToLocalTime();
            var chosen = day.Points.Contains(named);
            string Month(DateTimeOffset at) => at.ToString("MMM", System.Globalization.CultureInfo.InvariantCulture);
            // Days too thin for a word stand under one: their month.
            if (!chosen && edges[next] - edges[places[0]] < 12)
            {
                if (since is { } start)
                {
                    var word = Month(start) == Month(date) ? Month(date) : $"{Month(date)} - {Month(start)}";
                    hoops[^1] = hoops[^1] with { To = edges[next], Word = word, Shorter = [Month(start)] };
                }
                else
                {
                    since = date;
                    hoops.Add(new Hoop(edges[places[0]], edges[next], date.Day.ToString(System.Globalization.CultureInfo.InvariantCulture), Act: () => OpenPoint(first)));
                }
                continue;
            }
            since = null;
            hoops.Add(new Hoop(edges[places[0]], edges[next], day.Name, chosen,
                [date.ToString("MMM d", System.Globalization.CultureInfo.InvariantCulture), date.Day.ToString(System.Globalization.CultureInfo.InvariantCulture)], () => OpenPoint(first)));
        }
        if (edges[^1] >= a.Page.Width) hoops[^1] = hoops[^1] with { To = Beyond(a) };
        Ring(a, hoops, up);
    }

    /// <summary>The picture behind the blades, its subject under the open one.</summary>
    private void PaintPast(ChipArt a, float at)
    {
        a.Rect(-1, Roof(a), a.Page.Width + 1, Foot(a) + 1, T.Panel);
        if (CardPictures.Banner(Game, a.Page.Width, Foot(a) + a.Page.Spare, Arrived, out var none) is { } banner) Lay(a, banner, at, a.Page.Width);
        else if (none) a.Beams(y => Dial.E(y) - 10, Roof(a), Foot(a), Spread(a.Page.Width + 60), ColoursOf(_save), .6f, 0, 1);
    }

    /// <summary>The save as it was: who led, the team, the numbers, and going back there.</summary>
    private void OpenBlade(ChipArt a, float from, float to, float wide, BackupInfo point, int index, float rise)
    {
        a.Inside(Dial.Arc(from, to, Roof(a), Foot(a) + 1), () =>
        {
            var middle = (from + to) / 2;
            var (left, right) = (middle - wide / 2, middle + wide / 2);
            var top = 242 + a.Page.Spare;
            var low = (1 - rise) * 96;
            var known = _then.TryGetValue(point.BackupId, out var state);
            if (known && state is null) Shut(a, from, to, .5f);
            if (state?.Team.FirstOrDefault(mon => !mon.IsEgg) is { } first && Front(first.Look) is { } body)
                a.Body(body, new SKPoint(middle + Dial.E(190) + 8, top + low + 1), body.Step(wide - 12, top + a.Page.Spare - 52, 7));
            if (low >= 95) return;
            // The plate climbs with all it carries, along the curve.
            a.Canvas.Save();
            a.Canvas.Translate(ChipArt.Round(Dial.E(top + low + 20) - Dial.E(top + 20)), ChipArt.Round(low));
            Panel(a, left, right, top, on: true);
            if (known && state is null) a.Say("This one can't be read.", middle + Dial.E(top + 44), top + 44, DialShapes.BadInk, SKTextAlign.Center, 16);
            else
            {
                if (state is not null) Lineup(a, left, right, [.. state.Team.SkipWhile(mon => mon.IsEgg).Skip(1), .. state.Team.TakeWhile(mon => mon.IsEgg)], top + 24);
                Numbers(a, left, right, PastFacts(state), top + 33.5f);
                var undone = _shelf!.UndoneBy(index);
                Button(a, left, right, undone == 0 ? "Go back" : $"Go back, undoes {undone}", "history", top + 61, () => { if (index == _point) Run(GoBackAsync); });
            }
            a.Canvas.Restore();
        });
    }

    private static List<(string, string)> PastFacts(RestoreState? state) => RestorePieces.Facts(state);

    // ── Which kinds ────────────────────────────────────────────────────────

    private IReadOnlyList<(Sift Sift, int Count)> Sifts()
    {
        var sifts = new List<(Sift, int)> { (AllPoints, Points.Count) };
        if (Points.Count(point => point.Pinned) is > 0 and var kept) sifts.Add((new Sift("Kept", Kept: true), kept));
        sifts.AddRange(Points.GroupBy(point => RestorePoints.KindOf(point.ChangeDescription)).OrderByDescending(kind => kind.Count())
            .Select(kind => (new Sift(RestorePoints.Label(kind.Key), kind.Key), kind.Count())));
        return sifts;
    }

    /// <summary>The kinds with their count take the ring's place, the chosen one kept in sight.</summary>
    private void RingOfKinds(ChipArt a, float up)
    {
        var sifts = Sifts();
        var widths = sifts.Select(sift => ChipArt.Measure($"{sift.Sift.Name} {sift.Count}") + 24).ToList();
        var chosen = Math.Max(0, sifts.ToList().FindIndex(sift => sift.Sift == _sift));
        var room = a.Page.Width + 50;
        var first = 0;
        while (first < chosen && widths.Skip(first).Take(chosen - first + 1).Sum() > room - 60) first++;
        // The last of them reaches the edge of the screen.
        var (hoops, at) = (new List<Hoop>(), 0f);
        for (var i = first; i < sifts.Count && at < room; i++)
        {
            var sift = sifts[i].Sift;
            var end = i == sifts.Count - 1 ? MathF.Max(at + widths[i], room + 12) : at + widths[i];
            hoops.Add(new Hoop(i == first ? -60 : at + 44, end + 44, $"{sift.Name} {sifts[i].Count}", i == chosen, [sift.Name], () => TakeKind(sift)));
            at = end;
        }
        Ring(a, hoops, up);
    }

    private void TakeKind(Sift sift)
    {
        _sift = sift;
        if (Shown() is { Count: > 0 } shown && !shown.Contains(_point)) _point = shown.MinBy(i => Math.Abs(i - _point));
        _pointFrom = -1;
        News();
    }

    // ── Keys ───────────────────────────────────────────────────────────────

    /// <summary>Whether the open point can be gone back to: not when it was read and can't be opened.</summary>
    private bool CanGoBack => Point is { } point && !(_then.TryGetValue(point.BackupId, out var state) && state is null);

    private IReadOnlyList<(string, string)> PointKeys()
    {
        if (_sifting) return [("◀▶", "Kind"), ("A", "Show"), ("B", "Back")];
        var keys = new List<(string, string)>();
        if (Point is not { } point) return [("B", "Back")];
        if (CanGoBack) keys.Add(("A", "Go back"));
        keys.Add(("Y", point.Pinned ? "Don't keep" : "Keep"));
        if (RestoreBlades.Days(Points, Shown(), DateTimeOffset.Now).Count > 1) keys.Add(("LR", "Day"));
        if (Sifts().Count > 2) keys.Add(("−", "Filter"));
        keys.Add(("B", "Back"));
        return keys;
    }

    private (string, string, bool) PointsTold() => _sifting || !CanGoBack ? ("", "", false) : ("What you have now", "is kept too", false);

    private void PressPoints(PadButton button)
    {
        if (_sifting)
        {
            var sifts = Sifts();
            var at = Math.Max(0, sifts.ToList().FindIndex(sift => sift.Sift == _sift));
            switch (button)
            {
                case PadButton.Left or PadButton.L: TakeKind(sifts[Math.Max(0, at - 1)].Sift); break;
                case PadButton.Right or PadButton.R: TakeKind(sifts[Math.Min(sifts.Count - 1, at + 1)].Sift); break;
                case PadButton.A or PadButton.Select: _sifting = false; News(); break;
                case PadButton.B: _sifting = false; TakeKind(_siftBefore); break;
            }
            return;
        }
        switch (button)
        {
            case PadButton.Left: MovePoint(-1); break;
            case PadButton.Right: MovePoint(1); break;
            case PadButton.L: OpenPoint(RestoreBlades.Turn(RestoreBlades.Days(Points, Shown(), DateTimeOffset.Now), _point, -1)); break;
            case PadButton.R: OpenPoint(RestoreBlades.Turn(RestoreBlades.Days(Points, Shown(), DateTimeOffset.Now), _point, 1)); break;
            case PadButton.A when Point is not null && !CanGoBack: Tell("This one can't be read."); break;
            case PadButton.A when Point is not null: Run(GoBackAsync); break;
            case PadButton.Y when Point is not null: Run(KeepAsync); break;
            case PadButton.Select when Sifts().Count > 2: (_sifting, _siftBefore) = (true, _sift); News(); break;
            case PadButton.B: Back(); break;
        }
    }

    private void MovePoint(int by)
    {
        var shown = Shown();
        if (shown.Count == 0) return;
        OpenPoint(shown[Math.Clamp(shown.ToList().IndexOf(_point) + by, 0, shown.Count - 1)]);
    }

    private int PointPlace() => Shown().ToList().IndexOf(_point);

    private void OpenPoint(int index)
    {
        if (index == _point || index >= Points.Count) return;
        (_pointFrom, _point) = (_point, index);
        Skip("spread");
        Play("blade", 0.24f);
        Redraw();
    }

    // ── What is done ───────────────────────────────────────────────────────

    private async Task GoBackAsync()
    {
        if (Point is not { } point) return;
        var save = _save;
        var undone = _shelf!.UndoneBy(_point);
        var told = undone switch { 0 => "Everything done since then is undone.", 1 => "This undoes 1 change.", _ => $"This undoes {undone} changes." };
        if (!await RestoreQuestions.ConfirmAsync(Host, point, () => _model.Points.ComingBackAsync(save, point),
            $"{told} {TitleOf(save)} as it is now stays in the pile, so you can come back to it.", Moment(point), _then.GetValueOrDefault(point.BackupId)?.Team, Sprites)) return;
        var overlay = LoadingOverlay.Show(Host, TouchMode.On ? "Restoring…" : "Going back…");
        bool changed;
        try { changed = await _model.Points.GoBackAsync(save, point); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Error("restore", "Going back failed", error);
            Tell($"Not restored. {ErrorText.Plain(error)}", NoticeTone.Problem);
            return;
        }
        finally { overlay.Close(); }
        if (!changed) { Tell("Nothing to undo: the save is already like this."); return; }
        // The blades close on the save as it has become.
        Home();
        Turn(save);
        Tell($"{TitleOf(save)} is back to {Moment(point)}.");
    }

    private async Task KeepAsync()
    {
        if (Point is not { } point) return;
        if (RestorePoints.GoesAtOnce(Points, point) && await PadMenu.ShowAsync(Host, "It goes away now",
            $"This save already has {RestorePoints.Allowance} newer points.", "Let it go", "Keep it") != "Let it go") return;
        await _model.Points.KeepAsync(point, !point.Pinned);
        _shelf = await _model.PointsOfAsync(_save);
        if (Points.Count == 0) { Home(); return; }
        var at = Points.ToList().FindIndex(other => other.BackupId == point.BackupId);
        (_point, _pointFrom) = (at >= 0 ? at : Math.Min(_point, Points.Count - 1), -1);
        // Nothing kept any more: the blades that were sifted out come back.
        if (!Shown().Contains(_point)) _sift = AllPoints;
        News();
        Tell(point.Pinned ? "It can make room for newer ones again." : "Kept: newer ones won't push it out.");
    }
}
