using System.Globalization;
using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

internal enum TunePage { Training, IVs, Nature, Level }

/// <summary>The Pokémon to tune, and how its editor takes the change into the open session.</summary>
internal sealed record TuneTarget(ISaveEngineSession Session, int Box, int Slot, EntityDetail Detail, bool IsEgg, Action<TuneChange> Keep);

/// <summary>
/// What a Pokémon's six stats are made of: six tubes open like a fan behind it, each as long as its
/// stat, and the bright part of a tube is what the open page changes. Over them the wheel's rim is the
/// gauge of what is left to give. It works on its own numbers and hands back one change; saving stays
/// the editor's.
/// </summary>
internal sealed partial class TuneWheel : DialScreen<bool>
{
    private static readonly string[] Long = ["HP", "Attack", "Defense", "Sp. Atk", "Sp. Def", "Speed"];

    // A press this soon after the same one is a key held down.
    private const long HeldWithin = 130;

    private readonly TuneTarget _target;
    private readonly IStatBench? _bench;
    private readonly TuneLimits _limits;
    private readonly TuneValues _entry;
    private readonly IReadOnlyList<string> _natures;
    private readonly IReadOnlyList<TunePage> _pages;
    private readonly IReadOnlyList<int> _before;
    private readonly TuneSide? _side;
    private readonly int? _powerBefore;

    private TuneValues _now;
    private TunePage _page;
    private int _stat;

    // The nature under the cursor, while its page is open.
    private int _nature;

    private IReadOnlyList<ReadySet>? _sets;
    private int _set;

    public static Task<bool> ShowAsync(Grid host, ISpriteService sprites, TuneTarget target, TunePage page, int stat = 0, bool readyMade = false)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Detail.IsEmpty) return Task.FromResult(false);
        var wheel = new TuneWheel(host, sprites, target, page, stat);
        wheel.Open();
        wheel.Show(readyMade);
        return wheel.Completion;
    }

    private TuneWheel(Grid host, ISpriteService sprites, TuneTarget target, TunePage page, int stat) : base(host, sprites)
    {
        _target = target;
        var (session, detail) = (target.Session, target.Detail);
        _bench = NaturePicker.Service?.BenchFor(session, target.Box, target.Slot);
        _limits = _bench?.Limits ?? session.GetTuneLimits(target.Box, target.Slot);
        _now = _entry = _bench?.Stored ?? TuneValues.Of(session, target.Box, target.Slot, detail, _limits.Kind);
        _before = _bench?.Stats(_entry) ?? [0, 0, 0, 0, 0, 0];
        _side = _bench?.Side(_entry);
        _nature = _entry.Nature;
        _natures = IPlatformApplication.Current?.Services.GetService<IGameDataService>()?.NatureNames ?? [];
        _pages = _limits.HasNature ? [TunePage.Training, TunePage.IVs, TunePage.Nature, TunePage.Level] : [TunePage.Training, TunePage.IVs, TunePage.Level];
        _page = _pages.Contains(page) ? page : TunePage.Training;
        _stat = Math.Clamp(stat, 0, 5);
        Reseat();
        _powerBefore = Power(_entry);
        _shown = _next = Figure();
    }

    private void Show(bool readyMade)
    {
        if (readyMade) OpenSets();
        Play("in", 0.55f);
        LowerMoves = true;
        LookAround();
        Redraw();
    }

    // ── What the open page is about ────────────────────────────────────────

    private bool GameBoy => _limits.GameBoy;

    /// <summary>Generation 1 has one Special: its two tubes are one.</summary>
    private bool OneSpecial => _limits.GameBoy && _target.Session.Generation == 1;

    private static TunePart PartOf(TunePage page) => page switch
    {
        TunePage.Training => TunePart.Training, TunePage.IVs => TunePart.IVs, TunePage.Nature => TunePart.Nature, _ => TunePart.Level,
    };

    private TunePart Part => PartOf(_page);

    private string? Why => _limits.Why(Part);

    /// <summary>Whether the page is the fan with a tube to fill.</summary>
    private bool Filling => _page is TunePage.Training or TunePage.IVs;

    private bool Turns(int stat) => Filling && _limits.Turns(Part, stat);

    private string TrainingName => _limits.Kind switch
    {
        TrainingKind.StatExp => "Stat Exp", TrainingKind.Awakening => "AVs", TrainingKind.Grit => "Grit", _ => "EVs",
    };

    private string IvName => GameBoy ? "DVs" : "IVs";

    private string NameOf(TunePage page) => page switch
    {
        TunePage.Training => TrainingName, TunePage.IVs => IvName, TunePage.Nature => "Nature", _ => "Level",
    };

    private string StatName(int stat) => OneSpecial && stat is 3 or 4 ? "Special" : Long[stat];

    private static string Many(long number) => number.ToString("N0", CultureInfo.InvariantCulture);

    private string NatureName(int nature) => (uint)nature < (uint)_natures.Count ? _natures[nature] : "";

    /// <summary>The numbers the wheel shows: with the nature or the set under the cursor, before it is taken.</summary>
    private TuneValues Seen =>
        _sets is { } sets ? With(sets[_set]) : _page == TunePage.Nature && Why is null ? _now with { Nature = _nature } : _now;

    private TuneValues With(ReadySet set) => TuneMath.Follow(_limits, _now.With(Part, set.Values));

    private int? Power(TuneValues values) =>
        !_limits.ValuesKnown || _limits.IvChoices is not null ? null : InfoPickers.Info?.GetHiddenPowerType(_target.Session, values.IVs);

    private int Best(int stat) => _bench is { } bench ? Math.Max(TuneMath.Best(bench, Seen)[stat], bench.Stats(Seen)[stat]) : 0;

    /// <summary>Puts the cursor on a tube the page can fill, the nearest one when it stands on another.</summary>
    private void Reseat()
    {
        if (!Filling || Turns(_stat)) return;
        // Sp. Def goes with Sp. Atk in the Game Boy games.
        if (GameBoy && _stat == 4 && Turns(3)) { _stat = 3; return; }
        for (var by = 1; by < 6; by++)
            foreach (var stat in new[] { _stat + by, _stat - by })
                if (stat is >= 0 and < 6 && Turns(stat)) { _stat = stat; return; }
    }

    // ── The key bar ────────────────────────────────────────────────────────

    protected override IReadOnlyList<(string Key, string Text)> Keys
    {
        get
        {
            if (_sets is not null) return [("A", "Use it"), ("B", "Back")];
            if (Why is not null) return [("LR", "Page"), ("+", "Done"), ("B", "Back")];
            return _page switch
            {
                TunePage.Level => [("A", "Type it"), ("LR", "Page"), ("+", "Done"), ("B", "Back")],
                TunePage.Nature => [("A", "Use it"), ("LR", "Page"), ("+", "Done"), ("B", "Back")],
                _ when !Turns(_stat) => [("LR", "Page"), ("+", "Done"), ("B", "Back")],
                _ => [("A", "Type it"), ("X", "Ready-made"), ("LR", "Page"), ("+", "Done"), ("B", "Back")],
            };
        }
    }

    protected override (string Who, string More, bool Bad) Told
    {
        get
        {
            if (_sets is { } sets) return ToldOf(sets[_set]);
            if (Why is { } why) return (NameOf(_page), why, true);
            return _page switch { TunePage.Level => ToldOfLevel(), TunePage.Nature => ToldOfNature(), _ => ToldOfStat() };
        }
    }

    private (string, string, bool) ToldOfStat()
    {
        var value = _now.Of(Part)[_stat];
        if (_bench is not { } bench) return ($"{StatName(_stat)} {Many(value)}", "", false);
        var (now, before, best) = (bench.Stats(_now)[_stat], _before[_stat], Best(_stat));
        var who = $"{StatName(_stat)} {now}";
        if (SideEffect() is { } effect) return (who, effect, true);
        if (_page == TunePage.Training)
        {
            if (_target.IsEgg && _now.Training.Any(v => v > 0)) return (who, $"An egg can't have {TrainingName}.", true);
            if (bench.Least(_now) is { } least && value < least[_stat]) return (who, $"At level {_now.Level} it has at least {least[_stat]}.", true);
        }
        else
        {
            if (_limits.IvChoices is not null) return (who, TuneLimits.NoIVs, false);
            if (_now.Training[_stat] < _entry.Training[_stat] && _limits.Kind == TrainingKind.Grit) return (who, $"Its Grit goes down to {_now.Training[_stat]}.", true);
            if (_limits.Trained[_stat]) return (who, $"trained: it counts as {_limits.IvMax}", false);
        }
        var was = now == before ? "" : $"was {before}, ";
        return (who, was + (now < best ? $"{best} at best" : now == before ? "at its best" : "now at its best"), false);
    }

    /// <summary>What the DVs change besides the stats in the Game Boy games.</summary>
    private string? SideEffect()
    {
        if (!GameBoy || _side is not { } was || _bench?.Side(_now) is not { } now) return null;
        if (now.Shiny != was.Shiny) return now.Shiny ? "It becomes shiny." : "It stops being shiny.";
        if (now.Gender != was.Gender) return now.Gender == 1 ? "It becomes female." : "It becomes male.";
        return now.Form != was.Form ? $"Its letter becomes {now.Form switch { 26 => "!", 27 => "?", var form => (char)('A' + form) }}." : null;
    }

    private (string, string, bool) ToldOfLevel()
    {
        var who = $"Level {_now.Level}";
        if (_limits.MetLevel > _now.Level) return (who, $"It was met at level {_limits.MetLevel}.", true);
        var info = LevelInfo(_now.Level);
        return (who, info is null ? "" : $"{Many((_now.Level == _entry.Level ? info.ExpNow : info.ExpAtLevel))} Exp", false);
    }

    private readonly Dictionary<int, LevelInfo?> _levels = [];

    private LevelInfo? LevelInfo(int level) => _levels.TryGetValue(level, out var known) ? known
        : _levels[level] = InfoPickers.Info?.GetLevelInfo(_target.Session, _target.Box, _target.Slot, level);

    private (string, string, bool) ToldOfNature()
    {
        if (_bench?.Mint is { } mint) return ("Minted", $"its stats follow {NatureName(mint)}", false);
        return NatureFacts.LikedFlavor(_nature) is { } liked && NatureFacts.DislikedFlavor(_nature) is { } not
            ? ($"Likes {Flavor(liked)} food", $"not {Flavor(not)}", false) : ("Likes any food", "", false);
    }

    private static string Flavor(int id) => NatureFacts.FlavorNames[id].ToLowerInvariant();

    private (string, string, bool) ToldOf(ReadySet set)
    {
        if (!set.Reachable) return (set.Name, $"out of reach from these {IvName}", true);
        if (set.DropsEVs) return (set.Name, "This game has none", false);
        if (_bench is not { } bench) return (set.Name, "", false);
        var (now, then) = (bench.Stats(_now), bench.Stats(With(set)));
        var moved = Enumerable.Range(0, OneSpecial ? 5 : 6).Select(i => OneSpecial && i == 4 ? 5 : i).Where(i => now[i] != then[i])
            .OrderByDescending(i => Math.Abs(now[i] - then[i])).Take(2).Select(i => $"{StatName(i)} {now[i]} to {then[i]}").ToArray();
        return moved.Length == 0 ? (set.Name, "changes no stat", false) : (moved[0], moved.Length > 1 ? moved[1] : "", false);
    }

    // ── The buttons ────────────────────────────────────────────────────────

    private PadButton _lastButton;
    private long _lastPress;
    private int _steps;

    /// <summary>Whether this press is the same key still held, and for how many steps it has been.</summary>
    private bool Held(PadButton button)
    {
        var now = Environment.TickCount64;
        var held = button == _lastButton && now - _lastPress < HeldWithin;
        (_lastButton, _lastPress, _steps) = (button, now, held ? _steps + 1 : 0);
        return held;
    }

    protected override object CursorState => (_page, _stat, _nature, _now, _set);

    protected override void Press(PadButton button)
    {
        // A button takes over from the finger.
        Settle();
        _typed = null;
        var held = Held(button);
        if (_sets is not null) { PressInSets(button); return; }
        switch (button)
        {
            case PadButton.L: Turn(-1); return;
            case PadButton.R: Turn(1); return;
            case PadButton.Start: Run(DoneAsync); return;
            case PadButton.B: Run(BackAsync); return;
        }
        if (Why is not null) return;
        switch (_page, button)
        {
            case (TunePage.Level, PadButton.Left): SetLevel(_now.Level - 10); break;
            case (TunePage.Level, PadButton.Right): SetLevel(_now.Level + 10); break;
            case (TunePage.Level, PadButton.Up): SetLevel(_now.Level + (_steps > 10 ? 5 : 1)); break;
            case (TunePage.Level, PadButton.Down): SetLevel(_now.Level - (_steps > 10 ? 5 : 1)); break;
            case (TunePage.Level, PadButton.A): Run(TypeAsync); break;
            case (TunePage.Nature, PadButton.Left): WalkNatures(-1, 0); break;
            case (TunePage.Nature, PadButton.Right): WalkNatures(1, 0); break;
            case (TunePage.Nature, PadButton.Up): WalkNatures(0, -1); break;
            case (TunePage.Nature, PadButton.Down): WalkNatures(0, 1); break;
            case (TunePage.Nature, PadButton.A): UseNature(); break;
            case (_, PadButton.Left): Walk(-1); break;
            case (_, PadButton.Right): Walk(1); break;
            case (_, PadButton.Up): Step(1, held); break;
            case (_, PadButton.Down): Step(-1, held); break;
            case (_, PadButton.A) when Turns(_stat): Run(TypeAsync); break;
            case (_, PadButton.X) when Turns(_stat): MenuSounds.Play(MenuSound.Open); OpenSets(); break;
        }
    }

    private void PressInSets(PadButton button)
    {
        switch (button)
        {
            case PadButton.Left: PickSet((_set + _sets!.Count - 1) % _sets.Count); break;
            case PadButton.Right: PickSet((_set + 1) % _sets!.Count); break;
            case PadButton.A: UseSet(); break;
            case PadButton.B: CloseSets(0.3f); break;
        }
    }

    // ── What they do ───────────────────────────────────────────────────────

    private void Turn(int by)
    {
        var at = 0;
        while (_pages[at] != _page) at++;
        GoTo(_pages[(at + by + _pages.Count) % _pages.Count]);
    }

    private void GoTo(TunePage page)
    {
        if (page == _page || _sets is not null) return;
        // A nature looked at and not taken stays behind.
        _nature = _now.Nature;
        _turnedFrom = _page;
        _page = page;
        Reseat();
        Move(0.35f);
        LookAround();
    }

    private void Walk(int by)
    {
        for (var i = 1; i < 6; i++)
        {
            var stat = ((_stat + by * i) % 6 + 6) % 6;
            if (!Turns(stat)) continue;
            Pick(stat);
            return;
        }
    }

    private void Pick(int stat)
    {
        if (GameBoy && stat == 4) stat = 3;
        if (stat == _stat || !Turns(stat)) return;
        _stat = stat;
        Move(0.15f);
        LookAround();
    }

    /// <summary>One press of a direction: faster once it has been held a while, round to the other end when it starts there.</summary>
    private void Step(int by, bool held)
    {
        if (!Turns(_stat)) return;
        if (_steps > 8 && _limits.IvChoices is null) by *= _page == TunePage.Training ? _limits.Kind switch { TrainingKind.Awakening => 5, TrainingKind.Grit => 1, _ => 3 } : 1;
        var next = TuneMath.Step(_limits, _now, Part, _stat, by);
        if (next != _now.Of(Part)[_stat]) { Set(_stat, next); return; }
        if (!held && TuneMath.Round(_limits, _now, Part, _stat, by) is { } round) Set(_stat, round, 0.25f);
    }

    /// <summary>A number given to a stat; <paramref name="pour"/> seconds to get there when it comes from afar.</summary>
    private void Set(int stat, int value, float pour = 0)
    {
        if (_now.Of(Part)[stat] == value) return;
        _now = TuneMath.Set(_limits, _now, Part, stat, value);
        Move(pour);
    }

    private void SetLevel(int level, float pour = 0)
    {
        level = Math.Clamp(level, 1, 100);
        if (level == _now.Level) return;
        _now = _now with { Level = level };
        Move(pour);
    }

    private async Task TypeAsync()
    {
        if (_page == TunePage.Level)
        {
            if (await StatsPopup.ShowSingleAsync(Host, "Level", _now.Level, 100, min: 1) is { } level) SetLevel(level, 0.25f);
            return;
        }
        var (stat, part) = (_stat, Part);
        // The stat's own maximum, not what is left: a spread past the total can still be typed, and is told.
        var most = part == TunePart.IVs ? _limits.Most(part, stat, _now) : _limits.Kind == TrainingKind.Grit ? GritMath.Most(_now.IVs[stat]) : _limits.TrainingMax;
        var name = part == TunePart.IVs ? IvName : TrainingName;
        if (await StatsPopup.ShowSingleAsync(Host, $"{StatName(stat)} {name}", _now.Of(part)[stat], most) is not { } typed) return;
        if (part == TunePart.IVs && _limits.IvChoices is { } choices) typed = choices[stat].MinBy(iv => Math.Abs(iv - typed));
        Set(stat, typed, 0.25f);
    }

    // The table of the 25: a column for each stat they raise, a ring for each one they lower. The neutral ones raise what they lower.
    private static readonly int[,] NatureAt = Table();

    private static int[,] Table()
    {
        var table = new int[5, 5];
        // The games count Attack, Defense, Speed, Sp. Atk, Sp. Def; the fan ends with Speed.
        int[] place = [0, 1, 4, 2, 3];
        for (var nature = 0; nature < NatureFacts.Count; nature++) table[place[nature / 5], place[nature % 5]] = nature;
        return table;
    }

    private static (int Column, int Ring) CellOf(int nature)
    {
        for (var column = 0; column < 5; column++)
            for (var ring = 0; ring < 5; ring++)
                if (NatureAt[column, ring] == nature) return (column, ring);
        return (0, 0);
    }

    private void WalkNatures(int columns, int rings)
    {
        var (column, ring) = CellOf(_nature);
        PickNature(NatureAt[(column + columns + 5) % 5, (ring + rings + 5) % 5]);
    }

    private void PickNature(int nature)
    {
        if (nature == _nature) return;
        _nature = nature;
        Move(0.15f);
    }

    private void UseNature()
    {
        if (_nature == _now.Nature) return;
        _now = _now with { Nature = _nature };
        Play("taken", 0.25f);
        Redraw();
    }

    // ── Ready-made ─────────────────────────────────────────────────────────

    private void OpenSets()
    {
        if (!Turns(_stat)) return;
        Func<int, IReadOnlyList<int>?>? power = Power(_now) is null || InfoPickers.Info is not { } info ? null : type => info.GetIVsForHiddenPower(_target.Session, _now.IVs, type);
        _sets = _page == TunePage.Training ? ReadySets.Training(_limits, _now) : ReadySets.IVs(_limits, _now, power);
        // The one it has already, or the first.
        _set = Math.Max(0, _sets.ToList().FindIndex(set => set.Type is null && !set.DropsEVs && set.Values.SequenceEqual(_now.Of(Part))));
        Move(0.3f);
    }

    private void CloseSets(float seconds)
    {
        if (_sets is not null) MenuSounds.Closed(this);
        _sets = null;
        Move(seconds);
    }

    private void PickSet(int set)
    {
        if (set == _set) return;
        _set = set;
        Move(0.2f);
    }

    private void UseSet()
    {
        if (_sets?[_set] is not { Reachable: true } set) return;
        if (set.DropsEVs) _strayGone = true;
        else _now = With(set);
        CloseSets(0.3f);
    }

    // EVs a Let's Go Pokémon should not hold, taken off with the rest.
    private bool _strayGone;

    private bool Differs => !_now.Matches(_entry) || _strayGone;

    // ── Done, or back ──────────────────────────────────────────────────────

    private async Task DoneAsync()
    {
        // The six plates already show the nature under the cursor.
        if (_page == TunePage.Nature && Why is null) _now = _now with { Nature = _nature };
        if (!Differs) { Leave(); return; }
        try { _target.Keep(TuneChange.Between(_limits, _entry, _now, _strayGone)); }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or NotSupportedException)
        {
            // Refused before anything was written: the numbers stay to be changed.
            AppLog.Warn("tune", $"A change was refused: {error.Message}");
            await PadMenu.ShowAsync(Host, "Not changed", $"This change can't be made. {ErrorText.Plain(error)}", "OK");
            return;
        }
        Leave(true);
    }

    private async Task BackAsync()
    {
        if (!Differs) { Leave(); return; }
        switch (await PadMenu.ShowAsync(Host, "Keep your changes?", Name, "Keep", "Don't keep", "Stay"))
        {
            case "Keep": await DoneAsync(); break;
            case "Don't keep": Leave(); break;
        }
    }

    private string Name => _target.IsEgg ? "Egg" : string.IsNullOrWhiteSpace(_target.Detail.Nickname) ? _target.Detail.SpeciesName : _target.Detail.Nickname;

    // ── A finger along the wheel ───────────────────────────────────────────

    private enum Grip { None, Tube, Knob, Rail }

    private Grip _grip;
    private float _gripFrom;

    protected override bool Drag(SKPoint from, SKPoint to, bool ended)
    {
        var (radius, degrees) = _wheel.Of(from);
        if (_grip == Grip.None && !ended) Take(radius, degrees);
        var (r, d) = _wheel.Of(to);
        switch (_grip)
        {
            case Grip.Tube: Pour(r - _gripFrom); break;
            case Grip.Knob: SetLevel((int)MathF.Round(1 + (d + 90 - _gripFrom + LevelSpan) / (2 * LevelSpan) * 99)); break;
            case Grip.Rail: TurnRail(degrees - d); break;
        }
        return _grip != Grip.None;
    }

    protected override void DragOver()
    {
        var held = _grip;
        (_grip, _lowGrip) = (Grip.None, null);
        if (held == Grip.Rail) SettleRail();
    }

    private void Take(float radius, float degrees)
    {
        if (_sets is not null)
        {
            if (radius > Rim - 40) (_grip, _gripFrom) = (Grip.Rail, _next.Rail);
            return;
        }
        if (Why is not null) return;
        if (_page == TunePage.Level)
        {
            if (radius > Rim - 20) (_grip, _gripFrom) = (Grip.Knob, degrees + 90 - KnobAt(_now.Level));
            return;
        }
        if (!Filling || radius < Hub) return;
        for (var i = 0; i < 6; i++)
        {
            if (OneSpecial && i == 4 || MathF.Abs(degrees - Angle(i)) > Half(i)) continue;
            var stat = GameBoy && i == 4 ? 3 : i;
            if (!Turns(stat)) return;
            Pick(stat);
            // The head keeps its place under the finger.
            (_grip, _gripFrom) = (Grip.Tube, radius - _next.R(_next.Now[stat]));
            return;
        }
    }

    /// <summary>Fills the tube up to a radius: the fewest points that take the stat there, no more than what is left.</summary>
    private void Pour(float radius) => PourTo((radius - Hub) / _next.Scale);

    private void PourTo(float stat)
    {
        if (!Turns(_stat)) return;
        var reach = TuneMath.Reach(_limits, _now, Part, _stat);
        int value;
        if (_bench is { } bench)
        {
            // From nothing: what the stat has already must not count.
            var bare = _now.With(Part, [.. _now.Of(Part).Select((v, i) => i == _stat ? 0 : v)]);
            value = TuneMath.Need(bench, bare, Part, _stat, (int)MathF.Round(stat) - 1) ?? reach;
        }
        else
        {
            var step = _page == TunePage.IVs ? 1 : _limits.Step;
            value = (int)MathF.Round(stat / step) * step;
        }
        Set(_stat, Math.Clamp(value, 0, Math.Max(reach, 0)));
    }
}
