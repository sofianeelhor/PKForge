using PKForge.App.Services;
using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>One choice of a <see cref="ChipMenu"/>. <paramref name="Note"/> says what it does when its name does not.</summary>
internal sealed record ChipItem(string Id, string Label, string? Value = null, string? Note = null);

/// <summary>One kind of choices, under its name.</summary>
internal sealed record ChipColumn(string Head, IReadOnlyList<ChipItem> Items, string? Under = null);

/// <summary>
/// A menu that opens where the Pokémon's file is, so the box stays in sight: every choice at once,
/// a column for each kind, two presses at most to any of them.
/// </summary>
internal sealed class ChipMenu
{
    private readonly TaskCompletionSource<ChipItem?> _chosen = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public IReadOnlyList<ChipColumn> Columns { get; }
    /// <summary>Names of the rows, for a menu that crosses two questions (what, and as what).</summary>
    public IReadOnlyList<string>? Rows { get; init; }
    public float Top { get; init; } = 184;
    public float RowHeight { get; init; } = 32;
    /// <summary>Its name, over it on the page for two thumbs.</summary>
    public string? Title { get; init; }
    /// <summary>A line at the foot while the cursor's choice has none of its own.</summary>
    public string? Note { get; init; }
    /// <summary>What A does, said in the bar at the page's foot.</summary>
    public Func<ChipItem, string>? Verbs { get; init; }
    public string Verb => Verbs?.Invoke(Current) ?? "Choose";
    public int Column { get; private set; }
    public int Row { get; private set; }
    /// <summary>Steps on every change: what is drawn follows it.</summary>
    public int Version { get; private set; }

    public ChipMenu(IReadOnlyList<ChipColumn> columns, int column = 0, int row = 0)
    {
        Columns = columns;
        (Column, Row) = (column, row);
    }

    /// <summary>What was chosen; null when the menu was closed.</summary>
    public Task<ChipItem?> Chosen => _chosen.Task;

    public ChipItem Current => Columns[Column].Items[Row];

    public void Close(ChipItem? with = null) => _chosen.TrySetResult(with);

    public void Point(int column, int row)
    {
        (Column, Row) = (column, row);
        Version++;
    }

    public bool OnPadButton(PadButton button)
    {
        switch (button)
        {
            case PadButton.Up: Point(Column, (Row + Columns[Column].Items.Count - 1) % Columns[Column].Items.Count); break;
            case PadButton.Down: Point(Column, (Row + 1) % Columns[Column].Items.Count); break;
            case PadButton.Left or PadButton.Right:
                var next = (Column + (button == PadButton.Left ? Columns.Count - 1 : 1)) % Columns.Count;
                Point(next, Math.Min(Row, Columns[next].Items.Count - 1));
                break;
            case PadButton.A: Close(Current); break;
            // The key that opened it closes it.
            case PadButton.B or PadButton.X or PadButton.Start or PadButton.Select: Close(); break;
        }
        return true;
    }

    public void Paint(ChipArt a)
    {
        BankChip.Slab(a, Top, 331, cut: false);
        if (Rows is null) Table(a);
        else Crossed(a);
        if ((Current.Note ?? Note) is { } note) a.Text(ChipArt.Fit(note, a.Page.Width - a.Page.File(320) - 24), a.Page.File(321) + 16, 320, a.T.Soft);
    }

    private void Table(ChipArt a)
    {
        var (page, t) = (a.Page, a.T);
        var headed = Columns.Any(c => c.Head.Length > 0);
        var top = Top + (headed ? 24 : 10);
        var widths = Columns.Select(c => MathF.Max(ChipArt.Measure(c.Head), c.Items.Max(i => ChipArt.Measure(i.Label) + (i.Value is null ? 0 : ChipArt.Measure(i.Value) + 6))) + 9).ToArray();
        var room = page.Width - page.File(top) - 14 - 2 * Columns.Count;
        var more = (room - widths.Sum()) / widths.Length;
        for (var i = 0; i < widths.Length; i++) widths[i] = MathF.Floor(widths[i] + more);
        var off = 0f;
        for (var c = 0; c < Columns.Count; c++)
        {
            var w = widths[c];
            float X(float y) => page.File(y) + 12 + off;
            var here = c == Column;
            if (Columns[c].Head.Length > 0) a.Text(Columns[c].Head, X(Top + 13) + 5, Top + 13, here ? t.Ink : t.Soft);
            for (var r = 0; r < Columns[c].Items.Count; r++)
            {
                var item = Columns[c].Items[r];
                var y = top + r * RowHeight;
                var h = RowHeight - 2;
                var on = here && r == Row;
                a.Plate(X(y), X(y) + w, y, y + h, on, near: here);
                var m = y + h / 2 - (on ? 1 : 0);
                a.Text(ChipArt.Fit(item.Label, w - 6 - (item.Value is null ? 0 : ChipArt.Measure(item.Value) + 5)), X(m) + 5, m, on ? t.OnInk : t.Ink);
                if (item.Value is { } value) a.Text(value, X(m) + w - 5, m, on ? t.OnInk : t.Soft, align: SKTextAlign.Right);
                a.Hits.Add(new ChipHit("menu", c * 100 + r, X(y), X(y) + w, y, y + RowHeight));
            }
            off += w + 2;
        }
    }

    /// <summary>What on one side, as what along the top.</summary>
    private void Crossed(ChipArt a)
    {
        var (page, t) = (a.Page, a.T);
        const float first = 92;
        var w = MathF.Min(110, MathF.Floor((page.Width - page.File(Top + 38) - 12 - first - 14) / Columns.Count));
        for (var c = 0; c < Columns.Count; c++)
        {
            var x = page.File(Top + 18) + 118 + c * (w + 2);
            a.Text(Columns[c].Head, x, Top + 13, c == Column ? t.Ink : t.Soft);
            if (Columns[c].Under is { } under) a.Text(under, x - 4, Top + 27, t.Soft);
        }
        for (var r = 0; r < Rows!.Count; r++)
        {
            var y = Top + 38 + r * 34;
            var x = page.File(y) + 12;
            a.Slab(x, x + first, y, y + 32, r == Row ? t.Mid : PksmPaint.Mix(t.Panel, t.Plate, 0.8f));
            var m = y + 16;
            a.Text(ChipArt.Fit(Rows[r], first - 10), page.File(m) + 18, m);
            for (var c = 0; c < Columns.Count; c++)
            {
                var on = (r, c) == (Row, Column);
                var at = x + first + 4 + c * (w + 2);
                a.Plate(at, at + w, y, y + 32, on, near: true);
                a.Text(Columns[c].Items[r].Label, at - 16f / 3 + w / 2, m - (on ? 2 : 0), on ? t.OnInk : t.Soft, on ? 24 : 12, SKTextAlign.Center);
                a.Hits.Add(new ChipHit("menu", c * 100 + r, at, at + w, y, y + 34));
            }
        }
    }
}
