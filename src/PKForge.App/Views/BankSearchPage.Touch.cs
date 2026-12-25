using System.Diagnostics;
using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

// The search for two thumbs: what answers in a box of its own, every filter at once beside it, each one touch away.
// A touch on somebody shows them there in place of the filters.
public sealed partial class BankSearchPage
{
    private TouchBoard? _board;
    private SlantBox? _box;
    private SlantRange? _range;
    private SlantFile? _file;
    private Action<int>? _hall;
    // The page in sight, whoever is chosen; and whether somebody is: their file stands where the filters were.
    private int _leaf;
    private bool _picked;
    private (TouchDigits Digits, bool Lowest)? _typed;

    private TouchBoard Board => _board ??= new TouchBoard(_canvas, _frame.Request)
    {
        Busy = () => _router?.IsTop(this) == false,
        Swiped = way => { if (_picked && _typed is null) ShowTab(_tab + way); },
    };

    private void FreeTouch()
    {
        _board?.Free();
        _box?.Free();
    }

    private void OnStyleChanged()
    {
        StandStill();
        _board?.Drop();
        _box?.Stop();
        _menu?.Close();
        (_picked, _typed, _leaf) = (false, null, _index / Page);
        Repaint();
    }

    // ── What the touches do ────────────────────────────────────────────────

    /// <summary>A pad beside the touch page: what it moves is shown there. True when the button did all it does.</summary>
    private bool PadOverTouch(PadButton button)
    {
        if (_typed is not null)
        {
            if (button is PadButton.A or PadButton.B) KeepTyped(button == PadButton.A);
            return true;
        }
        switch (button)
        {
            case PadButton.B when _picked: Filters(); return true;
            case PadButton.Select: _ = PadFiltersAsync(); return true;
            case PadButton.L or PadButton.R: TurnLeaf(button == PadButton.L ? -1 : 1, slides: true); return true;
            case PadButton.X: Change(_filter with { ShinyOnly = !_filter.ShinyOnly }); return true;
            // Nobody is chosen yet: the first one in sight is.
            case PadButton.Left or PadButton.Right or PadButton.Up or PadButton.Down or PadButton.A when !_picked || _index / Page != _leaf:
                Pick(_leaf * Page);
                return true;
            case PadButton.Left or PadButton.Right or PadButton.Up or PadButton.Down:
                OnButton(button);
                _leaf = _index / Page;
                return true;
            default: return false;
        }
    }

    /// <summary>The filters as a list, for the pad.</summary>
    private async Task PadFiltersAsync()
    {
        static string Yes(bool value) => value ? "On" : "Off";
        while (true)
        {
            (string Id, string Name, string Value)[] rows =
            [
                ("name", "Name", _filter.Query.Length > 0 ? _filter.Query : "Any"), ("shiny", "Shiny", Yes(_filter.ShinyOnly)), ("eggs", "Eggs", Yes(_filter.EggOnly)),
                ("named", "Unnamed", Yes(_filter.DefaultNamedOnly)), ("gender", "Gender", _filter.Gender switch { 0 => "Male", 1 => "Female", 2 => "None", _ => "All" }), ("rarity", "Rarity", Rarities[(int)_filter.Rarity]),
                ("from", "From Lv.", $"{_filter.LevelMin ?? 1}"), ("to", "To Lv.", $"{_filter.LevelMax ?? MaxLevel}"), ("type", "Type", TypeWord), ("gen", "Gen", _filter.Generation?.ToString(CultureInfo.InvariantCulture) ?? "All"),
                ("game", "Game", Short(_filter.SourceName) ?? "All"), ("item", "Item", HeldItemLabel()), ("sort", "Sort", SortKeys.First(k => k.Order == _sort).Label), ("reset", "Reset all", ""),
            ];
            var choice = await PadMenu.ShowAsync(_host, "Filters", null, [.. rows.Select(r => new PadOption(r.Name, Detail: r.Value))]);
            if (choice is null) return;
            if (!await ChangeAsync(rows.First(r => r.Name == choice).Id)) continue;
            Change(_filter);
        }
    }

    private static readonly string[] Rarities = [.. Enum.GetValues<BankRarity>().Select(r => r switch { BankRarity.Legendary => "Legend", BankRarity.Mythical => "Myth", BankRarity.LegendaryOrMythical => "Both", _ => "All" })];
    private string TypeWord => _filter.TypeId is { } type ? TypeNames[type] : "All";

    /// <summary>Other filters: the box fills again from its first page.</summary>
    private void Change(BankFilter filter)
    {
        (_picked, _leaf) = (false, 0);
        _box?.Stop();
        SetFilter(filter);
    }

    private async Task AskAsync(Func<Task<bool>> ask)
    {
        if (await ask()) Change(_filter);
    }

    private async Task PickKeyAsync()
    {
        var choice = await PadMenu.ShowAtAsync(_host, "Sort by", null, Array.FindIndex(SortKeys, k => k.Order == _sort), [.. SortKeys.Select(k => new PadOption(k.Label, IconPath: k.Icon))]);
        if (Array.FindIndex(SortKeys, k => k.Label == choice) is not (>= 0 and var index)) return;
        (_sort, _reverse) = (SortKeys[index].Order, false);
        Change(_filter);
    }

    private void Pick(int index)
    {
        if (index < 0 || index >= Count) return;
        (_index, _picked, _leaf) = (index, true, index / Page);
        RequestSummary();
        Repaint();
    }

    private void Filters()
    {
        _picked = false;
        Repaint();
    }

    private void TurnLeaf(int way, bool slides)
    {
        if (_leaf + way < 0 || _leaf + way >= Pages) return;
        _leaf += way;
        if (slides) _box?.Bring(way);
        Repaint();
    }

    private void Levels(int from, int to)
    {
        var filter = _filter with { LevelMin = from <= 1 ? null : from, LevelMax = to >= MaxLevel ? null : to };
        if (filter != _filter) Change(filter);
    }

    private void TypeLevel(bool lowest)
    {
        var digits = new TouchDigits();
        digits.Start(lowest ? _filter.LevelMin ?? 1 : _filter.LevelMax ?? MaxLevel, MaxLevel);
        _typed = (digits, lowest);
        Repaint();
    }

    /// <summary>One end written past the other takes it along.</summary>
    private void KeepTyped(bool keep)
    {
        if (_typed is not var (digits, lowest)) return;
        _typed = null;
        if (keep)
        {
            var level = Math.Clamp((int)digits.Value, 1, MaxLevel);
            if (lowest) Levels(level, Math.Max(level, _filter.LevelMax ?? MaxLevel)); else Levels(Math.Min(level, _filter.LevelMin ?? 1), level);
        }
        Repaint();
    }

    private void Hall(int to)
    {
        if (to != 0 && _hall is not { }) return;
        var hall = _hall;
        Close();
        if (to != 0) hall?.Invoke(to);
    }

    // ── The page ───────────────────────────────────────────────────────────

    private void PaintTouch(SKCanvas c, SKImageInfo info) => Board.Paint(c, info, a =>
    {
        var h = new SlantPage(a.P);
        var t = DialTone.Current;
        a.Ground();
        a.Layer("side", 0, b => SlantArt.Ground(b, y => h.E(y), SlantArt.Low), new(h.E(h.Height) - 6, 0, h.Width + 1, h.Height));
        _leaf = Math.Clamp(_leaf, 0, Math.Max(0, Pages - 1));
        _box ??= new SlantBox(_sprites);
        _box.Paint(a, info, h, new SlantPages(Math.Clamp(_home, 0, _bank.BoxCount - 1), _leaf, Pages, (_filter, _sort, _reverse), page => [.. SlotsOf(page).Select(s => s is null ? (SlantMon?)null : SlantMon.Of(s))],
            _picked && _index / Page == _leaf ? _index % Page : -1, place => Pick(_leaf * Page + place), way => TurnLeaf(way, slides: false), _all.Count == 0 ? "The Bank is empty." : "No Pokémon match."));
        SlantArt.Bar(a, h, "bar", (_filter.Query, Count), _leaf > 0, _leaf + 1 < Pages, way => TurnLeaf(way, slides: true), () => _ = AskAsync(AskNameAsync), (b, left, right, y) =>
        {
            SaveDial.Icon(b.A, "art_search", left + 8, y - 2, t.Ink, 1);
            var found = $"{Count.ToString(CultureInfo.CurrentCulture)} found";
            b.A.Text(found, right, y, t.Light ? t.Ink : t.ColdInk, align: SKTextAlign.Right, shade: SaveDial.Under);
            b.A.Text(ChipArt.Fit(_filter.Query.Length > 0 ? _filter.Query : "Search", right - ChipArt.Measure(found) - 8 - left - 20), left + 20, y, t.Ink, shade: SaveDial.Under);
        });
        if (_typed is var (digits, lowest))
        {
            SlantArt.Digits(a, h, digits, y => h.E(y), lowest ? "Lowest level" : "Highest level", $"1 to {MaxLevel}");
            SlantArt.Ends(a, h, y => h.E(y), "Undo", () => KeepTyped(false), "Done", () => KeepTyped(true));
        }
        else if (_picked && Current is { } entry) Card(a, h, entry);
        else Sieve(a, h);
        SlantArt.Halls(a, h, "Bank", 0, [_all.Count.ToString(CultureInfo.InvariantCulture), _items.ToString(CultureInfo.InvariantCulture), ""], _hall is null ? null : Hall);
        List<SlantTool> tools =
        [
            new("Filters", "px_filter", Filters, _picked ? TouchLook.Cold : TouchLook.Lit),
            new("Reset", "art_reset", () => { ResetFilters(); Change(_filter); }, _filter == BankFilter.None && !IsSorted ? TouchLook.Off : TouchLook.Cold),
        ];
        if (_markAll is not null) tools.Add(new("Select all", "px_selectall", MarkAllResults, Count == 0 ? TouchLook.Off : TouchLook.Cold));
        SlantArt.Tools(a, h, tools);
        a.Back(Close);
    });

    /// <summary>Every filter, a row each; the level's are the two ends of one bar.</summary>
    private void Sieve(TouchArt a, SlantPage h)
    {
        var pitch = MathF.Min(74, MathF.Floor((h.Height - 10) / 7));
        var tall = pitch - 3;
        float Y(int row) => 4 + row * pitch;
        float X(int row) => h.E(Y(row) + tall, 10);
        float M(int row) => Y(row) + tall / 2 + 1;
        var end = h.Width - 4;
        DialPoint[] Plate(int row, float left, float right) => right >= end ? SlantPage.Quad(y => left + (Y(row) + tall - y) * h.K, _ => h.Width + 6, Y(row), Y(row) + tall) : h.Lean(left, right, Y(row), Y(row) + tall);
        var t = DialTone.Current;
        a.Layer("sieve", (_filter with { LevelMin = null, LevelMax = null, Query = "" }, _sort, _reverse), b =>
        {
            // On or off, each as wide as its word asks.
            (string Name, bool On, Func<BankFilter> Flip)[] flips =
                [("Shiny", _filter.ShinyOnly, () => _filter with { ShinyOnly = !_filter.ShinyOnly }), ("Eggs", _filter.EggOnly, () => _filter with { EggOnly = !_filter.EggOnly }), ("Unnamed", _filter.DefaultNamedOnly, () => _filter with { DefaultNamedOnly = !_filter.DefaultNamedOnly })];
            var x = X(0);
            var spare = (end - x - flips.Sum(f => ChipArt.Measure(f.Name) + 34) - 6) / 3;
            foreach (var (name, on, flip) in flips)
            {
                var to = x + ChipArt.Measure(name) + 34 + spare;
                var shape = Plate(0, x, name == "Unnamed" ? end : to);
                b.A.Plate(shape, DialPlate.Cold);
                var side = MathF.Max(4, (spare - 5) / 2);
                b.A.Text(name, x + side + tall / 2 * h.K, M(0), t.ColdInk, shade: t.Shade);
                Chip(b.A, h, to - side + tall / 2 * h.K - 14, M(0) - 1, on);
                b.Hit(shape, () => Change(flip()));
                x = to + 3;
            }
            OneOf(1, "Gender", ["All", "", "", "None"], _filter.Gender switch { 0 => 1, 1 => 2, 2 => 3, _ => 0 }, [null, "art_male", "art_female", null], i => _filter with { Gender = i switch { 1 => 0, 2 => 1, 3 => 2, _ => null } });
            BankRarity[] rare = [BankRarity.Any, BankRarity.Legendary, BankRarity.Mythical, BankRarity.LegendaryOrMythical];
            OneOf(2, "Rarity", ["All", "Legend", "Myth", "Both"], Array.IndexOf(rare, _filter.Rarity), null, i => _filter with { Rarity = rare[i] });
            b.A.Text("Level", h.E(M(3), 12), M(3), t.Label);
            var half = (end - X(4) + 3) / 2;
            SlantArt.Field(b, Plate(4, X(4), X(4) + half - 3), "Type", TypeWord, () => _ = AskAsync(PickTypeAsync));
            SlantArt.Field(b, Plate(4, X(4) + half, end), "Gen", _filter.Generation?.ToString(CultureInfo.InvariantCulture) ?? "All", () => _ = AskAsync(PickGenerationAsync));
            half = (end - X(5) + 3) / 2;
            SlantArt.Field(b, Plate(5, X(5), X(5) + half - 3), "Game", Short(_filter.SourceName) ?? "All", () => _ = AskAsync(PickSourceAsync));
            SlantArt.Field(b, Plate(5, X(5) + half, end), "Item", _filter.HoldsItemOnly && _filter.HeldItemId is null ? "Any" : HeldItemLabel(), () => _ = AskAsync(PickHeldItemAsync));
            var key = SortKeys.First(k => k.Order == _sort);
            var from = X(6) + 148 + h.Extra * 0.2f;
            SlantArt.Field(b, Plate(6, X(6), from), "Sort", key.Label, () => _ = PickKeyAsync(), size: 12);
            half = (end - from) / 2;
            for (var i = 0; i < 2; i++)
            {
                var back = i == 1;
                b.Button(Plate(6, from + 3 + i * half, i == 1 ? end : from + half), First(back ? key.Reversed : key.Forward), null, () => { if (_reverse == back) return; _reverse = back; Change(_filter); }, _reverse == back ? TouchLook.Lit : TouchLook.Cold);
            }

            void OneOf(int row, string label, string[] names, int on, string?[]? icons, Func<int, BankFilter> with)
            {
                b.A.Text(label, h.E(M(row), 12), M(row), t.Label);
                var left = X(row) + 50;
                var wide = (end - left + 3) / 4;
                for (var i = 0; i < 4; i++)
                {
                    var take = i;
                    b.Button(Plate(row, left + i * wide, i == 3 ? end : left + (i + 1) * wide - 3), names[i], icons?[i], () => { if (take != on) Change(with(take)); }, i == on ? TouchLook.Lit : TouchLook.Cold);
                }
            }
        }, new(h.E(h.Height) - 2, 0, h.Width + 1, h.Height));
        _range ??= new SlantRange(1, MaxLevel);
        _range.Changed = Levels;
        _range.Paint(a, h, X(3) + 50, end - 13, Y(3), Y(3) + tall, _filter.LevelMin ?? 1, _filter.LevelMax ?? MaxLevel, TypeLevel);

        static string First(string words) => char.ToUpper(words[0], CultureInfo.InvariantCulture) + words[1..];
    }

    /// <summary>The app's own On / Off, leaning with the page.</summary>
    private static void Chip(ChipArt a, SlantPage h, float x, float y, bool on)
    {
        var t = DialTone.Current;
        a.Plate(SlantPage.Quad(v => x - 15 + (y - v) * h.K, v => x + 15 + (y - v) * h.K, y - 8, y + 9, 1), on ? TouchArt.Fine : new(t.Dark, t.Dark, t.Line, 1));
        a.Text(on ? "On" : "Off", x + 1, y + 1, on ? TouchArt.FineInk : TouchArt.Soft, align: SKTextAlign.Center);
    }

    private void Card(TouchArt a, SlantPage h, BankEntry entry)
    {
        var summary = _summaryFor == entry.Id ? _summary : null;
        var cry = summary is not null && CryButton.Shows(entry.Info.Species, entry.Info.Form, entry.Info.Generation, entry.Info.Traits?.Gigantamax == true, summary.IsEgg);
        _file ??= new SlantFile(_sprites);
        _file.Paint(a, h, new BankMonCard.Shown(entry, SpeciesName(entry.Info.Species), summary, ([], ""), false), _tab, ShowTab, cry ? PlayCry : null, Cry() is not null);
        a.Button(SlantFile.Act(h), "To its box", "boxes", Jump, TouchLook.Lit, stacked: true);
    }
}

/// <summary>From one number to another: the two ends of one leaning bar, each held on its own.</summary>
internal sealed class SlantRange(int least, int most) : ITouchGrip
{
    private const float Wide = 54;
    private TouchBoard? _board;
    private float _left, _room, _middle, _k, _off;
    private (int From, int To) _at, _before;
    private int _held = -1;
    private long _cost;

    /// <summary>Told as they move, and as they are let go.</summary>
    public Action<int, int>? Changed { get; set; }

    // The two never stand on each other, even on one number.
    private float X(int end, int value) => _left + Wide / 2 + end * (Wide + 2) + (value - least) * _room / (most - least);

    /// <param name="write">A touch on an end: to write it by its digits.</param>
    public void Paint(TouchArt a, SlantPage h, float left, float right, float top, float bottom, int from, int to, Action<bool> write)
    {
        (_board, _left, _room, _middle, _k) = (a.Board, left, right - left - 2 * Wide - 2, (top + bottom) / 2, h.K);
        if (_held < 0) _at = (from, to);
        var t = DialTone.Current;
        var rise = (bottom - top) / 2 * h.K;
        // Told by its foot, like every plate here.
        void Bar(float x0, float x1, SKColor color) => a.A.Plate(SlantPage.Quad(y => x0 + rise + (_middle - y) * _k, y => x1 + rise + (_middle - y) * _k, _middle - 6, _middle + 6, 0), DialPlate.Flat(color));
        Bar(left, right, t.Light ? t.Line : PksmPaint.Mix(t.Panel, t.ColdTop, 0.4f));
        Bar(X(0, _at.From), X(1, _at.To), PksmPaint.Mix(t.GlossTop, t.GlossBottom, 0.4f));
        for (var end = 0; end < 2; end++)
        {
            var lowest = end == 0;
            var value = lowest ? _at.From : _at.To;
            var x = X(end, value);
            var shape = h.Lean(x - Wide / 2, x + Wide / 2, top, bottom);
            a.A.Plate(shape, DialPlate.Gloss, shadow: true);
            a.A.Text(value.ToString(CultureInfo.InvariantCulture), x + rise + 1, _middle + 1, t.Ink, 24, SKTextAlign.Center, SaveDial.Under);
            a.Hit(shape, () => write(lowest));
        }
        a.Grip(h.Lean(left - 6, right + 6, top, bottom, 0), this);
    }

    private float Foot(SKPoint at) => at.X - (_middle - at.Y) * _k;

    bool ITouchGrip.Down(SKPoint at) => false;

    bool ITouchGrip.Take(SKPoint from, SKPoint to)
    {
        if (MathF.Abs(to.Y - from.Y) > MathF.Abs(to.X - from.X)) return false;
        var x = Foot(from) - 23.5f * _k;
        var (d0, d1) = (MathF.Abs(x - X(0, _at.From)), MathF.Abs(x - X(1, _at.To)));
        if (MathF.Min(d0, d1) > Wide / 2 + 8) return false;
        (_held, _before) = (d0 <= d1 ? 0 : 1, _at);
        _off = to.X - X(_held, _held == 0 ? _at.From : _at.To);
        return true;
    }

    void ITouchGrip.Move(SKPoint to)
    {
        if (_held < 0) return;
        var value = least + (int)MathF.Round((to.X - _off - _left - Wide / 2 - _held * (Wide + 2)) * (most - least) / _room);
        var was = _at;
        _at = _held == 0 ? (Math.Clamp(value, least, _at.To), _at.To) : (_at.From, Math.Clamp(value, _at.From, most));
        if (_at == was) return;
        // A large Bank takes a moment to answer: it is asked again only once the finger is gone.
        if (_cost < 12) Tell();
        _board?.Redraw();
    }

    void ITouchGrip.Let(SKPoint at, SKPoint speed, bool cut)
    {
        if (_held < 0) return;
        if (cut) _at = _before;
        _held = -1;
        Tell();
        _board?.Redraw();
    }

    private void Tell()
    {
        var watch = Stopwatch.StartNew();
        Changed?.Invoke(_at.From, _at.To);
        _cost = watch.ElapsedMilliseconds;
    }
}
