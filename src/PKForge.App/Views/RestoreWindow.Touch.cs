using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>For two thumbs, the same page as the game's card has: what goes with the chosen point struck out over it, and the save as it was then.</summary>
internal sealed partial class RestoreWindow
{
    private const float RowsLeft = 70, RowPitch = 45;

    // By the point's id: what the save held.
    private readonly Dictionary<string, RestoreState?> _then = new(StringComparer.Ordinal);
    private RestoreState? _nowRead;
    private bool _reading;
    private int _read;
    private TouchList? _rowList;
    private string _seen = "";

    /// <summary>Reads the save at each point, the chosen one first.</summary>
    private async void ReadStates()
    {
        if (!ByTouch) return;
        _nowRead ??= _points.Now();
        if (_reading) return;
        _reading = true;
        try
        {
            while (!_closed && (Chosen is { } on && !_then.ContainsKey(on.Info.BackupId) ? on : _points.Backups.FirstOrDefault(row => !_then.ContainsKey(row.Info.BackupId))) is { } next)
            {
                _then[next.Info.BackupId] = await _points.ThenAsync(next.Info);
                _read++;
                if (!_closed && Chosen?.Info.BackupId == next.Info.BackupId) Show();
            }
        }
        // async void: without it the page only says less.
        catch (Exception error) when (error is not OutOfMemoryException) { AppLog.Warn("restore", $"The restore points could not be read: {error.Message}"); }
        finally { _reading = false; }
    }

    protected override void PaintTouch(TouchArt a, EditScene s)
    {
        a.Ground();
        var p = a.P;
        var filters = _points.Filters;
        var rows = _points.Backups;
        a.Layer("points-top", (rows.Count, _page, string.Join('|', filters.Select(f => $"{f.Label}{f.Count}"))), b =>
        {
            var end = b.Title("Restore points", 62, filters.Count > 2 ? 150 : 480);
            if (filters.Count > 2) b.Tabs(MathF.Max(end + 14, 216), p.Width - 4, [.. filters.Select(f => f.PinnedOnly ? "Kept" : f.Label)], _points.FilterIndex,
                i => Safely(() => { if (i < Pages.Count) TurnPage(i); }), [.. filters.Select(f => f.Count.ToString(CultureInfo.InvariantCulture))]);
        }, new(0, 0, p.Width + 1, 47));
        if (Chosen is not { } on)
        {
            var y = p.Cy - 9;
            foreach (var line in TouchArt.Words(s.Empty ?? "", 420, 3)) { a.A.Text(line, p.Width / 2, y, DialTone.Current.Value, align: SKTextAlign.Center, shade: DialTone.Current.Shade); y += 18; }
            a.Back(GoesBack);
            return;
        }
        var undone = _points.Since(on).Select(row => row.Info.BackupId).ToHashSet();
        var chosen = At("r") ?? 0;
        var right = p.Card - 8;
        var fits = rows.Count * RowPitch <= p.Height - 48;
        var list = new TouchRows(RowsLeft, right, 48, p.Height, rows.Count, RowPitch, i => (rows[i], i == chosen, i < chosen), (b, i, y) =>
        {
            var row = rows[i];
            var shape = p.Bent(RowsLeft, fits ? right : right - TouchList.ThumbRoom, y, y + 42);
            var tale = _points.TaleOf(row.Info);
            RestorePieces.Row(b, row.Info, tale, shape, i == chosen ? TouchLook.Lit : TouchLook.Cold, i != chosen && undone.Contains(row.Info.BackupId), (left, m) => Face(b, tale.Look, tale.IsEgg, left + 26, m));
            if (i != chosen) b.Hit(shape, () => Safely(() => { if (i < rows.Count && rows[i].Info.BackupId == row.Info.BackupId) { Aim($"r{i}"); ReadStates(); } }));
        });
        _rowList ??= new(_host.Dispatcher);
        if (_seen != on.Info.BackupId) _rowList.Reveal(list, chosen);
        _seen = on.Info.BackupId;
        _rowList.Paint(a, list);
        var known = _then.TryGetValue(on.Info.BackupId, out var state);
        a.Layer("point", (on, state, known, _nowRead, undone.Count, _status), b => RestorePieces.Side(b, on.Info, known, state, _nowRead, undone.Count, top => Team(b, state!, top),
            Doing(() => _points.TogglePinAsync(on)), known && state is null ? null : Doing(() => GoBackAsync(on.Info)), _status), new(p.Card - 64, 44, p.Width + 1, p.Height + 1));
        a.Back(GoesBack);
    }

    private void Team(TouchArt b, RestoreState state, float top)
    {
        var from = b.P.Card + 10 + b.P.E(top + 20);
        var each = (b.P.Width - 16 - b.P.Card - b.P.E(top + 20)) / 6;
        for (var i = 0; i < Math.Min(6, state.Team.Count); i++) Face(b, state.Team[i].Look, state.Team[i].IsEgg, from + each * (i + .5f), top + 20);
    }

    private void Face(TouchArt b, SpriteLook? look, bool egg, float x, float y)
    {
        if (egg) EggSprite.Draw(b.A.Canvas, SKRect.Create(x - 12, y - 14, 24, 28));
        else if (look is { } who) _dial.Small(b, who, x, y);
    }
}
