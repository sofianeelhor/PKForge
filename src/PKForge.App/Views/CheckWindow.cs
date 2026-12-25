using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Views;

/// <summary>What looks through the whole save, on the disc: it turns from one to the other.</summary>
internal enum CheckTool { Items, Ivs, Legality, Audit, Nuzlocke }

/// <summary>
/// Looks through every Pokémon of the save: who holds what, the best IVs, the illegal ones, the
/// clones, and the first catch of each place. A on a Pokémon closes the window on it.
/// </summary>
internal sealed partial class CheckWindow : SaveWindow
{
    private sealed record Found(SlotSummary Slot, string Name, string Where);
    private sealed record Ranked(Found On, IReadOnlyList<int> Ivs, int Total);
    private sealed record Copy(Found On, CloneGroup Group, int Number, IReadOnlyList<Found> All);

    private readonly IGameDataService _data;
    private readonly ILegalizerService? _legalizer;
    private readonly Func<int, int, bool> _locked;
    private readonly IReadOnlyList<string> _itemNames;
    private readonly List<CheckTool> _tools;
    private readonly bool _judged;
    private readonly int _ivMax;

    private int? _item;
    private bool _holders, _lowest, _broken;
    private int _auditTab;
    private List<(int Id, int Count)> _items = [];
    private List<Ranked>? _ranks;
    private IReadOnlyList<SlotLegality>? _sweep;
    private List<(Found On, SlotLegality Verdict)> _illegal = [];
    private List<Copy>? _clones;
    private int _groups;
    private List<IGrouping<string, NuzlockeCatch>>? _routes;

    /// <summary>The Pokémon to go to once the window is gone.</summary>
    public (int Box, int Slot)? Go { get; private set; }

    /// <summary>Those to mark once it is gone.</summary>
    public IReadOnlyList<(int Box, int Slot)>? Marked { get; private set; }

    public CheckTool Tool => _tools[_page];

    public static async Task<CheckWindow?> ShowAsync(Grid host, ISpriteService sprites, ISaveEngineSession session, BoxBrowserViewModel viewModel, CheckTool tool,
        IReadOnlyList<string> itemNames, Func<int, int, bool> locked)
    {
        var services = IPlatformApplication.Current!.Services;
        var window = new CheckWindow(host, sprites, session, viewModel, services.GetRequiredService<IGameDataService>(), services.GetService<ILegalizerService>(), itemNames, locked);
        window._page = Math.Max(0, window._tools.IndexOf(tool));
        if (!await window.ReadAsync(window.Tool)) return null;
        window.Open();
        window.Aimed();
        await window.Completion;
        return window;
    }

    private CheckWindow(Grid host, ISpriteService sprites, ISaveEngineSession session, BoxBrowserViewModel viewModel, IGameDataService data, ILegalizerService? legalizer,
        IReadOnlyList<string> itemNames, Func<int, int, bool> locked) : base(host, sprites, session, viewModel, SaveAction.EditMon)
    {
        (_data, _legalizer, _itemNames, _locked) = (data, legalizer, itemNames, locked);
        _judged = session.SupportsLegalityAnalysis;
        _ivMax = session.GetTrainingCaps().IvMax;
        _tools = _judged ? [CheckTool.Items, CheckTool.Ivs, CheckTool.Legality, CheckTool.Audit, CheckTool.Nuzlocke] : [CheckTool.Items, CheckTool.Ivs, CheckTool.Nuzlocke];
    }

    protected override IReadOnlyList<(string Name, string Icon)> Pages => [.. _tools.Select(x => x switch
    {
        CheckTool.Items => ("Items", "art_helditems"),
        CheckTool.Ivs => ("IVs", "art_stats"),
        CheckTool.Legality => ("Legality", "art_legality"),
        CheckTool.Audit => ("Audit", "art_audit"),
        _ => ("Nuzlocke", "art_nuzlocke"),
    })];

    private bool Classic => _ivMax == 15;

    // ── Reading the save ───────────────────────────────────────────────────

    private Found Of(SlotSummary s)
    {
        var species = PokemonForms.Called(SpeciesOf(s.Species ?? 0), s.Species ?? 0, s.Form);
        return new(s, s.Nickname is { Length: > 0 } nick ? nick : species, (s.Box < 0 ? s.Slot : s.Also?.Slot) is { } place ? $"Party, place {place + 1}" : $"{BoxOf(s.Box)}, slot {s.Slot + 1}");
    }

    /// <summary>A box by the name the game gives it.</summary>
    private string BoxOf(int box)
    {
        if (box < 0) return "Party";
        try { return Session.GetBoxName(box) is { Length: > 0 } name ? name : $"Box {box + 1}"; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException) { return $"Box {box + 1}"; }
    }

    private string SpeciesOf(int id) => (uint)id < (uint)_data.SpeciesNames.Count ? _data.SpeciesNames[id] : $"No. {id}";

    private Found At(int box, int slot) => Of(ViewModel.AllSlots.FirstOrDefault(s => s.Box == box && s.Slot == slot) ?? new SlotSummary(box, slot, null, null, false, true));

    /// <summary>What a page shows, read once. False when the player stopped it.</summary>
    private async Task<bool> ReadAsync(CheckTool tool)
    {
        switch (tool)
        {
            case CheckTool.Items:
                _items = [.. HeldItemSearch.Tally(ViewModel.AllSlots.Once().Where(s => s.Species is not null).Select(s => s.HeldItem)).Select(t => (t.ItemId, t.Count))];
                return true;
            case CheckTool.Ivs when _ranks is null:
                var all = ViewModel.AllSlots.Once().Where(s => s.Species is not null && !s.IsEgg).Select(Of).ToList();
                _ranks = await Task.Run(() =>
                {
                    var read = new List<Ranked>(all.Count);
                    foreach (var on in all)
                    {
                        try
                        {
                            var ivs = Session.ReadEntity(on.Slot.Box, on.Slot.Slot).IVs;
                            read.Add(new(on, ivs, ivs.Sum()));
                        }
                        catch (Exception error) when (error is ArgumentException or InvalidOperationException) { }
                    }
                    return read;
                });
                Order();
                return true;
            case CheckTool.Legality or CheckTool.Audit when _sweep is null:
                return await SweepAsync();
            case CheckTool.Nuzlocke when _routes is null:
                _routes = [.. Session.GetNuzlockeReport().GroupBy(c => c.Route)];
                return true;
            default: return true;
        }
    }

    private void Order()
    {
        if (_ranks is null) return;
        _ranks = [.. IvRank.Order(_ranks.Select(r => (r, r.Ivs)), highestFirst: !_lowest)];
    }

    private async Task<bool> SweepAsync()
    {
        LoadingOverlay? overlay = null;
        using var stop = new CancellationTokenSource();
        try
        {
            _sweep = await ViewModel.GetLegalitySweepAsync(() =>
            {
                overlay = LoadingOverlay.Show(_host, "Checking them all…");
                overlay.Cancellation.Token.Register(stop.Cancel);
            }, (done, total) => overlay?.Report(done, total), stop.Token);
            // Let's Go's party stands in its boxes: one of them is one Pokémon looked at.
            _sweep = [.. _sweep.Where(v => v.Box >= 0 || At(v.Box, v.Slot).Slot.Also is null)];
            _illegal = [.. _sweep.Where(v => !v.Valid).Select(v => (At(v.Box, v.Slot), v))];
            var found = await Task.Run(() => Fingerprints(Session), stop.Token);
            var where = found.ToDictionary(f => f.Mon.SlotLabel, f => f.Slot);
            var groups = CollectionAudit.GroupClones([.. found.Select(f => f.Mon)]);
            _groups = groups.Count;
            _clones = [.. groups.SelectMany(g =>
            {
                var all = g.Members.Select(m => where[m.SlotLabel]).Select(s => At(s.Box, s.Slot)).ToList();
                return all.Select((on, i) => new Copy(on, g, i + 1, all));
            })];
            return true;
        }
        catch (OperationCanceledException) { return false; }
        finally { overlay?.Close(); }
    }

    /// <summary>The identity facts the clones are grouped by, for every Pokémon.</summary>
    private static List<(MonFingerprint Mon, (int Box, int Slot) Slot)> Fingerprints(ISaveEngineSession session)
    {
        var found = new List<(MonFingerprint, (int, int))>();
        foreach (var s in session.Snapshot.Slots.Once())
        {
            if (s.Species is null) continue;
            var rng = session.GetRngInfo(s.Box, s.Slot);
            var detail = session.ReadEntity(s.Box, s.Slot);
            var name = detail.Nickname is { Length: > 0 } ? detail.Nickname : detail.SpeciesName;
            // Gen 1/2 have no PID: every Pokémon of a trainer would share one fingerprint.
            found.Add((new(rng.Pid, rng.EncryptionConstant, detail.OriginalTrainer, session.GetMetInfo(s.Box, s.Slot).TID,
                s.Box == -1 ? $"Party {s.Slot + 1}" : $"B{s.Box + 1}-{s.Slot + 1}", name,
                session.Generation <= 2 ? MonFingerprint.GameBoy(detail.Species, detail.Level, rng.IVs, name) : null), (s.Box, s.Slot)));
        }
        return found;
    }

    // ── The pages ──────────────────────────────────────────────────────────

    private IReadOnlyList<Found> Holders => [.. HeldItemSearch.Find(ViewModel.AllSlots, _item).Select(Of)];

    private string ItemName(int id) => HeldItemSearch.NameOf(_itemNames, id);

    protected override void Lay()
    {
        switch (Tool)
        {
            case CheckTool.Items: LayItems(); break;
            case CheckTool.Ivs: LayRanks(); break;
            case CheckTool.Legality: LayIllegal(); break;
            case CheckTool.Audit: LayAudit(); break;
            default: LayRoutes(); break;
        }
    }

    private Stop To(Found on, string more) => new(() => GoTo(on), on.Name, more, Verb: "Go to it");

    private Task GoTo(Found on)
    {
        Go = (on.Slot.Box, on.Slot.Slot);
        Close(Changed);
        return Task.CompletedTask;
    }

    private void Mark(IEnumerable<Found> who)
    {
        Marked = [.. who.Select(h => (h.Slot.Box, h.Slot.Slot))];
        Close(Changed);
    }

    private void LayItems()
    {
        if (_item is null) Tabs("Held items", ["Items", "Holders"], _holders ? 1 : 0, i => _holders = i == 1);
        if (_items.Count == 0) { _empty = "Nobody in this save holds an item."; return; }
        if (_item is null && !_holders)
        {
            Many("i", _items.Count, 3, 44, Foot, 52, i =>
            {
                var name = ItemName(_items[i].Id);
                return (Cell("", EditKind.Tile) with { Item = name, Value = name, End = $"{_items[i].Count}" },
                    new Stop(() => { _item = _items[i].Id; MenuSounds.Play(MenuSound.Open); (_cursor, _spot, _row) = ("", "", 0); return Task.CompletedTask; }, name, _items[i].Count == 1 ? "one holds it." : $"{_items[i].Count} hold it.", Verb: "Who holds it"));
            });
            if (At("i") is { } on && on < _items.Count)
            {
                var id = _items[on].Id;
                Do(_items[on].Count == 1 ? "Mark its holder" : $"Mark the {_items[on].Count}", "px_selectall", () => Mark(HeldItemSearch.Find(ViewModel.AllSlots, id).Select(Of)), "Y", "Mark");
            }
            return;
        }
        var holders = Holders;
        Many("h", holders.Count, 1, 44, Foot, 36, i =>
            (Cell("", EditKind.Line) with { Look = holders[i].Slot.Look, Value = holders[i].Name, Note = holders[i].Where, End = _item is null ? ItemName(holders[i].Slot.HeldItem) : "" }, To(holders[i], $"holds {ItemName(holders[i].Slot.HeldItem)}.")));
        Do(holders.Count == 1 ? "Mark it" : $"Mark the {holders.Count}", "px_selectall", () => Mark(holders), "Y", "Mark");
    }

    private void LayRanks()
    {
        var word = Classic ? "DVs" : "IVs";
        Tabs(word, ["Highest", "Lowest"], _lowest ? 1 : 0, i => { _lowest = i == 1; Order(); });
        if (_ranks is not { Count: > 0 } ranks) { _empty = "Nobody to rank in this save."; return; }
        // The rows leave room for the rail; so do the names over their columns.
        const float top = 58, tall = 36;
        Add(new("names", EditKind.Ranked, Left, Right - (ranks.Count > 7 ? 7 : 0), 43, 56));
        Many("r", ranks.Count, 1, top, Foot, tall, i =>
        {
            var r = ranks[i];
            return (Cell("", EditKind.Ranked) with
            {
                Look = r.On.Slot.Look, Label = $"{i + 1}", Value = r.On.Name, Note = BoxOf(r.On.Slot.Box), End = $"{r.Total}",
                Numbers = [.. r.Ivs, _ivMax, Classic ? -1 : IvRank.Stars(r.Total)],
            }, To(r.On, ByTouch ? "" : r.On.Where + "."));
        });
    }

    private void LayIllegal()
    {
        Verdicts("v");
        if (_illegal.Count == 0) _empty = _sweep!.Count == 0 ? "This save holds no Pokémon." : _sweep.Count == 1 ? "The one Pokémon here is legal." : $"All {_sweep.Count} are legal.";
        else Repairs();
    }

    private void Verdicts(string word) => Many(word, _illegal.Count, 1, 44, Foot, 38, i =>
        (Cell("", EditKind.Line) with { Look = _illegal[i].On.Slot.Look, Value = _illegal[i].On.Name, Note = _illegal[i].On.Where, Wrong = true }, To(_illegal[i].On, _illegal[i].On.Where + ".")));

    private void Repairs()
    {
        var off = _legalizer is null || ReadOnly;
        if (Verdict is { } on) Do("Legalize this one", "px_fix", () => LegalizeAsync([on]), "X", "Legalize", off);
        if (_illegal.Count > 1) Do($"Legalize all {_illegal.Count}", ByTouch ? "art_legal" : "px_all", () => LegalizeAsync(_illegal), "+", "All", off);
    }

    private void LayAudit()
    {
        Tabs("Audit", [$"Clones {_groups}", $"Illegal {_illegal.Count}"], _auditTab, i => _auditTab = i);
        if (_auditTab == 1)
        {
            Verdicts("v");
            if (_illegal.Count == 0) _empty = "Nobody holds a value the game can't make.";
            else Repairs();
        }
        else
        {
            var clones = _clones!;
            Many("c", clones.Count, 1, 44, Foot, 38, i =>
                (Cell("", EditKind.Line) with { Look = clones[i].On.Slot.Look, Value = clones[i].On.Name, Note = clones[i].On.Where, End = $"{clones[i].Number} of {clones[i].All.Count}", On = clones[i].Number == 1 }, To(clones[i].On, ByTouch ? "" : clones[i].On.Where + ".")));
            if (clones.Count == 0) _empty = "No Pokémon stands here twice.";
            else if (At("c") is { } on && on < clones.Count) Do("Release this copy", "art_release", () => ReleaseAsync(clones[on]), "X", "Release", Blocked(SaveAction.Release));
        }
        Do("Share the report", "px_send", ShareAsync, null, "Share");
    }

    private void LayRoutes()
    {
        var broken = _routes!.Count(r => r.Skip(1).Any());
        Tabs("Nuzlocke", ["All", $"Broken rule {broken}"], _broken ? 1 : 0, i => _broken = i == 1);
        var routes = Routes;
        Many("n", routes.Count, 1, 44, Foot, 35, i =>
        {
            var met = routes[i].ToList();
            return (Cell("", EditKind.Met) with { Value = routes[i].Key, Mons = [.. met.Select(m => new SlotSummary(0, 0, m.Species, m.Name, false, true))] },
                new Stop(null, routes[i].Key, met.Count == 1 ? "one catch, as the rule says." : $"{met.Count} caught, {met.Count - 1} too many."));
        });
        if (routes.Count == 0) _empty = _broken ? "One catch a place, everywhere." : "This save tells nothing of its catches.";
    }

    private List<IGrouping<string, NuzlockeCatch>> Routes => _broken ? [.. _routes!.Where(r => r.Skip(1).Any())] : _routes!;

    private (Found On, SlotLegality Verdict)? Verdict => At("v") is { } i && i < _illegal.Count ? _illegal[i] : null;

    protected override EditScene Dress(EditScene scene)
    {
        EditScene With(Found on) => scene with { Look = on.Slot.Look, IsEgg = on.Slot.IsEgg, Name = on.Name, Types = on.Slot.IsEgg ? [] : TypesOf(on.Slot.Species ?? 0) };
        EditChange Row(Found on) => new(on.Slot.Look, on.Name, on.Where, BoxOf(on.Slot.Box));
        IReadOnlyList<EditChange> Rows(IEnumerable<Found> all) => [.. all.Take(7).Select(Row).Select(r => r with { Before = r.After })];
        switch (Tool)
        {
            case CheckTool.Items:
                scene = scene with { Title = _item is { } id ? ItemName(id) : "Held items", Emblem = "art_helditems", Name = "" };
                if (_item is null && !_holders)
                {
                    if (At("i") is not { } i || i >= _items.Count) break;
                    var name = ItemName(_items[i].Id);
                    scene = scene with { Item = name, Name = name, Changes = Rows(HeldItemSearch.Find(ViewModel.AllSlots, _items[i].Id).Select(Of)) };
                }
                else if (At("h") is { } h && Holders is var holders && h < holders.Count)
                    scene = With(holders[h]) with { Facts = ByTouch ? [("Where", holders[h].Where)] : [("Holds", ItemName(holders[h].Slot.HeldItem)), ("Where", holders[h].Where)] };
                break;
            case CheckTool.Ivs:
                scene = scene with { Title = Classic ? "DVs" : "IVs", Emblem = "art_stats" };
                if (At("r") is { } r && _ranks is { } ranks && r < ranks.Count)
                    scene = With(ranks[r].On) with
                    {
                        Facts = [("Where", ranks[r].On.Where), ("Total", $"{ranks[r].Total} of {_ivMax * ranks[r].Ivs.Count}"), ($"At {_ivMax}", $"{ranks[r].Ivs.Count(v => v >= _ivMax)} of {ranks[r].Ivs.Count}")],
                    };
                break;
            case CheckTool.Legality or CheckTool.Audit:
                scene = scene with { Emblem = Tool == CheckTool.Audit ? "art_audit" : "art_legality", Aside = Tool == CheckTool.Legality && _illegal.Count > 0 ? $"{_illegal.Count} of {_sweep!.Count} illegal" : "", Name = _empty is null ? "" : Tool == CheckTool.Audit && _auditTab == 0 ? "No clones" : "All good" };
                if (Verdict is { } on && (Tool == CheckTool.Legality || _auditTab == 1))
                    scene = With(on.On) with { Legal = false, Note = ReadOnly ? Refused : on.Verdict.Problem.StartsWith("Invalid: ", StringComparison.Ordinal) ? on.Verdict.Problem[9..] : on.Verdict.Problem };
                else if (_auditTab == 0 && Tool == CheckTool.Audit && At("c") is { } c && c < _clones!.Count)
                    scene = ByTouch ? With(_clones[c].On) with { Facts = [("Copy", $"{_clones[c].Number} of {_clones[c].All.Count}"), ("Where", _clones[c].On.Where), ("Same", _clones[c].Group.KeyKind.Replace(" + ", ", "))] }
                        : With(_clones[c].On) with { Facts = [("Same", _clones[c].Group.KeyKind.Replace(" + ", ", "))], Changes = Rows(_clones[c].All) };
                break;
            default:
                scene = scene with { Emblem = "art_nuzlocke", Name = "" };
                if (At("n") is { } n && n < Routes.Count)
                {
                    var met = Routes[n].ToList();
                    scene = scene with
                    {
                        Look = new SpriteLook(met[0].Species, 0, false), Types = TypesOf(met[0].Species), Name = met[0].Name,
                        Changes = [.. met.Take(8).Select((m, i) => new EditChange(new SpriteLook(m.Species, 0, false), m.Name, i == 0 ? "First" : m.MetDate ?? "", i == 0 ? "First" : m.MetDate ?? ""))],
                    };
                }
                break;
        }
        return Said(scene);
    }

    private IReadOnlyList<int> TypesOf(int species) => species > 0 ? Session.GetSpeciesTypes(species) : [];

    protected override IEnumerable<(string, string)> LastKeys => [("LR", "Tool"), ("B", _item is null ? "Close" : "Items")];

    protected override void TurnPage(int page)
    {
        page = (page + Pages.Count) % Pages.Count;
        var before = _page;
        Run(async () =>
        {
            if (!await ReadAsync(_tools[page])) { _page = before; return; }
            (_page, _item, _cursor, _spot, _row, _status) = (page, null, "", "", 0, "");
        });
    }

    protected override void Build()
    {
        base.Build();
        if (ActOf(_cursor) is null) _spot = _cursor;
    }

    public override Task<bool> LeaveAsync()
    {
        if (_item is not { } id) return base.LeaveAsync();
        MenuSounds.Closed(this);
        var at = _items.FindIndex(x => x.Id == id);
        (_item, _row, _cursor, _spot) = (null, 0, $"i{Math.Max(0, at)}", $"i{Math.Max(0, at)}");
        Build();
        return Task.FromResult(false);
    }

    // ── What can be done ───────────────────────────────────────────────────

    private async Task LegalizeAsync(IReadOnlyList<(Found On, SlotLegality Verdict)> who)
    {
        if (!await PadMenu.ConfirmAsync(_host, who.Count == 1 ? $"Legalize {who[0].On.Name}?" : $"Legalize all {who.Count}?", "PID, nature or IVs may change. Restore points can undo it.", "Legalize")) return;
        var targets = who.Select(v => (v.Verdict.Box, v.Verdict.Slot)).ToList();
        var overlay = LoadingOverlay.Show(_host, "Legalizing…");
        try
        {
            var done = await ViewModel.RunMutationAsync(s => _legalizer!.LegalizeSlots(s, targets, (at, total) => overlay.Report(at, total)),
                Math.Max(0, ViewModel.SelectedSlot), refreshSlot: false, changeDescription: $"Legalize {targets.Count} flagged Pokémon", action: SaveAction.EditMon);
            ViewModel.RefreshAllSlots();
            if (!done) { Close(Changed); return; }
            (Changed, _status) = (true, ViewModel.Status);
        }
        finally { overlay.Close(); }
        await ReadAgainAsync();
    }

    private async Task ReleaseAsync(Copy copy)
    {
        var (box, slot) = (copy.On.Slot.Box, copy.On.Slot.Slot);
        if (box < 0 || copy.On.Slot.Also is not null) { await PadMenu.ShowAsync(_host, "It's in your party", "Release the copy in the boxes.", "OK"); return; }
        if (_locked(box, slot)) { await PadMenu.ShowAsync(_host, "It's locked", $"{copy.On.Name} is locked against release.", "OK"); return; }
        if (!await SureAsync($"Release {copy.On.Name}?", "Release", $"{copy.On.Where}. {(copy.All.Count == 2 ? "The other copy stays." : $"{copy.All.Count - 1} copies stay.")} Restore points can undo it.")) return;
        if (!await ViewModel.BulkReleaseAsync([(box, slot)])) { Close(Changed); return; }
        (Changed, _status) = (true, $"{copy.On.Name} was released.");
        await ReadAgainAsync();
    }

    private async Task ReadAgainAsync()
    {
        (_sweep, _ranks) = (null, null);
        await ReadAsync(CheckTool.Items);
        if (!await SweepAsync()) Close(Changed);
    }

    private async Task ShareAsync()
    {
        var lines = new List<string> { $"{_sweep!.Count} Pokémon looked at in this save.", "", _groups == 0 ? "No clones." : $"Clones, {_groups} {(_groups == 1 ? "group" : "groups")}" };
        foreach (var c in _clones!)
        {
            if (c.Number == 1) lines.Add($"{c.Group.KeyKind}, {c.All.Count} times:");
            lines.Add($"   {c.On.Where}: {c.On.Name}");
        }
        lines.Add("");
        lines.Add(_illegal.Count == 0 ? "No impossible values." : $"Impossible values, {_illegal.Count}");
        lines.AddRange(_illegal.Select(x => $"   {x.On.Where}: {x.On.Name}. {x.Verdict.Problem}"));
        try
        {
            var path = System.IO.Path.Combine(FileSystem.CacheDirectory, "pkforge-audit.txt");
            await File.WriteAllTextAsync(path, string.Join(Environment.NewLine, lines));
            await Share.Default.RequestAsync(new ShareFileRequest { Title = "PKForge audit", File = new ShareFile(path) });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { _status = "The report couldn't be written."; }
    }
}
