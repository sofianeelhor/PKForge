using System.Globalization;
using PKForge.App.Services;
using PKForge.Domain;
using PKForge.Domain.Strategy;
using PKForge.Engine;

namespace PKForge.App.Views;

/// <summary>The battle tools, on the disc of the save page: it turns from one to the other.</summary>
internal enum BattleTool { Team, Speed, Sets }

/// <summary>What the battle windows share: which tools the disc holds, and the one it was turned to.</summary>
internal abstract class BattleWindow(Grid host, ISpriteService sprites, BattleTool tool, bool one) : DialWindow(host, sprites)
{
    /// <summary>The tool the disc was turned to, or null.</summary>
    public BattleTool? Next { get; private set; }

    protected string _status = "";

    // Speed and sets are about one Pokémon: without one there is only the team.
    protected override IReadOnlyList<(string Name, string Icon)> Pages => one
        ? [("Team", "art_battleprep"), ("Speed", "art_stats"), ("Sets", "art_preset")] : [("Team", "art_battleprep")];

    protected override IEnumerable<(string, string)> LastKeys => Pages.Count > 1 ? [("LR", "Tool"), ("B", "Close")] : [("B", "Close")];

    protected override void TurnPage(int page)
    {
        page = (page + Pages.Count) % Pages.Count;
        if (page == (int)tool) return;
        Next = (BattleTool)page;
        Close(Changed);
    }

    protected EditScene Said(EditScene scene) => _status.Length == 0 ? scene : scene with { Told = _status, More = "" };

    protected static string NameOf(EntityDetail mon) => mon.Nickname is { Length: > 0 } nick ? nick : mon.SpeciesName;
}

/// <summary>
/// Team check: the party or a box against every attacking type, who moves first, the format's common
/// threats and tips. Read-only, so Hardcore mode keeps it.
/// </summary>
internal sealed partial class TeamWindow : BattleWindow
{
    private static readonly string[] TabNames = ["Types", "Speed", "Threats", "Tips"];

    private readonly ISaveEngineSession _session;
    private readonly int _boxes;
    private readonly string _stamp;
    private int _box, _tab;
    private TeamReport? _report;

    public TeamWindow(Grid host, ISpriteService sprites, ISaveEngineSession session, int box, int boxes, bool one) : base(host, sprites, BattleTool.Team, one)
    {
        (_session, _boxes, _box) = (session, boxes, Math.Clamp(box, -1, boxes - 1));
        var game = StrategyService.GameOf(session);
        var format = game is null ? null : StrategyData.Default.Format(game.DefaultFormat);
        _stamp = format is null ? "" : $"{format.Label}, Smogon, {StrategyData.Default.MonthLabel}";
        _report = StrategyService.CheckTeam(session, _box);
        Open();
    }

    private void Walk(int way)
    {
        // The party, then box 1, box 2... and around.
        var count = _boxes + 1;
        _box = ((_box + 1 + way) % count + count) % count - 1;
        _report = StrategyService.CheckTeam(_session, _box);
        _row = 0;
        if (_cursor.StartsWith('m')) _cursor = _spot = "m0";
    }

    private string Where(int box) => box < 0 ? "The party" : $"Box {box + 1}";

    protected override void Lay()
    {
        Tabs("Team", TabNames, _tab, i => _tab = i);
        // The fingers have no cursor on the tabs: the page is about the first of its list.
        if (ByTouch && _tab > 0 && !_cursor.StartsWith('m')) _cursor = _spot = "m0";
        if (_report is null) { _empty = "This game's team can't be checked."; return; }
        var members = _report.Members;
        if (members.Count == 0) _empty = "Nobody to check here.";
        else switch (_tab)
        {
            case 0: Types(); break;
            case 1:
                var fastest = Math.Max(1, _report.SpeedOrder.Max(m => m.Speed));
                Many("m", _report.SpeedOrder.Count, 1, 44, Foot, 36, i =>
                {
                    var m = _report.SpeedOrder[i];
                    return (Cell("", EditKind.Line) with { Look = m.Look, Value = m.Name, Note = $"Lv. {m.Level}", End = $"{m.Speed}", Share = m.Speed / (float)fastest },
                        new Stop(null, m.Name, i == 0 ? "moves first." : $"moves after {_report.SpeedOrder[i - 1].Name}."));
                });
                break;
            case 2:
                Many("m", _report.Threats.Count, 1, 44, Foot, 40, i =>
                {
                    var x = _report.Threats[i];
                    return (Cell("", EditKind.Line) with { Look = new SpriteLook(x.Mon.Species, x.Mon.Form, false), Value = StrategyService.SpeciesName(x.Mon), Note = $"Hits {x.HitsSuperEffective.Count} of yours hard", End = string.Create(CultureInfo.InvariantCulture, $"{x.Usage * 100:0}%") },
                        new Stop(null, StrategyService.SpeciesName(x.Mon), string.Create(CultureInfo.InvariantCulture, $"on {x.Usage * 100:0}% of teams.")));
                });
                if (_report.Threats.Count == 0)
                    _empty = _report.FormatLabel is null ? "No usage numbers for this game." : $"None of the Pokémon {_report.FormatLabel} plays most hits half the team hard.";
                break;
            default:
                Many("m", _report.Tips.Count, 1, 44, Foot, 54, i => (Cell("", EditKind.Words) with { Value = _report.Tips[i].Text }, new Stop(null)));
                if (_report.Tips.Count == 0) _empty = "Nothing to point out.";
                break;
        }
        // For the fingers the boxes turn on a plate of their own.
        if (ByTouch) return;
        Do(Where(_box + 1 >= _boxes ? -1 : _box + 1), "px_next", () => Walk(1), "X");
        Do(Where(_box < 0 ? _boxes - 1 : _box - 1), "px_back", () => Walk(-1), null);
    }

    /// <summary>Each attacking type down the page, each of the team across; past six, how many are weak, resist or aren't hit.</summary>
    private void Types()
    {
        var members = _report!.Members;
        var few = members.Count <= 6;
        var columns = few ? members.Count : 3;
        const float from = 64, top = 68;
        var each = (Right - Left - from - 6) / columns;
        for (var i = 0; i < columns; i++)
        {
            var x = Left + from + i * each;
            var place = new EditCell($"h{i}", EditKind.Slot, x, x + each, 40, top - 1);
            Add(few ? place with { Look = members[i].Look } : place with { Kind = EditKind.Caption, Label = i switch { 0 => "Weak", 1 => "Resist", _ => "Immune" } });
        }
        var tall = (Foot - top) / Math.Max(1, _report.Rows.Count);
        for (var r = 0; r < _report.Rows.Count; r++)
        {
            var row = _report.Rows[r];
            Add(new($"r{r}", EditKind.Versus, Left, Right, top + r * tall, top + (r + 1) * tall)
            {
                Type = row.Type, Mood = few ? 0 : 1, Numbers = few ? [.. row.Factors.Select(f => (int)Math.Round(f * 4))] : [row.Weak, row.Resist, row.Immune],
            });
        }
    }

    protected override void Aimed()
    {
        if (ActOf(_cursor) is null) Build();
    }

    protected override EditScene Dress(EditScene scene)
    {
        scene = scene with { Title = "Team", Emblem = "art_battleprep", Name = Where(_box), Note = _tab == 0 ? "" : _stamp };
        if (_report is null) return scene with { Note = "" };
        var members = _report.Members;
        if (members.Count == 0) return scene with { Note = "" };
        switch (_tab)
        {
            case 0:
                var groups = new List<(string, IReadOnlyList<int>)>();
                var holes = _report.Holes.Select(h => h.Type).ToList();
                if (holes.Count > 0) groups.Add(("Nothing resists", holes));
                if (_report.Coverage.HasAttacks)
                {
                    int[] walls = [.. _report.Coverage.Resisted, .. _report.Coverage.Immune];
                    if (walls.Length > 0) groups.Add(("Walls your moves", walls));
                    if (_report.Coverage.SuperEffective.Count > 0) groups.Add(("Your moves hit hard", _report.Coverage.SuperEffective));
                }
                return scene with { Groups = groups, Note = _report.Coverage.HasAttacks ? "" : "No attacking move here.", Told = "Each type", More = "against your team." };
            case 1 when At("m") is { } i && i < _report.SpeedOrder.Count:
                var on = _report.SpeedOrder[i];
                return scene with { Look = on.Look, Types = on.Types, Name = on.Name, Facts = [("Speed", $"{on.Speed}"), ("Level", $"{on.Level}")], Note = "As it is now: level, nature and EVs." };
            case 2 when At("m") is { } j && j < _report.Threats.Count:
                var x = _report.Threats[j];
                return scene with
                {
                    Look = new SpriteLook(x.Mon.Species, x.Mon.Form, false), Name = StrategyService.SpeciesName(x.Mon),
                    Note = $"Hits {string.Join(", ", x.HitsSuperEffective)}.", Groups = [("With", [.. x.MoveTypes.Take(6)])],
                    Facts = x.Speed <= 0 ? [] : [("Speed", $"{x.Speed}"), ("Faster than", x.Faster.Count == 0 ? "None" : $"{x.Faster.Count} of yours")],
                };
            case 3 when At("m") is { } k && k < _report.Tips.Count:
                return scene with { Note = _report.Tips[k].Why };
            default: return scene;
        }
    }
}

/// <summary>
/// Speed tiers for one Pokémon: the format's common speeds with this one among them. Pick a faster one
/// and give it the fewest Speed EVs (and a mint where the game has them) that outspeed it, one
/// backed-up write.
/// </summary>
internal sealed class SpeedWindow : BattleWindow
{
    private readonly ISaveEngineSession _session;
    private readonly int _box, _slot;
    private readonly bool _canEdit;
    private readonly Func<OutspeedPlan, string, Task<bool>> _apply;
    private readonly IReadOnlyList<string> _formats;
    private int _format;
    private SpeedReport? _report;
    private EntityDetail _mon;
    // Null is this Pokémon's own place.
    private List<SpeedBenchmark?> _rungs = [];
    private OutspeedPlan? _plan;

    public SpeedWindow(Grid host, ISpriteService sprites, ISaveEngineSession session, int box, int slot, bool canEdit, Func<OutspeedPlan, string, Task<bool>> apply)
        : base(host, sprites, BattleTool.Speed, true)
    {
        (_session, _box, _slot, _canEdit, _apply) = (session, box, slot, canEdit, apply);
        _page = (int)BattleTool.Speed;
        _formats = StrategyService.GameOf(session)?.Formats ?? [];
        _mon = session.ReadEntity(box, slot);
        Load(true);
        Open();
    }

    private void Load(bool toSelf)
    {
        _mon = _session.ReadEntity(_box, _slot);
        _report = _formats.Count == 0 ? null : StrategyService.Speed(_session, _box, _slot, _formats[_format]);
        _rungs = [];
        if (_report is null) return;
        _rungs.AddRange(_report.Benchmarks);
        var self = _rungs.FindIndex(b => b!.Speed <= _report.Speed);
        _rungs.Insert(self < 0 ? self = _rungs.Count : self, null);
        if (!toSelf) { Plan(); return; }
        // On the next one to outspeed, its own place under it.
        _cursor = _spot = $"r{Math.Max(0, self - 1)}";
        _row = Math.Max(0, self - 5);
        Plan();
    }

    private SpeedBenchmark? Target => At("r") is { } i && i < _rungs.Count ? _rungs[i] : null;

    private string NameOf(SpeedBenchmark b) => _report!.Names.GetValueOrDefault(b.Mon, "?");

    private void Plan() => _plan = _report is null || Target is not { } target ? null
        : StrategyService.PlanOutspeed(_session, _box, _slot, _report.Format, target, NameOf(target));

    private bool Gives => _plan is { Reachable: true } plan && (!plan.EVs.SequenceEqual(plan.Before) || plan.NeedsMint);

    protected override void Lay()
    {
        if (_report is null) { _empty = "No speed tiers for this game."; return; }
        if (_formats.Count > 1)
            Tabs("Speed", [.. _formats.Select(f => StrategyData.Default.Format(f)?.Label ?? f)], _format, i => { _format = i; _status = ""; var held = _cursor; Load(true); if (held.StartsWith("tab", StringComparison.Ordinal)) _cursor = held; });
        var fastest = Math.Max(1, _rungs.Max(r => r?.Speed ?? _report.Speed));
        Many("r", _rungs.Count, 1, 44, Foot, 27, i =>
        {
            if (_rungs[i] is not { } b)
                return (Cell("", EditKind.Line) with { Look = _mon.Look, Value = NameOf(_mon), End = $"{_report.Speed}", On = true, Share = _report.Speed / (float)fastest },
                    new Stop(null, NameOf(_mon), $"faster than {_report.Placement.BeatenCount} of these {_report.Placement.Total}."));
            return (Cell("", EditKind.Line) with { Look = new SpriteLook(b.Mon.Species, b.Mon.Form, false), Value = NameOf(b), End = $"{b.Speed}", Share = b.Speed / (float)fastest },
                new Stop(_canEdit && b.Speed >= _report.Speed ? ApplyAsync : null, NameOf(b), b.Basis + ".", Verb: "Outspeed it"));
        });
        Do("Give it these EVs", "art_stats", ApplyAsync, "+", off: !_canEdit || !Gives);
    }

    protected override void Aimed()
    {
        _status = "";
        if (ActOf(_cursor) is not null) return;
        Plan();
        Build();
    }

    protected override EditScene Dress(EditScene scene)
    {
        var note = _report is null ? "" : _plan is { Reachable: false } or { NeedsMint: true } ? _plan.Summary
            : _plan is not null && !Gives ? "Already faster."
            : Target is null ? "Pick a faster one to see the EVs it takes."
            : _report.CanPlan ? "At 31 IVs, no boosts, weather or Trick Room." : "Game Boy stat experience isn't planned here: vitamins and battles max it.";
        var rows = new List<EditChange>();
        if (_plan is { Reachable: true } plan && Gives)
        {
            string[] names = ["HP EVs", "Attack EVs", "Defense EVs", "Sp. Atk EVs", "Sp. Def EVs", "Speed EVs"];
            for (var i = 5; i >= 0; i--)
                if (plan.EVs[i] != plan.Before[i]) rows.Add(new(null, names[i], $"{plan.Before[i]}", $"{plan.EVs[i]}"));
            rows.Add(new(null, "Speed", $"{_report!.Speed}", $"{plan.Speed}"));
        }
        return Said(scene with
        {
            Title = "Speed", Aside = _formats.Count == 1 ? _report?.Format.Label ?? "" : "",
            Look = _mon.Look, Types = _mon.Types ?? [], Name = NameOf(_mon), Note = note, Changes = rows,
            Facts = _report is null || rows.Count > 0 ? [] : [($"Speed at Lv. {_report.Level}", $"{_report.Speed}"), ("Base", $"{_report.BaseSpeed}")],
        });
    }

    private async Task ApplyAsync()
    {
        if (Target is not { } target || _plan is not { } plan || !Gives) return;
        var name = NameOf(target);
        if (!await PadMenu.ConfirmAsync(_host, $"Outspeed {name}?", plan.Summary, "Give them")) return;
        var done = await _apply(plan, $"Speed EVs to outspeed {name}");
        if (done) Changed = true;
        Load(false);
        _status = done ? $"{NameOf(_mon)} now outspeeds {name}." : "Nothing was changed.";
    }
}

/// <summary>
/// The sets most played with one Pokémon, and Showdown's random battle roles. "Make a new one" goes
/// through the Showdown import; "Give it this set" writes only what its game allows and PKHeX's
/// legality check accepts, one backed-up write.
/// </summary>
internal sealed partial class SetsWindow : BattleWindow
{
    private readonly ISaveEngineSession _session;
    private readonly int _box, _slot;
    private readonly bool _canMake, _canEdit;
    private readonly Func<SetApplyPreview, Task<bool>> _apply;
    private readonly Dictionary<int, SetApplyPreview?> _previews = [];
    private IReadOnlyList<BattleSet> _sets = [];
    private EntityDetail _mon;

    /// <summary>The set to make once the window is gone.</summary>
    public string? Make { get; private set; }

    public SetsWindow(Grid host, ISpriteService sprites, ISaveEngineSession session, int box, int slot, bool canMake, bool canEdit, Func<SetApplyPreview, Task<bool>> apply)
        : base(host, sprites, BattleTool.Sets, true)
    {
        (_session, _box, _slot, _canMake, _canEdit, _apply) = (session, box, slot, canMake, canEdit, apply);
        _page = (int)BattleTool.Sets;
        _mon = session.ReadEntity(box, slot);
        _cursor = "s0";
        Load();
        Open();
    }

    private void Load()
    {
        _mon = _session.ReadEntity(_box, _slot);
        _sets = StrategyService.Sets(_session, new SpeciesForm(_mon.Species, _mon.Form));
        _previews.Clear();
    }

    private int? Chosen => At("s") is { } i && i < _sets.Count ? i : null;

    /// <summary>What the Pokémon can take of a set runs PKHeX's legality check for each step: off the UI thread, once.</summary>
    private SetApplyPreview? PreviewOf(int index)
    {
        if (_previews.TryGetValue(index, out var known)) return known;
        _previews[index] = null;
        var set = _sets[index];
        Task.Run(() => StrategyService.PreviewApply(_session, _box, _slot, set)).ContinueWith(task => MainThread.BeginInvokeOnMainThread(() =>
        {
            if (_closed || index >= _sets.Count || !ReferenceEquals(_sets[index], set)) return;
            if (task.IsCompletedSuccessfully) _previews[index] = task.Result;
            else _ = task.Exception;
            if (!_busy) Build();
        }), TaskScheduler.Default);
        return null;
    }

    protected override void Lay()
    {
        if (_sets.Count == 0) { _empty = $"No common set for {_mon.SpeciesName} in this game."; return; }
        const float split = 268;
        Many("s", _sets.Count, 1, 44, Foot, 44, i =>
            (Cell("", EditKind.Words) with { Value = $"{Short(_sets[i])}" }, new Stop(ByTouch ? null : () => { Aim("act0"); return Task.CompletedTask; }, _sets[i].Title, _sets[i].Detail, Verb: "Choose")), until: split);
        if (Chosen is not { } on) return;
        var set = _sets[on];
        var preview = PreviewOf(on);
        Sheet(set, split + 5);
        Do(preview is null ? "Checking..." : preview.Accepted.Count == 0 ? "Nothing it can take" : "Give it this set", "art_preset", GiveAsync, "+", "Give it", !_canEdit || preview is not { Accepted.Count: > 0 });
        Do("Make a new one", "px_create", () =>
        {
            Make = StrategyService.ShowdownText(set, _session.Generation);
            Close(Changed);
        }, "X", "Make one", !_canMake);
        if (preview is not null && Left0(preview).Count > 0) Do("What it can't take", "px_warning", () => PadMenu.ShowAsync(_host, "Not taken", string.Join('\n', Left0(preview)), "OK"), null, "Not taken");
    }

    private static string Short(BattleSet set) => set.Title.Replace("Random battles: ", "", StringComparison.Ordinal);

    private static List<string> Left0(SetApplyPreview p) => [.. p.Plan.NeedsNewPokemon, .. p.Refused.Select(r => $"{r.Step.Text}: {r.Reason}"), .. p.Plan.Notes];

    /// <summary>The set itself: what it holds, its spread and its moves.</summary>
    private void Sheet(BattleSet set, float left)
    {
        var y = 44f;
        void Row(string name, string? value)
        {
            if (value is null) return;
            Add(new($"f{y}", EditKind.Line, left, Right, y, y + 21) { Value = name, End = value, Dark = true });
            y += 23;
        }
        Row("Item", set.Item);
        Row("Ability", set.Ability is { } ability ? StrategyService.AbilityName(ability) : null);
        Row("Nature", set.Nature is { } nature ? StrategyService.NatureName(nature) : null);
        Row("Tera", set.TeraType is { } tera ? TypeFacts.Name(tera) : null);
        if (set.EVs is { } evs)
        {
            if (ByTouch)
            {
                var each = SetApply.EvText(evs).Split(" / ");
                var wide = (Right - left + 3) / 3;
                for (var i = 0; i < each.Length; i++) Add(new($"ev{i}", EditKind.Small, left + i % 3 * wide, left + (i % 3 + 1) * wide - 3, y + i / 3 * 33, y + i / 3 * 33 + 30) { Value = each[i] });
                y += 33 * ((each.Length + 2) / 3);
            }
            else
            {
                Add(new("evs", EditKind.Words, left, Right, y, y + 54) { Value = SetApply.EvText(evs) });
                y += 57;
            }
        }
        var engine = _session as SaveEngineSession;
        var also = set.Alternatives.Count > 0 ? "Also " + string.Join(", ", set.Alternatives.Select(m => StrategyService.MoveName(m.Move))) : "";
        var under = also.Length == 0 ? 0 : ByTouch ? 56 : 40;
        var room = Foot - y - under;
        var tall = MathF.Min(30, room / Math.Max(1, set.Moves.Count));
        foreach (var m in set.Moves)
        {
            var type = m.Type ?? (engine is null ? null : StrategyService.MoveOf(engine, m.Move)?.Type) ?? DexFacts.Move(m.Move)?.Type ?? 0;
            var name = m.Move == SetMove.HiddenPower && m.Type is { } t ? $"Hidden Power {TypeFacts.Name(t)}" : StrategyService.MoveName(m.Move);
            Add(new($"m{y}", EditKind.Small, left, Right, y, y + tall - 3) { Value = name, Type = type });
            y += tall;
        }
        if (also.Length > 0) Add(new("also", EditKind.Words, left, Right, Foot - under + 2, Foot) { Value = also });
    }

    protected override void Aimed()
    {
        _status = "";
        if (ActOf(_cursor) is null) Build();
    }

    protected override EditScene Dress(EditScene scene)
    {
        var preview = Chosen is { } i ? _previews.GetValueOrDefault(i) : null;
        // For two thumbs the set stands beside it already, whole.
        var note = preview is null || ByTouch && preview.Accepted.Count > 0 ? "" : preview.Accepted.Count > 0 ? string.Join('\n', preview.Accepted.Select(x => x.Text))
            : Left0(preview).Count == 0 ? "It already matches this set." : "";
        return Said(scene with
        {
            Title = "Sets", Aside = _sets.Count == 0 ? "" : "Smogon and Showdown", Look = _mon.Look, Types = _mon.Types ?? [], Name = NameOf(_mon), Note = note,
        });
    }

    private async Task GiveAsync()
    {
        if (Chosen is not { } on || _previews.GetValueOrDefault(on) is not { Accepted.Count: > 0 } preview) return;
        if (!await PadMenu.ConfirmAsync(_host, $"Give {NameOf(_mon)} this set?", string.Join('\n', preview.Accepted.Select(x => x.Text)), "Give it")) return;
        var done = await _apply(preview);
        if (done) Changed = true;
        Load();
        _status = done ? $"{NameOf(_mon)} has it." : "Nothing was changed.";
    }
}
