using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Views;

/// <summary>
/// The legendaries that roam: each stands whole, its IVs and state at the right. A new PID comes
/// from the game's own generation, so the one caught stays legal; a shiny is looked for, never made.
/// </summary>
internal sealed class RoamerEditor : SaveWindow
{
    private IReadOnlyList<RoamerInfo> _roamers = [];
    private readonly IReadOnlyList<string> _species = IPlatformApplication.Current?.Services.GetService<IGameDataService>()?.SpeciesNames ?? [];

    public static async Task<Sister?> ShowAsync(Grid host, ISpriteService sprites, ISaveEngineSession session, BoxBrowserViewModel viewModel)
    {
        var window = new RoamerEditor(host, sprites, session, viewModel);
        await window.Completion;
        return window.Next;
    }

    protected override Sister? World => ByTouch ? Sister.Roaming : null;

    private RoamerEditor(Grid host, ISpriteService sprites, ISaveEngineSession session, BoxBrowserViewModel viewModel)
        : base(host, sprites, session, viewModel, SaveAction.EditWorld) => Open();

    protected override IReadOnlyList<(string Name, string Icon)> Pages => [("Roaming", "art_origin")];

    private RoamerInfo? Chosen => At("r") is { } i && i < _roamers.Count ? _roamers[i] : null;

    private static string StateOf(RoamerInfo r) => r.State.StartsWith("Not roaming", StringComparison.Ordinal) ? "Gone" : r.State.StartsWith("Not released", StringComparison.Ordinal) ? "Not yet" : r.State;

    /// <summary>Who roams there, told by the place's name until the game has let it out.</summary>
    private SpriteLook? LookOf(RoamerInfo r)
    {
        var species = r.Species != 0 ? r.Species : Math.Max(0, _species.ToList().FindIndex(n => n.Length > 0 && r.Label.StartsWith(n, StringComparison.Ordinal)));
        return species == 0 ? null : new(species, 0, r.IsShiny);
    }

    protected override void Lay()
    {
        _roamers = RoamerService.GetRoamers(Session);
        var columns = _roamers.Count switch { 1 => 1, 2 or 4 => 2, _ => 3 };
        Many("r", _roamers.Count, columns, 44, Foot, _roamers.Count > columns ? 138 : 210, i =>
        {
            var r = _roamers[i];
            return (Cell("", EditKind.Form) with { Look = LookOf(r), Value = r.Species == 0 ? r.Label : r.SpeciesName, Dark = !r.IsActive },
                new Stop(null, r.Label, StateOf(r).ToLowerInvariant() + "."));
        });
        if (_roamers.Count == 0) _empty = "Nobody roams in this game.";
        if (Chosen is not { } on) return;
        if (on.CanReroll)
        {
            Do("New PID and IVs", "px_refresh", () => RerollAsync(on, false), "X", "Reroll", ReadOnly);
            Do("Shiny, legally", "icon_shiny", () => RerollAsync(on, true), "Y", "Shiny", ReadOnly || on.IsShiny);
        }
        if (on.Generation == 6)
        {
            Do("Where it stands", "art_origin", () => StateAsync(on), "+", "State", ReadOnly);
            Do("Times met", "art_records", () => TimesAsync(on), null, "Met", ReadOnly);
        }
    }

    protected override EditScene Dress(EditScene scene)
    {
        scene = scene with { Emblem = "art_origin", Note = ReadOnly ? Refused : "" };
        if (Chosen is not { } on) return Said(scene);
        var facts = new List<(string, string)> { ("State", StateOf(on)) };
        if (on.Species != 0) facts.Add(("Level", $"{on.Level}"));
        if (on.Nature is { } nature) facts.Add(("Nature", nature));
        if (on.Species != 0 && on.Pid is { } pid) facts.Add(("PID", $"{pid:X8}"));
        if (on.Species != 0 && on.IVs.Count == 6)
        {
            facts.Add(("IVs", string.Join(" ", on.IVs)));
            // Some games copy only part of them onto the one that's caught.
            if (!on.CatchIVs.SequenceEqual(on.IVs)) facts.Add(("Once caught", string.Join(" ", on.CatchIVs)));
        }
        if (on.TimesEncountered is { } times) facts.Add(("Met", times == 1 ? "Once" : $"{times} times"));
        return Said(scene with
        {
            Look = LookOf(on), Types = LookOf(on) is { } look ? Session.GetSpeciesTypes(look.Species) : [], Name = on.Species == 0 ? on.Label : on.SpeciesName,
            Facts = facts, Note = ReadOnly ? Refused : on.Note ?? "",
        });
    }

    protected override IEnumerable<(string, string)> LastKeys => [("B", "Close")];

    private Task RerollAsync(RoamerInfo on, bool shiny) => WriteAsync(s =>
    {
        var after = RoamerService.Reroll(s, on.Index, shiny);
        return $"{after.SpeciesName}: PID {after.Pid:X8}{(after.IsShiny ? ", shiny" : "")}.";
    });

    private async Task StateAsync(RoamerInfo on)
    {
        var states = RoamerService.Gen6States.ToArray();
        if (await PadMenu.ShowAsync(_host, on.SpeciesName, null, states) is not { } picked || Array.IndexOf(states, picked) is not (>= 0 and var state)) return;
        await WriteAsync(s => $"{RoamerService.SetGen6State(s, state).Label} is now {picked.ToLowerInvariant()}.");
    }

    private async Task TimesAsync(RoamerInfo on)
    {
        if (await StatsPopup.ShowSingleAsync(_host, "Times met", (int)(on.TimesEncountered ?? 0), 9999) is not { } times) return;
        var state = Math.Max(0, RoamerService.Gen6States.ToList().IndexOf(on.State));
        await WriteAsync(s => $"{RoamerService.SetGen6State(s, state, (uint)times).Label}: met {Words.Count(times, "time")}.");
    }
}
