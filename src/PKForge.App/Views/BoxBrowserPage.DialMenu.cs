using PKForge.App.Services;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Views;

// The save page's own menus: what to do with a Pokémon (or the marked ones) takes the place of its
// file in the panel, and the disc turns to the save (Y) and to the tools (X).
public sealed partial class BoxBrowserPage
{
    // ── The panel's menu ───────────────────────────────────────────────────

    /// <summary>An open menu: its pages by name, where the player came through, and the answer to come.</summary>
    private sealed class OpenMenu(IReadOnlyDictionary<string, DialSheet> pages, string first, bool many)
    {
        public IReadOnlyDictionary<string, DialSheet> Pages { get; } = pages;
        public List<(string Page, int Row)> Path { get; } = [(first, 0)];
        public bool Many { get; } = many;
        public TaskCompletionSource<string?> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public DialSheet Sheet => Pages[Path[^1].Page];
        public int Row { get => Path[^1].Row; set => Path[^1] = (Path[^1].Page, value); }
        public DialRow? Chosen => Row < Sheet.Rows.Count ? Sheet.Rows[Row] : null;
    }

    private OpenMenu? _menu;

    /// <summary>Opens a menu in the panel; the answer is a row's choice, or null when it is left.</summary>
    private async Task<string?> AskInPanelAsync(IReadOnlyDictionary<string, DialSheet> pages, string first, bool many)
    {
        _menu?.Answer.TrySetResult(null);
        var menu = _menu = new OpenMenu(pages, first, many);
        MenuSounds.Play(MenuSound.Open);
        _canvas.InvalidateSurface();
        try { return await menu.Answer.Task; }
        finally
        {
            if (ReferenceEquals(_menu, menu))
            {
                _menu = null;
                MenuSounds.Closed(menu);
            }
            _canvas.InvalidateSurface();
        }
    }

    private void CloseMenus()
    {
        _menu?.Answer.TrySetResult(null);
        _faceAnswer?.TrySetResult(FaceAnswer.Away);
    }

    private bool OnMenuButton(OpenMenu menu, PadButton button)
    {
        var rows = menu.Sheet.Rows.Count;
        switch (button)
        {
            case PadButton.Up when rows > 0: menu.Row = (menu.Row + rows - 1) % rows; break;
            case PadButton.Down when rows > 0: menu.Row = (menu.Row + 1) % rows; break;
            case PadButton.A: TakeRow(menu); break;
            case PadButton.B: LeavePage(menu); break;
            // The key that opened it closes it.
            case PadButton.X or PadButton.Start: menu.Answer.TrySetResult(null); break;
            case PadButton.L or PadButton.R or PadButton.Left or PadButton.Right when menu.Sheet is { Half: >= 0, Halves: 2 }:
                TurnHalf(menu, button is PadButton.L or PadButton.Left ? 0 : 1);
                break;
        }
        _canvas.InvalidateSurface();
        return true;
    }

    private static void TakeRow(OpenMenu menu)
    {
        if (menu.Chosen is not { Off: false } row) return;
        if (row.Page is { } page && menu.Pages.ContainsKey(page))
        {
            menu.Path.Add((page, 0));
            MenuSounds.Play(page == "release" ? MenuSound.Warning : MenuSound.Open);
        }
        else if (row.Choice is { } choice) menu.Answer.TrySetResult(choice);
    }

    private static void LeavePage(OpenMenu menu)
    {
        if (menu.Path.Count > 1)
        {
            menu.Path.RemoveAt(menu.Path.Count - 1);
            MenuSounds.Play(MenuSound.Close);
        }
        else menu.Answer.TrySetResult(null);
    }

    /// <summary>Send and Copy: the same places, so the cursor keeps the one it is on.</summary>
    private static void TurnHalf(OpenMenu menu, int half)
    {
        if (menu.Sheet.Half == half) return;
        var page = half == 0 ? "send" : "copy";
        if (!menu.Pages.TryGetValue(page, out var other)) return;
        var at = Math.Max(0, menu.Chosen is { } row ? other.Rows.ToList().FindIndex(r => r.Name == row.Name) : 0);
        menu.Path[^1] = (page, at);
    }

    private DialMenu? MenuScene() => _menu is not { } menu ? null
        : new DialMenu(menu.Sheet, menu.Row, menu.Many ? _menuMany : NoMany, menu.Many ? _viewModel.MarkedCount : 1, menu.Many ? _menuTypes : NoTypes);

    private static readonly IReadOnlyList<SlotSummary> NoMany = [];
    // One list for as long as the menu is open: the panel's head is drawn once for it.
    private IReadOnlyList<SlotSummary> _menuMany = NoMany;
    private static readonly IReadOnlyList<int> NoTypes = [];
    private IReadOnlyList<int> _menuTypes = NoTypes;

    /// <summary>The marked Pokémon a menu is about, and the colours of the first and the last of them.</summary>
    private void TakeMarked()
    {
        _menuMany = _viewModel.MarkedSummaries(8);
        var session = _sessionsFor();
        _menuTypes = session is null || _menuMany.Count == 0 ? NoTypes
            : [.. ((SlotSummary[])[_menuMany[0], _menuMany[^1]]).Select(m => m is { IsEgg: false, Species: int species } ? session.GetSpeciesTypes(species).FirstOrDefault(-1) : -1)];
    }

    private static DialRow? Can(SaveAction action, DialRow row) => Guard.Allows(action) ? row : null;
    private static IReadOnlyList<DialRow> Rows(params IEnumerable<DialRow?> rows) => [.. rows.OfType<DialRow>()];

    /// <summary>The pages for one Pokémon. The rows answer with the words <see cref="ShowMonActionsAsync"/> knows.</summary>
    private Dictionary<string, DialSheet> MonPages(int slot, string name, SlotLegality? verdict, bool visiting, EvolutionPlan? evolution)
    {
        var party = _viewModel.BoxIndex == -1;
        var bad = verdict is { Valid: false };
        var place = ComparePlaceOf(_viewModel.BoxIndex, slot);
        var locked = place is not null && HasLock(place);
        var compare = CompareFlow.Option(place);
        var others = _viewModel.LegalitySweep?.Count(v => !v.Valid);
        var problem = verdict?.Problem ?? "";
        if (problem.StartsWith("Invalid: ", StringComparison.Ordinal)) problem = problem["Invalid: ".Length..];

        DialRow Park(string why) => visiting
            ? new("Call back", "art_park", "Retrieve from Poképark", Told: "comes back from the Poképark.")
            : new("Poképark", "art_park", "Send to Poképark", Why: why, Told: "visits the park, and stays in this save too.");
        var copies = Guard.Allows(SaveAction.Duplicate);
        var pages = new Dictionary<string, DialSheet>
        {
            ["main"] = new(null, null, Rows(
                bad ? new("Legalize", "px_fix", Page: "legal", Why: problem, Bad: true) : null,
                new("Summary", "art_info", "Summary"),
                Can(SaveAction.EditMon, new("Edit", "art_edit", "Edit", Why: "Name, level, moves")),
                Can(SaveAction.EditMon, new("Evolve", "px_evolve", "Evolve…", Why: evolution is null ? "" : EvolutionWords.Why(evolution.Bar), Off: evolution is { Options.Count: 0 })),
                new("Send", "px_send", Page: "send", Why: "Bank, game, park"),
                new("More", "art_settings", Page: "more", Why: "Export, compare…"),
                new("Release", "art_release", Page: "release"))),
            ["send"] = new(null, null, Rows(
                new("Bank", "art_bank", "Send to Bank", Told: "leaves this save for the Bank."),
                new("Another game", "px_game", "Send to another game…", Told: "leaves this save for the game you choose."),
                Park("It stays in this save too.")), Half: 0, Verb: "Send", Halves: copies ? 2 : 1),
            ["copy"] = new(null, null, Rows(
                new("Bank", "art_bank", "Copy to Bank", Told: "stays here, and a copy goes to the Bank."),
                new("Another game", "px_game", "Copy to another game…", Told: "stays here, and a copy goes to the game you choose."),
                Park(""),
                new("This save", "px_copy", "Duplicate", Why: party ? "Into the party's next place." : "Into the first free slot.", Told: "stays here, and its copy joins it.")), Half: 1, Verb: "Copy"),
            ["more"] = new("More", "art_settings", Rows(
                new("Move", "px_move", "Move", Told: "goes where you set it down."),
                new(compare.Name, "px_range", CompareFlow.Choice, Why: compare.Why),
                new("RNG / IVs", "ivs", "RNG / IVs"),
                new("Export", "art_export", Page: "export"),
                new("Widget partner", "art_friendship", "Set as widget partner", Told: "walks on your home screen."),
                new(locked ? "Unlock" : "Lock", "art_lock", "Lock / Unlock release", Told: locked ? "can be released again." : "can't be released by mistake."))),
            ["export"] = new("Export", "art_export", Rows(
                new(".pk file", "px_file", "Export .pk file"),
                new("Showdown set", "art_showdown", "Show as Showdown set"),
                new("QR code", "px_qr", "Show as QR code", Why: "Its Showdown set."),
                new(".pk QR", "px_scan", "Show as .pk QR", Why: "To scan with PKForge."))),
            ["release"] = new("Release", "art_release", Rows(
                new("Let it go", "art_release", "Release", Told: "leaves this save for good."),
                new("To the Wilds", "art_park", "Release to the Wilds", Why: "It may visit your Poképark.", Told: "leaves this save for good."))),
        };
        if (bad)
            pages["legal"] = new("Legalize", "px_fix", Rows(
                Can(SaveAction.EditMon, new("This one", "px_fix", "Legalize this one", Told: "may get another PID, nature or IVs.")),
                Can(SaveAction.EditMon, new("All illegal ones", "px_all", "Legalize all illegal", Why: others is > 0 and var n ? $"{n} in this save." : "")),
                new("What's wrong", "art_info", "Explain legality", Why: problem)));
        return pages;
    }

    /// <summary>The pages for the marked Pokémon (or, with none marked, the ways to mark some).</summary>
    private Dictionary<string, DialSheet> ManyPages(int count)
    {
        var party = _viewModel.BoxIndex == -1;
        var here = party ? "the party" : "this box";
        var full = _viewModel.CurrentBoxFullyMarked;
        var bulk = BulkOptions().Select(o => o.Label).ToHashSet(StringComparer.Ordinal);
        DialRow? Bulk(string choice, string name, string icon, string why = "", string? told = null) =>
            bulk.Contains(choice) ? new(name, icon, choice, Why: why, Told: told) : null;
        var copies = Guard.Allows(SaveAction.Duplicate);
        var one = count == 1;
        var pages = new Dictionary<string, DialSheet>
        {
            ["select"] = new("Select", "px_selectall", Rows(
                new(full ? $"Unmark {here}" : party ? "Whole party" : "Whole box", "px_selectall", full ? $"Unmark {here}" : $"Select all in {here}"),
                new("All boxes", "px_all", "Select all boxes"),
                new("Invert", "px_invert", $"Invert {here}"),
                new("Holding an item", "art_helditems", "Mark Pokémon holding…"),
                count > 0 ? new("Clear", "px_deselect", "Clear marks") : null,
                new("Boxes", "boxes", "Box manager…"))),
        };
        if (count == 0) return pages;
        var change = Rows(
            Bulk(BulkLegalize, "Legalize", "px_fix", told: "PID, nature or IVs may change."),
            Bulk(BulkShiny, "Make shiny", "star", told: BulkBoxActions.OwnBatch(_sessionsFor()) || HaXMode.IsOn ? null : "Shiny-locked ones are skipped."),
            Bulk(BulkUnshiny, "Remove shiny", "px_clear"),
            Bulk(BulkHandler, "Set me as handler", "art_card", told: "You become their current trainer."),
            Bulk(BulkHeal, "Heal", "px_heal", told: "HP, status and PP."),
            Bulk(BulkMarks, "Markings", "px_palette", told: "get one marking on or off."));
        pages["main"] = new(null, null, Rows(
            new("Move", "px_move", "Move to box…", Why: "To another box"),
            new("Send", "px_send", Page: "send", Why: "Bank, game, park"),
            change.Count > 0 ? new("Change", "art_edit", Page: "change", Why: "Shiny, heal…") : null,
            new("Export", "art_export", Page: "export", Why: "Files or a folder"),
            one ? null : new("Compare", "px_range", CompareFlow.Choice, Why: count > CompareTray.Most ? "Six at most" : "Side by side", Off: count > CompareTray.Most),
            new("Select", "px_selectall", Page: "select", Why: "All, invert, holding"),
            new("Release", "art_release", Page: "release", Why: bulk.Contains(BulkClones) ? "All, or only clones" : "")));
        pages["send"] = new(null, null, Rows(
            new("Bank", "art_bank", "Move to Bank", Told: one ? "leaves this save for the Bank." : "leave this save for the Bank."),
            new("Another game", "px_game", "Move to another game…", Told: one ? "leaves this save for the game you choose." : "leave this save for the game you choose."),
            new("Poképark", "art_park", "Send to Poképark", Why: one ? "It stays in this save too." : "They stay in this save too.")), Half: 0, Verb: "Send", Halves: copies ? 2 : 1);
        pages["copy"] = new(null, null, Rows(
            new("Bank", "art_bank", "Copy to Bank", Told: one ? "stays here, and a copy goes to the Bank." : "stay here, and copies go to the Bank."),
            new("Another game", "px_game", "Copy to another game…", Told: one ? "stays here, and a copy goes to the game you choose." : "stay here, and copies go to the game you choose."),
            new("Poképark", "art_park", "Send to Poképark", Told: "stay in this save too."),
            new("This save", "px_copy", "Duplicate", Why: "Into the first free slots.", Told: one ? "stays here, and its copy joins it." : "stay here, and their copies join them.")), Half: 1, Verb: "Copy");
        pages["change"] = new("Change", "art_edit", change);
        pages["export"] = new("Export", "art_export", Rows(
            new("Share the files", "art_export", "Export (.pk files)"),
            new("Save to a folder", "art_folder", "Save .pk files to a folder")));
        pages["release"] = new("Release", "art_release", Rows(
            new(one ? "Let it go" : $"All {count}", "art_release", "Release", Told: one ? "leaves this save for good." : "leave this save for good."),
            Bulk(BulkClones, "Only clones", "px_compact", "Keeps one of each.")));
        return pages;
    }

    /// <summary>What the chosen row does, for the key bar: whom it is about, and what happens to them.</summary>
    private (string Who, string What)? MenuTold()
    {
        if (_menu is not { Chosen: { Told: { } told } row } menu) return null;
        // A change is told by its own name; the rest by who it happens to.
        if (menu.Path[^1].Page is "change") return (row.Name, told);
        return (menu.Many ? $"{_viewModel.MarkedCount} Pokémon" : _shown is { } mon ? mon.IsEgg ? "The Egg" : mon.DisplayName : row.Name, told);
    }

    // ── The save and its tools ─────────────────────────────────────────────

    private enum FaceAnswer { Open, Close, Boxes, Save, Tools, Away }

    private DialFan? _fan;
    private TaskCompletionSource<FaceAnswer>? _faceAnswer;
    private bool _facesOpen;
    // + comes back to the side of the disc left last.
    private int _lastFace = 1;

    /// <summary>Turns the disc to the save (1) or the tools (2), and on to the other while the player asks for it.</summary>
    private async Task ShowFacesAsync(int face)
    {
        if (_facesOpen || !await SettledHereAsync(anywhere: true)) return;
        _facesOpen = true;
        MenuSounds.Play(MenuSound.Open);
        try
        {
            while (face != 0)
            {
                _lastFace = face;
                face = face == 1 ? await ShowSaveDataAsync() : await ShowToolsAsync();
            }
        }
        finally
        {
            _facesOpen = false;
            _fan = null;
            // Not when a window took its place, or the page is left.
            if (IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.IsTop(this) == true) MenuSounds.Closed(this);
            _canvas.InvalidateSurface();
        }
    }

    /// <summary>Shows a face and waits. The face stays while the tool it opened runs over it.</summary>
    private async Task<(FaceAnswer Answer, int Group, int Tile)> AskOnDiscAsync(DialFan fan)
    {
        var groups = fan.Groups.Count;
        var group = Math.Clamp(fan.Group, 0, Math.Max(0, groups - 1));
        _fan = fan with { Group = group, Tile = groups == 0 ? 0 : Math.Clamp(fan.Tile, 0, fan.Groups[group].Tiles.Count - 1) };
        var asked = _faceAnswer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _canvas.InvalidateSurface();
        try
        {
            var answer = await asked.Task;
            return (answer, _fan?.Group ?? 0, _fan?.Tile ?? 0);
        }
        finally { if (ReferenceEquals(_faceAnswer, asked)) _faceAnswer = null; }
    }

    private static int NextFace(FaceAnswer answer) => answer switch { FaceAnswer.Save => 1, FaceAnswer.Tools => 2, _ => 0 };

    private bool OnFaceButton(DialFan fan, PadButton button)
    {
        // A tool is at work over the page.
        if (_faceAnswer is not { } asked || fan.Groups.Count == 0) return true;
        void Go(int group, int tile)
        {
            group = Math.Clamp(group, 0, fan.Groups.Count - 1);
            _fan = fan with { Group = group, Tile = Math.Clamp(tile, 0, fan.Groups[group].Tiles.Count - 1) };
            _canvas.InvalidateSurface();
        }
        switch (button)
        {
            case PadButton.Up: Go((fan.Group + fan.Groups.Count - 1) % fan.Groups.Count, fan.Tile); break;
            case PadButton.Down: Go((fan.Group + 1) % fan.Groups.Count, fan.Tile); break;
            case PadButton.L or PadButton.R: asked.TrySetResult(fan.Face == 1 ? FaceAnswer.Tools : FaceAnswer.Save); break;
            case PadButton.Left when fan.Tile > 0: Go(fan.Group, fan.Tile - 1); break;
            case PadButton.Right: Go(fan.Group, fan.Tile + 1); break;
            case PadButton.A: asked.TrySetResult(FaceAnswer.Open); break;
            case PadButton.B or PadButton.Start: asked.TrySetResult(FaceAnswer.Close); break;
        }
        return true;
    }

    /// <summary>A touch on a menu or a face; false when the page should answer it.</summary>
    private bool TouchMenus(DialHit? hit)
    {
        if (_fan is { } fan)
        {
            switch (hit)
            {
                case { Kind: "tile", Index: var at }:
                    var there = (fan.Group, fan.Tile) == (at / 16, at % 16);
                    _fan = fan with { Group = at / 16, Tile = at % 16 };
                    if (there) _faceAnswer?.TrySetResult(FaceAnswer.Open);
                    break;
                case { Kind: "group", Index: var group } when group < fan.Groups.Count:
                    _fan = fan with { Group = group, Tile = 0 };
                    break;
                case { Kind: "face:0" or "face:1" or "face:2", Index: var face }:
                    if (face != fan.Face) _faceAnswer?.TrySetResult(face switch { 1 => FaceAnswer.Save, 2 => FaceAnswer.Tools, _ => FaceAnswer.Boxes });
                    break;
                case { } key when ButtonOf(key) is { } button:
                    OnPadButton(button);
                    break;
            }
            _canvas.InvalidateSurface();
            return true;
        }
        if (_menu is not { } menu) return false;
        switch (hit)
        {
            case { Kind: "row", Index: var row } when row < menu.Sheet.Rows.Count:
                menu.Row = row;
                TakeRow(menu);
                break;
            case { Kind: "half", Index: var half }: TurnHalf(menu, half); break;
            case { } key when ButtonOf(key) is { } button:
                OnPadButton(button);
                break;
            case { Kind: "panel" }: break;
            default: menu.Answer.TrySetResult(null); break; // beside the menu: it closes
        }
        _canvas.InvalidateSurface();
        return true;
    }

    // The artist's icons, by a tool's short name.
    private static readonly Dictionary<string, string> TileArt = new(StringComparer.Ordinal)
    {
        ["Card"] = "card", ["Hall of Fame"] = "art_achievements", ["Pokédex"] = "dex", ["Records"] = "records", ["Fashion"] = "px_fashion", ["Compass"] = "art_settings",
        ["Training"] = "px_train", ["Plaza"] = "px_community", ["Bag"] = "bag", ["Poké Beans"] = "px_item", ["Poffins"] = "poffin", ["Pokéblocks"] = "px_blocks",
        ["Underground"] = "underground", ["Encounters"] = "encounters", ["Honey"] = "honey", ["Pokéwalker"] = "art_park", ["Pal Park"] = "art_tree", ["Raids"] = "px_battle",
        ["Cells"] = "px_rarity", ["Flags"] = "flags", ["Mystery Gift"] = "giftgallery", ["Stored gifts"] = "storedgifts", ["Tickets"] = "tickets", ["e-Reader"] = "px_scan",
        ["Restore"] = "restore", ["Export"] = "export", ["Close"] = "art_quit", ["Blocks"] = "px_code", ["Bytes"] = "bytes",
        ["Select"] = "select", ["Boxes"] = "boxes", ["Sort"] = "sort", ["Files"] = "art_folder", ["Showdown"] = "showdown", ["Random"] = "art_random", ["Eggs"] = "egg",
        ["Living Dex"] = "livingdex", ["Day Care"] = "daycare", ["Batch"] = "batch", ["Presets"] = "preset", ["Rename / OT"] = "renameot", ["Profiles"] = "art_card",
        ["Team check"] = "px_report", ["Speed"] = "art_stats", ["Sets"] = "px_preset", ["Battle prep"] = "battleprep", ["How to get"] = "howtoget", ["Held items"] = "helditems",
        ["IVs"] = "ivs", ["Collection"] = "collection", ["Legality"] = "legality", ["Audit"] = "audit", ["Nuzlocke"] = "art_nuzlocke",
    };

    private static DialTile TileOf(string shortName, string title, string detail, string value = "") =>
        new(shortName, TileArt.GetValueOrDefault(shortName, "art_settings"), title, detail, value);

    /// <summary>Who the save belongs to, for its face.</summary>
    private DialFan SaveFace(ISaveEngineSession session, IReadOnlyList<SaveDataGroup> groups)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var trainer = session.GetTrainer();
        var stats = session.GetTrainerStats();
        // A hack engine with no dex cells would read 0 of every species: no count then.
        _saveDataDex ??= SaveDataSupport.Of(session).Pokedex ? CountDex(session) : (0, 0, 0);
        string Count(SaveDataEntry entry) => entry switch
        {
            SaveDataEntry.Pokedex when _saveDataDex is { Total: > 0 } dex => dex.Caught.ToString(inv),
            SaveDataEntry.RestorePoints when _saveStory?.RestorePoints is > 0 and var points => points.ToString(inv),
            _ => "",
        };
        return new DialFan(1, [.. groups.Select(g => new DialGroup(g.Title, [.. g.Rows.Select(r => TileOf(r.Short, r.Title, r.Detail, Count(r.Entry)))]))],
            _saveDataTab, _saveDataRow, trainer.Name, stats.SupportsPlayTime ? $"{stats.PlayTimeHours}:{stats.PlayTimeMinutes:00}" : null,
            trainer.Ids.TidText, trainer.Money.ToString("N0", inv), StoryFacts());
    }

    /// <summary>Where the adventure stands: badges and dates, those the game keeps.</summary>
    private IReadOnlyList<(string, string)> StoryFacts()
    {
        if (_saveStory is not { } story) return [];
        var facts = new List<(string, string)>();
        if (story.BadgesTotal > 0) facts.Add(("Badges", $"{story.BadgesGot} of {story.BadgesTotal}"));
        if (story.Started is { Length: > 0 } started) facts.Add(("Started", started));
        if (story.HallOfFame is { } fame) facts.Add(("Hall of Fame", fame.Length > 0 ? fame : "Not yet"));
        if (story.LastSaved is { Length: > 0 } last) facts.Add(("Last saved", last));
        return facts;
    }

    /// <summary>The tools, and how full the save is.</summary>
    private DialFan ToolsFace(IReadOnlyList<StorageToolGroup> groups)
    {
        var slots = _viewModel.AllSlots;
        string Of(Func<SlotSummary, bool> where) => $"{slots.Count(s => where(s) && s.Species is not null)} of {slots.Count(where)}";
        return new DialFan(2, [.. groups.Select(g => new DialGroup(g.Title == "Check & share" ? "Check" : g.Title, [.. g.Rows.Select(r => TileOf(r.Short, r.Title, r.Detail))]))],
            _toolsTab, _toolsRow, Facts:
            [
                ("This box", Of(s => s.Box == _shownBox)), ("All boxes", Of(s => s.Box >= 0)),
                ("Party", $"{slots.Count(s => s.Box == -1 && s.Species is not null)} of 6"),
            ]);
    }
}
