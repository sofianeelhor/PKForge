using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

// The editor for two thumbs: its sections on the left wheel, one page between the wheels, who it is on the card, what
// can be done or the number that is chosen under the right thumb. What each thing does is the page's own (Lay).
internal sealed partial class DialEditor
{
    /// <summary>What stands in place of the open page: the level with what it does, or a date taken apart.</summary>
    private enum Sight { Page, Level, Date }

    /// <summary>A long number written by its digits, on the card.</summary>
    private sealed class Writing(string title, int least, int most, Action<int> keep)
    {
        public string Title => title;
        public int Least => least;
        public int Most => most;
        public Action<int> Keep => keep;
        public TouchDigits Pad { get; } = new();
    }

    private Sight _sight;
    // The number the right thumb turns, by its cell's key.
    private string _num = "";
    // The level being chosen: the save's own only changes once it is, or its points over that level would be lost on the way.
    private int? _level;
    private Writing? _writing;
    private (string Key, Action Back, bool Dirty, string Told)? _last;
    private int? _live;
    private string _asked = "";
    private TouchWheel? _acts;
    private TouchPage _p = null!;
    private readonly Dictionary<string, TouchList> _lists = [];

    // ── Numbers ────────────────────────────────────────────────────────────

    /// <summary>A number the fingers turn: written whole, and put back to what it was.</summary>
    private Turn? Reeled(int now, int least, int most, Action<int> set, Action? back = null) => !ByTouch ? null
        : new(by => { if (Math.Clamp(by switch { 2 => most, -2 => least, _ => now + by }, least, most) is var to && to != now) set(to); }, back ?? (() => set(now)))
        { Now = () => now, Set = set, Least = least, Most = most };

    /// <summary>A number begins to turn: what it was is kept until something else is changed.</summary>
    private void Began(string key)
    {
        if (_last?.Key != key) _last = (key, _putBack!, _dirty, _stops[key].Told);
    }

    private bool LevelStaged => _level is { } to && to != _detail.Level;

    /// <summary>The level chosen goes on the Pokémon, once. False when the game refuses it; the page has said so.</summary>
    private bool KeepLevel()
    {
        if (_level is not { } to || _sessions.CurrentSession is null) { _level = null; return true; }
        _level = null;
        if (to == Session.ReadEntity(_box, _slot).Level) return true;
        try
        {
            Apply(new EntityEdit(Level: to));
            _detail = Session.ReadEntity(_box, _slot);
            return true;
        }
        catch (Exception error)
        {
            FailedAsync(error).Observe("editor");
            return false;
        }
    }

    /// <summary>Back, one step: out of the digits, of what stands in place of the page, off the number. False when only the page is left.</summary>
    private bool StepBack()
    {
        if (_writing is not null) _writing = null;
        else if (_sight != Sight.Page) Whole();
        else if (Reeling) _num = "";
        else return false;
        Build();
        return true;
    }

    /// <summary>The page itself again, with what was chosen kept.</summary>
    private void Whole()
    {
        KeepLevel();
        (_sight, _num, _writing) = (Sight.Page, "", null);
    }

    protected override void TurnPage(int page)
    {
        Whole();
        (_last, _place, _rib, _mark, _slot0, _allForms) = (null, null, null, null, 0, false);
        _learnt = null;
        base.TurnPage(page);
    }

    protected override void Build()
    {
        // The other way to play was chosen meanwhile.
        if (!TouchMode.On && (_sight != Sight.Page || _level is not null || _num.Length > 0)) Whole();
        base.Build();
    }

    /// <summary>A number of the page has the right thumb: the drum stands in place of the wheel.</summary>
    private bool Reeling => _num.Length > 0 && _stops.GetValueOrDefault(_num)?.Turn is not null && !_num.StartsWith("contest", StringComparison.Ordinal);

    private Action Choose(string key) => Seeing(() =>
    {
        _writing = null;
        if (_stops.GetValueOrDefault(key) is not { } stop) return;
        if (stop.Turn is null) { if (stop.More.Length > 0) Run(() => EditorMenu.ShowAsync(_host, stop.Told, Sentence(stop.More), "OK")); return; }
        Aim(key);
        _num = key;
    });

    private static string Sentence(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>Runs what a cell of the page does, as it stands now.</summary>
    private Action Press1(string key) => Seeing(() =>
    {
        _writing = null;
        if (!_stops.ContainsKey(key)) return;
        Aim(key);
        if (_stops.GetValueOrDefault(key) is not { Activate: { } act }) return;
        // It stays lit behind what it opens.
        _asked = key;
        Show();
        Run(act);
    });

    private Action Write(string title, int now, int least, int most, Action<int> keep) => Seeing(() =>
    {
        _writing = new(title, least, most, keep);
        _writing.Pad.Start(now, most);
    });

    /// <summary>The chosen number by its digits.</summary>
    private Action WriteNumber(string title) => Seeing(() =>
    {
        var key = _num;
        if (_stops.GetValueOrDefault(key)?.Turn is not { Now: { } now } turn) return;
        var rungs = Rungs(key);
        _writing = new(title, rungs?[0] ?? turn.Least, rungs?[^1] ?? turn.Most, v =>
        {
            if (_num != key) return;
            // A value between two notches is written as it is.
            if (rungs is not null) { Run(() => { Write(PartOf(key), key[2] - '0', v); return Task.CompletedTask; }); return; }
            Typed(key, v);
        });
        _writing.Pad.Start(rungs?[now()] ?? now(), rungs?[^1] ?? turn.Most);
    });

    private static TunePart PartOf(string key) => key.StartsWith("iv", StringComparison.Ordinal) ? TunePart.IVs : TunePart.Training;

    /// <summary>The values a stat's number stops on, when the drum goes by their places.</summary>
    private int[]? Rungs(string key) => _page == 1 && _tune is { } tune && key.Length == 3 && char.IsDigit(key[2]) ? Ladder(tune.Limits, tune.Now, PartOf(key), key[2] - '0') : null;

    private Action Go(int value) => () => Safely(() =>
    {
        if (_num.StartsWith("contest", StringComparison.Ordinal)) { Typed(_num, value); return; }
        var to = value;
        if (Rungs(_num) is { } rungs) to = Array.IndexOf(rungs, rungs.MinBy(r => Math.Abs(r - value)));
        Reel(_num, to);
    });

    private async Task UndoLastAsync()
    {
        if (LevelStaged) { (_level, _last) = (null, null); return; }
        if (_last is { } last && _stops.GetValueOrDefault(last.Key) is { } stop && stop.Told != last.Told)
        {
            _last = null;
            last.Back();
            _dirty = last.Dirty;
            return;
        }
        (_last, _level) = (null, null);
        await UndoAsync();
    }

    // ── The page ───────────────────────────────────────────────────────────

    /// <summary>What a page for the fingers shows besides the cells, read once when it is laid out.</summary>
    private void LayTouch()
    {
        switch (_page)
        {
            case 0 when _sight == Sight.Level:
                ReadLevel();
                // Until the level is on the Pokémon, nothing else is done to it: with a pad either.
                _cells.RemoveAll(c => c.Key != "level");
                foreach (var key in _stops.Keys.Where(k => k != "level").ToList()) _stops.Remove(key);
                _deeds.RemoveAll(d => d.Shown.Name is not ("Save" or "Undo"));
                break;
            case 0: ReadInfo(); break;
            case 1: ReadStats(); break;
            case 2: ReadMoves(); break;
            case 3: ReadMet(); break;
            case 5: ReadAwards(); break;
            case 6: ReadForm(); break;
            case 7: _ids = Ask(() => Session.GetMetInfo(_box, _slot))?.Ids; break;
            case 8: ReadLooks(); break;
            case 9: ReadEgg(); break;
        }
    }

    // The four squares are "More" on these pages.
    private string AllIcon => ByTouch ? "art_legal" : "px_all";

    protected override TouchPlan PlanTouch(TouchPage p) => new(true, true, p.Left, p.Right, p.Card, p.Top, p.Foot);

    protected override void PaintTouch(TouchArt a, EditScene s)
    {
        _p = a.P;
        // Across the page a finger goes from section to section, a chosen number or not.
        Board.Swiped = way => Safely(() => { if (_writing is null) TurnPage(_page + way); });
        a.Ground();
        TouchRight(a, s);
        TouchTop(a, s);
        TouchCard(a, s);
        TouchMiddle(a, s);
        TouchLeft(a, s);
        a.Back(Seeing(() => LeaveAsync().Observe("dial", error => FailedAsync(error).Observe("dial"))));
    }

    protected override void TouchTop(TouchArt a, EditScene s)
    {
        var end = a.NamePlate(s.Name, _p.Left, 210);
        if (s.Legal is not null || s.Pending) a.Verdict(end, 3, s.Legal, s.Legal is null ? null : Seeing(() => OnHit(new("legal", 0))));
        if (_page == 5 && _awards is { Ribbons.Count: > 0 } awards)
            a.A.Text(RibbonCount(awards.Ribbons), end + 78, 22, TouchArt.Soft);
    }

    protected override void TouchMiddle(TouchArt a, EditScene s)
    {
        if (s.Empty is { } empty && _page != 9)
        {
            var y = V(120);
            foreach (var line in TouchArt.Words(empty, _p.Right - _p.Left - 40, 8)) { a.A.Text(line, X(_p.Left + 20, y), y, TouchArt.Soft); y += 17; }
            return;
        }
        switch (_page)
        {
            case 0 when _sight == Sight.Level: LevelMiddle(a, s); break;
            case 0: InfoMiddle(a, s); break;
            case 1: StatsMiddle(a, s); break;
            case 2: MovesMiddle(a, s); break;
            case 3: MetMiddle(a, s); break;
            case 4: PotentialMiddle(a, s); break;
            case 5: AwardsMiddle(a, s); break;
            case 6: FormMiddle(a, s); break;
            case 7: TrainersMiddle(a, s); break;
            case 8: LooksMiddle(a, s); break;
            case 9: EggMiddle(a, s); break;
        }
    }

    protected override void TouchCard(TouchArt a, EditScene s)
    {
        if (_writing is { } writing) { Digits(a, writing); return; }
        switch (_page)
        {
            case 0 when _sight == Sight.Level: return;
            case 1: StatsCard(a, s); break;
            case 2: MovesCard(a, s); break;
            case 3 when _sight == Sight.Date: DateCard(a, s); break;
            case 7: TrainersCard(a, s); break;
            case 5: AwardsCard(a, s); break;
            case 8 when !Reeling: LooksCard(a, s); break;
            case var _ when Reeling: NumberCard(a, s); break;
            case 3: MetCard(a, s); break;
            case 4: PotentialCard(a, s); break;
            case 6: FormCard(a, s); break;
            case 9: EggCard(a, s); break;
            default: InfoCard(a, s); break;
        }
        Kept(a);
    }

    private void Kept(TouchArt a) =>
        a.Ends("Undo", _dirty || LevelStaged ? Doing(UndoLastAsync) : null, "Save", _dirty || LevelStaged ? Doing(SaveAsync) : null);

    protected override void TouchRight(TouchArt a, EditScene s)
    {
        _live = null;
        if (_writing is not null) return;
        if (Reeling)
        {
            var rungs = Rungs(_num);
            var shown = PaintReel(a, _num, rungs is null ? _num == OpenDate && _part == 0 ? MonthName : null : i => rungs[Math.Clamp(i, 0, rungs.Length - 1)].ToString(CultureInfo.InvariantCulture), WriteNumber(NumberName(s)));
            _live = shown is { } i && rungs is not null ? rungs[Math.Clamp(i, 0, rungs.Length - 1)] : shown;
            return;
        }
        var slices = Slices();
        if (slices.Count == 0) return;
        (_acts ??= new("right", true)).Paint(a, slices, $"deeds{_page}", _p.Step * (slices.Count switch { <= 3 => 15f, 4 => 14f, 5 => 12.5f, _ => 11 }) / 11);
    }

    // What the slices say, where the panel's own words are too long or too short for one.
    private static readonly Dictionary<string, string> Words = new(StringComparer.Ordinal)
    {
        ["Make it mine"] = "Make mine", ["Best moves"] = "Best", ["Max PP Ups"] = "PP Ups", ["Heal the PP"] = "Heal PP", ["Moves to relearn"] = "Relearn", ["Its PP by hand"] = "PP by hand",
        ["Suggest all this"] = "Suggest", ["Suggest the egg"] = "Suggest egg", ["Train every stat"] = "Train all", ["Undo the training"] = "Undo the training", ["Wear its title"] = "Wear title",
        ["Change who has it"] = "Who has it", ["Friendship 255"] = "Friend 255", ["Turn into an egg"] = "Turn into an egg", ["Hatch it now"] = "Hatch", ["One step left"] = "One step", ["Make it legal"] = "Legalize",
    };

    // These stand elsewhere on the page.
    private static readonly HashSet<string> Elsewhere = new(StringComparer.Ordinal)
    {
        "Save", "Undo", "Another date", "Another level", "From an egg", "Not from an egg", "Make it shiny", "Not shiny", "All the forms", "Every legal one", "Clear them all", "Cooking and care",
    };

    /// <summary>What can be done, the way out of trouble first. A deed the page shows elsewhere has no slice.</summary>
    protected override IReadOnlyList<TouchSlice> Slices()
    {
        var slices = new List<TouchSlice>();
        TouchSlice Of(int i)
        {
            var shown = _deeds[i].Shown;
            return new(Words.GetValueOrDefault(shown.Name, shown.Name), shown.Icon, shown.Off ? null : DealtAt(i), shown.Off ? TouchLook.Off : Padded($"act{i}") ? TouchLook.Lit : TouchLook.Cold);
        }
        if (_deeds.FindIndex(d => d.Shown.Name == "Make it legal") is >= 0 and var legal) slices.Add(Of(legal));
        if (_page == 5) slices.AddRange(RibbonSlices());
        for (var i = 0; i < _deeds.Count; i++)
            if (_deeds[i].Shown.Name is not "Make it legal" and var name && !Elsewhere.Contains(name) && !(name == "Make it mine" && _page == 7 && !_stops.ContainsKey("htf"))) slices.Add(Of(i));
        return slices;
    }

    // ── Places ─────────────────────────────────────────────────────────────

    // The pictures are drawn on 360 units: a taller screen gives each row its share of the rest.
    private float V(float y) => 46 + (y - 46) * (_p.Height - 53) / 307;
    private float C(float y) => y * (_p.Height - 55) / 305;
    private float X(float k, float y) => k + _p.E(y);
    private float L(float y, float k = 0) => _p.Card + _p.E(y) + k;
    private float R(float y, float k = 14) => _p.Before(y, k);

    private DialPoint[] Mid1(float from, float to, float top, float bottom)
    {
        float K(float q) => _p.Left + (_p.Right - _p.Left + TouchPage.Gap) * q;
        return _p.Bent(K(from), K(to) - TouchPage.Gap, V(top), V(bottom + TouchPage.Gap) - TouchPage.Gap);
    }

    private DialPoint[] Col(float from, float to, float top, float bottom)
    {
        float Edge(float y, float q) => L(y, 10) + (R(y) - L(y, 10) + TouchPage.Gap) * q;
        return TouchPage.Band(y => Edge(y, from), y => Edge(y, to) - TouchPage.Gap, C(top), C(bottom + TouchPage.Gap) - TouchPage.Gap);
    }

    private static (float Top, float Bottom) Span(DialPoint[] shape) => (shape.Min(q => q.Y), shape.Max(q => q.Y));

    private SKRect CardArea => new(_p.Card - 70, 0, _p.Width + 1, _p.Height + 1);
    private SKRect MidArea => new(0, 40, _p.Card + 14, _p.Height + 1);

    private EditCell? Of(EditScene s, string key) => s.Cells.FirstOrDefault(c => c.Key == key);

    // ── Pieces ─────────────────────────────────────────────────────────────

    private TouchLook Look(string key, bool on = false) => on || Padded(key) || _asked == key || _num == key && key.Length > 0 ? TouchLook.Lit : TouchLook.Cold;

    /// <summary>A name over its value, with a picture at the end; larger when the plate is.</summary>
    private void Field(TouchArt a, DialPoint[] shape, string label, string value, Action? act, TouchLook look = TouchLook.Cold, string? item = null, SpriteLook? mon = null, string? icon = null, SKColor? ink = null, float size = 0, bool faint = false, float inset = 12)
    {
        var t = DialTone.Current;
        var on = look == TouchLook.Lit;
        if (act is null && look == TouchLook.Cold) look = TouchLook.Read;
        a.A.Plate(shape, TouchArt.PlateOf(look), shadow: on);
        var (top, bottom) = Span(shape);
        var m = (top + bottom) / 2;
        var end = item is not null || mon is not null || icon is not null ? 40f : 8;
        if (size == 0) size = bottom - top >= 58 ? 24 : 12;
        var apart = size > 24 ? 20 : size > 12 ? 14 : 9;
        var (l, _) = TouchArt.Across(shape, m - apart);
        a.A.Text(ChipArt.Fit(label, TouchArt.Across(shape, m - apart).Right - l - inset - 6), l + inset, m - apart, on ? t.Ink : TouchArt.Soft, shade: on ? SaveDial.Under : null);
        var low = m + (size > 24 ? 12 : size > 12 ? 9 : 9);
        var (l1, r1) = TouchArt.Across(shape, low);
        var (word, fit) = TouchArt.Sized(value, r1 - l1 - inset - end, size);
        a.A.Text(word, l1 + inset, low, on ? t.Ink : faint ? TouchArt.Soft : look == TouchLook.Off ? t.Faint : t.Rim, fit, shade: on ? SaveDial.Under : t.Shade);
        var x = TouchArt.Across(shape, m).Right - 22;
        if (item is not null) _dial.Thing(a, item, x, m, 30);
        else if (mon is { } who) _dial.Small(a, who, x, m);
        else if (icon is not null) SaveDial.Icon(a.A, icon, x, m, on ? t.Ink : ink ?? t.ColdInk, 1);
        if (act is not null && look != TouchLook.Off) a.Hit(shape, act);
    }

    /// <summary>One of the page's cells as a plate: its own words, its own act.</summary>
    // The field whose words are being typed: they stand in the band under it, not here as well.
    private string? _typing;

    private async Task<string?> TypeAsync(string key, string title, string now)
    {
        if (!ByTouch) return await TextPopup.ShowLineAsync(_host, title, "", now);
        _typing = key;
        Build();
        try { return await TextPopup.ShowLineAsync(_host, title, "", now, named: true); }
        finally { _typing = null; if (!_closed) Build(); }
    }

    private static void Typing(TouchArt a, DialPoint[] shape, string word, float inset)
    {
        a.A.Plate(shape, DialPlate.Gloss, shadow: true);
        var (top, bottom) = Span(shape);
        var (left, right) = TouchArt.Across(shape, (top + bottom) / 2);
        var (fit, size) = TouchArt.Sized(word, right - left - inset - 8);
        a.A.Text(fit, left + inset, (top + bottom) / 2, DialTone.Current.Ink, size, shade: SaveDial.Under);
    }

    private void FieldOf(TouchArt a, EditScene s, string key, DialPoint[] shape, string? label = null, float size = 0, Action? act = null, bool bare = false, float inset = 12)
    {
        if (Of(s, key) is not { } cell) return;
        var stop = _stops.GetValueOrDefault(key);
        if (_typing == key) { Typing(a, shape, label ?? cell.Label, inset); return; }
        act ??= stop?.Turn is not null ? Choose(key) : stop?.Activate is not null ? Press1(key) : null;
        Field(a, shape, label ?? cell.Label, cell.Value.Length == 0 ? cell.Note : cell.Value, act, act is null ? TouchLook.Read : Look(key), cell.Item, cell.Look, bare ? null : cell.Icon, cell.Ink, size, inset: inset);
    }

    /// <summary>Who it is, over the card's panel: its colours, and itself as large as there is room.</summary>
    private void Stands(TouchArt a, EditScene s, float panel, float cx, float foot, float wide, float tall, bool tags = false, bool bare = false)
    {
        var types = s.IsEgg ? [] : s.Types.Where(TypeFacts.IsValid).ToList();
        MonCard.Bands(a, types, TouchPage.Band(y => L(y), y => _p.Before(y, 0), -2, panel, 0), _p.Width - 276, 0, MonCard.BehindIt);
        if (tags)
        {
            var y = 10f;
            foreach (var type in types.Take(2)) { a.A.TypeTag(type, L(10, 22), y); y += 17; }
        }
        if (s.IsEgg) _dial.Stand(a, s.Look ?? default, cx, foot, wide, tall, egg: true);
        else if (s.Look is { } look) _dial.Stand(a, look, cx, foot, wide, tall);
        if (!bare) a.Panel(panel);
    }

    private void Plus(TouchArt a, float x, float y, int by, float size = 12, SKTextAlign align = SKTextAlign.Left)
    {
        if (by != 0) a.A.Text(by > 0 ? $"+{by}" : $"{by}", x, y, by > 0 ? Pksm.Legal : TouchArt.DangerInk, size, align, DialTone.Current.Shade);
    }

    /// <summary>The chosen number, as large as it goes, with its two ends: a touch on it writes it.</summary>
    private void NumberCard(TouchArt a, EditScene s)
    {
        var t = DialTone.Current;
        var turn = _stops[_num].Turn!;
        var name = NumberName(s);
        var top = C(210);
        a.Layer("card", (s, _num, "number"), b =>
        {
            Stands(b, s, top, (L(top) + R(top)) / 2 + 40, top - 5, 130, top - 52);
            b.A.Text(name, L(22, 22), 22, TouchArt.Soft, TouchArt.Sized(name, R(22) - L(22, 22)).Size, shade: t.Shade);
            b.A.Text($"of {turn.Most}", L(112, 24), 112, TouchArt.Soft, shade: t.Shade);
            foreach (var (value, i) in new[] { turn.Least, turn.Most }.Distinct().Select((v, i) => (v, i)))
                b.Button(Col(i / 2f, (i + 1) / 2f, 220, 302), value.ToString(CultureInfo.InvariantCulture), null, Go(value), size: 36);
        }, CardArea);
        Big(a, $"{_live ?? turn.Now!()}", 74, name);
    }

    /// <summary>The number itself, over the card: it goes with the thumb.</summary>
    private void Big(TouchArt a, string value, float y, string name, float at = 24)
    {
        var t = DialTone.Current;
        a.A.Text(value, L(y, at), y, t.Rim, 48, shade: t.Shade);
        a.Hit(new SKRect(L(y, at - 6), y - 27, L(y, at + 6) + MathF.Max(48, ChipArt.Measure(value, 48)), y + 27), WriteNumber(name));
    }

    private string NumberName(EditScene s) => _num switch
    {
        "level" => "Level", "metlv" => "Met level", "cycles" => "Cycles left", "otf" or "htf" or "friendship" => "Friendship", "dynamax" => "Dynamax Level", "date-met" or "date-egg" => _part switch { 0 => "Month", 1 => "Day", _ => "Year" },
        ['i' or 'e', 'v', >= '0' and <= '5'] => $"{StatNames[_num[2] - '0']} {(_tune is { } tune ? _num[0] == 'i' ? tune.Iv : tune.Ev : "")}",
        [.., >= '0' and <= '5'] when _num.StartsWith("av", StringComparison.Ordinal) || _num.StartsWith("gv", StringComparison.Ordinal) => StatNames[_num[2] - '0'],
        _ => Of(s, _num) is { Label.Length: > 0 } cell ? cell.Label : _stops.GetValueOrDefault(_num)?.Told ?? "",
    };

    /// <summary>A long number by its digits, in place of the card and of what the right thumb had.</summary>
    private void Digits(TouchArt a, Writing writing)
    {
        var t = DialTone.Current;
        a.Layer("card", (writing, writing.Pad.Text), b =>
        {
            b.Panel(70, false);
            var room = _p.Width - 34 - L(30, 14) - ChipArt.Measure(writing.Pad.Text, writing.Pad.Text.Length > 6 ? 36 : 48);
            var (name, size) = TouchArt.Sized(writing.Title, room);
            b.A.Text(name, L(30, 14), 30, TouchArt.Soft, size, shade: t.Shade);
            b.A.Text(writing.Pad.Text, _p.Width - 18, 34, t.Rim, writing.Pad.Text.Length > 6 ? 36 : 48, SKTextAlign.Right, t.Shade);
        }, CardArea);
        writing.Pad.Paint(a, y => L(y, 10), _ => _p.Width - 10, 78, _p.Height - 54);
        a.Ends("Undo", Seeing(() => _writing = null), "Done", () => Safely(() =>
        {
            if (!ReferenceEquals(_writing, writing)) return;
            _writing = null;
            writing.Keep((int)Math.Clamp(writing.Pad.Value, writing.Least, writing.Most));
            if (!_closed && !_busy) Build();
        }), wheel: false);
    }

    private TouchList List(string name) => _lists.TryGetValue(name, out var list) ? list : _lists[name] = new(_host.Dispatcher);
}
