using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

// The Items page for two thumbs: the list between them, one item open in it from the Bank's side to the game's, and
// how many of it cross on the drum at its end. The pad's buttons still move the same line and the same amount.
public sealed partial class ItemBankPage
{
    private const float Pitch = 43, OpenTall = 78;
    private const float Drum = 48;

    private TouchBoard? _board;
    private SlantList? _shelf;
    private readonly SlantDrum _drum = new();
    private TouchDigits? _typed;
    // The way the player chose for the open item, while nothing is on its way yet.
    private (ItemBankLine Of, int Way)? _way;
    private (object? Of, int At) _shown;

    private TouchBoard Board => _board ??= new TouchBoard(_canvas, _frame.Request)
    {
        Busy = () => _busy || IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.IsTop(this) == false,
        Swiped = way => { if (_typed is null) TurnPouch(way); },
    };

    private void TouchBoards(SKTouchEventArgs args)
    {
        args.Handled = true;
        Board.Touch(args);
        if (args.ActionType is SKTouchAction.Released or SKTouchAction.Cancelled) _canvas.InvalidateSurface();
    }

    private void DropTouch()
    {
        _board?.Drop();
        _shelf?.Stop();
        _typed = null;
    }

    private void FreeTouch()
    {
        DropTouch();
        _board?.Free();
        _shelf?.Free();
    }

    private void OnStyleChanged()
    {
        _finger.Drop();
        Rest();
        DropTouch();
        _shown = default;
        if (!TouchMode.On)
        {
            (_toast.HorizontalOptions, _toast.VerticalOptions, _toast.Margin) = (LayoutOptions.Center, LayoutOptions.Start, new Thickness(16, 31, 16, 0));
        }
        _canvas.InvalidateSurface();
    }

    /// <summary>Back: out of the digits, the maker or the search, then of the page.</summary>
    private void Leave()
    {
        if (_busy) return;
        if (_typed is not null) _typed = null;
        else if (_making) CloseMaker();
        else if (_query.Length > 0) SetQuery("");
        else { _ = Navigation.PopAsync(false); return; }
        Invalidate();
    }

    /// <summary>The digits are open: the pad only closes them. False when they aren't.</summary>
    private bool PadOverDigits(PadButton button)
    {
        if (_typed is null) return false;
        if (button is PadButton.B or PadButton.A) { if (button == PadButton.A) KeepTyped(); _typed = null; Invalidate(); }
        return true;
    }

    // ── What crosses ───────────────────────────────────────────────────────

    private int Way => _making ? 1 : _push != 0 ? Math.Sign(_push)
        : _way is { } chosen && ReferenceEquals(chosen.Of, Line) ? chosen.Way : Line is { Banked: > 0 } or null ? 1 : -1;

    private int Amount => _making ? _make : Math.Abs(_push);

    private int MostOf(int way) => _making ? MakeItem is null ? 0 : MostMake : Line is not { } line ? 0 : way > 0 ? line.Banked : line.Bag is { Kept: null } bag ? bag.Count : 0;

    private void Give(int amount)
    {
        if (_busy) return;
        var way = Way;
        amount = Math.Clamp(amount, 0, MostOf(way));
        if (_making) _make = amount;
        else
        {
            if (Line is { } line) _way = (line, way);
            _push = amount * way;
        }
        Invalidate();
    }

    /// <summary>The other way from now on; an amount stays as far as that side has it. A way that is shut says why.</summary>
    private void Turn(int way)
    {
        if (Line is not { } line) return;
        if (ShutWay(way) is { } why) { Report(why); return; }
        if (way == Way) return;
        var amount = Math.Min(Math.Abs(_push), MostOf(way));
        (_way, _push) = ((line, way), amount * way);
        Invalidate();
    }

    private string? ShutWay(int way)
    {
        if (Line is not { } line) return "";
        if (way > 0) return line.Bank is null ? "The Bank has none." : null;
        if (_targetTitle is null) return "Choose a game to take items from.";
        if (!HardcoreMode.Guard.CanEditInventory) return HardcoreMode.StatusFor(SaveAction.EditInventory);
        return line.Bag is null ? $"{Short(_targetTitle)} has none." : line.Bag.Kept;
    }

    private object? Aimed => _making ? MakeItem : Line;

    /// <summary>A list still running took another item under the plate since the finger came down: nothing crosses.</summary>
    private bool Slipped(object? item)
    {
        if (Equals(item, Aimed)) return false;
        Report("The list was still moving. Try again.");
        return true;
    }

    /// <summary>What the plate said when the finger came down is what goes, whatever the drum does since.</summary>
    private void Send(int amount, object? item)
    {
        if (Slipped(item)) return;
        Give(amount);
        _drum.Set(Amount);
        if (_making) Make(); else _ = ActAsync();
    }

    private void Throw(int amount, object? item)
    {
        if (Slipped(item)) return;
        if (amount <= 0 || Way < 0) { Report("Choose how many to throw away first."); return; }
        Give(amount);
        _drum.Set(Amount);
        _ = DiscardAsync();
    }

    private void Write()
    {
        if (MostOf(Way) == 0) return;
        _typed = new TouchDigits();
        _typed.Start(Amount, MostOf(Way));
        Invalidate();
    }

    private void KeepTyped()
    {
        if (_typed is { } typed) Give((int)Math.Clamp(typed.Value, 0, MostOf(Way)));
        _typed = null;
    }

    // ── Where we are ───────────────────────────────────────────────────────

    private void TurnPouch(int way) { if (_making) SwitchMakeTab(_makeTab + way); else SwitchTab(_tab + way); }

    private void TakePouch(int index) { if (_making) SwitchMakeTab(index); else SwitchTab(index); }

    private async Task PickPouchAsync()
    {
        var tabs = _making ? _makeTabs : _tabs;
        var options = tabs.Select((p, i) => PouchOf(p, _making ? _makeTabCounts.ElementAtOrDefault(i) : CountIn(p, i))).Select(p => new PadOption(p.Title, IconPath: p.Icon, Detail: p.Count.ToString(CultureInfo.CurrentCulture))).ToArray();
        var choice = await PadMenu.ShowAtAsync(_hostGrid, "Pouch", null, _making ? _makeTab : _tab, options);
        if (Array.FindIndex(options, o => o.Label == choice) is >= 0 and var index) TakePouch(index);
    }

    private static readonly (ItemBankSort Sort, string Name, string Word)[] Sorts =
        [(ItemBankSort.Name, "By name", "By name"), (ItemBankSort.Count, "The most first", "By count"), (ItemBankSort.Recent, "The latest first", "Latest"), (ItemBankSort.Game, "By game", "By game")];

    private async Task PickOrderAsync()
    {
        var choice = await PadMenu.ShowAtAsync(_hostGrid, "Sort the items", null, Array.FindIndex(Sorts, s => s.Sort == _sort), [.. Sorts.Select(s => new PadOption(s.Name))]);
        if (Array.FindIndex(Sorts, s => s.Name == choice) is not (>= 0 and var index) || Sorts[index].Sort == _sort) return;
        _sort = Sorts[index].Sort;
        _cursor = 0;
        Rebuild();
    }

    private void Aim(int index)
    {
        if (_busy || index == At) return;
        if (_making) (_makeCursor, _make) = (Math.Clamp(index, 0, Math.Max(0, _makeRows.Count - 1)), 0);
        else (_cursor, _push) = (Math.Clamp(index, 0, Math.Max(0, _lines.Count - 1)), 0);
        Invalidate();
    }

    private void Hall(int to)
    {
        if (_busy) return;
        if (to == 1) { if (_making) CloseMaker(); }
        else if (to == 0) _ = Navigation.PopAsync(false);
        else _ = ToLivingDexAsync();
    }

    // ── The page ───────────────────────────────────────────────────────────

    private void PaintTouch(SKCanvas c, SKImageInfo info) => Board.Paint(c, info, PaintTouch);

    private void PaintTouch(TouchArt a)
    {
        var h = new SlantPage(a.P);
        var t = DialTone.Current;
        PlaceNotices(h);
        a.Ground();
        // The open line stands a third of the way down, whole rows over it.
        var op = SlantPage.Top + Pitch * MathF.Round((h.Height * 0.375f - SlantPage.Top) / Pitch);
        float Cut(float y) => 457 + h.Extra + (h.Foot - y) * h.K;
        var middle = op + 39;
        float D(float y) => h.Width - Drum + (middle - y) * h.K;
        SlantArt.Ground(a, Cut);
        Tabs(a, h, Cut);
        var views = _making ? _makeViews : _views;
        PaintShelf(a, h, views, Cut, op);
        Open(a, h, views.ElementAtOrDefault(At), Cut, D, op);
        Game(a, h, Cut, op);
        if (_typed is { } typed) SlantArt.Digits(a, h, typed, Cut, "", $"of {MostOf(Way)}");
        else if (Count > 0) Amounts(a, h, Cut, D, op);
        Foot(a, h, Cut);
        SlantArt.Halls(a, h, _making ? "Make items" : "Bank", 1, [Pokemon.ToString(CultureInfo.InvariantCulture), _bank.Entries.Count.ToString(CultureInfo.InvariantCulture), ""], Hall);
        SlantArt.Tools(a, h, ToolsOf());
        a.Back(Leave);
        if (_busy) Stay(a, h, Cut);
    }

    private List<SlantTool> ToolsOf()
    {
        var query = _making ? _makeQuery : _query;
        var search = new SlantTool(query.Length > 0 ? $"\"{query}\"" : "Search", "art_search", () => _ = _making ? SearchMakerAsync() : SearchAsync(), query.Length > 0 ? TouchLook.Lit : TouchLook.Cold);
        List<SlantTool> tools = _making ? [] : [new(Sorts.First(s => s.Sort == _sort).Word, "art_sort", () => _ = PickOrderAsync())];
        tools.Add(search);
        if (query.Length > 0) tools.Add(new("Clear", "px_clear", () => { if (_making) SetMakeQuery(""); else SetQuery(""); }));
        tools.Add(_making ? new("Done", "art_legal", CloseMaker) : new("Make items", "px_create", () => _ = OpenMakerAsync()));
        return tools;
    }

    private static string ShortPouch(string title) => title switch
    {
        "TMs & HMs" => "TMs", "Poké Balls" => "Balls", "Battle Items" => "Battle", "PC Storage" => "PC", "Mega Stones" => "Mega", "Free Space" => "Free", "Ingredients" => "Food", _ => title,
    };

    /// <summary>The pouches: with their names while they all fit, by their icons, or one at a time.</summary>
    private void Tabs(TouchArt a, SlantPage h, Func<float, float> cut)
    {
        var tabs = _making ? _makeTabs : _tabs;
        var chosen = Math.Clamp(_making ? _makeTab : _tab, 0, tabs.Count - 1);
        if (tabs.Count < 2 && !_making) { return; }
        var t = DialTone.Current;
        var pouches = tabs.Select((p, i) => PouchOf(p, _making ? _makeTabCounts.ElementAtOrDefault(i) : CountIn(p, i))).ToList();
        var (left, right) = (h.L(43, 6), cut(43) - 8);
        string CountOf(int i) => pouches[i].Count.ToString(CultureInfo.InvariantCulture);
        float Wide(int i, bool named, bool counted = false) => MathF.Round(!named ? 42 : (i == 0 ? 13 : 30) + ChipArt.Measure(ShortPouch(pouches[i].Title)) + (counted ? 12 + ChipArt.Measure(CountOf(i)) : 0) + 12);
        var all = Enumerable.Range(0, pouches.Count).ToList();
        // Told for whichever is chosen: the pouches don't change their looks from one to the next.
        bool Fits(bool named, bool counted) => all.Max(lit => all.Sum(i => Wide(i, named || i == lit || i == 0, counted && i == lit) + 3)) - 3 <= right - left;
        if (!Fits(false, false))
        {
            foreach (var way in (int[])[-1, 1])
            {
                var x0 = way < 0 ? left : right - 48;
                var shape = h.Lean(x0, x0 + 48, 1, 43);
                a.A.Plate(shape, DialPlate.Cold);
                TouchArt.Chevron(a.A, x0 + 24 + 21 * h.K, 22, way, t.Light ? t.ColdInk : SKColors.White);
                a.Hit(shape, () => TurnPouch(way));
            }
            var plate = h.Lean(left + 51, right - 51, 1, 43);
            a.A.Plate(plate, DialPlate.Gloss, shadow: true);
            var (l, r) = TouchArt.Across(plate, 23);
            if (chosen > 0) SaveDial.Icon(a.A, Icon(pouches[chosen]), l + 20, 22, t.Ink, 1);
            a.A.Text(ChipArt.Fit(pouches[chosen].Title, r - l - 80), l + (chosen > 0 ? 34 : 14), 23, t.Ink, shade: SaveDial.Under);
            a.A.Text(CountOf(chosen), r - 14, 23, t.Ink, align: SKTextAlign.Right, shade: SaveDial.Under);
            a.Hit(plate, () => _ = PickPouchAsync());
            return;
        }
        var named = Fits(true, false);
        var counted = Fits(named, true);
        var x = left;
        foreach (var i in all)
        {
            var (on, says) = (i == chosen, named || i == chosen || i == 0);
            var wide = Wide(i, says, counted && on);
            var shape = h.Lean(x, x + wide, 1, 43);
            a.A.Plate(shape, on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
            var (ink, shade) = (on ? t.Ink : t.ColdInk, on ? SaveDial.Under : t.Shade);
            var at = x + 21 * h.K;
            if (i > 0) SaveDial.Icon(a.A, Icon(pouches[i]), says ? at + 18 : at + wide / 2, 22, ink, 1);
            if (says) a.A.Text(ShortPouch(pouches[i].Title), at + (i > 0 ? 30 : 13), 23, ink, shade: shade);
            if (on && counted) a.A.Text(CountOf(i), at + wide - 12, 23, ink, align: SKTextAlign.Right, shade: shade);
            var to = i;
            if (!on) a.Hit(shape, () => TakePouch(to));
            x += wide + 3;
        }

        static string Icon(ItemPouch pouch) => Path.GetFileNameWithoutExtension(PksmIconCatalog.Asset(pouch.Icon));
    }

    private void PaintShelf(TouchArt a, SlantPage h, IReadOnlyList<ItemView> views, Func<float, float> cut, float op)
    {
        _shelf ??= new SlantList(_canvas.Dispatcher) { Moved = () => { if (_shelf is { } s) { Aim((int)MathF.Round(s.Offset / Pitch)); _shown.At = At; } } };
        // The pad, the lower screen or a touch went to another line: the list goes there. Another list stands there at once.
        if (!ReferenceEquals(_shown.Of, views)) _shelf.Set(At * Pitch);
        else if (_shown.At != At) _shelf.Go(At * Pitch);
        _shown = (views, At);
        _shelf.Paint(a, h, new SlantRows(y => h.L(y), y => cut(y) - 34, SlantPage.Top, h.Height, views.Count, Pitch, i => (views[i], _making), (b, i, y) => Row(b, h, views[i], cut, i, y)) { Open = (op, OpenTall) });
    }

    private void Row(TouchArt b, SlantPage h, ItemView item, Func<float, float> cut, int index, float y)
    {
        var t = DialTone.Current;
        var (foot, m) = (y + Pitch - 3, y + 20);
        var bank = _making ? item.Right : item.Left;
        var shape = SlantPage.Quad(v => h.L(v), v => cut(v) - 34, y, foot, 0);
        b.A.Plate(shape, DialPlate.Rest);
        b.A.Plate(SlantPage.Quad(v => h.L(v), v => h.L(v, 46), y, foot, 0), new(t.PlaceTop, t.PlaceTop, t.Line, 1));
        b.A.Text(bank.ToString(CultureInfo.InvariantCulture), h.L(m, 37), m + 1, bank > 0 ? t.Rim : t.Faint, align: SKTextAlign.Right);
        ItemChip.Item(b.A, item.Art, h.L(m, 67), m, 2, 30, b.Board.Arrived);
        var right = cut(m) - 48;
        if (!_making)
        {
            if (item.Right > 0 || item.Note is null) b.A.Text(item.Right.ToString(CultureInfo.InvariantCulture), right, m + 1, item.Right > 0 ? TouchArt.Soft : t.Faint, align: SKTextAlign.Right);
            if (item.Right > 0 || item.Note is null) right -= 30;
            if (item.Note is { } note) { b.A.Text(note, right, m + 1, t.Faint, align: SKTextAlign.Right); right -= ChipArt.Measure(note) + 10; }
        }
        b.A.Text(ChipArt.Fit(item.Name, right - h.L(m, 88)), h.L(m, 88), m + 1, bank > 0 && !item.Dim ? t.Value : PksmPaint.Mix(t.Value, t.Panel, 0.4f));
        b.Hit(shape, () => Aim(index));
    }

    private void Open(TouchArt a, SlantPage h, ItemView? item, Func<float, float> cut, Func<float, float> d, float op)
    {
        var t = DialTone.Current;
        float X(float y, float k = 0) => h.L(y) - 4 + k;
        var (foot, m) = (op + OpenTall, op + 39);
        float Right(float y) => _typed is null && Count > 0 ? d(y) - 47 : cut(y) - 6;
        var body = SlantPage.Quad(y => X(y), Right, op, foot, 0);
        a.A.Plate(SlantPage.Quad(y => X(y) - 2, y => Right(y) + 2, op - 4, foot + 4, 0), DialPlate.Flat(t.Light ? t.Line : t.Shade));
        a.A.Plate(body, DialPlate.Flat(t.Dark));
        foreach (var y in (float[])[op + 1, foot - 3]) a.A.Plate(SlantPage.Quad(v => X(v, 2), v => Right(v) - 1, y, y + 2, 0), DialPlate.Flat(t.Rim));
        // Nothing under it answers through it.
        a.Hit(body, null);
        if (item is null)
        {
            var (none, size) = TouchArt.Sized(Query.Length > 0 ? $"No \"{Query}\"" : "Nothing here", Right(m) - X(m, 40));
            a.A.Text(none, X(m - 14, 34), m - 14, t.Rim, size, shade: t.Shade);
            var hint = _making ? ["Try part of its name."] : EmptyHint();
            for (var i = 0; i < hint.Count; i++) a.A.Text(hint[i], X(m + 8 + i * 15, 34), m + 8 + i * 15, TouchArt.Soft);
            return;
        }
        var (amount, way) = (Amount, Way);
        var bank = _making ? item.Right + amount : item.Left - amount * way;
        void Number(string label, int count, float from)
        {
            a.A.Text(label, from + 20 * h.K, m - 20, TouchArt.Soft, align: SKTextAlign.Center, shade: t.Shade);
            var word = count.ToString(CultureInfo.InvariantCulture);
            a.A.Text(word, from - 8 * h.K, m + 10, amount > 0 ? t.Rim : t.Value, ChipArt.Measure(word, 36) <= 70 ? 36 : 24, SKTextAlign.Center, t.Shade);
        }
        Number("Bank", bank, X(m, 40));
        var cell = SlantPage.Quad(y => X(y, 82), y => X(y, 138), op + 8, foot - 8);
        a.A.Plate(cell, DialPlate.Gloss);
        ItemChip.Item(a.A, item.Art, X(m, 110), m, 4, 46, a.Board.Arrived);
        var end = Right(m) - 14;
        if (!_making && _targetTitle is not null && _typed is null)
        {
            Number("In the bag", item.Right + amount * way, Right(m) - 49);
            end -= 82;
        }
        if (!_making && item.Left > 0 && _typed is null)
        {
            // It needs how many; until then it says so.
            var ready = amount > 0 && way > 0;
            var (from, to) = (end - 79, end);
            var shape = h.Lean(from - 23 * h.K, to - 23 * h.K, m - 23, m + 23);
            a.A.Plate(shape, ready ? TouchArt.Danger : DialPlate.Rest);
            var ink = ready ? TouchArt.DangerInk : t.Faint;
            SaveDial.Icon(a.A, "px_delete", (from + to) / 2 + 2, m - 7, ink, 1);
            a.A.Text("Throw away", (from + to) / 2 - 4, m + 13, ink, align: SKTextAlign.Center, shade: t.Shade);
            var aimed = Aimed;
            a.Hit(shape, () => Throw(ready ? amount : 0, aimed));
            end = from - 6;
        }
        var refusal = amount == 0 ? null : _making ? MakeRefusal() : Refusal();
        // An item that stays on its side says why as soon as it is open.
        refusal ??= _making ? null : MostOf(way) == 0 ? ShutWay(way) : way > 0 && _view is not null ? Line?.Bank?.Reason : null;
        var text = refusal ?? Text(item.Art) ?? "";
        var room = end - X(m, 152);
        var lines = TouchArt.Words(text, room, 2);
        var (word1, size1) = TouchArt.Sized(item.Name, end - X(m - 18, 152));
        var first = lines.Count == 0 ? m : m - 17;
        a.A.Text(word1, X(first, 152), first, t.Rim, size1, shade: t.Shade);
        for (var i = 0; i < lines.Count; i++) a.A.Text(lines[i], X(m + 6 + i * 15, 152), m + 6 + i * 15, refusal is null ? TouchArt.Soft : amount > 0 ? TouchArt.DangerInk : t.Value);
    }

    private string Query => _making ? _makeQuery : _query;

    /// <summary>The other side: the game, its trainer's bag, and the way to another one.</summary>
    private void Game(TouchArt a, SlantPage h, Func<float, float> cut, float op)
    {
        var t = DialTone.Current;
        var tall = _typed is null ? op - 55 : MathF.Min(op - 55, 79);
        var shape = SlantPage.Quad(y => cut(y) + 12, _ => h.Width + 6, 4, 4 + tall);
        a.A.Plate(shape, DialPlate.Cold);
        var label = (_makeFamily?.Label ?? "").Split(" / ");
        var (name, under, change) = _making ? (label[0], label.Length > 1 ? label[1] : "", "Change")
            : _targetTitle is null ? ("No game", "", "Choose") : (Short(_targetTitle), _trainer.Length > 0 ? $"{_trainer}'s bag" : "The bag", "Change");
        var m = 4 + tall / 2;
        var icon = _making ? AutopilotArt.Game(label[0], a.Board.Arrived) : _target is { } save ? AutopilotArt.Save(save, a.Board.Arrived) : null;
        var at = cut(m) + 12;
        var side = MathF.Min(66, tall - 12);
        if (icon is not null)
        {
            var k = side / MathF.Max(icon.Width, icon.Height);
            a.A.Canvas.DrawImage(SpriteImages.Of(icon), SKRect.Create(ChipArt.Round(at + 46 - icon.Width * k / 2), ChipArt.Round(m - icon.Height * k / 2), icon.Width * k, icon.Height * k), ChipArt.Soft);
        }
        else SaveDial.Icon(a.A, "px_game", at + 46, m, t.ColdInk, 2);
        var y = m - (under.Length > 0 ? 19 : 10);
        float X(float v) => cut(v) + 12 + 90;
        var (word, size) = TouchArt.Sized(name, h.Width - 8 - X(y));
        a.A.Text(word, X(y), y, t.Rim, size, shade: t.Shade);
        if (under.Length > 0) a.A.Text(ChipArt.Fit(under, h.Width - 8 - X(m + 3)), X(m + 3), m + 3, TouchArt.Soft, shade: t.Shade);
        var low = m + (under.Length > 0 ? 23 : 14);
        a.A.Text(change, X(low), low, t.ColdInk, shade: t.Shade);
        a.Hit(shape, () => { _typed = null; _ = _making ? ChangeFamilyAsync() : PickGameAsync(); });
    }

    /// <summary>Which way, how many: the drum at the end of the open line, and the amounts one asks for most.</summary>
    private void Amounts(TouchArt a, SlantPage h, Func<float, float> cut, Func<float, float> d, float op)
    {
        var (way, amount) = (Way, Amount);
        var most = MostOf(way);
        float From(float y) => cut(y) + 12;
        float To(float y) => d(y) - 46;
        if (!_making && _targetTitle is not null)
        {
            var to = $"To {Short(_targetTitle)}";
            string[] names = ["To the Bank", ChipArt.Measure(to) <= 78 ? to : "To the game"];
            for (var i = 0; i < 2; i++)
            {
                var (side, k) = (i * 2 - 1, i);
                var shape = SlantPage.Quad(y => From(y) + (To(y) - From(y) + 3) * k / 2, y => From(y) + (To(y) - From(y) + 3) * (k + 1) / 2 - 3, op - 46, op - 4);
                a.Button(shape, names[i], null, null, ShutWay(side) is not null ? TouchLook.Off : way == side ? TouchLook.Lit : TouchLook.Cold);
                a.Hit(shape, () => Turn(side));
            }
        }
        _drum.Turned = Give;
        _drum.Paint(a, h, d, op + 39, op - 42, h.Height - 56, amount, 0, most, most > 0 ? Write : null);
        (string Word, int Value)[] amounts = [("1", 1), ("10", 10), ("All", most)];
        for (var i = 0; i < 3; i++)
        {
            var (value, k) = (amounts[i].Value, i);
            var shape = SlantPage.Quad(y => From(y) + (To(y) - From(y) + 3) * k / 3, y => From(y) + (To(y) - From(y) + 3) * (k + 1) / 3 - 3, op + 92, op + 152);
            a.Button(shape, amounts[i].Word, null, () => _drum.Go(value), most < Math.Max(1, value) ? TouchLook.Off : TouchLook.Cold, 24);
        }
    }

    private void Foot(TouchArt a, SlantPage h, Func<float, float> cut)
    {
        var (top, foot) = (h.Height - 48, h.Height - 6);
        float From(float y) => cut(y) + 12;
        void Ends(string back, Action? undo, string main, Action? keep, Action? why = null) => SlantArt.Ends(a, h, cut, back, undo, main, keep, why);
        if (_typed is not null) { Ends("Undo", () => { _typed = null; Invalidate(); }, "Done", () => { KeepTyped(); Invalidate(); }); return; }
        if (!HardcoreMode.Guard.CanEditInventory && !_making)
        {
            var told = SlantPage.Quad(From, _ => h.Width + 6, top, foot);
            a.Button(told, "Hardcore: bags can't change", null, null, TouchLook.Read);
            return;
        }
        if (Count == 0) return;
        var (amount, way, aimed) = (Amount, Way, Aimed);
        var refusal = amount == 0 ? null : _making ? MakeRefusal() : Refusal();
        var verb = _making ? "Make" : way > 0 ? "Send" : "Take";
        Ends("Undo", amount == 0 ? null : () => { Give(0); _drum.Set(0); }, amount == 0 ? verb : $"{verb} {amount}",
            amount == 0 || refusal is not null ? null : () => Send(amount, aimed), () => Report(refusal ?? "Choose how many first."));
    }

    /// <summary>The bag is being written: what it does stands in place of what can be done.</summary>
    private void Stay(TouchArt a, SlantPage h, Func<float, float> cut)
    {
        var shape = SlantPage.Quad(y => cut(y) + 12, _ => h.Width + 6, h.Height - 48, h.Height - 6);
        a.A.Plate(SlantPage.Quad(y => cut(y) + 6, _ => h.Width + 6, h.Height - 52, h.Height + 2, 0), DialPlate.Flat(SlantArt.Side));
        a.Button(shape, _busyWith ?? "", null, null, TouchLook.Read);
    }

    /// <summary>Notices stand at the foot of the list, off everything that is touched to send.</summary>
    private void PlaceNotices(SlantPage h)
    {
        var left = Math.Round((h.L(h.Height) + 6) / h.Width * _canvas.Width);
        if (left <= 0 || _toast.VerticalOptions.Alignment == LayoutAlignment.End && Math.Abs(_toast.Margin.Left - left) < 1) return;
        Dispatcher.Dispatch(() => (_toast.HorizontalOptions, _toast.VerticalOptions, _toast.Margin) = (LayoutOptions.Start, LayoutOptions.End, new Thickness(left, 0, 16, 10)));
    }
}
