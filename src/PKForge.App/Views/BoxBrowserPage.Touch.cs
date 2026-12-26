using PKForge.App.Services;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

// The save page for two thumbs. The left one says where (the party, the save's sides, the way back), the right
// one what to do with who is chosen; between them the open box, which follows the finger, and the Pokémon's file.
// The pad's buttons go on doing what they do: both hands move the same cursor, carry and marks.
public sealed partial class BoxBrowserPage : ISystemBackHandler
{
    private TouchBoard? _board;
    private readonly TouchWheel _places = new("team", false), _acts = new("acts", true);
    private TouchSheet? _file, _mapSheet;
    private BoxGrip? _boxGrip;
    /// <summary>The boxes at a glance take the place of the file.</summary>
    private bool _map;
    /// <summary>The last press was a pad's: its cursor shows in the menus and among the marks.</summary>
    private bool _padded;
    private int _move;
    private SKPoint _touchedAt;

    private TouchBoard Board => _board ??= new TouchBoard(_canvas, _frame.Request)
    {
        Busy = () => _stay is not null || IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.IsTop(this) == false,
        Swiped = SwipedAside,
    };

    private void TouchBoards(SKTouchEventArgs args)
    {
        if (args.ActionType == SKTouchAction.Pressed)
        {
            _padded = false;
            if (_board?.Page is { } page) _touchedAt = page.Chip.ToArt(args.Location);
        }
        Board.Touch(args);
        // What was touched may have changed anything: the page is read again.
        if (args.ActionType is SKTouchAction.Released or SKTouchAction.Cancelled) _canvas.InvalidateSurface();
    }

    /// <summary>The page is left, or takes the other style: nothing of a touch goes on.</summary>
    private void DropTouch()
    {
        _board?.Drop();
        _file?.Stop();
        _mapSheet?.Stop();
        _pull = null;
        _slide.Set(0);
    }

    private void FreeTouch()
    {
        DropTouch();
        _board?.Free();
        _dial.FreeTouch();
    }

    private void OnStyleChanged()
    {
        _finger.Drop();
        LetGo();
        DropTouch();
        _map = false;
        CloseMenus();
        if (!TouchMode.On) _toast.Margin = new Thickness(6, 0, 16, 4);
        _canvas.InvalidateSurface();
    }

    /// <summary>Notices stand at the foot of the box, off the party and the wheel's plates.</summary>
    private void PlaceNotices(TouchPage p)
    {
        var left = Math.Round((p.Left + p.E(p.Height) + 6) / p.Width * _canvas.Width);
        if (left <= 0 || Math.Abs(_toast.Margin.Left - left) < 1) return;
        Dispatcher.Dispatch(() => _toast.Margin = new Thickness(left, 0, 16, 10));
    }

    // ── The page ───────────────────────────────────────────────────────────

    private void PaintTouch(SKCanvas c, SKImageInfo info, SaveScene s)
    {
        var board = Board;
        _dial.TouchArrived(board);
        // One in hand trades with one other, whom the card tells of; a group shows who makes room, while it is over a place.
        if (s.Held.Count > 0 && (!_groupHeld || _hand is { Over: not { Over: TouchOver.Slot } } or { Looked: false })) s = s with { Trades = [], Landing = [] };
        var wait = Follow(board);
        board.Paint(c, info, a =>
        {
            if (s.Fan is { } fan)
            {
                _dial.TouchFan(a, fan,
                    (group, tile) => { _fan = fan with { Group = group, Tile = tile }; _faceAnswer?.TrySetResult(FaceAnswer.Open); },
                    face => _faceAnswer?.TrySetResult(face switch { 1 => FaceAnswer.Save, 2 => FaceAnswer.Tools, _ => FaceAnswer.Boxes }),
                    () => _faceAnswer?.TrySetResult(FaceAnswer.Close), aimed: _padded);
                return;
            }
            var p = a.P;
            PlaceNotices(p);
            var over = _hand?.Over;
            a.Ground();
            var (shift, next, aside) = Sliding(a.Board, p, s);
            _dial.TouchBox(a, info, s, shift, next, aside);
            a.Grip(p.Bent(p.Left, p.Right, p.Top, p.Foot, 0), _boxGrip ??= new(this));
            SaveDial.TouchBar(a, s, _map, over?.Over, wait, way => TurnTouched(way), _map ? CloseMap : OpenMap);
            var aimed = _hand is not null ? over is { Over: TouchOver.Slot } slot ? slot.Index : -1
                : !s.OnTeam && (s.Held.Count > 0 || s.Marking && _padded) ? s.Cursor : -1;
            _dial.TouchSlots(a, s, aimed, shift != 0, i => { if (s.Box == _shownBox) TapPlace(false, i); }, i => HoldOf(false, i, s.Slots[i].Species is not null));
            PaintCard(a, s);
            TeamWheel(a, s);
            a.Hub(0, face => ToFace(face), rest: Choosing);
            a.Back(() => LeaveStep());
            var (slices, holds) = WheelOf(s);
            if (!Choosing || !CompareLeaf.Paint(a, _sprites)) _acts.Paint(a, slices, holds);
            if (s.Held.Count > 0 && (_hand is null || a.Board.Finger is not null)) _dial.TouchHeld(a, s, a.Board.Finger ?? SaveDial.TouchSpotOf(p, s));
        });
    }

    private void TeamWheel(TouchArt a, SaveScene s)
    {
        var p = a.P;
        var over = _hand?.Over is { Over: TouchOver.Team } at ? at.Index : _hand is null && s.Held.Count > 0 && s.OnTeam ? s.Cursor : -1;
        _places.Paint(a, _dial.TouchTeam(p, s, over, i => TapPlace(true, i)), "team");
        for (var i = 0; i < 6; i++)
        {
            var place = i;
            var c = (i - 2.5f) * p.Step;
            a.Hit(p.Slice(false, p.Hub, p.Radius, c - p.Step / 2, c + p.Step / 2, 0, 0), () => TapPlace(true, place), new TouchSpot(TouchOver.Team, i), HoldOf(true, i, i < s.Team.Count && s.Team[i] is not null));
        }
    }

    /// <summary>One waits to be compared: its half of the poster stands where the card and the wheel are, a touch on another one is its other half.</summary>
    private bool Choosing => CompareFlow.Waiting is not null && _viewModel is { SelectMode: false, CarrySource: null } && !_groupHeld && !_map && _menu is null;

    private void PaintCard(TouchArt a, SaveScene s)
    {
        if (Choosing) return;
        if (_map) { MapCard(a, s); return; }
        if (s.Menu is { } menu) { SaveDial.TouchMenu(a, menu, MenuTitle(menu), _padded, i => TakeTouched(i)); return; }
        if (s.Held.Count > 0) { HeldCard(a, s); return; }
        if (s.Marking) { _dial.TouchMarks(a, Marks(), s.Bdsp, WholeMarked(), MarkWhole, () => _viewModel.ClearMarks()); return; }
        if ((s.OnTeam ? s.Team[Math.Clamp(s.Cursor, 0, 5)] is null : s.Cursor >= s.Slots.Count || s.Slots[s.Cursor].Species is null) || s.Slots.Count == 0)
        {
            var fills = s.CanEdit && Guard.Allows(SaveAction.CreateMon);
            var checks = _sessionsFor()?.SupportsLegalityAnalysis == true;
            SaveDial.TouchEmpty(a, s, fills, s.Slots.Count(x => x is { Species: not null, IsShiny: true }), checks ? Illegal(v => v.Box == s.Box) : null,
                checks ? () => ShowCheckAsync(CheckTool.Legality).Observe("box", ReportScreenError) : null);
            return;
        }
        if (s.Shown is not { } mon) { a.Panel(SaveDial.HeadFoot); return; }
        FileCard(a, s, null, FileActs(s, mon));
    }

    private void FileCard(TouchArt a, SaveScene s, string? title, CardActs acts)
    {
        _dial.TouchHead(a, s, title, title is null ? CryAt() : null, acts);
        _dial.TouchFile(a, s, _file ??= new(Dispatcher), _move, acts, i => _move = i, ShowTab, s.Tab == 3 && s.Shown is { } mon ? HistoryOf(mon) : null);
    }

    private CardActs FileActs(SaveScene s, MonSummary mon)
    {
        var edits = s.CanEdit && !mon.IsEgg && Guard.Allows(SaveAction.EditMon);
        var wrong = mon.Legal == false;
        return new(
            Name: edits ? () => EditAsync("name").Observe("box", ReportScreenError) : null,
            Level: edits ? () => EditAsync("level").Observe("box", ReportScreenError) : null,
            Cry: s.HasCry ? () => CryAsync().Observe("box", ReportScreenError) : null,
            Check: () => ShowTab(4),
            // These write at once: a second tap waits for the first one's write.
            Legalize: wrong && Guard.Allows(SaveAction.EditMon) ? () => { if (!_viewModel.IsBusy) Act("Legalize this one"); } : null,
            All: wrong && Guard.Allows(SaveAction.EditMon) ? () => { if (!_viewModel.IsBusy) Act("Legalize all illegal"); } : null,
            Explain: wrong ? () => Act("Explain legality") : null,
            Ivs: () => Act("RNG / IVs"));
    }

    private int? Illegal(Func<SlotLegality, bool> where) => _viewModel.LegalitySweep?.Count(v => !v.Valid && where(v));

    // Every slot of the save is gone through: once for the same marks, not at every picture.
    private CardMarks? _marksRead;
    private (long, IReadOnlyList<SlotLegality>?, int, int) _marksFor;

    private CardMarks Marks()
    {
        var hash = new HashCode();
        foreach (var place in _viewModel.MarkedPlaces) hash.Add(place);
        var now = (_viewModel.MutationGeneration, _viewModel.LegalitySweep, _viewModel.MarkedCount, hash.ToHashCode());
        if (_marksRead is null || now != _marksFor) (_marksFor, _marksRead) = (now, ReadMarks());
        return _marksRead;
    }

    private CardMarks ReadMarks()
    {
        var places = _viewModel.MarkedPlaces.ToHashSet();
        var shiny = _viewModel.AllSlots.Count(x => x is { Species: not null, IsShiny: true } && places.Contains((x.Box, x.Slot)));
        return new(_viewModel.MarkedCount, _viewModel.MarkedSummaries(6), shiny, Illegal(v => places.Contains((v.Box, v.Slot))));
    }

    // Trips read from the device once a Pokémon, not while the page is painted.
    private readonly Dictionary<string, PokemonHistoryRecord?> _histories = new(StringComparer.Ordinal);

    private PokemonHistoryRecord? HistoryOf(MonSummary mon)
    {
        if (mon.HistoryKey is not { } key) return null;
        if (_histories.TryGetValue(key, out var known)) return known;
        _histories[key] = null;
        ReadAsync().Observe("box", ReportScreenError);
        return null;

        async Task ReadAsync()
        {
            try { _histories[key] = await Task.Run(() => PokemonHistorySetting.Store.Find([key])); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return; }
            _canvas.InvalidateSurface();
        }
    }

    // ── A touch on a place ─────────────────────────────────────────────────

    /// <summary>One tap shows who is there. While several are chosen it chooses or leaves one; while something is in hand it goes there.</summary>
    private void TapPlace(bool team, int slot)
    {
        CloseMenu();
        _map = false;
        if (_viewModel.CarrySource is not null || _groupHeld) { PlaceTapped(team, slot); return; }
        var other = Choosing;
        PointAt(team, slot);
        if (other && CompareTouched(slot)) return;
        if (_viewModel.SelectMode) _viewModel.ToggleMark(slot);
    }

    private void CloseMenu() => _menu?.Answer.TrySetResult(null);

    private void SwipedAside(int way)
    {
        if (_board?.Page is not { } p || _fan is not null || _menu is not null || _map || _hand is not null || _viewModel.SelectMode || Choosing) return;
        // Over the card: its next page.
        if (_touchedAt.X > p.Card + p.E(_touchedAt.Y) && _touchedAt.X < p.Before(_touchedAt.Y) && _shown is not null)
            ShowTab(((int)(Second?.InspectorPage ?? _page) + (way > 0 ? 1 : 4)) % 5);
    }

    private void ToFace(int face)
    {
        if (_groupHeld || _viewModel.CarrySource is not null) PutBack();
        if (_viewModel.SelectMode)
        {
            if (_viewModel.MarkedCount > 0) { _viewModel.Status = "Tap Done first. Some Pokémon are still chosen."; return; }
            ExitSelectMode();
        }
        _map = false;
        Next(() => ShowFacesAsync(face).Observe("box", ReportScreenError));
    }

    /// <summary>One step back: the page of a menu, the map, what is in hand, the marks, a comparison that waits, and then the page.</summary>
    private bool LeaveStep()
    {
        if (_stay is not null) return true;
        if (_editor is { } editor) editor.LeaveAsync().Observe("box", ReportScreenError);
        else if (_fan is not null) _faceAnswer?.TrySetResult(FaceAnswer.Close);
        else if (_menu is { } menu) LeavePage(menu);
        else if (_map) CloseMap();
        else if (_groupHeld || _viewModel.CarrySource is not null) PutBack();
        else if (_viewModel.SelectMode) ExitSelectMode();
        else if (CompareFlow.Cancel() is { } cancelled) _viewModel.Status = cancelled;
        else _ = Navigation.PopAsync();
        _canvas.InvalidateSurface();
        return true;
    }

    /// <summary>The phone's own Back is the plate in the corner.</summary>
    public bool OnSystemBack() => LeaveStep();

    /// <summary>What only this style of page has, for a pad beside it. False: the button does what it always does.</summary>
    private bool OnTouchButton(PadButton button)
    {
        _padded = true;
        if (!TouchMode.On) return false;
        // A finger holds something: the pad waits, and B gives it back.
        if (_hand is not null) { if (button == PadButton.B) _board?.Drop(); return true; }
        // What a finger is about to touch may be elsewhere once the button did its part.
        _board?.Drop();
        if (!_map) return false;
        CloseMap();
        return button is PadButton.B or PadButton.Select;
    }

    // ── The right wheel ────────────────────────────────────────────────────

    private void Act(string choice)
    {
        if (_viewModel.SelectedSlot is >= 0 and var slot) ShowMonActionsAsync(slot, taken: choice).Observe("box", ReportScreenError);
    }

    private void ActOnMarked(string choice) => ShowOrganizerMenuAsync(choice).Observe("box", ReportScreenError);

    private void Fill(string choice) => OfferAddPokemonAsync(Math.Max(0, _viewModel.SelectedSlot), choice).Observe("box", ReportScreenError);

    /// <summary>Goes on to something else once an open menu is gone.</summary>
    private void Next(Action act)
    {
        if (_menu is null) { act(); return; }
        CloseMenu();
        Dispatcher.Dispatch(act);
    }

    private (IReadOnlyList<TouchSlice> Slices, string Holds) WheelOf(SaveScene s)
    {
        TouchSlice Of(string word, string icon, Action act, TouchLook look = TouchLook.Cold) => new(word, icon, () => Next(act), look);
        if (s.Held.Count > 0) return (Holding(), "held");
        if (_map)
        {
            var session = _sessionsFor();
            var lays = session is not null && Guard.Allows(SaveAction.EditTrainer);
            // Their places would change under the marks.
            var free = !s.Marking;
            return ([
                Of("Rename", "px_rename", RenameShown, lays && BoxLayoutService.SupportsNames(session!) ? TouchLook.Cold : TouchLook.Off),
                Of("Wallpaper", "px_palette", DressShown, lays && BoxLayoutService.SupportsWallpapers(session!) ? TouchLook.Cold : TouchLook.Off),
                Of("Sort", "art_sort", () => ShowSortMenuAsync().Observe("box", ReportScreenError), free ? TouchLook.Cold : TouchLook.Off),
                Of("Whole box", "select", () => { CloseMap(); if (!_viewModel.SelectMode) EnterSelectMode(); _viewModel.MarkBoxes([_shownBox]); }),
                Of("Check", "art_legality", () => ShowCheckAsync(CheckTool.Legality).Observe("box", ReportScreenError), session?.SupportsLegalityAnalysis == true ? TouchLook.Cold : TouchLook.Off),
                Of("Reorder", "px_move", OpenBoxManager),
            ], "map");
        }
        var root = _menu?.Path[0].Page;
        if (s.Marking)
        {
            var none = _viewModel.MarkedCount == 0;
            var legalizes = !none && BulkOptions().Any(o => o.Label == BulkLegalize);
            var on = none ? TouchLook.Off : TouchLook.Cold;
            return ([
                Of("Edit all", "art_edit", () => ShowManyAsync(0).Observe("box", ReportScreenError), on),
                Of("Legalize", "art_legality", () => ActOnMarked(BulkLegalize), legalizes ? TouchLook.Cold : TouchLook.Off),
                Of("Move", "px_move", LiftMarked, on),
                Page("Send", "px_send", "send", none, () => OpenMarkedMenuAsync("send")),
                Of("Done", "art_legal", ExitSelectMode),
                Page("More", "px_all", "touch", false, () => OpenMarkedMenuAsync("touch")),
            ], "many");
        }
        var bare = s.OnTeam ? s.Team[Math.Clamp(s.Cursor, 0, 5)] is null : s.Cursor >= s.Slots.Count || s.Slots[s.Cursor].Species is null;
        if (bare)
        {
            var on = s.Slots.Count > 0 && Guard.Allows(SaveAction.CreateMon) ? TouchLook.Cold : TouchLook.Off;
            return ([
                Of("Create", "px_create", () => Fill("Create a Pokémon"), on),
                Of("Egg", "art_egg", () => ShowEggFactoryAsync().Observe("box", ReportScreenError), on),
                Of("Event", "art_gift", () => Fill("From event database"), on),
                Of("Bank", "art_bank", () => PushAsync<BankPage>().Observe("box", ReportScreenError)),
                Of("File", "art_folder", () => Fill("Import .pk file"), on),
                Of("Showdown", "art_showdown", () => Fill("Paste a Showdown set"), on),
            ], "empty");
        }
        return ([
            Of("Edit", "art_edit", () => EditAsync().Observe("box", ReportScreenError)),
            // One waits to be compared: that comes before everything else.
            CompareFlow.Waiting is null ? Of("Summary", "art_info", () => Act("Summary")) : Of("Compare", "px_range", () => Act(CompareFlow.Choice), _menu is null ? TouchLook.Lit : TouchLook.Cold),
            Of("Move", "px_move", () => Act("Move")),
            Page("Send", "px_send", "send", false, () => OpenOneMenuAsync("send")),
            Of("Select", "select", SelectTouched),
            Page("More", "px_all", "touch", false, () => OpenOneMenuAsync("touch")),
        ], "mon");

        // Lit while its page is open; a touch on it then closes it.
        TouchSlice Page(string word, string icon, string page, bool off, Func<Task> open) => root == page
            ? new(word, icon, CloseMenu, TouchLook.Lit)
            : Of(word, icon, () => open().Observe("box", ReportScreenError), off ? TouchLook.Off : TouchLook.Cold);
    }

    /// <summary>Several from here on, the one on show the first of them.</summary>
    private void SelectTouched()
    {
        var slot = _viewModel.SelectedSlot;
        EnterSelectMode();
        if (slot >= 0) _viewModel.ToggleMark(slot);
    }

    private bool WholeMarked()
    {
        var marks = _viewModel.MarkedPlaces.Where(m => m.Box == _shownBox).Select(m => m.Slot).ToHashSet();
        return marks.Count > 0 && BoxSlots().All(x => x.Species is null || marks.Contains(x.Slot));
    }

    private void MarkWhole()
    {
        if (WholeMarked()) _viewModel.UnmarkQuietly([.. _viewModel.MarkedPlaces.Where(m => m.Box == _shownBox)]);
        else _viewModel.MarkBoxes([_shownBox]);
    }

    // ── The menus on the card ──────────────────────────────────────────────

    private string MenuTitle(DialMenu menu) => _menu?.Path[^1].Page switch
    {
        "send" => "Send", "copy" => "Copy", "export" => "Export", "release" => "Release", "shiny" => "Shiny", "legal" => "Legalize", "add" => "Add", "select" => "Select",
        _ => _menu?.Many == true ? $"{menu.Count} chosen" : _shown is { } mon ? mon.IsEgg ? "Egg" : mon.DisplayName : "",
    };

    private void TakeTouched(int row)
    {
        if (_menu is not { } menu || row >= menu.Sheet.Rows.Count) return;
        menu.Row = row;
        if (menu.Chosen is { Off: true, Why: { Length: > 0 } why }) _viewModel.Status = why;
        TakeRow(menu);
    }

    private static DialSheet Red(DialSheet sheet) => sheet with { Rows = [.. sheet.Rows.Select(r => r with { Bad = true })] };

    /// <summary>What there is to do with the one chosen, beside what the wheel has. It opens at once: whether it evolves is told as soon as it is known.</summary>
    private async Task OpenOneMenuAsync(string page)
    {
        if (!await SettledHereAsync() || _viewModel.Selected is not { IsEmpty: false } || _viewModel.SelectedSlot is not (>= 0 and var slot)) return;
        var box = _viewModel.BoxIndex;
        var visiting = IPlatformApplication.Current?.Services.GetService<PokeparkService>()?.VisitorAt(box, slot) is not null;
        var pages = MonPages(slot, "", null, visiting, null);
        void Lay(EvolutionPlan? plan)
        {
            var place = ComparePlaceOf(box, slot);
            var compare = CompareFlow.Option(place);
            pages["touch"] = new(null, null, Rows(
                Can(SaveAction.EditMon, new("Evolve", "px_evolve", "Evolve…", Why: plan is null ? "" : EvolutionWords.Why(plan.Bar), Off: plan is { Options.Count: 0 })),
                new("Copy", "px_copy", Page: "copy"),
                new(compare.Name, "px_range", CompareFlow.Choice, Why: compare.Why),
                Can(SaveAction.EditMon, new("Make mine", "renameot", "Make mine")),
                new(place is not null && HasLock(place) ? "Unlock" : "Lock", "art_lock", "Lock / Unlock release"),
                new("Export", "art_export", Page: "export"),
                new("Widget", "px_compact", "Set as widget partner"),
                visiting ? new("Call back", "art_park", "Retrieve from Poképark") : null,
                new("Release", "art_release", Page: "release", Bad: true)));
        }
        Lay(null);
        pages["release"] = Red(pages["release"]);
        if (!Guard.Allows(SaveAction.Duplicate)) pages["copy"] = pages["copy"] with { Rows = [.. pages["copy"].Rows.Where(r => r.Choice != "Duplicate")] };
        if (page == "touch") PlanAsync().Observe("box", ReportScreenError);
        var choice = await AskInPanelAsync(pages, page, many: false);
        if (choice is null || (box, slot) != (_viewModel.BoxIndex, _viewModel.SelectedSlot)) return;
        await ShowMonActionsAsync(slot, taken: choice);

        async Task PlanAsync()
        {
            if (_sessionsFor() is not { } session || IPlatformApplication.Current?.Services.GetService<IEvolutionService>() is not { } evolutions || !Guard.Allows(SaveAction.EditMon)) return;
            var hax = HaXMode.IsOn;
            EvolutionPlan plan;
            try { plan = await Task.Run(() => evolutions.Plan(session, box, slot, hax)); }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException) { return; }
            Lay(plan);
            _canvas.InvalidateSurface();
        }
    }

    private async Task OpenMarkedMenuAsync(string page)
    {
        if (!await SettledHereAsync(anywhere: true)) return;
        var count = _viewModel.MarkedCount;
        TakeMarked();
        var pages = ManyPages(count);
        var bulk = BulkOptions().Select(o => o.Label).ToHashSet(StringComparer.Ordinal);
        var on = count > 0;
        DialRow Change(string choice, string name, string icon) => new(name, icon, choice, Off: !on);
        pages["touch"] = new(null, null, Rows(
            new("Compare", "px_range", CompareFlow.Choice, Why: count > CompareTray.Most ? "Six at most" : count < 2 ? "Choose two or more" : "", Off: count < 2 || count > CompareTray.Most),
            new("Copy", "px_copy", Page: "copy", Off: !on || !Guard.Allows(SaveAction.Duplicate)),
            new("Export", "art_export", Page: "export", Off: !on),
            bulk.Contains(BulkShiny) ? new("Shiny", "icon_shiny", Page: "shiny", Off: !on) : null,
            bulk.Contains(BulkHeal) ? Change(BulkHeal, "Heal", "px_heal") : null,
            bulk.Contains(BulkHandler) ? Change(BulkHandler, "Set me as handler", "art_card") : null,
            bulk.Contains(BulkMarks) ? Change(BulkMarks, "Markings", "px_type") : null,
            new("All boxes", "px_selectall", "Select all boxes"),
            new("Invert", "px_invert", "Invert this box"),
            new("Holding items", "art_helditems", "Mark Pokémon holding…"),
            new("Release", "art_release", Page: "release", Bad: true, Off: !on)));
        pages["shiny"] = new("Shiny", null, Rows(
            Change(BulkShiny, "Make shiny", "icon_shiny") with { Why = BulkBoxActions.OwnBatch(_sessionsFor()) || HaXMode.IsOn ? "" : "Shiny-locked ones are skipped" },
            bulk.Contains(BulkUnshiny) ? Change(BulkUnshiny, "Remove shiny", "px_clear") : null));
        if (pages.TryGetValue("release", out var release)) pages["release"] = Red(release);
        var choice = await AskInPanelAsync(pages, page, many: true);
        if (choice is null || !_viewModel.SelectMode) return;
        // The box in sight, wherever the cursor is.
        if (choice == "Invert this box" && OnTeam) PointAt(false, 0);
        await ShowOrganizerMenuAsync(choice);
    }

    // ── The map of the boxes ───────────────────────────────────────────────

    private void OpenMap()
    {
        CloseMenu();
        _map = BoxTotal > 0;
        if (!_map) return;
        MenuSounds.Play(MenuSound.Open);
        if (_board?.Page is { } p) (_mapSheet ??= new(Dispatcher)).Wanted = SaveDial.MapRow(p, _shownBox) - (p.Height - 150) / 2;
        _canvas.InvalidateSurface();
    }

    private void CloseMap()
    {
        _map = false;
        MenuSounds.Play(MenuSound.Close);
        _canvas.InvalidateSurface();
    }

    private (IReadOnlyList<int> Counts, IReadOnlyList<SlotSummary>? Of) _tally = ([], null);

    private const float MapTop = 44;

    private void MapCard(TouchArt a, SaveScene s)
    {
        var p = a.P;
        var all = _viewModel.AllSlots;
        if (!ReferenceEquals(_tally.Of, all) || _tally.Counts.Count != BoxTotal)
        {
            var counts = new int[BoxTotal];
            foreach (var slot in all) if (slot.Species is not null && slot.Box >= 0 && slot.Box < counts.Length) counts[slot.Box]++;
            _tally = (counts, all);
        }
        var session = _sessionsFor();
        var hot = _hand?.Over is { Over: TouchOver.Box } over ? over.Index : -1;
        a.Panel(-4);
        a.NamePlate((s.Held.Count > 0 ? TitleOver(s) : null) ?? $"{BoxTotal} boxes", p.Card + 14, p.Before(20, 20) - p.Card);
        (_mapSheet ??= new(Dispatcher)).Paint(a, "map", "map", (_viewModel.MutationGeneration, _tally.Counts, s.Style, _shownBox, hot, _wallAssets.Values.Count(x => WallNamed(x) is not null)), MapTop, p.Height + 1,
            (b, y, _) => SaveDial.TouchMap(b, _tally.Counts, box => WallOf(session, box), y, MapTop, p.Height, _shownBox, hot, GoToBox), slim: true);
    }

    /// <summary>A touch on the map opens that box beside it; the map stays, to go on from there.</summary>
    private void GoToBox(int box)
    {
        if (box != _shownBox) TurnTouched(box - _shownBox);
    }

    private void RenameShown() => LayShownAsync(session => BoxLayoutEditor.RenameAsync(_hostGrid, session, _viewModel, _shownBox)).Observe("box", ReportScreenError);

    private void DressShown() => LayShownAsync(session => BoxLayoutEditor.PickWallpaperAsync(session, _viewModel, _shownBox,
        (title, options, current) => new WallpaperWindow(this, title, options, current, BoxSlots()).PickedAsync())).Observe("box", ReportScreenError);

    private async Task LayShownAsync(Func<ISaveEngineSession, Task> change)
    {
        if (!await SettledHereAsync(anywhere: true) || _sessionsFor() is not { } session) return;
        await change(session);
        ForgetPictures();
        _canvas.InvalidateSurface();
    }

    // ── The box follows the finger ─────────────────────────────────────────

    private readonly TouchGlide _slide = new();
    // The box that leaves, and on which side of the one that comes it stands.
    private SaveScene? _leaving;
    private int _leavingSide;
    private float? _pull;

    /// <summary>Turns the box as the chevrons, a swipe and what waits over an arrow do: the one that comes pushes the other out.</summary>
    /// <param name="by">How many boxes on, or back.</param>
    /// <param name="from">How far the finger had drawn it already.</param>
    private void TurnTouched(int by, float from = 0)
    {
        if (_viewModel.Save is null || BoxTotal < 2 || by == 0) return;
        CloseMenu();
        var (was, side) = (_scene, Math.Sign(by));
        TurnBox(by);
        _leaving = null;
        if (MotionSetting.Decorative && _board?.Page is { } p && was is not null && was.Box != _shownBox)
        {
            (_leaving, _leavingSide) = (was, -side);
            _slide.Go(from + side * (p.Right - p.Left), 0, 220);
        }
        else _slide.Set(0);
        _canvas.InvalidateSurface();
    }

    private (float Shift, SaveScene? Next, float Aside) Sliding(TouchBoard board, TouchPage p, SaveScene s)
    {
        var wide = p.Right - p.Left;
        if (_pull is { } pulled && pulled != 0)
        {
            var way = pulled < 0 ? 1 : -1;
            var box = (_shownBox + way + BoxTotal) % BoxTotal;
            if (_beside?.Box != box) _beside = Beside(box, null);
            (_leaving, _leavingSide) = (_beside, way);
            return (pulled, _beside, way * wide);
        }
        var at = _slide.Now(board);
        if (MathF.Abs(at) < 0.3f) { (_leaving, _beside) = (null, null); return (0, null, 0); }
        return (at, _leaving is { } other && other.Box != s.Box ? other : null, _leavingSide * wide);
    }

    /// <summary>The box under a finger: across, it goes; while several are chosen, an area is marked.</summary>
    /// <param name="held">The one the finger rested on first, to mark an area from; -1 when it only slid.</param>
    private sealed class BoxGrip(BoxBrowserPage page, int held = -1) : ITouchGrip
    {
        private bool _marks;
        private int _from;

        public bool Down(SKPoint at)
        {
            _marks = false;
            if (held >= 0) Mark(held);
            return false;
        }

        private bool Mark(int slot)
        {
            page.CloseMenu();
            page.PointAt(false, slot);
            page._viewModel.BeginRectangle(slot);
            page._canvas.InvalidateSurface();
            return _marks = true;
        }

        public bool Take(SKPoint from, SKPoint to)
        {
            if (page._hand is not null) return false;
            if (page._viewModel.SelectMode && !page._groupHeld)
            {
                if (page._board?.TagAt(from) is not TouchSpot { Over: TouchOver.Slot } spot || spot.Box != page._shownBox) return false;
                return Mark(spot.Index);
            }
            if (page.BoxTotal < 2 || MathF.Abs(to.X - from.X) <= MathF.Abs(to.Y - from.Y)) return false;
            page.CloseMenu();
            (_from, page._start) = (page._shownBox, from.X);
            return true;
        }

        public void Move(SKPoint to)
        {
            if (_marks)
            {
                if (page._board?.TagAt(to) is not TouchSpot { Over: TouchOver.Slot } spot || page._viewModel.PendingRectangle is not { } area || area.To == spot.Index) return;
                page._viewModel.ExtendRectangle(spot.Index);
                page._canvas.InvalidateSurface();
                return;
            }
            page._pull = page._shownBox == _from ? to.X - page._start : null;
            page._frame.Request();
        }

        public void Let(SKPoint at, SKPoint speed, bool cut)
        {
            if (_marks)
            {
                _marks = false;
                if (cut) page._viewModel.DropRectangle(); else page._viewModel.CommitRectangle();
                page._canvas.InvalidateSurface();
                return;
            }
            if (page._pull is not { } pulled) return;
            page._pull = null;
            var way = pulled < 0 ? 1 : -1;
            var wide = page._board?.Page is { } p ? p.Right - p.Left : 1;
            // Thrown that way, or laid down past the middle and not thrown back.
            var on = -speed.X * way > 0.25f || MathF.Abs(pulled) > wide / 2 && -speed.X * way > -0.1f;
            if (!cut && on && page._shownBox == _from) page.TurnTouched(way, pulled);
            else if (MotionSetting.Decorative) page._slide.Go(pulled, 0, 180);
            else page._slide.Set(0);
            page._canvas.InvalidateSurface();
        }
    }

    private float _start;
}
