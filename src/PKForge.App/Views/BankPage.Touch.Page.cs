using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

// The Bank for two thumbs. The left one says where (its halls, its tools, the way back), the right one what to do
// with who is chosen; between them the open box, which follows the finger, and the Pokémon's file, which gives its
// place to the map of the boxes, to those chosen, to a menu. The pad's buttons go on doing what they do.
public sealed partial class BankPage : ISystemBackHandler
{
    private TouchBoard? _board;
    private RowSheet? _mapRows, _menuRows, _spriteRows;
    private BoxPull? _boxPull;
    private readonly TouchGlide _glide = new();
    /// <summary>How far the finger has pulled the box; and which box is beside it, on which side.</summary>
    private float? _pull;
    private ChipBeside? _leaving;
    private int _leavingSide;
    /// <summary>The boxes at a glance take the place of the file; then they are put in another order.</summary>
    private bool _map, _reorder, _swapping;
    private BoxHold? _boxHeld;
    /// <summary>The last press was a pad's: its cursor shows.</summary>
    private bool _padded;
    /// <summary>The Sprites tab opens again as soon as the next one's file is read.</summary>
    private bool _spritesNext;
    // Commands under way, and one about to begin once a menu is gone.
    private int _doing;
    private bool _next;
    private SKPoint _touchedAt;

    private RowSheet MapSheet => _mapRows ??= new(Dispatcher);
    private RowSheet MenuSheet => _menuRows ??= new(Dispatcher);
    private RowSheet SpriteSheet => _spriteRows ??= new(Dispatcher);

    private TouchBoard Board => _board ??= new TouchBoard(_canvas, _frame.Request)
    {
        // A command runs, or a window is over the page: what is touched meanwhile does nothing.
        Busy = () => _next || _doing > 0 && _menu is null || IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.IsTop(this) == false,
        Swiped = SwipedAside,
    };

    /// <summary>Several are being chosen.</summary>
    private bool Many => _selecting || _marked.Count > 0;

    /// <summary>One waits to be compared: its half of the poster stands where the file and the column are, a touch on another one is its other half.</summary>
    private bool Choosing => CompareFlow.Waiting is not null && _hand.Count == 0 && !Many && !_map && _menu is null;

    private void TouchBank(SKTouchEventArgs args)
    {
        if (args.ActionType == SKTouchAction.Pressed)
        {
            _padded = false;
            if (_board?.Page is { } page) _touchedAt = page.Chip.ToArt(args.Location);
            // The boxes beside this one are read now, or they would come in without their wallpapers.
            foreach (var way in (int[])[-1, 1])
                if (Neighbour(way) is { } box) BankBoxArt.Art(box, _frame.Request);
        }
        Board.Touch(args);
        if (args.ActionType is SKTouchAction.Released or SKTouchAction.Cancelled) _canvas.InvalidateSurface();
    }

    /// <summary>The page is left, or takes the other style: nothing of a touch goes on.</summary>
    private void DropTouch()
    {
        _board?.Drop();
        _mapRows?.Stop();
        _menuRows?.Stop();
        _spriteRows?.Stop();
        (_pull, _leaving, _spritesNext) = (null, null, false);
        _glide.Set(0);
    }

    private void OnStyleChanged()
    {
        StandStill();
        DropTouch();
        CloseMap();
        CloseMenu();
        if (!TouchMode.On)
        {
            _toast.Margin = new Thickness(6, 0, 16, 4);
            _board?.Free();
            _chip.FreeTouch();
        }
        // Taken with the other one's rules: it goes back.
        _hand.Clear();
        ForgetHand();
        _dexLines = null;
        ForgetPanelSummary();
        RequestPanelSummary();
        StartMotion();
        RepaintGrid();
    }

    /// <summary>Notices stand at the foot of the box, off the column's plates.</summary>
    private void PlaceNotices(BankLean l)
    {
        var left = Math.Round((l.L(l.Height) + 6) / l.Width * _canvas.Width);
        if (left <= 0 || Math.Abs(_toast.Margin.Left - left) < 1) return;
        Dispatcher.Dispatch(() => _toast.Margin = new Thickness(left, 0, 16, 10));
    }

    // ── The page ───────────────────────────────────────────────────────────

    private void PaintTouch(SKPaintSurfaceEventArgs args)
    {
        var board = Board;
        _chip.TouchArrived(board);
        var wait = Follow(board);
        board.Paint(args.Surface.Canvas, args.Info, a =>
        {
            var l = _chip.LeanOf(a.P);
            var s = _scene ??= Scene(a.P.Chip, l.DexWidth);
            // One in hand trades with one other, whom the file tells of; a group shows who makes room, while it is over a place.
            if (_hand.Count > 0 && (!_manyHeld || _grasp is { Over: not { Over: TouchOver.Slot } } or { Looked: false })) s = s with { Trades = [], TradesTo = [], Landing = [], Trading = [] };
            PlaceNotices(l);
            a.Ground();
            var over = _grasp?.Over;
            var box = new ChipBeside(s.Box, s.Slots, _hand.Count > 0 ? [] : s.Marked, s.Lifted);
            var many = Many && _hand.Count == 0;
            var (shift, beside, aside) = Sliding(a.Board, l);
            _chip.TouchBox(a, args.Info, l, box, shift, beside, aside, many ? s.Marked : null);
            a.Grip(l.Bed(), _boxPull ??= new(this));
            BankChip.TouchHeader(a, l, s, _map, Neighbour(-1) is not null, Neighbour(1) is not null, over?.Over, wait, way => TurnTouched(way), _map ? CloseMap : OpenMap);
            var aimed = _grasp is not null ? over is { Over: TouchOver.Slot } slot ? slot.Index : -1
                : _hand.Count > 0 || _padded && _zone == BankZone.Box ? s.Cursor : -1;
            _chip.TouchSlots(a, l, s, box, aimed, _hand.Count > 0 || many || _map ? -1 : s.Cursor, shift != 0, TapSlot,
                i => s.Slots[i] is null || _hand.Count > 0 ? null : _ => s.Box != _boxIndex ? null : Many && !_marked.Contains((_boxIndex, i)) ? new BoxPull(this, i) : PickUp(i));
            PaintCard(a, l, s);
            BankChip.TouchHalls(a, l, 0, s.Total, s.Items, _hand.Count > 0 || Choosing ? null : i => Next(() => OpenSection(i)), _padded && _zone == BankZone.Sections ? _zoneAt : -1);
            BankChip.TouchTools(a, l, ToolsNow(over?.Over), _padded && _zone == BankZone.Tools ? _zoneAt : -1);
            a.Back(() => LeaveStep());
            if (!Choosing) BankChip.TouchColumn(a, l, ColumnNow(s));
            if (s.Hand.Count > 0 && (_grasp is null || a.Board.Finger is not null)) _chip.TouchHeld(a, l, s, a.Board.Finger ?? l.Slot(s.Cursor) + new SKPoint(6, -9), _map ? BankChip.MapTop : -99);
            if (_boxHeld is { } held && a.Board.Finger is { } at) _chip.TouchBoxHeld(a, l, held.Box, at);
        });
    }

    private void PaintCard(TouchArt a, BankLean l, BankScene s)
    {
        if (Choosing && _chip.TouchLeaf(a, l)) return;
        if (_menu is { } menu) { BankChip.TouchMenu(a, l, menu, menu.Title ?? "", _padded, TakeTouched, MenuSheet); return; }
        if (_map) { MapCard(a, l, s); return; }
        if (_hand.Count > 0) { HeldCard(a, l, s); return; }
        if (Many)
        {
            var who = _markedWho ??= [.. Selection().Take(40).Select(e => Slot(e, e.Slot))];
            _chip.TouchMany(a, l, _marked.Count == 0 ? [] : who, _marked.Count, $"{_marked.Count} chosen", (s.Slots.Any(x => x is not null) ? MarkWhole : null, s.Total > 0 ? MarkWholeBank : null, s.Slots.Any(x => x is not null) ? InvertThisBox : null, LeaveAll), BoxAllMarked);
            return;
        }
        if (s.Shown is not { } shown) { BankChip.TouchEmpty(a, l, s); return; }
        var picks = _picking && s.Picker is not null;
        _chip.TouchFile(a, l, s, null, Cry(), new(
            Cry: PlayPanelCry,
            Check: shown.Summary is { IsEgg: false, Legal: not null } ? () => Do(() => OpenSummaryAsync(SummaryPage.Legality)) : null,
            Tab: TabTouched,
            Shiny: picks ? () => SetPickShiny(!_pickShiny) : null,
            Female: picks ? () => SetPickFemale(!_pickFemale) : null,
            Wear: picks ? i => { _pickCursor = i; SetPicked(); } : null), SpriteSheet, _padded);
    }

    // Those chosen, for the card; forgotten when anything changes.
    private IReadOnlyList<SlotSummary>? _markedWho;

    // ── The box follows the finger ─────────────────────────────────────────

    private (float Shift, ChipBeside? Next, float Aside) Sliding(TouchBoard board, BankLean l)
    {
        if (_pull is { } pulled && pulled != 0)
        {
            var way = pulled < 0 ? 1 : -1;
            // With nothing beside it, a pull moves it a little only.
            if (Neighbour(way) is not { } box) return (pulled / 4, null, 0);
            if (!_beside.TryGetValue(box, out var there)) _beside[box] = there = Beside(box);
            (_leaving, _leavingSide) = (there, way);
            return (pulled, there, way * l.Box);
        }
        var at = _glide.Now(board);
        if (MathF.Abs(at) < 0.3f) { _leaving = null; return (0, null, 0); }
        return (at, _leaving is { } other && other.Box != _boxIndex ? other : null, _leavingSide * l.Box);
    }

    /// <summary>The next box takes this one's place, from where the finger left them. What is in hand stays in hand.</summary>
    private void TurnTouched(int way, float from = 0)
    {
        if (Neighbour(way) is null || _board?.Page is not { } page) return;
        CloseMenu();
        var left = Beside(_boxIndex);
        _sweep = null;
        _zone = BankZone.Box;
        KeepSprites();
        ChangeBox(way);
        if (_picking) _spritesNext = false;
        (_leaving, _leavingSide) = (left, -way);
        if (MotionSetting.Decorative) _glide.Go(from + way * _chip.LeanOf(page).Box, 0, 220);
        else _glide.Set(0);
        _frame.Request();
    }

    /// <summary>The box under a finger: across, it goes; while several are chosen, an area is marked.</summary>
    /// <param name="held">The one the finger rested on first, to mark an area from; -1 when it only slid.</param>
    private sealed class BoxPull(BankPage page, int held = -1) : ITouchGrip
    {
        private bool _marks;
        private int _from;
        private float _start;

        public bool Down(SKPoint at)
        {
            _marks = false;
            if (held >= 0) Mark(held);
            return false;
        }

        private bool Mark(int slot)
        {
            page.CloseMenu();
            page.CloseMap();
            (page._selecting, page._selectedSlot) = (true, slot);
            page._sweep = (slot, !page._marked.Contains((page._boxIndex, slot)), [.. page._marked]);
            page.Sweep();
            return _marks = true;
        }

        public bool Take(SKPoint from, SKPoint to)
        {
            if (page._hand.Count > 0) return false;
            if (page.Many)
            {
                if (page._board?.TagAt(from) is not TouchSpot { Over: TouchOver.Slot } spot || spot.Box != page._boxIndex) return false;
                return Mark(spot.Index);
            }
            if (MathF.Abs(to.X - from.X) <= MathF.Abs(to.Y - from.Y)) return false;
            page.CloseMenu();
            (_from, _start) = (page._boxIndex, from.X);
            return true;
        }

        public void Move(SKPoint to)
        {
            if (_marks)
            {
                if (page._board?.TagAt(to) is not TouchSpot { Over: TouchOver.Slot } spot || spot.Box != page._boxIndex || spot.Index == page._selectedSlot) return;
                page._selectedSlot = spot.Index;
                page.Sweep();
                return;
            }
            page._pull = page._boxIndex == _from ? to.X - _start : null;
            page._frame.Request();
        }

        public void Let(SKPoint at, SKPoint speed, bool cut)
        {
            if (_marks)
            {
                _marks = false;
                if (cut && page._sweep is { } sweep)
                {
                    page._marked.Clear();
                    page._marked.UnionWith(sweep.Before);
                }
                page._sweep = null;
                page.RepaintGrid();
                return;
            }
            if (page._pull is not { } pulled) return;
            page._pull = null;
            var way = pulled < 0 ? 1 : -1;
            var wide = page._board?.Page is { } p ? page._chip.LeanOf(p).Box : 1;
            var next = page.Neighbour(way) is not null;
            // Thrown that way, or laid down past the middle and not thrown back.
            var on = next && (-speed.X * way > 0.25f || MathF.Abs(pulled) > wide / 2 && -speed.X * way > -0.1f);
            if (!cut && on && page._boxIndex == _from) page.TurnTouched(way, pulled);
            else if (MotionSetting.Decorative) page._glide.Go(next ? pulled : pulled / 4, 0, 180);
            else page._glide.Set(0);
            page._frame.Request();
        }
    }

    // ── A touch on a place ─────────────────────────────────────────────────

    /// <summary>One tap shows who is there. While several are chosen it chooses or leaves one; while something is in hand it goes there.</summary>
    private void TapSlot(int slot)
    {
        if (_scene is { } painted && painted.Box != _boxIndex) return;
        CloseMenu();
        _zone = BankZone.Box;
        if (_hand.Count > 0) { PlaceTapped(slot); return; }
        CloseMap();
        var other = Choosing;
        KeepSprites();
        _selectedSlot = slot;
        UpdatePreview();
        if (_picking || EntryAt(slot) is null) _spritesNext = false;
        UpdateStatus();
        RepaintGrid();
        if (EntryAt(slot) is not { } entry) return;
        if (other) { Do(() => CompareEntryAsync(entry)); return; }
        if (!Many) return;
        _selecting = true;
        ToggleCursorMark();
    }

    /// <summary>The Sprites tab stays for the next one: its sprites come with its file.</summary>
    private void KeepSprites() => _spritesNext |= _picking && _hand.Count == 0;

    private void TabTouched(int tab)
    {
        _spritesNext = tab == BankMonCard.SpritesTab && _panelSummary is null;
        if (_spritesNext) RepaintGrid(); else ShowCardTab(tab);
    }

    private void SwipedAside(int way)
    {
        if (_board?.Page is not { } p || _menu is not null || _map || _hand.Count > 0 || Many || Choosing || EntryAt(_selectedSlot) is null) return;
        var l = _chip.LeanOf(p);
        // Over the file: its next page.
        if (_touchedAt.X > l.E(_touchedAt.Y) && _touchedAt.X < l.Width - 80)
            TabTouched(((_picking || _spritesNext ? BankMonCard.SpritesTab : _cardTab) + (way > 0 ? 1 : 3)) % 4);
    }

    /// <summary>One step back: a menu, the map, what is in hand, those chosen, a comparison that waits, and then the page.</summary>
    private bool LeaveStep()
    {
        if (_next || _doing > 0 && _menu is null) return true;
        if (_menu is not null) CloseMenu();
        else if (_reorder) _reorder = false;
        else if (_map) CloseMap();
        else if (_hand.Count > 0) PutBack();
        else if (Many) Done();
        else if (CompareFlow.Cancel() is { } cancelled) _boxViewModel.Status = cancelled;
        else _ = Navigation.PopAsync();
        RepaintGrid();
        return true;
    }

    /// <summary>The phone's own Back is the plate in the corner; with a pad it is B, as ever.</summary>
    public bool OnSystemBack() => TouchMode.On ? LeaveStep() : OnPadButton(PadButton.B);

    /// <summary>What only this style of page has, for a pad beside it. False: the button does what it always does.</summary>
    private bool OnTouchButton(PadButton button)
    {
        if (!TouchMode.On) return false;
        _padded = true;
        // A finger holds something: the pad waits, and B gives it back.
        if (_grasp is not null || _boxHeld is not null) { if (button == PadButton.B) _board?.Drop(); return true; }
        // What a finger is about to touch may be elsewhere once the button did its part.
        _board?.Drop();
        if (_next || _doing > 0 && _menu is null) return true;
        if (_menu is null && _hand.Count > 0 && (button is PadButton.A or PadButton.B))
        {
            if (button == PadButton.B) PutBack(); else PlaceAt(_selectedSlot);
            return true;
        }
        if (button == PadButton.A && _menu is null && !_map && !_selecting && !_picking && _zone == BankZone.Box && (_marked.Count > 0 || EntryAt(_selectedSlot) is not null))
        {
            if (_marked.Count > 0 || !RefuseLocked(_boxIndex)) Lift(_selectedSlot);
            return true;
        }
        if (!_map || _menu is not null) return false;
        switch (button)
        {
            case PadButton.Left or PadButton.L: Walk(-1); return true;
            case PadButton.Right or PadButton.R: Walk(1); return true;
            case PadButton.Up: Walk(-4); return true;
            case PadButton.Down: Walk(4); return true;
            case PadButton.A or PadButton.B or PadButton.Select: CloseMap(); RepaintGrid(); return true;
            default: CloseMap(); return false;
        }
    }

    // ── What is done, one thing at a time ──────────────────────────────────

    private void Do(Func<Task> act)
    {
        RunAsync().Observe("bank", ReportError);

        async Task RunAsync()
        {
            _doing++;
            try { await act(); }
            finally
            {
                _doing--;
                RepaintGrid();
            }
        }
    }

    private void CloseMenu() => _menu?.Close();

    /// <summary>Goes on to something else once an open menu is gone.</summary>
    private void Next(Action act)
    {
        if (_menu is null) { act(); return; }
        CloseMenu();
        _next = true;
        Dispatcher.Dispatch(() =>
        {
            _next = false;
            act();
        });
    }

    private void Act(string choice) => Do(() => OpenCursorMenuAsync(choice));
    private void ActOnMarked(string choice) => Do(() => ShowBankActionsAsync(taken: choice));

    /// <summary>Several from here on, the one on show the first of them.</summary>
    private void SelectTouched()
    {
        StopPicking();
        _selecting = true;
        if (EntryAt(_selectedSlot) is not null) ToggleCursorMark();
        RepaintGrid();
    }

    private void Done()
    {
        _selecting = false;
        ClearMarks();
        UpdatePreview();
    }

    private void LeaveAll()
    {
        _selecting = true;
        ClearMarks();
    }

    private void MarkWhole()
    {
        _selecting = true;
        if (!BoxAllMarked) { MarkThisBox(); return; }
        foreach (var entry in _boxEntries.Values) _marked.Remove((entry.Box, entry.Slot));
        RepaintGrid();
    }

    // ── The tools and the column ───────────────────────────────────────────

    private IReadOnlyList<TouchSlice> ToolsNow(TouchOver? over)
    {
        var boxes = new TouchSlice("Boxes", "boxes", _map ? CloseMap : () => Next(OpenMap)) { Hot = _map || over == TouchOver.Name, Tag = new TouchSpot(TouchOver.Name) };
        if (_hand.Count > 0) return [boxes];
        var search = new TouchSlice("Search", "art_search", () => Next(() => Do(OpenSearchAsync)));
        if (Many) return [boxes, search];
        var rest = Choosing ? TouchLook.Off : TouchLook.Cold;
        return [boxes, search, Tool("Import", "px_import", 2, () => ImportAsync()), Tool("Export", "art_export", 3, ExportArchiveAsync)];

        // Lit while its menu is open; a touch on it then closes it.
        TouchSlice Tool(string word, string icon, int tool, Func<Task> open) => _menu is not null && _menuTool == tool
            ? new(word, icon, CloseMenu, TouchLook.Lit) : new(word, icon, () => Next(() => { _menuPage = ""; Do(open); }), rest);
    }

    private IReadOnlyList<TouchSlice> ColumnNow(BankScene s)
    {
        TouchSlice Of(string word, string icon, Action act, TouchLook look = TouchLook.Cold) => new(word, icon, () => Next(act), look);
        TouchLook If(bool can) => can ? TouchLook.Cold : TouchLook.Off;
        // Lit while its menu is open; a touch on it then closes it.
        TouchSlice Page(string word, string icon, string page, Func<string, Task> open, bool can = true) => _menu is not null && _menuPage == page
            ? new(word, icon, CloseMenu, TouchLook.Lit) : Of(word, icon, () => { _menuPage = page; Do(() => open(page)); }, If(can));

        if (_hand.Count > 0) return Holding();
        if (_map && _reorder)
        {
            var (before, after) = (Along(-1), Along(1));
            return
            [
                Of("Earlier", "px_back", () => MoveBox(_boxIndex, before, false), If(before != _boxIndex)),
                Of("Later", "px_next", () => MoveBox(_boxIndex, after, false), If(after != _boxIndex)),
                Of("New before", "px_create", () => AddBox(_boxIndex, InGroup(_boxIndex))),
                Of("New after", "px_create", () => AddBox(_boxIndex + 1, InGroup(_boxIndex))),
                Page("Group", "art_folder", "group", _ => OpenGroupMenuAsync()),
                Of("Done", "art_legal", () => { _reorder = false; RepaintGrid(); }),
            ];
        }
        if (_map)
        {
            var box = _boxIndex;
            return
            [
                Of("Delete", "px_delete", () => Do(() => DeleteBoxAsync(box)), _bank.BoxCount > 1 && !s.Locked ? TouchLook.Red : TouchLook.Off),
                Of("Rename", "px_rename", () => Do(() => RenameBoxAsync(box))),
                Of("Wallpaper", "px_palette", () => Do(() => PickWallpaperAsync(box))),
                Of(s.Locked ? "Unlock" : "Lock", "art_lock", () => ToggleBoxLock(box)),
                Of("As .pk files", "art_export", () => ActOnMarked("Save box"), If(_boxEntries.Count > 0)),
                // Their places would change under the marks.
                Of("Reorder", "px_move", () => { _reorder = true; RepaintGrid(); }),
            ];
        }
        if (Many)
        {
            var some = _marked.Count > 0;
            return
            [
                Of("Copy", "px_copy", () => ActOnMarked("Duplicate"), If(some && Allowed(SaveAction.Duplicate))),
                Page("Export", "art_export", "export many", _ => ExportArchiveAsync(), some),
                Of("Move", "px_move", () => Lift(_selectedSlot), If(some)),
                Of("Send", "px_send", () => ActOnMarked("Send to a game…"), If(some)),
                Of("Done", "art_legal", Done),
                Page("More", "px_all", "more many", _ => OpenManyAsync(), some),
            ];
        }
        if (EntryAt(_selectedSlot) is not { } entry)
        {
            var makes = Allowed(SaveAction.CreateMon);
            return
            [
                Of("Create", "px_create", () => Do(() => AddAsync("Create a Pokémon")), If(makes)),
                Of("Showdown", "art_showdown", () => Do(() => AddAsync("Paste a Showdown set")), If(makes)),
                Of(".pk file", "px_file", () => Do(() => AddAsync("Import .pk file")), If(makes)),
                Of("QR code", "px_qr", () => Do(() => AddAsync("Scan a .pk QR")), If(makes)),
                Of("PKSM", "art_bank", () => Do(ImportPksmAsync)),
                Of(".pk folder", "art_folder", () => Do(ImportFolderAsync), If(makes)),
            ];
        }
        return
        [
            Of("Edit", "art_edit", () => Act("Edit"), If(Allowed(SaveAction.EditMon))),
            Of("Summary", "art_info", () => Act("Summary")),
            Of("Move", "px_move", () => { if (!RefuseLocked(entry.Box)) Lift(entry.Slot); }),
            Page("Send", "px_send", "send", OpenOneAsync),
            Of("Select", "select", SelectTouched),
            Page("More", "px_all", "more", OpenOneAsync),
        ];
    }

    // ── The menus on the card ──────────────────────────────────────────────

    /// <summary>Which plate of the column opened the menu.</summary>
    private string _menuPage = "";

    private void TakeTouched(int column, int row)
    {
        if (_menu is not { } menu) return;
        menu.Point(column, row);
        menu.Close(menu.Current);
    }

    private async Task<string?> PickAsync(string title, params ChipColumn[] columns)
    {
        columns = [.. columns.Where(c => c.Items.Count > 0)];
        if (columns.Length == 0) return null;
        return (await MenuAsync(new ChipMenu(columns) { Title = title }))?.Id;
    }

    /// <summary>What there is to do with the one on show, beside what the column has: a page of it, then the choice itself.</summary>
    private async Task OpenOneAsync(string page)
    {
        RefreshBoxEntries(); // never decide the menu from a stale slot map
        if (EntryAt(_selectedSlot) is not { } entry) return;
        var (edits, copies, held) = (Allowed(SaveAction.EditMon), Allowed(SaveAction.Duplicate), IsLocked(entry.Box));
        var items = new List<ChipItem>();
        void Add(bool can, string id, string label, string? note = null) { if (can) items.Add(new(id, label, Note: note)); }
        switch (page)
        {
            case "send":
                Add(!held, "Send to game…", "To a game");
                Add(copies, "Copy to game…", "Copy to game");
                Add(true, "Send to Poképark", "To Poképark");
                break;
            case "copy":
                Add(copies, "Duplicate", "Copy");
                Add(copies, "Copy to game…", "To a game");
                break;
            case "export":
                Add(true, "Export .pk file", "Export .pk");
                Add(true, "Save .pk file to a folder", "To folder");
                break;
            default:
                var place = ReadablePlaceOf(entry);
                Add(edits, "Evolve…", "Evolve");
                Add(copies, "Duplicate", "Copy");
                Add(place is not null, CompareFlow.Choice, CompareFlow.Option(place).Name);
                Add(true, "Export .pk file", "Export .pk");
                Add(true, "Save .pk file to a folder", "To folder");
                Add(true, "Set as widget partner", "Widget");
                Add(!held, "Release from bank", "Release");
                Add(!held, "Release to the Wilds", "To Wilds");
                break;
        }
        var title = page switch { "send" => "Send", "copy" => "Copy", "export" => "Export", _ => NameOf(entry) };
        var choice = await PickAsync(title, new ChipColumn("", items));
        // The one it was asked for, or nothing.
        if (choice is null || EntryAt(_selectedSlot)?.Id != entry.Id) return;
        await OpenCursorMenuAsync(choice);
    }

    /// <summary>The same for those chosen.</summary>
    private async Task OpenManyAsync()
    {
        RefreshBoxEntries();
        if (_marked.Count == 0) return;
        var items = new List<ChipItem>();
        if (_marked.Count is > 1 and <= CompareTray.Most) items.Add(new(CompareFlow.Choice, "Compare"));
        items.Add(new("Send to Poképark", "To Poképark"));
        items.Add(new("Move to a position…", "To a place"));
        items.Add(new("Move to another box…", "To a box"));
        if (_marked.Count > 1) items.Add(new("Sort the marked into boxes…", "Sort them"));
        if (_anchor is not null && _anchor != (_boxIndex, _selectedSlot)) items.Add(new("Mark range to here", "Up to here"));
        items.Add(new("Mark by filter…", "By filter"));
        items.Add(new("Release from bank…", "Release"));
        if (await PickAsync($"{_marked.Count} chosen", new ChipColumn("", items)) is { } choice) await ShowBankActionsAsync(taken: choice);
    }

    // ── The map of the boxes ───────────────────────────────────────────────

    private void OpenMap()
    {
        CloseMenu();
        (_map, _reorder) = (true, false);
        MapSheet.Wanted = float.NegativeInfinity; // the open box in sight
        RepaintGrid();
    }

    private void CloseMap()
    {
        if (!_map) return;
        (_map, _reorder, _boxHeld) = (false, false, null);
        _mapRows?.Stop();
        _frame.Request();
    }

    /// <summary>The boxes the map shows, by group; only the group's while one stays in it.</summary>
    private IReadOnlyList<BankBoxSection> Runs() =>
        ScopeMembers() is { } members ? [new(_groupScope, members)] : BankBoxGroups.Sections(_bank.BoxGroups, _bank.BoxCount);

    private string? InGroup(int box) => BankBoxGroups.GroupOf(_bank.BoxGroups, box);

    /// <summary>The box so many places further on the map, or the last one that way.</summary>
    private int Along(int by)
    {
        var order = Runs().SelectMany(r => r.Boxes).ToList();
        var at = order.IndexOf(_boxIndex);
        return at < 0 || order.Count == 0 ? _boxIndex : order[Math.Clamp(at + by, 0, order.Count - 1)];
    }

    /// <summary>A direction only looks at another box, whatever is held: it never puts anything down there.</summary>
    private void Walk(int by)
    {
        if (Along(by) is var box && box != _boxIndex) ChangeTo(box);
    }

    private void OpenTile(int box)
    {
        if (_hand.Count > 0) { PlaceIn(box); return; }
        if (box == _boxIndex) return;
        ChangeTo(box);
    }

    private void MapCard(TouchArt a, BankLean l, BankScene s)
    {
        var carries = _hand.Count > 0;
        var whole = carries || _reorder;
        var hot = _grasp?.Over is { Over: TouchOver.Box } over ? over.Index : _boxHeld?.Over ?? -1;
        var title = carries ? TitleOver(s) is var said && said.Small.Length > 0 ? $"{said.Small} {said.Big}" : said.Big
            : _boxHeld is { } held ? hot < 0 || hot == held.Box ? "Put back" : _swapping ? $"Swap {held.Box + 1:00} and {hot + 1:00}" : $"To place {hot + 1:00}"
            : _reorder ? "Reorder" : _groupScope ?? $"{_bank.BoxCount} box{(_bank.BoxCount == 1 ? "" : "es")}";
        // Beside its name: out of the group's boxes, or whether a box dropped on another one trades places with it.
        TouchSlice? side = carries || _boxHeld is not null ? null
            : _reorder ? new("Swap", null, () => { _swapping = !_swapping; RepaintGrid(); }, _swapping ? TouchLook.Lit : TouchLook.Cold)
            : _groupScope is not null ? new("All boxes", null, () => { _groupScope = null; UpdatePageLabel(); }) : null;
        _chip.TouchMap(a, l, new BankMap(Runs(), s.Boxes, _bank.LockedBoxes, _boxIndex, hot, _boxHeld?.Box ?? -1, !whole), title, whole, OpenTile,
            whole ? null : () => AddBox(_bank.BoxCount, _groupScope), _reorder ? box => _ => HoldBox(box) : null, MapSheet, side);
        if (whole) return;
        TouchSlice Of(string word, string? icon, Action act, bool can = true) => new(word, icon, act, can ? TouchLook.Cold : TouchLook.Off);
        var some = _boxEntries.Count > 0;
        BankChip.TouchSorts(a, l,
        [
            Of("Whole box", "select", () => { CloseMap(); _selecting = true; MarkThisBox(); }, some),
            Of("All boxes", "px_selectall", () => { CloseMap(); _selecting = true; MarkWholeBank(); }, _bank.Count > 0),
            Of("By filter", "px_filter", () => { CloseMap(); Do(OpenSearchAsync); }, _bank.Count > 0),
            Of("Invert", "px_invert", () => { CloseMap(); _selecting = true; InvertThisBox(); }, some),
        ],
        [
            Of("This box", null, () => ActOnMarked("Sort box"), _boxEntries.Count > 1),
            Of("All boxes", null, () => ActOnMarked("Sort the whole bank…"), _bank.Count > 1),
            Of("Close gaps", null, () => ActOnMarked("Close the gaps in the bank"), _bank.Count > 0),
        ]);
    }

    /// <summary>A finger with a box of the map in it.</summary>
    private sealed class BoxHold(BankPage page, int box) : ITouchGrip
    {
        public int Box => box;
        /// <summary>The one it is over, or -1.</summary>
        public int Over { get; set; } = -1;

        public bool Down(SKPoint at) { page._frame.Request(); return false; }
        public bool Take(SKPoint from, SKPoint to) => true;
        public void Move(SKPoint to) => page._frame.Request();

        public void Let(SKPoint at, SKPoint speed, bool cut)
        {
            if (!ReferenceEquals(page._boxHeld, this)) return;
            var to = page._board?.TagAt(at) is TouchSpot { Over: TouchOver.Box } spot ? spot.Index : box;
            page._boxHeld = null;
            if (!cut && to != box) page.MoveBox(box, to, page._swapping);
            page.RepaintGrid();
        }
    }

    private BoxHold? HoldBox(int box) => _reorder && _boxHeld is null && _hand.Count == 0 ? _boxHeld = new(this, box) : null;

    /// <summary>Takes a box to another one's place, and into its group; the others make room, or the two trade.</summary>
    private void MoveBox(int box, int to, bool swap)
    {
        if (box == to) return;
        var count = _bank.BoxCount;
        var (mine, other) = (InGroup(box), InGroup(to));
        var remap = swap ? BankBoxRemap.Swap(count, box, to) : BankBoxRemap.Move(count, box, to);
        if (!ApplyBoxRemap(remap)) return;
        if (mine == other || remap.Map(box) is not { } landed || remap.Map(to) is not { } left) return;
        ChangeGroups(groups =>
        {
            groups = BankBoxGroups.Assign(groups, landed, other);
            return swap ? BankBoxGroups.Assign(groups, left, mine) : groups;
        }, null);
    }

    private void AddBox(int at, string? group)
    {
        if (!ApplyBoxRemap(BankBoxRemap.Insert(_bank.BoxCount, at))) return;
        if (group is not null) ChangeGroups(groups => BankBoxGroups.Assign(groups, at, group), null);
        _selectedSlot = 0;
        ChangeTo(at);
        MapSheet.Wanted = float.NegativeInfinity;
    }

    /// <summary>The open box's group: into one, out of it; and the groups themselves.</summary>
    private async Task OpenGroupMenuAsync()
    {
        var (box, mine) = (_boxIndex, InGroup(_boxIndex));
        var names = _bank.BoxGroups.Select(g => g.Name).ToList();
        var put = names.Where(n => n != mine).Select(n => new ChipItem($"group:in:{n}", n)).ToList();
        put.Add(new("group:new", "New group"));
        if (mine is not null) put.Add(new("group:out", "Take it out"));
        var see = new List<ChipItem>();
        if (mine is not null && _groupScope is null) see.Add(new("group:only", "Only its boxes"));
        if (_groupScope is not null) see.Add(new("group:all", "All boxes"));
        if (mine is not null)
        {
            see.Add(new("group:rename", "Rename"));
            see.Add(new("group:delete", "Delete group"));
        }
        var choice = await PickAsync($"Box {box + 1:00}", new ChipColumn("Put it in", put), new ChipColumn(mine ?? "Groups", see));
        // The box it was asked for.
        if (choice is null || box != _boxIndex) return;
        switch (choice)
        {
            case "group:new":
                if (await AskNameAsync("New group", "") is { } name) ChangeGroups(groups => BankBoxGroups.Create(groups, name, box), null);
                return;
            case "group:out":
                ChangeGroups(groups => BankBoxGroups.Assign(groups, box, null), null);
                return;
            case "group:only":
                _groupScope = mine;
                UpdatePageLabel();
                return;
            case "group:all":
                _groupScope = null;
                UpdatePageLabel();
                return;
            case "group:rename" when mine is not null:
                if (await AskNameAsync("Rename group", mine) is not { } called || called == mine) return;
                var scoped = _groupScope == mine;
                if (ChangeGroups(groups => BankBoxGroups.Rename(groups, mine, called), null) && scoped) { _groupScope = called; UpdatePageLabel(); }
                return;
            case "group:delete" when mine is not null:
                if (await PadMenu.ConfirmAsync(_hostGrid, $"Delete the group {mine}?", "The boxes and their Pokémon stay.", "Delete group"))
                    ChangeGroups(groups => BankBoxGroups.Delete(groups, mine), null);
                return;
            default:
                ChangeGroups(groups => BankBoxGroups.Assign(groups, box, choice["group:in:".Length..]), null);
                return;
        }
    }

    private async Task<string?> AskNameAsync(string title, string current)
    {
        var name = await TextPopup.ShowLineAsync(_hostGrid, title, "Like Shiny or Living dex.", current, maxLength: BankBoxGroups.MaxNameLength);
        return name is null || BankBoxGroups.Clean(name) is not { Length: > 0 } clean ? null : clean;
    }
}
