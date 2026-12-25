using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;

namespace PKForge.App.Views;

/// <param name="Open">The save to open, or null.</param>
/// <param name="Wrote">A file was written: the dates the library shows are old.</param>
public sealed record SaveCompareAnswer(SaveLibraryRow? Open, bool Wrote);

/// <summary>
/// Two saves of one game as two wheels. What both hold is where the wheels cross; what only one holds
/// rides on that one's rim. Linked: the same adventure. Apart: two adventures. One over the other: the
/// same save. L and R bring the next file in front of the first one.
/// </summary>
internal sealed partial class SaveCompareScreen : DialScreen<SaveCompareAnswer>
{
    /// <summary>What the wheels are to each other.</summary>
    private enum Shape { Reading, Linked, Apart, One }

    /// <summary>One file on its wheel.</summary>
    private sealed class Rider(SaveLibraryRow row, string name)
    {
        public SaveLibraryRow Row { get; set; } = row;
        public DetectedSave Save => Read?.Save ?? Row.Entry.Save;
        public string Name { get; } = name;
        public ReadSave? Read { get; init; }
        /// <summary>It was tried and can't be read.</summary>
        public bool Lost { get; init; }
        /// <summary>Who rides on the rim, and what the rim says of them.</summary>
        public IReadOnlyList<RosterMon> Rim { get; init; } = [];
        public string Words { get; init; } = "";
        public RimTurn At { get; set; }
        public RosterMon? Mon => Rim.Count == 0 ? null : Rim[At.Index(Rim.Count)];
    }

    /// <summary>The first file and one of the others, as far as they are known.</summary>
    private sealed record Pair(int Serial, Shape Shape, Rider First, Rider Other, SaveMeeting? Met, bool Same)
    {
        public Rider this[int side] => side == 0 ? First : Other;
        public bool Linked => Shape is Shape.Linked;
    }

    private readonly SaveLibraryViewModel _saves;
    private readonly List<SaveLibraryRow> _others;
    private readonly Func<DetectedSave, Task<DetectedSave?>>? _restorePoints;
    // The files read, by document: the first one and the last two others. Null: it can't be read.
    private readonly Dictionary<string, ReadSave?> _read = new(StringComparer.Ordinal);
    private readonly List<string> _lately = [];
    private readonly Dictionary<(ReadSave, SlotRef), int?> _levels = [];
    private SaveLibraryRow _first;
    private CancellationTokenSource? _reading;
    private Pair _pair;
    private SKImage? _icon;
    private int _index, _serial;
    // The wheel the cursor is on, and the one the player chose: it leaves that one only while nobody is there.
    private int _focus, _chosen;
    // The wheels came in: that waits for the files a moment, so they rarely come in empty.
    private bool _wrote, _here;

    /// <summary>Opens over a page; it is over when its <see cref="DialScreen{T}.Completion"/> is.</summary>
    /// <param name="others">The other files to put beside the first, in the order L and R go through them.</param>
    /// <param name="restorePoints">Shows the restore points of a save; what it returns is a save to open.</param>
    public static SaveCompareScreen Show(Grid host, ISpriteService sprites, SaveLibraryViewModel saves, SaveLibraryRow first, IReadOnlyList<SaveLibraryRow> others, Func<DetectedSave, Task<DetectedSave?>>? restorePoints)
    {
        var screen = new SaveCompareScreen(host, sprites, saves, first, others, restorePoints);
        screen.Open();
        _ = screen.FaceAsync(1);
        return screen;
    }

    private SaveCompareScreen(Grid host, ISpriteService sprites, SaveLibraryViewModel saves, SaveLibraryRow first, IReadOnlyList<SaveLibraryRow> others, Func<DetectedSave, Task<DetectedSave?>>? restorePoints)
        : base(host, sprites)
    {
        (_saves, _first, _others, _restorePoints) = (saves, first, [.. others], restorePoints);
        _pair = Unknown();
        // What the library does for it is said here, not under it.
        saves.ActionReported += Tell;
        _ = IconAsync();
    }

    private async Task IconAsync()
    {
        _icon = await GameIcons.OfAsync(_first.Entry.Save);
        Came();
    }

    protected override void Closing()
    {
        _reading?.Cancel();
        foreach (var list in _lists) list?.Free();
        foreach (var read in _read.Values) read?.Dispose();
        Let();
        _saves.ActionReported -= Tell;
    }

    // ── Reading ────────────────────────────────────────────────────────────

    private DetectedSave Other => _others[_index].Entry.Save;

    /// <summary>
    /// Puts the file L and R stand on in front of the first one. What the shelf knows of it shows while it is
    /// read, but only when that takes long enough to be seen.
    /// </summary>
    private async Task FaceAsync(int way)
    {
        _reading?.Cancel();
        var turn = _reading = new CancellationTokenSource();
        try
        {
            var reading = ReadBothAsync(Other, turn.Token);
            if (await Task.WhenAny(reading, Task.Delay(150, turn.Token)) != reading)
                MainThread.BeginInvokeOnMainThread(() => { if (!turn.IsCancellationRequested && !Closed && !reading.IsCompleted) Settle(Unknown(), way); });
            await reading;
            MainThread.BeginInvokeOnMainThread(() => { if (!turn.IsCancellationRequested && !Closed) Settle(Known(), way); });
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is not OutOfMemoryException) { AppLog.Error("saves", "Two saves could not be put side by side", error); }
    }

    private async Task ReadBothAsync(DetectedSave other, CancellationToken cancellation)
    {
        foreach (var save in new[] { _first.Entry.Save, other })
        {
            cancellation.ThrowIfCancellationRequested();
            lock (_read)
                if (_read.TryGetValue(save.DocumentId, out var known) && (known is not null || save.DocumentId == _first.Entry.Save.DocumentId)) continue;
            var read = await _saves.ReadWholeAsync(save, cancellation);
            Hold(save.DocumentId, read);
        }
    }

    /// <summary>Keeps a file read; of the others only the last two, so going back and forth reads nothing again. The one on show always stays.</summary>
    private void Hold(string document, ReadSave? read)
    {
        lock (_read)
        {
            if (Closed) { read?.Dispose(); return; }
            if (_read.TryGetValue(document, out var before)) before?.Dispose();
            _read[document] = read;
            if (document == _first.Entry.Save.DocumentId) return;
            _lately.Remove(document);
            _lately.Add(document);
            var shown = _pair[1].Row.Entry.Save.DocumentId;
            if (_lately.Count <= 2 || _lately.Find(one => one != shown && one != document) is not { } oldest) return;
            if (_read.Remove(oldest, out var old)) old?.Dispose();
            _lately.Remove(oldest);
        }
    }

    /// <summary>Reads a file again that was written, or may have been.</summary>
    private async Task AgainAsync(DetectedSave save)
    {
        try
        {
            ReadSave? before;
            lock (_read) before = _read.GetValueOrDefault(save.DocumentId);
            var was = before?.Snapshot.OriginalBytes;
            var read = await _saves.ReadWholeAsync(save);
            if (was is { } bytes && read is not null && !bytes.Span.SequenceEqual(read.Snapshot.OriginalBytes.Span))
            {
                // The shelf learns a file's date when its folders are read again.
                read.Save = save with { LastModified = DateTimeOffset.Now };
                _wrote = true;
            }
            Hold(save.DocumentId, read);
            // Still reading the other one: that ends in the same place.
            MainThread.BeginInvokeOnMainThread(() => { if (!Closed && _pair.Shape != Shape.Reading) Settle(Known(), 0); });
        }
        catch (OperationCanceledException) { }
    }

    private (string First, string Other) Names() => SaveTargets.ShortNames(_first.Entry.Save, Other, SaveDescriptions.EmulatorName);

    /// <summary>The two files with what the shelf knows of them.</summary>
    private Pair Unknown()
    {
        var (first, other) = Names();
        ReadSave? here;
        lock (_read) here = _read.GetValueOrDefault(_first.Entry.Save.DocumentId);
        return new Pair(++_serial, Shape.Reading,
            here is null ? new Rider(_first, first) : Whole(_first, first, here), new Rider(_others[_index], other), null, false);
    }

    private static Rider Whole(SaveLibraryRow row, string name, ReadSave read) => new(row, name) { Read = read, Rim = read.Mons, Words = "Pokémon" };

    /// <summary>The two files side by side, once each was tried.</summary>
    private Pair Known()
    {
        var (first, other) = Names();
        ReadSave? here, there;
        lock (_read)
        {
            here = _read.GetValueOrDefault(_first.Entry.Save.DocumentId);
            there = _read.GetValueOrDefault(Other.DocumentId);
        }
        Rider Alone(SaveLibraryRow row, string name, ReadSave? read) => read is null ? new(row, name) { Lost = true } : Whole(row, name, read);
        if (here is null || there is null)
            return new Pair(++_serial, Shape.Apart, Alone(_first, first, here), Alone(_others[_index], other, there), null, false);
        var met = SaveMatch.Meet(here.Mons, there.Mons, SaveRosters.SameFamily);
        var kin = SaveMatch.KinshipOf(here.Facts, there.Facts, met, here.Snapshot.OriginalBytes.Span.SequenceEqual(there.Snapshot.OriginalBytes.Span));
        if (kin == SaveKinship.TwoAdventures)
            return new Pair(++_serial, Shape.Apart, Whole(_first, first, here), Whole(_others[_index], other, there), met, false);
        Rider Only(SaveLibraryRow row, string name, ReadSave read, IReadOnlyList<RosterMon> mons) => new(row, name) { Read = read, Rim = mons, Words = "only here" };
        return new Pair(++_serial, kin == SaveKinship.SameAdventure ? Shape.Linked : Shape.One,
            Only(_first, first, here, met.OnlyInFirst), Only(_others[_index], other, there, met.OnlyInSecond), met, kin == SaveKinship.SameSave);
    }

    /// <summary>Shows another pair: the cursors stay on who they were on when they are still there.</summary>
    /// <param name="way">Which way the files turned; 0 when they stayed.</param>
    private void Settle(Pair next, int way)
    {
        var was = _pair;
        var stood = _seen is { } page ? (Wheel(0, page), Wheel(1, page)) : ((Shown, Shown)?)null;
        for (var side = 0; side < 2; side++)
        {
            var (before, now) = (was[side], next[side]);
            if (before.Save.DocumentId != now.Save.DocumentId || before.Mon is not { } mon) continue;
            var at = now.Rim.ToList().FindIndex(m => m.Slot.Box == mon.Slot.Box && m.Slot.Slot == mon.Slot.Slot && m.Slot.Species == mon.Slot.Species);
            // Gone from the rim: whoever stands where it stood.
            if (at < 0) at = Math.Min(before.At.Index(before.Rim.Count), now.Rim.Count - 1);
            if (at > 0) now.At = default(RimTurn).To(at, now.Rim.Count, RoomOf(next, side));
        }
        _pair = next;
        // Open rows are about the wheel they left from: the cursor stays there, and they say what is true now.
        if (_rows is null && next.Shape != Shape.Reading) _focus = next.Shape != Shape.One && next[_chosen].Mon is null && next[1 - _chosen].Mon is not null ? 1 - _chosen : _chosen;
        Together(next, _focus);
        if (!_here) RollIn();
        else if (stood is var (first, other)) Roll(was, way, first, other);
        _here = true;
        Reread();
        Fronts();
        Redraw();
    }

    // ── The cursor ─────────────────────────────────────────────────────────

    /// <summary>The same Pokémon grown up in one of the files: the other wheel stands on it too.</summary>
    /// <param name="side">The wheel that leads.</param>
    private void Together(Pair pair, int side)
    {
        if (pair[side].Mon is not { } mon || Partner(pair, side, mon) is not { } partner) return;
        var other = pair[1 - side];
        var at = other.Rim.ToList().IndexOf(partner);
        if (at >= 0) other.At = other.At.To(at, other.Rim.Count, RoomOf(pair, 1 - side));
    }

    /// <summary>The same individual in the other file, under another species.</summary>
    private static RosterMon? Partner(Pair pair, int side, RosterMon mon)
    {
        if (pair.Met?.Changed.FirstOrDefault(two => ReferenceEquals(side == 0 ? two.First : two.Second, mon)) is not { } met) return null;
        return side == 0 ? met.Second : met.First;
    }

    private void Go(int side, RimTurn to)
    {
        var rider = _pair[side];
        if (rider.Rim.Count == 0) return;
        var way = Math.Sign(to.Place - rider.At.Place);
        if (way == 0 && to.Top == rider.At.Top && side == _focus) return;
        var before = (_pair.First.At, _pair.Other.At);
        rider.At = to;
        Together(_pair, side);
        _chosen = side;
        if (side != _focus) { _focus = side; Play("focus", 0.18f); }
        Stepped(before.Item1, before.Item2);
        Fronts();
        Redraw();
    }

    private void Focus(int side)
    {
        _chosen = side;
        if (side == _focus) return;
        _focus = side;
        Play("focus", 0.18f);
        Redraw();
    }

    /// <summary>What stands in front, and beside it, is asked for before it is needed.</summary>
    private void Fronts()
    {
        for (var side = 0; side < 2; side++)
        {
            var rider = _pair[side];
            if (rider.Mon is not { } mon || rider.Read is not { } read) continue;
            _ = LevelAsync(read, mon);
            var n = rider.Rim.Count;
            foreach (var by in new[] { 1, -1 }) _ = Front(rider.Rim[RimTurn.IndexOf(rider.At.Place + by, n)].Slot.Look);
        }
    }

    private async Task LevelAsync(ReadSave read, RosterMon mon)
    {
        var key = (read, mon.Place);
        if (_levels.ContainsKey(key)) return;
        _levels[key] = null;
        try
        {
            var level = await read.AskAsync(session => (int)session.ReadEntity(mon.Slot.Box, mon.Slot.Slot).Level);
            MainThread.BeginInvokeOnMainThread(() => { _levels[key] = level; if (!Closed) Redraw(); });
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException or ArgumentException or InvalidDataException) { }
    }

    private int? LevelOf(Rider rider, RosterMon mon) => rider.Read is { } read && _levels.TryGetValue((read, mon.Place), out var level) ? level : null;

    // ── Words ──────────────────────────────────────────────────────────────

    private string SpeciesOf(RosterMon mon) => _saves.SpeciesName(mon.Slot.Species ?? 0);

    /// <summary>A name of its own; some games write the species' where there is none.</summary>
    private string? NickOf(RosterMon mon) =>
        mon.Slot.Nickname is { Length: > 0 } nick && !string.Equals(nick, SpeciesOf(mon), StringComparison.OrdinalIgnoreCase) ? nick : null;

    private string NameOf(RosterMon mon) => NickOf(mon) ?? SpeciesOf(mon);

    private static string PlaceOf(Rider rider, RosterMon mon) => mon.InTeam ? "in the party" : $"{BoxOf(rider.Read, mon.Slot.Box)}, slot {mon.Slot.Slot + 1}";

    private static string BoxOf(ReadSave? read, int box) => read?.OwnNameOf(box) ?? $"box {box + 1}";

    /// <summary>A file by where it is ("nds/backup/Platinum.sav").</summary>
    private static string FileOf(DetectedSave save) => save.FolderHint is { Length: > 0 } folder ? $"{folder}/{save.FileName}" : save.FileName;

    protected override IReadOnlyList<(string Key, string Text)> Keys
    {
        get
        {
            if (_rows is not null) return [("A", "Choose"), ("B", "Close")];
            var keys = new List<(string, string)>(4);
            if (_pair.Shape == Shape.One) keys.Add(("A", "Open"));
            else if (_pair[_focus].Mon is not null) keys.Add(("A", "Summary"));
            if (_pair.Shape != Shape.Reading) keys.Add(("X", "Actions"));
            if (_others.Count > 1) keys.Add(("LR", "Other file"));
            keys.Add(("B", "Back"));
            return keys;
        }
    }

    protected override (string Who, string More, bool Bad) Told
    {
        get
        {
            var rider = _pair[_focus];
            if (_rows is { } rows && rows[_row].OfFile) return (rider.Name, FileOf(rider.Save), false);
            if (_pair.Shape == Shape.Reading) return (_here ? "Reading the save…" : "", "", false);
            if (_pair.Shape == Shape.One) return (rider.Name, Age(_focus), false);
            if (rider.Mon is not { } mon) return (rider.Name, FileOf(rider.Save), false);
            var more = (NickOf(mon) is null ? "" : SpeciesOf(mon) + ", ") + PlaceOf(rider, mon);
            // Two adventures that traded: said on the ones they share.
            if (_pair is { Shape: Shape.Apart, Met: { InBoth.Count: > 0 } met } && met.InBoth.Any(two => ReferenceEquals(_focus == 0 ? two.First : two.Second, mon)))
                more += $", one of {met.InBoth.Count} in both";
            return (NameOf(mon), more, false);
        }
    }

    /// <summary>Which of two files of the same save is the later one, when their dates say so.</summary>
    private string Age(int side)
    {
        if (_pair[side].Save.LastModified is not { } mine || _pair[1 - side].Save.LastModified is not { } theirs || mine == theirs) return "";
        return mine > theirs ? "the newer file" : "the older file";
    }

    // ── The buttons and touch ──────────────────────────────────────────────

    protected override object CursorState => (_focus, _pair.First.At, _pair.Other.At, _row, _deeds?.Hot);

    protected override void Press(PadButton button)
    {
        if (ByTouch && PressTouch(button)) return;
        if (_rows is not null) { PressRows(button); return; }
        if (!_here && button != PadButton.B) return;
        switch (button)
        {
            case PadButton.A: Look(); break;
            case PadButton.B: Leave(new SaveCompareAnswer(null, _wrote)); break;
            case PadButton.X: ShowRows(); break;
            case PadButton.L: Turn(-1); break;
            case PadButton.R: Turn(1); break;
            case PadButton.Up: Step(-1); break;
            case PadButton.Down: Step(1); break;
            case PadButton.Left: Focus(0); break;
            case PadButton.Right: Focus(1); break;
        }
    }

    private void Step(int way)
    {
        var rider = _pair[_focus];
        if (_pair.Shape != Shape.One && rider.Rim.Count > 1) Go(_focus, rider.At.Step(way, rider.Rim.Count, RoomOf(_pair, _focus)));
    }

    private void Turn(int way)
    {
        if (_others.Count < 2) return;
        _index = RimTurn.IndexOf(_index + way, _others.Count);
        _ = FaceAsync(way);
    }

    /// <summary>A on the page: the Pokémon in front, or the file when there is none of its own.</summary>
    private void Look()
    {
        if (_pair.Shape == Shape.One) Leave(new SaveCompareAnswer(_pair[_focus].Row, _wrote));
        else if (_pair[_focus].Mon is not null) Run(LookAsync);
    }
}
