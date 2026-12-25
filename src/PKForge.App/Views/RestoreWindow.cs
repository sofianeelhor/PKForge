using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>
/// The open save's restore points: the kinds of change on the disc, the points newest first, and at
/// the right what going back would undo.
/// </summary>
internal sealed partial class RestoreWindow : DialWindow
{
    private readonly BackupHistoryViewModel _points;
    private string _status = "";

    public static async Task ShowAsync(Grid host, ISpriteService sprites)
    {
        var points = IPlatformApplication.Current!.Services.GetRequiredService<BackupHistoryViewModel>();
        await points.LoadCommand.ExecuteAsync(null);
        await new RestoreWindow(host, sprites, points).Completion;
    }

    private RestoreWindow(Grid host, ISpriteService sprites, BackupHistoryViewModel points) : base(host, sprites)
    {
        _points = points;
        _points.ActionReported += Report;
        _cursor = "r0";
        Open();
        ReadStates();
    }

    private void Report(string outcome) => _status = outcome;

    protected override void Closing()
    {
        _points.ActionReported -= Report;
        _rowList?.Free();
    }

    protected override IReadOnlyList<(string Name, string Icon)> Pages =>
        [.. _points.Filters.Select(f => f.PinnedOnly ? ("Kept", "px_preset") : f.Kind is { } kind ? (Short(kind), IconOf(kind)) : ("All", "px_all"))];

    private static string Short(RestorePointKind kind) => kind switch
    {
        RestorePointKind.New => "New",
        RestorePointKind.Transfer => "Sent",
        RestorePointKind.Restore => "Restored",
        RestorePointKind.Release => "Released",
        RestorePointKind.Edit => "Edited",
        RestorePointKind.Move => "Moved",
        RestorePointKind.Snapshot => "Snapshot",
        _ => RestorePoints.Label(kind),
    };

    private static string IconOf(RestorePointKind kind) => kind switch
    {
        RestorePointKind.Edit => "art_edit",
        RestorePointKind.Move => "px_move",
        RestorePointKind.New => "px_create",
        RestorePointKind.Release => "art_release",
        RestorePointKind.Transfer => "art_bank",
        RestorePointKind.Items => "art_bag",
        RestorePointKind.World => "art_origin",
        RestorePointKind.Restore => "art_reset",
        RestorePointKind.Snapshot => "px_file",
        _ => "art_info",
    };

    private RestorePointRow? Chosen => At("r") is { } i && i < _points.Backups.Count ? _points.Backups[i] : null;

    // For the fingers the corner's plate is the way back: this one says what it does.
    private string Back => ByTouch ? "Restore" : "Go back";

    protected override void Lay()
    {
        _page = _points.FilterIndex;
        var rows = _points.Backups;
        var now = DateTimeOffset.Now;
        Many("r", rows.Count, 1, 44, Foot, 37, i =>
        {
            var row = rows[i];
            return (Cell("", EditKind.Line) with { Value = row.Title, Small = true, Note = RestorePoints.When(row.Info.CreatedUtc, now), Icon = IconOf(row.Kind), End = row.Pinned ? "Kept" : "" },
                new Stop(() => GoBackAsync(row.Info), row.Title, "", Verb: Back));
        });
        if (rows.Count == 0) _empty = "Nothing to go back to yet. PKForge keeps a point before every change.";
        if (Chosen is not { } on) return;
        Do(Back, "art_reset", () => GoBackAsync(on.Info));
        Do(on.Pinned ? "Don't keep it" : "Keep this point", "px_preset", () => _points.TogglePinAsync(on), "Y", on.Pinned ? "Don't keep" : "Keep");
    }

    protected override EditScene Dress(EditScene scene)
    {
        var note = "";
        if (Chosen is { } on)
        {
            var undone = _points.Since(on);
            note = undone.Count == 1 ? $"Undoes:\n{Cut(on.Title)}" : $"Undoes {undone.Count} changes:\n{string.Join('\n', undone.Take(undone.Count > 5 ? 4 : 5).Select(r => Cut(r.Title)))}{(undone.Count > 5 ? $"\nand {undone.Count - 4} more" : "")}";
        }
        var count = _points.Backups.Count;
        return scene with
        {
            Title = "Restore points", Aside = count == 0 ? "" : $"{count} {(count == 1 ? "point" : "points")}",
            Emblem = "art_reset", Name = Chosen is { } at ? Kit.Tidy(RestorePoints.When(at.Info.CreatedUtc, DateTimeOffset.Now)) : "Restore", Note = note,
            Told = _status.Length > 0 ? _status : scene.Told, More = _status.Length > 0 ? "" : scene.More,
        };
    }

    // Where it was is told in the list; here, what it was.
    private static string Cut(string title)
    {
        var end = title.IndexOfAny(['(', ':']);
        return ChipArt.Fit(end > 3 ? title[..end].Trim() : title, 168);
    }

    protected override void Aimed()
    {
        _status = "";
        if (ActOf(_cursor) is null) Build();
    }

    protected override void TurnPage(int page)
    {
        _status = "";
        _points.SelectFilter(page);
        base.TurnPage(_points.FilterIndex);
        ReadStates();
    }

    private async Task GoBackAsync(BackupInfo point)
    {
        if (!await RestoreQuestions.ConfirmAsync(_host, _points, point)) return;
        await _points.RestoreAsync(point);
        Changed = true;
        (_cursor, _spot, _row) = ("r0", "r0", 0);
        _nowRead = null;
        ReadStates();
    }
}
