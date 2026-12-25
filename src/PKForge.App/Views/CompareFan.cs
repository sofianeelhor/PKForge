using PKForge.App.Services;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>
/// Three to six Pokémon as a fan of cards around half a wheel: each card is as long as its value on
/// the chosen row, the best one on top. The hub holds the chosen one's own values, and a row of the
/// hub is what everybody is ranked on. Those to keep are pulled out of the fan.
/// </summary>
internal sealed partial class CompareFan : DialScreen<CompareAnswer>
{
    private readonly CompareTable _table;
    private MonLineup _model;
    private ComparePage _page;
    private int _chosen;
    private readonly HashSet<int> _kept;

    // The six stats and their total are the same rows on every page of numbers; each page of words has its own.
    private int _stat = 6;
    private readonly Dictionary<ComparePage, int> _row = [];

    // Who stands where, from the best to the last. A page of words ranks nobody: they stay as they were.
    private int[] _order;

    public static async Task<CompareAnswer?> ShowAsync(Grid host, ISpriteService sprites, CompareTable table, CompareStart start)
    {
        var fan = new CompareFan(host, sprites, table, start);
        fan.Open();
        if (!start.Again) fan.Move(Motion.Enter, 0.62f);
        return await fan.Completion;
    }

    private CompareFan(Grid host, ISpriteService sprites, CompareTable table, CompareStart start) : base(host, sprites)
    {
        (_table, _model) = (table, MonLineup.Build([.. table.Entries.Select(e => e.Summary)], table.OneLevel));
        _page = _model.Pages.Contains(start.Page) ? start.Page : ComparePage.IVs;
        _kept = [.. start.Kept ?? []];
        _order = [.. (OnNumbers ? Numbers : _model[ComparePage.IVs].Numbers[6]).Order];
        // The best one is chosen first; after an action, the one it was about.
        _chosen = start is { Again: false, Side: 0 } ? _order[0] : Math.Clamp(start.Side, 0, Count - 1);
        _was = _goal = Goal();
        _faces = _wereFaces = Faces();
        _wasChosen = _chosen;
        table.Changed += Reread;
    }

    protected override void Closing() => _table.Changed -= Reread;

    private void Reread()
    {
        _model = MonLineup.Build([.. _table.Entries.Select(e => e.Summary)], _table.OneLevel);
        // The cards may say something else now, and stand higher or lower for it.
        if (Faces().SequenceEqual(_faces)) Redraw();
        else Move(Motion.Ease, 0.32f);
    }

    // ── What is shown ──────────────────────────────────────────────────────

    private int Count => _model.Mons.Count;
    private MonSummary Mon => _model.Mons[_chosen];
    private static bool Counts(ComparePage page) => page is ComparePage.IVs or ComparePage.EVs or ComparePage.Stats or ComparePage.Base;
    private bool OnNumbers => Counts(_page);

    /// <summary>The row everybody is ranked on, on a page of numbers.</summary>
    private LineupRow Numbers => _model[_page].Numbers[_stat];

    private int Row
    {
        get => OnNumbers ? _stat : Math.Min(_row.GetValueOrDefault(_page), Rows - 1);
        set { if (OnNumbers) _stat = value; else _row[_page] = value; }
    }

    private int Rows => OnNumbers ? 7 : _page == ComparePage.Moves ? 4 : _model[_page].Words.Count;

    private SummaryMove? MoveAt(int row) => Mon.AllMoves.ElementAtOrDefault(row);

    /// <summary>What stands on one's ring.</summary>
    private string Value(int mon) => OnNumbers ? MonComparison.Said(Numbers.Values[mon])
        : _page == ComparePage.Moves ? MoveAt(Row) is not { } move ? MonComparison.Missing : _model.Knows(mon, move) ? "Yes" : "No"
        : _model[_page].Words[Row].Values[mon];

    /// <summary>On a page of words: it has what the chosen one has.</summary>
    private bool Alike(int mon) => _page == ComparePage.Moves ? MoveAt(Row) is { } move && _model.Knows(mon, move) : _model[_page].Words[Row].Same(mon, _chosen);

    private float LengthOf(int mon)
    {
        if (OnNumbers) return Numbers.Length(mon);
        var alike = Enumerable.Range(0, Count).Count(Alike);
        return alike == 0 || alike == Count ? 0.55f : Alike(mon) ? 1 : 0;
    }

    /// <summary>Its box; and what keeps it, when that isn't the page underneath.</summary>
    private string Where(int mon) => _table.Elsewhere(mon) is not null ? _table.Entries[mon].Where
        : _table.Entries[mon].Where is var where && where.IndexOf(", ", StringComparison.Ordinal) is >= 0 and var cut ? where[(cut + 2)..] : where;

    protected override IReadOnlyList<(string Key, string Text)> Keys
    {
        get
        {
            if (_asking is { } asking) return [("A", "Choose"), ("B", asking.Done ? "Back" : "Close")];
            var keys = new List<(string, string)> { ("A", "Summary") };
            if (Actions().Count > 0) keys.Add(("X", "Actions"));
            keys.Add(("Y", _kept.Contains(_chosen) ? "Don't keep" : "Keep"));
            keys.Add(("LR", "Page"));
            if (_kept.Count > 0) keys.Add(("+", "Done"));
            keys.Add(("B", "Back"));
            return keys;
        }
    }

    protected override (string Who, string More, bool Bad) Told => _asking is { Done: false } ? (MonComparison.NameOf(Mon), "", false)
        : _kept.Count > 0 ? ($"{_kept.Count} to keep", _asking?.Stays ?? "", false) : (_model.Named, More(), false);

    private string More() => _page switch
    {
        ComparePage.IVs or ComparePage.EVs when !_model[_page].OneScale => "Not the same scale",
        ComparePage.Stats => _model.StatsLevel is { } level ? $"All at Lv. {level}" : "Each at its own level",
        ComparePage.IVs or ComparePage.EVs or ComparePage.Base => "",
        _ => _model.Shared(_page, Row, _chosen),
    };

    // ── What the player does ───────────────────────────────────────────────

    private void Turn(ComparePage page)
    {
        if (page == _page) return;
        var before = _order;
        _page = page;
        if (OnNumbers) _order = [.. Numbers.Order];
        Follow(before, turned: true);
    }

    /// <summary>The cards change their places behind each other; when none does, only their lengths change.</summary>
    private void Follow(int[] before, bool turned = false)
    {
        var same = _order.SequenceEqual(before);
        Move(same ? Motion.Ease : Motion.Fold, same ? 0.3f : 0.6f, turned);
    }

    private void Step(int by)
    {
        var pages = _model.Pages.ToList();
        Turn(pages[(pages.IndexOf(_page) + by + pages.Count) % pages.Count]);
    }

    /// <summary>Ranks everybody on another row; on a page of words, another thing they may share.</summary>
    private void Rank(int row)
    {
        if (row == Row || row < 0 || row >= Rows) return;
        if (_page == ComparePage.Moves && MoveAt(row) is null) return;
        var before = _order;
        Row = row;
        if (OnNumbers) _order = [.. Numbers.Order];
        Follow(before);
    }

    private void Choose(int mon)
    {
        if (mon == _chosen) return;
        (_wasChosen, _chosen) = (_chosen, mon);
        // The next one may know fewer moves.
        if (_page == ComparePage.Moves && MoveAt(Row) is null) _row[_page] = 0;
        Move(Motion.Choose, 0.4f);
    }

    /// <summary>The next card to the left or right; the fan has two ends.</summary>
    private void Beside(int by)
    {
        var seats = MonLineup.Seats(Count);
        var seat = seats[Array.IndexOf(_order, _chosen)] + by;
        if (seat < 0 || seat >= Count) return;
        Choose(_order[seats.ToList().IndexOf(seat)]);
    }

    private void Keep(int mon)
    {
        if (!_kept.Remove(mon)) _kept.Add(mon);
        Move(Motion.Ease, 0.32f);
    }

    private void Summary() => Run(async () =>
    {
        // L and R there go from the best to the last, as they stand here.
        var seen = await _table.SummaryAsync(_chosen, _order);
        if (seen != _chosen) Choose(seen);
    });

    protected override object CursorState => (_page, _chosen, Row, _asking?.Row, _deeds?.Hot);

    protected override void Press(PadButton button)
    {
        if (ByTouch && PressTouch(button)) return;
        if (_asking is not null) { PressAsk(button); return; }
        switch (button)
        {
            case PadButton.A: Summary(); break;
            case PadButton.B: Leave(); break;
            case PadButton.X: AskActions(); break;
            case PadButton.Y: Keep(_chosen); break;
            case PadButton.Start: AskDone(); break;
            case PadButton.L: Step(-1); break;
            case PadButton.R: Step(1); break;
            case PadButton.Left: Beside(-1); break;
            case PadButton.Right: Beside(1); break;
            case PadButton.Up: Rank(Row - 1); break;
            case PadButton.Down: Rank(Row + 1); break;
        }
    }

    // ── Movement ───────────────────────────────────────────────────────────

    private enum Motion { Ease, Choose, Fold, Enter }

    /// <summary>Everything that moves, at one moment: a change starts from wherever the last one had come to.</summary>
    /// <param name="Seat">Its place around the wheel, from the left.</param>
    /// <param name="Out">How far it is pulled out of the fan, to be kept.</param>
    /// <param name="Fold">1: all the cards behind each other, on top.</param>
    /// <param name="Sunk">1: the wheel is under the page's foot.</param>
    /// <param name="Broad">1: the ring is the broad one words need.</param>
    /// <param name="Values">The chosen one's seven numbers, and how full their bars are.</param>
    private sealed record Pose(float[] Seat, float[] Length, float[] Open, float[] Out, float Fold, float Sunk, float Row, float Broad, float[] Values, float[] Bars);

    /// <summary>What a card's ring says: its value, and whether that is the best one, or what the chosen one has too.</summary>
    private readonly record struct Face(string Text, bool Won, bool Alike);

    private Pose _was, _goal;
    private Motion _motion;
    private Face[] _faces, _wereFaces;
    private int _wasChosen;

    private Face[] Faces() => [.. Enumerable.Range(0, Count).Select(i => new Face(Value(i), OnNumbers ? Numbers.Best(i) : i == _chosen, !OnNumbers && Alike(i)))];

    private Pose Goal()
    {
        var seats = MonLineup.Seats(Count);
        var at = new float[Count];
        for (var place = 0; place < Count; place++) at[_order[place]] = seats[place];
        float[] Each(Func<int, float> of) => [.. Enumerable.Range(0, Count).Select(of)];
        var rows = OnNumbers ? _model[_page].Numbers : [];
        return new(at, Each(LengthOf), Each(i => i == _chosen ? 1 : 0), Each(i => _kept.Contains(i) ? 1 : 0), 0, 0, Row, OnNumbers ? 0 : 1,
            [.. rows.Select(r => (float)(r.Values[_chosen] ?? 0))], [.. rows.Select(r => r.Fraction(_chosen))]);
    }

    /// <param name="turned">Another page: its rows are other rows, the lit one doesn't slide between them.</param>
    private void Move(Motion motion, float seconds, bool turned = false)
    {
        _was = motion == Motion.Enter ? _goal with { Fold = 1, Sunk = 1 } : Now();
        _goal = Goal();
        if (turned && !(OnNumbers && _was.Values.Length > 0)) _was = _was with { Row = _goal.Row };
        if (_was.Values.Length != _goal.Values.Length) _was = _was with { Values = _goal.Values, Bars = _goal.Bars };
        (_wereFaces, _faces) = (_faces, Faces());
        _motion = motion;
        Play("move", seconds);
        Redraw();
    }

    private Pose Now()
    {
        var q = At("move");
        if (q >= 1) return _goal;
        var ease = q * q * (3 - 2 * q);
        var settle = DialShapes.Settle(q);
        var late = _motion is Motion.Fold && q <= 0.45f ? 0f : 1f;
        float[] Mix(float[] from, float[] to, Func<float, float, float> how) => [.. from.Select((v, i) => how(v, to[i]))];
        return new(
            _motion == Motion.Fold ? late > 0 ? _goal.Seat : _was.Seat : Mix(_was.Seat, _goal.Seat, (a, b) => DialShapes.Between(a, b, settle)),
            Mix(_was.Length, _goal.Length, (a, b) => DialShapes.Between(a, b, _motion == Motion.Fold ? ease : settle)),
            Mix(_was.Open, _goal.Open, (a, b) => DialShapes.Between(a, b, settle)),
            Mix(_was.Out, _goal.Out, (a, b) => a == b ? b : DialShapes.Between(a, b, b > a ? DialShapes.Spring(q) : settle)),
            _motion switch
            {
                Motion.Fold when q <= 0.45f => DialShapes.Between(_was.Fold, 1, q / 0.45f * (q / 0.45f)),
                Motion.Fold => 1 - DialShapes.Settle((q - 0.45f) / 0.55f),
                Motion.Enter => 1 - DialShapes.Settle((q - 0.35f) / 0.65f),
                _ => DialShapes.Between(_was.Fold, 0, settle),
            },
            _motion == Motion.Enter ? 1 - DialShapes.Settle(q / 0.5f) : DialShapes.Between(_was.Sunk, 0, settle),
            DialShapes.Between(_was.Row, _goal.Row, DialShapes.Settle(q * 2.4f)),
            DialShapes.Between(_was.Broad, _goal.Broad, settle),
            Mix(_was.Values, _goal.Values, (a, b) => DialShapes.Between(a, b, settle)),
            Mix(_was.Bars, _goal.Bars, (a, b) => DialShapes.Between(a, b, settle)));
    }
}
