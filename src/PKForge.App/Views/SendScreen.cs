using PKForge.App.Services;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>A save Pokémon can be sent to.</summary>
/// <param name="Save">Null for an open save the shelf doesn't know.</param>
/// <param name="Name">Its short name, as the shelf has it.</param>
/// <param name="Who">Its player and time, or whatever else tells it from another of the same name.</param>
/// <param name="Open">The save open in PKForge: its live session takes them.</param>
/// <param name="File">Where its file is, and from when.</param>
/// <param name="Caution">What to do before anything is written there.</param>
internal sealed record SendPlace(DetectedSave? Save, string Name, string Who, bool Open, string? File = null, string? Caution = null)
{
    public bool Backup => Save is { IsCopy: true };
}

/// <summary>What is asked: who would travel, from where, and to which saves.</summary>
/// <param name="First">Which of <paramref name="Places"/> is shown first.</param>
internal sealed record SendRequest(IReadOnlyList<Traveller> Group, IReadOnlyList<SendPlace> Places, int First)
{
    /// <summary>Where they are, for "Keep it in …": "Black", "the Bank".</summary>
    public required string From { get; init; }
    /// <summary>The same with the box: "Black, Box 3".</summary>
    public required string Where { get; init; }
    /// <summary>The save they are in; null from the Bank.</summary>
    public DetectedSave? Save { get; init; }
    /// <summary>The game whose picture is worked into the wheel.</summary>
    public string? Art { get; init; }
    /// <summary>The game that drew each of them, null for its usual picture.</summary>
    public required Func<int, VersionSprites.Game?> Drawn { get; init; }
    public bool Copy { get; init; }
    public bool MayCopy { get; init; }
    /// <summary>Why they can't leave where they are; null when they can.</summary>
    public string? WhyNotMove { get; init; }
    /// <summary>There is no lower screen: what it shows opens over this one.</summary>
    public bool OneScreen { get; init; }
    /// <summary>What a save would make of the group, from a slot on, its verdicts included when asked. Writes nothing.</summary>
    public required Func<SendPlace, SlotRef?, bool, CancellationToken, Task<TransferCheck>> Check { get; init; }
    /// <summary>One of the group with its verdict where it stands.</summary>
    public Func<int, Task<MonSummary?>>? Judge { get; init; }
}

/// <summary>What was decided. <paramref name="Going"/>: the places in the group of those that go, each with its slot in <paramref name="Rooms"/>.</summary>
internal sealed record SendAnswer(SendPlace To, bool Copy, IReadOnlyList<int> Going, IReadOnlyList<SlotRef> Rooms);

/// <summary>
/// Sending Pokémon to another game: a wheel with who leaves in its middle and the games around it. What the
/// Pokémon has are the slices of the wheel; what the game on screen keeps runs over the rim into it, what it
/// changes comes out as something else, what is lost breaks off at the rim. It only asks: nothing is written.
/// </summary>
internal sealed partial class SendScreen : DialScreen<SendAnswer>
{
    private enum Face { Trip, Slot, Games, Changes, Ask, Checks }
    private enum How { Kept, New, Lost, Miss }

    /// <summary>One slice of the wheel: what was, and what it becomes.</summary>
    private sealed record Plate(How How, string Left, string Right, int Was = -1, int Now = -1, string? LeftItem = null, string? RightItem = null, bool Place = false, string Label = "");

    /// <summary>A save, and what is known of it so far.</summary>
    private sealed class Sight(SendPlace place)
    {
        public SendPlace Place { get; } = place;
        public SKImage? Icon { get; set; }
        public TransferCheck? Check { get; set; }
        /// <summary>The slot to fill from, once one was chosen.</summary>
        public SlotRef? Start { get; set; }
        /// <summary>The slot has changed since it was read.</summary>
        public bool Stale { get; set; }
        /// <summary>Goes up with everything learned about it.</summary>
        public int Version { get; set; }
        public TransferRehearsal? Read => Check?.Rehearsal;
        /// <summary>Known to take none of them, or not to be written at all.</summary>
        public bool Barred => Check is { } check && (check.ReadOnly is not null || check.Rehearsal is not { Going.Count: > 0 });
        public VersionSprites.Game? Drawn => BoxBrowserPage.Drawing(Place.Save?.ArtLabel ?? Place.Save?.GameLabel ?? Place.Name, Place.Save?.Generation ?? Read?.Generation ?? 0);
    }

    private sealed record Past(Sight Of, IReadOnlyList<Plate> Plates, MonSummary? After, int Way);

    // A group in sight at once; more than that turn past.
    private const int MostSlices = 8;
    // Past this many, only the game on screen is checked for legality.
    private const int MostJudged = 12;

    private readonly SendRequest _r;
    private readonly Sight[] _sights;
    private readonly MonSummary?[] _before;
    private readonly CancellationTokenSource _closing = new();
    private int[] _order;
    private (Sight Of, SlotRef? Start, CancellationTokenSource Stop)? _reading;
    private Past? _past;
    private SKImage? _hero;
    private int _at, _who, _first, _taker, _tab;
    private bool _copy, _go, _touched, _pointed;
    private int _stamp;
    private long _lit;
    private Face _face;

    public static Task<SendAnswer?> AskAsync(Grid host, ISpriteService sprites, SendRequest request)
    {
        var screen = new SendScreen(host, sprites, request);
        screen.Open();
        screen.Begin();
        return screen.Completion;
    }

    private SendScreen(Grid host, ISpriteService sprites, SendRequest request) : base(host, sprites)
    {
        _r = request;
        _sights = [.. request.Places.Select(place => new Sight(place))];
        _before = [.. request.Group.Select(one => one.Before)];
        _order = [.. Enumerable.Range(0, request.Group.Count)];
        _at = Math.Clamp(request.First, 0, _sights.Length - 1);
        _copy = request.Copy;
        _boxes = new SaveDial(sprites, Arrived);
        LowerMoves = false;
    }

    private void Begin()
    {
        Play("open", 0.4f);
        TouchMode.Changed += Restyle;
        _ = IconsAsync();
        _ = HeroAsync();
        _ = ReadAsync();
        _ = JudgeAsync();
    }

    protected override void Closing()
    {
        _closing.Cancel();
        TouchMode.Changed -= Restyle;
        _fire?.Dispose();
        _lines?.Free();
        _grid?.Free();
        _burst.Dispose();
        _sliding.Free();
        _hero?.Dispose();
    }

    // ── What is on screen ──────────────────────────────────────────────────

    private Sight Here => _sights[_at];
    private bool One => _r.Group.Count == 1;
    private int Count => _r.Group.Count;
    /// <summary>The one under the cursor, by its place in the group.</summary>
    private int Who => _order[_who];
    private MonSummary? Before => _before[Who];
    private Arrival? Now => Here.Read?.Each[Who];

    private string NameOf(int one) => _before[one] is { } mon ? mon.IsEgg ? "Egg" : mon.DisplayName : _r.Group[one].Item.Nickname;
    /// <summary>What it is, for the slices of a group and for what a game lacks; an egg keeps its secret.</summary>
    private string KindOf(int one) => _before[one] is { } mon ? mon.IsEgg ? "Egg" : mon.SpeciesName : _r.Group[one].Item.Nickname;

    /// <summary>Nothing breaks and nothing is against the rules: the light may stand on Send by itself.</summary>
    private bool Safe(TransferRehearsal read) => _copy || (read.Going.Count == Count && read.Each.All(one =>
        !one.Lines.Any(line => line.Kind == CrossingKind.Lost) && (one.After?.Legal != false || _before[one.Index]?.Legal == false) && (read.Judged || !read.Judges)));

    private bool Risky(TransferRehearsal read) => read.Each.Any(one => one.Goes && (one.Backwards || one.After?.Legal == false || one.Lines.Any(line => line.Kind == CrossingKind.Lost)));

    /// <summary>The button says "Send anyway".</summary>
    private bool Anyway => One && !_copy && Here is { Barred: false, Read: { } read } && Risky(read);

    private Sight? _warned;

    /// <summary>The warning is heard once when the button turns to "Send anyway", and again only for another game.</summary>
    private void Warn()
    {
        var risky = Anyway ? Here : null;
        if (risky is not null && risky != _warned) MenuSounds.Play(MenuSound.Warning);
        _warned = risky;
    }

    /// <summary>The games that take at least one of them, those that take them all first.</summary>
    private List<int> Takers() => [.. Enumerable.Range(0, _sights.Length).Where(i => i != _at && _sights[i] is { Barred: false, Read: not null })
        .OrderByDescending(i => _sights[i].Read!.Going.Count)];

    private bool Unread => _sights.Any(sight => sight.Check is null);

    // ── Reading the saves ──────────────────────────────────────────────────

    /// <summary>What a save still has to be read for: null for nothing, else whether the verdicts are wanted.</summary>
    private static bool? Needs(Sight sight) => sight.Check is null ? false
        : sight.Stale || sight.Read is { Judged: false, Judges: true, Going.Count: > 0 } ? true : null;

    private (Sight Of, bool Judge)? Next()
    {
        if (Needs(Here) is { } judge) return (Here, judge);
        var around = Enumerable.Range(1, _sights.Length).Select(i => _sights[(_at + (i % 2 == 1 ? (i + 1) / 2 : _sights.Length - i / 2)) % _sights.Length]).ToList();
        if (around.Find(sight => sight.Check is null) is { } unread) return (unread, false);
        return Count <= MostJudged && around.Find(sight => Needs(sight) is not null) is { } unjudged ? (unjudged, true) : null;
    }

    /// <summary>Reads the saves one after the other: the one on screen, then its neighbours, then the rest, verdicts last.</summary>
    private async Task ReadAsync()
    {
        if (_reading is { } running)
        {
            // The game on screen doesn't wait for one nobody looks at.
            if (Needs(Here) is not null && (!ReferenceEquals(running.Of, Here) || running.Start != Here.Start)) running.Stop.Cancel();
            return;
        }
        while (!Closed && Next() is { } next)
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
            var (sight, start) = (next.Of, next.Of.Start);
            _reading = (sight, start, stop);
            try
            {
                var check = await _r.Check(sight.Place, start, next.Judge, stop.Token);
                if (!Closed && sight.Start == start) Take(sight, check);
            }
            catch (OperationCanceledException) { }
            finally { _reading = null; }
        }
    }

    private void Take(Sight sight, TransferCheck check)
    {
        var first = sight.Check is null;
        (sight.Check, sight.Stale) = (check, false);
        sight.Version++;
        if (ReferenceEquals(sight, Here))
        {
            Arrange(first);
            if (_face != Face.Slot) SyncBox();
            Warn();
        }
        else if (Here.Barred)
        {
            _taker = Math.Clamp(_taker, 0, Math.Max(0, Takers().Count - 1));
            Settle();
            _stamp++;
        }
        Redraw();
    }

    /// <summary>The verdicts of those who leave, one after the other.</summary>
    private async Task JudgeAsync()
    {
        if (_r.Judge is not { } judge) return;
        foreach (var one in _order.ToArray())
        {
            var judged = await judge(one);
            if (Closed) return;
            if (judged is null) continue;
            _before[one] = judged;
            Settle();
            _stamp++;
            Redraw();
        }
    }

    private async Task IconsAsync()
    {
        var icons = await Task.WhenAll(_sights.Select(sight => sight.Place.Save is { } save ? GameIcons.OfAsync(save) : GameIcons.OfAsync(sight.Place.Name)).Append(GameIcons.OfAsync(_r.Save)));
        if (Closed) return;
        for (var i = 0; i < _sights.Length; i++) _sights[i].Icon = icons[i];
        _home = icons[^1];
        Arrived();
    }

    /// <summary>The player's own picture of the game, when there is one.</summary>
    private async Task HeroAsync()
    {
        if (_r.Save is not { } save || GameArt.GetHero(save) is not { } path) return;
        var hero = await Task.Run(() =>
        {
            try { return SKImage.FromEncodedData(path); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
        });
        if (Closed) { hero?.Dispose(); return; }
        _hero = hero;
        Arrived();
    }

    // ── Where the light stands ─────────────────────────────────────────────

    /// <summary>The game on screen has just been read, or read again.</summary>
    private void Arrange(bool first)
    {
        _stamp++;
        if (Count > MostSlices && !_pointed && Here.Read is { } read)
        {
            // Too many to be in sight together: what needs a look comes first.
            int Weight(int one) => read.Each[one] is var it && !it.Goes ? 0
                : it.Lines.Any(line => line.Kind == CrossingKind.Lost) || it.After?.Legal == false ? 1 : it.Lines.All(line => line.Kept) ? 3 : 2;
            _order = [.. Enumerable.Range(0, Count).OrderBy(Weight)];
        }
        if (!One && !_pointed && Here.Read is { } known) Point(known);
        Settle();
        if (first && Here is { Barred: false }) Play("out", OutTime, Playing("turn") ? Turning * (1 - At("turn")) - 0.05f : Playing("open") ? 0.2f : 0);
    }

    /// <summary>The cursor on the first that goes and has something to say; else on the first that goes.</summary>
    private void Point(TransferRehearsal read)
    {
        bool Speaks(Arrival one) => one.Goes && (one.After?.Legal == false || one.Lines.Any(line => line.Kind == CrossingKind.Lost));
        var at = Array.FindIndex(_order, one => Speaks(read.Each[one]));
        if (at < 0) at = Array.FindIndex(_order, one => read.Each[one].Goes);
        See(Math.Max(0, at));
    }

    private void See(int who)
    {
        _who = Math.Clamp(who, 0, Count - 1);
        _first = Count <= MostSlices ? 0 : Math.Clamp(_who - (_who - _first < 1 ? 1 : _who - _first > MostSlices - 2 ? MostSlices - 2 : _who - _first), 0, Count - MostSlices);
    }

    /// <summary>Puts the light where it should start, unless the player has moved it.</summary>
    private void Settle()
    {
        if (_touched) return;
        var go = Here.Barred ? Unread || Takers().Count > 0 : Here.Read is { } read && Safe(read);
        if (go == _go) return;
        _go = go;
        _lit = Environment.TickCount64;
        Play("light", 0.3f, Playing("turn") ? Turning * (1 - At("turn")) + 0.1f : Playing("open") ? 0.35f : 0);
    }

    private void Light(bool go)
    {
        _touched = true;
        if (go == _go || (go && Here.Check is null)) return;
        _go = go;
        Play("light", 0.24f);
        Redraw();
    }

    // ── The wheel ──────────────────────────────────────────────────────────

    private const float Turning = 0.55f;
    private float OutTime => 0.2f + 0.02f * Math.Max(6, Math.Min(Count, MostSlices));

    /// <summary>The next game, or the one before.</summary>
    private void Turn(int way)
    {
        if (_sights.Length > 1) Go((_at + way + _sights.Length) % _sights.Length, way);
    }

    private void Go(int place, int way)
    {
        if (place == _at) return;
        // A second press doesn't wait for the first one's turn.
        foreach (var name in new[] { "turn", "out", "light", "open" }) Skip(name);
        _past = new(Here, Plates(), Now?.After, way);
        _at = place;
        (_taker, _scroll) = (0, 0);
        (_touched, _go) = (false, false);
        Reveal(place);
        _stamp++;
        Play("turn", Turning);
        if (Here.Check is not null) Arrange(true);
        SyncBox();
        Warn();
        _ = ReadAsync();
        Redraw();
    }

    private void Swap()
    {
        if (!_r.MayCopy) return;
        if (_copy && _r.WhyNotMove is { } why) { Tell(why, NoticeTone.Problem); return; }
        _copy = !_copy;
        _touched = false;
        _stamp++;
        Settle();
        Warn();
        Redraw();
    }

    // ── The answer ─────────────────────────────────────────────────────────

    private void Send()
    {
        if (Here is not { Barred: false, Stale: false, Read: { Going.Count: > 0 } read } here) return;
        // The light has just come here by itself: that press was meant for the other button.
        if (!_touched && Environment.TickCount64 - _lit < 400) return;
        Leave(new SendAnswer(here.Place, _copy, [.. read.Going.Select(one => one.Index)], [.. read.Going.Select(one => one.Room!.Value)]));
    }

    private void Confirm()
    {
        if (!_go) { Leave(); return; }
        if (!Here.Barred) { Send(); return; }
        if (Takers() is { Count: > 0 } takers) Go(takers[Math.Min(_taker, takers.Count - 1)], 1);
        else Leave();
    }

    // ── The buttons ────────────────────────────────────────────────────────

    public override bool ShouldersRepeat => _face == Face.Slot;

    protected override IReadOnlyList<(string Key, string Text)> Keys
    {
        get
        {
            if (_face == Face.Slot) return SlotKeys();
            if (_face == Face.Games) return [("A", "Choose"), ("▲▼", "Game"), ("B", "Back")];
            if (_face == Face.Changes) return [("▲▼", "Scroll"), .. _sights.Length > 1 ? [("LR", "Game")] : Array.Empty<(string, string)>(), ("B", "Back")];
            var keys = new List<(string, string)>();
            var barred = Here.Barred;
            keys.Add(("A", !_go ? _copy ? "Don't copy" : One ? "Keep it" : "Keep them" : barred ? Takers().Count > 0 ? "Choose" : "Back" : "Send"));
            if (!barred && MayPlace) keys.Add(("X", "Slot"));
            if (!barred && _r.MayCopy) keys.Add(("Y", _copy ? "Move instead" : "Copy instead"));
            if (_r.OneScreen) { keys.Add(("+", "Changes")); if (_sights.Length > 1) keys.Add(("-", "Games")); }
            else if (_sights.Length > 1) keys.Add(("LR", "Game"));
            keys.Add(("B", "Back"));
            return keys;
        }
    }

    protected override object CursorState => (_face, _at, _go, _who, _taker, _row, _scroll, _box, _slot, _dare);

    protected override void Press(PadButton button)
    {
        if (ByTouch) { PressTouch(button); return; }
        if (_face == Face.Slot) { PressSlot(button); return; }
        if (_face != Face.Trip) { PressOver(button); return; }
        switch (button)
        {
            case PadButton.A: Confirm(); break;
            case PadButton.B: Leave(); break;
            case PadButton.X: OpenSlot(); break;
            case PadButton.Y when !Here.Barred: Swap(); break;
            case PadButton.L: Turn(-1); break;
            case PadButton.R: Turn(1); break;
            case PadButton.Left: Light(false); break;
            case PadButton.Right: Light(true); break;
            case PadButton.Up: Step(-1); break;
            case PadButton.Down: Step(1); break;
            case PadButton.Start: Show(0); break;
            case PadButton.Select: Show(2); break;
        }
    }

    private void Step(int way)
    {
        if (Here.Barred)
        {
            var n = Takers().Count;
            if (n == 0) return;
            _taker = Math.Clamp(_go ? _taker + way : _taker, 0, n - 1);
            Light(true);
            _stamp++;
            Redraw();
        }
        else if (One) Scroll(way * 24);
        else if (_who + way is var who && who >= 0 && who < Count) Choose(who);
    }

    /// <summary>The cursor on one of the group, by its place in the wheel.</summary>
    private void Choose(int who)
    {
        if (who == _who) return;
        See(who);
        _scroll = 0;
        _pointed = true;
        _stamp++;
        Redraw();
    }

    /// <summary>The lower screen's page, or that page over this one when there is no lower screen.</summary>
    private void Show(int tab)
    {
        _scroll = 0;
        if (!_r.OneScreen) { _tab = tab; Redraw(); return; }
        if (tab == 2 && _sights.Length < 2) return;
        if (_face == Face.Trip) MenuSounds.Play(MenuSound.Open);
        _face = tab == 0 ? Face.Changes : Face.Games;
        _row = _at;
        Reveal(_row);
        Play("over", 0.22f);
        Redraw();
    }

    private void PressOver(PadButton button)
    {
        switch (button)
        {
            case PadButton.B:
            case PadButton.Start when _face == Face.Changes:
            case PadButton.Select when _face == Face.Games:
                Close();
                break;
            case PadButton.L or PadButton.R when _face == Face.Changes:
                Turn(button == PadButton.L ? -1 : 1);
                foreach (var name in new[] { "turn", "out", "light" }) Skip(name);
                break;
            case PadButton.A when _face == Face.Games:
                var (place, was) = (_row, _at);
                Close();
                if (place != was) Go(place, place > was ? 1 : -1);
                break;
            case PadButton.Up or PadButton.Down:
                var way = button == PadButton.Up ? -1 : 1;
                if (_face == Face.Changes) Scroll(way * 24);
                else { _row = Math.Clamp(_row + way, 0, _sights.Length - 1); Reveal(_row); Redraw(); }
                break;
        }
    }

    private void Close()
    {
        _face = Face.Trip;
        MenuSounds.Closed(this);
        _scroll = 0;
        Redraw();
    }

    /// <summary>A finger up or down across the wheel turns it; over a list it moves the list.</summary>
    protected override bool Drag(SKPoint from, SKPoint to, bool ended)
    {
        var by = to.Y - from.Y;
        if (_face is Face.Games or Face.Changes) return DragList(by, _face == Face.Games);
        if (MathF.Abs(by) < 24 || MathF.Abs(by) < MathF.Abs(to.X - from.X)) return false;
        if (!ended) return true;
        if (_face == Face.Slot) TurnBox(by < 0 ? 1 : -1);
        else Turn(by < 0 ? 1 : -1);
        return true;
    }
}
