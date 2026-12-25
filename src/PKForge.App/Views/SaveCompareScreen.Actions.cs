using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>What can be done with the Pokémon in front, then with its file: rows that leave from the wheel's rim.</summary>
internal sealed partial class SaveCompareScreen
{
    /// <param name="Note">What it does here, or why it can't be done.</param>
    /// <param name="Why">The whole reason, when the note only has room for its beginning.</param>
    /// <param name="Can">False: it is shown, and choosing it says why not.</param>
    private sealed record Row(string Name, string Icon, Action Act, string? Note = null, string? Why = null, bool Can = true, bool OfFile = false, SpriteLook? With = null);

    private IReadOnlyList<Row>? _rows, _shut;
    private int _row;

    private static T? Service<T>() where T : class => IPlatformApplication.Current?.Services.GetService<T>();

    private void ShowRows()
    {
        (_rows, _row, _shut) = (RowsNow(), 0, null);
        MenuSounds.Play(MenuSound.Open);
        Play("rows", RowsTime);
        Redraw();
    }

    private void CloseRows()
    {
        (_shut, _rows) = (_rows, null);
        MenuSounds.Closed(this);
        Play("rows", RowsTime * 0.8f);
        Redraw();
    }

    /// <summary>What the open rows say may have changed: they are made again, on the same one.</summary>
    private void Reread()
    {
        if (_rows is not { } were) return;
        var now = RowsNow();
        var at = now.FindIndex(row => row.Icon == were[_row].Icon);
        (_rows, _row) = (now, at >= 0 ? at : Math.Min(_row, now.Count - 1));
    }

    private List<Row> RowsNow()
    {
        var rows = new List<Row>(6);
        var (mine, other) = (_pair[_focus], _pair[1 - _focus]);
        if (_pair.Shape is Shape.Linked or Shape.Apart && mine is { Mon: { } mon, Read: not null })
        {
            if (other.Read is { } target) rows.Add(BringRow(mon, target, other.Name));
            if (Across(mon) is { } with) rows.Add(new("Compare", "range", () => Run(CompareAsync), $"With {NameOf(with)} in {other.Name}", With: with.Slot.Look));
        }
        rows.Add(new("Open", "game", () => Leave(new SaveCompareAnswer(_pair[_focus].Row, _wrote)), OfFile: true));
        rows.Add(new("Snapshot", "kept", () => Run(SnapshotAsync), OfFile: true));
        if (_restorePoints is not null) rows.Add(new("Restore points", "history", () => Run(RestorePointsAsync), OfFile: true));
        var shown = mine.Row.Entry.OnShelf;
        rows.Add(new(shown ? "Hide from Home" : "Show on Home", shown ? "hide" : "show", () => Run(ShelveAsync), OfFile: true));
        return rows;
    }

    private Row BringRow(RosterMon mon, ReadSave target, string name)
    {
        const string bring = "Bring it over", icon = "send";
        Row No(string note, string? why = null) => new(bring, icon, () => { }, note, why, Can: false);
        if (HardcoreMode.Blocks(SaveAction.Duplicate, out var status)) return No(status.TrimEnd('.'));
        if (_saves.WhyReadOnly(target) is { } refused) return No($"{name} is read-only", refused);
        if (!SlotPlanning.FreeSlotsFrom(target.Snapshot.Slots, null).Any()) return No($"No free slot in {name}");
        var known = _pair.Met?.InBoth.Any(two => ReferenceEquals(_focus == 0 ? two.First : two.Second, mon)) == true;
        return new(bring, icon, () => Run(BringAsync),
            known ? $"{name} already has it" : Partner(_pair, _focus, mon) is not null ? $"{name} will have both" : $"A copy goes to {name}");
    }

    /// <summary>Who a Pokémon is compared with: its other self, else the one in front on the other wheel.</summary>
    private RosterMon? Across(RosterMon mon) => Partner(_pair, _focus, mon) ?? _pair[1 - _focus].Mon;

    private void PressRows(PadButton button)
    {
        switch (button)
        {
            case PadButton.A: Choose(_row); break;
            case PadButton.B: CloseRows(); break;
            case PadButton.Up: Pick(_row - 1); break;
            case PadButton.Down: Pick(_row + 1); break;
        }
    }

    private void Pick(int row)
    {
        _row = RimTurn.IndexOf(row, _rows!.Count);
        Redraw();
    }

    private void Choose(int row)
    {
        // The finger may land where a row was the moment before.
        if (_rows is not { } rows || row >= rows.Count) return;
        _row = row;
        var chosen = rows[row];
        if (chosen.Can) chosen.Act();
        else if (chosen.Why is { } why) Run(() => PadMenu.ShowAsync(Host, chosen.Note!, why, "OK"));
        else Tell(chosen.Note!, NoticeTone.Problem);
        Redraw();
    }

    // ── Looking ────────────────────────────────────────────────────────────

    /// <summary>The summary of the Pokémon in front; L and R go along its rim.</summary>
    private async Task LookAsync()
    {
        var (side, rider) = (_focus, _pair[_focus]);
        if (Service<IMonSummaryService>() is not { } summaries || rider.Read is not { } read) return;
        var rim = rider.Rim;
        await MonSummaryScreen.ShowAsync(Host, Sprites, new SummaryDeck(rim.Count, _ => true, rider.At.Index(rim.Count),
            (i, legality) => read.AskAsync(session => summaries.Build(session, rim[i].Slot.Box, rim[i].Slot.Slot, legality)), rider.Name,
            Moved: i => Go(side, rider.At.To(i, rim.Count, RoomOf(_pair, side))),
            Icon: i => rim[i].Slot is var slot ? new SlotIcon(slot.Species ?? 0, slot.Form, slot.IsShiny, slot.HasItem, slot.Traits) : null));
    }

    private async Task CompareAsync()
    {
        var (mine, other) = (_pair[_focus], _pair[1 - _focus]);
        if (mine.Mon is not { } mon || Across(mon) is not { } with) return;
        if (Service<IMonSummaryService>() is not { } summaries || Service<ISaveEngine>() is not { } engine || Service<IStatPreviewService>() is not { } stats) return;
        CompareEntry?[] two = [await EntryAsync(summaries, mine, mon), await EntryAsync(summaries, other, with)];
        if (two is not [{ } first, { } second]) { Tell("That Pokémon couldn't be read.", NoticeTone.Problem); return; }
        var table = new CompareTable(new Beside(Host, Sprites, text => Tell(text)), [first, second], await CompareReader.AtOneLevelAsync([first, second], engine, stats));
        try { await ComparePoster.ShowAsync(Host, Sprites, table, new CompareStart()); }
        finally { table.Close(); }
    }

    private static async Task<CompareEntry?> EntryAsync(IMonSummaryService summaries, Rider rider, RosterMon mon) => rider.Read is not { } read ? null
        : await read.AskAsync(session => CompareReader.FromSlotAsync(session, summaries, read.Save.DocumentId, rider.Name, mon.Slot.Box, mon.Slot.Slot, judge: true).GetAwaiter().GetResult());

    /// <summary>Two Pokémon of two files that aren't open: they are looked at, and nothing is done with them from there.</summary>
    private sealed class Beside(Grid host, ISpriteService sprites, Action<string> say) : ICompareHost
    {
        public Grid CompareGrid => host;
        public ISpriteService CompareSprites => sprites;
        public bool TakesMore => false;
        public void Say(string text) => say(text);
        public IReadOnlyList<CompareAction> ActionsFor(CompareEntry entry) => [];
        public string? Elsewhere(CompareEntry entry) => null;
        public string ToggleLock(CompareEntry entry) => "";
        public Task<CompareEntry?> FindAsync(CompareEntry entry, bool changed) => Task.FromResult<CompareEntry?>(entry);
        public Task<MonSummary?> JudgeAsync(CompareEntry entry) => Task.FromResult<MonSummary?>(entry.Summary);
        public Task<bool> DoAsync(CompareEntry entry, CompareWish wish) => Task.FromResult(false);
        public Task MarkAsync(IReadOnlyList<CompareEntry> entries) => Task.CompletedTask;
        public OthersPlan PlanOthers(IReadOnlyList<CompareEntry> all, IReadOnlyCollection<int> kept) => new([], [], []);
        public Task<string?> ReleaseAsync(IReadOnlyList<CompareEntry> all, OthersPlan plan) => Task.FromResult<string?>(null);
    }

    // ── The file ───────────────────────────────────────────────────────────

    private async Task SnapshotAsync()
    {
        var row = _pair[_focus].Row;
        if (await TextPopup.ShowLineAsync(Host, $"Snapshot of {row.Title}, {_pair[_focus].Name}", "A name, like: before the League", "") is not { } name) return;
        await _saves.SnapshotAsync(row, name);
        Renew();
    }

    /// <summary>The file's restore points; it is opened from there too.</summary>
    private async Task RestorePointsAsync()
    {
        if (_restorePoints is null) return;
        if (await _restorePoints(_pair[_focus].Save) is { } open && _saves.RowOf(open.DocumentId) is { } row) Leave(new SaveCompareAnswer(row, _wrote));
        // One may have been put back: what was read of the file is old.
        else if (!Closed)
        {
            Renew();
            await AgainAsync(_pair[_focus].Save);
        }
    }

    private async Task ShelveAsync()
    {
        var row = _pair[_focus].Row;
        await _saves.SetOnShelfAsync(row, !row.Entry.OnShelf);
        Renew();
    }

    /// <summary>The library was read again: its rows are other ones, and the words of these follow.</summary>
    private void Renew()
    {
        _first = _saves.RowOf(_first.Entry.Save.DocumentId) ?? _first;
        for (var i = 0; i < _others.Count; i++) _others[i] = _saves.RowOf(_others[i].Entry.Save.DocumentId) ?? _others[i];
        (_pair.First.Row, _pair.Other.Row) = (_first, _others[_index]);
        Reread();
        Redraw();
    }

    // ── A copy into the other file ─────────────────────────────────────────

    /// <summary>
    /// Puts a copy of the Pokémon in front in the other file's first empty slot. The file is read again to be
    /// written, a restore point is kept first, and nothing is written when anything says no; the one here stays.
    /// </summary>
    private async Task BringAsync()
    {
        var (mine, other) = (_pair[_focus], _pair[1 - _focus]);
        if (mine is not { Mon: { } mon, Read: { } read } || other.Read is not { } held || Service<TransferService>() is not { } transfer
            || Service<SaveCopier>() is not { } copier || Service<IMonSummaryService>() is not { } summaries) return;
        var (target, name) = (held.Save, NameOf(mon));
        var export = await read.AskAsync(session => session.ExportSlot(mon.Slot.Box, mon.Slot.Slot));
        var before = await read.AskAsync(session => summaries.Build(session, mon.Slot.Box, mon.Slot.Slot));
        Traveller[] group = [new(new TransferItem(export.Data, export.Format, name), before)];
        // The other file is the only place it can go to from here, and it stays in this one.
        var place = SendFlow.Place(transfer, target, other.Name, here: false);
        var drawn = BoxBrowserPage.Drawing(read.Save.ArtLabel ?? read.Save.GameLabel, read.Save.Generation);
        var answer = await SendScreen.AskAsync(Host, Sprites, new SendRequest(group, [place], 0)
        {
            From = mine.Name, Where = $"{mine.Name}, {(mon.InTeam ? "Party" : read.OwnNameOf(mon.Slot.Box) ?? $"Box {mon.Slot.Box + 1}")}", Save = read.Save, Art = read.Save.ArtLabel,
            Drawn = _ => drawn, Copy = true, OneScreen = SendFlow.OneScreen,
            Check = SendFlow.Checks(transfer, group),
            Judge = _ => read.AskAsync(session => summaries.Build(session, mon.Slot.Box, mon.Slot.Slot, true)),
        });
        if (answer is not { Rooms: [var room, ..] } || Closed) return;

        string said;
        var tone = NoticeTone.Success;
        try
        {
            // An edit made in the boxes may still be on its way to this file.
            if (Service<BoxBrowserViewModel>() is { } open) await open.SettledAsync();
            var copy = await Task.Run(() => copier.CopyAsync(export.Data, export.Format, name, target, room));
            if (copy.Landed is not { } landed)
            {
                await PadMenu.ShowAsync(Host, "Nothing was sent", copy.Full ? $"{other.Name} has no free slot left." : copy.Refusal ?? $"{other.Name} can't hold {name}.", "OK");
                return;
            }
            said = $"Copied to {other.Name}, {BoxOf(held, landed.Box)}, slot {landed.Slot + 1}.";
        }
        catch (SaveAlreadyWrittenException error)
        {
            // It is in the file all the same: only the open game doesn't show it.
            AppLog.Error("saves", "A copy was written but the open game could not be loaded again", error);
            (said, tone) = (ErrorText.Plain(error), NoticeTone.Problem);
        }
        _wrote = true;
        if (Service<ISaveSessionService>() is { } sessions && Service<BoxBrowserViewModel>() is { } boxes && boxes.IsConnected)
        {
            if (sessions.Current is null) boxes.Disconnect();
            else if (sessions.Current.Document.DocumentId == target.DocumentId) boxes.RefreshFromCurrentSession();
        }
        if (_rows is not null) CloseRows();
        await AgainAsync(target);
        Tell(said, tone);
    }

    // ── Painting ───────────────────────────────────────────────────────────

    private void PaintRows(ChipArt a, Shown wheel)
    {
        var rows = (_rows ?? _shut)!;
        var side = wheel.Side;
        // They come in from their own side of the page.
        var (open, way) = (Opened, side == 0 ? 1 : -1);
        // The Pokémon's own end where the file's title begins; alone, the file's stand in the middle.
        var own = rows.Count(row => !row.OfFile);
        var files = rows.Count - own;
        var down = own == 0 ? (Floor - (114 + 48.5f * files - 4.5f)) / 2 - 57 : 0;
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var top = row.OfFile ? 134 + down + 48.5f * (i - own) : 57 - 51 * (own - 1 - i);
            var slide = (1 - open) * (330 + 26 * i) * way;
            PaintRow(a, wheel, i, row, top, top + (row.OfFile ? 44 : 47), slide, i == _row && _rows is not null);
        }
        var y = 122 + down;
        var aside = (1 - open) * 420 * way;
        var shape = new DialPoint[] { new(End(wheel, y + 8) + aside, y + 8), new(End(wheel, y) + aside, y), new(End(wheel, y - 8) + aside, y - 8), new(Outside(a, side) + aside, y - 8), new(Outside(a, side) + aside, y + 8) };
        a.Plate(shape, DialPlate.Flat(DialTone.Current.Page));
        var room = MathF.Abs(Outside(a, side) - End(wheel, y)) - 30;
        a.Say($"-- {ChipArt.Fit(wheel.Rider.Name, room - 30)} --", (End(wheel, y) + (side == 0 ? a.Page.Width : 0)) / 2 + aside, y, DialTone.Current.Value, SKTextAlign.Center);
        if (_rows is null || open < 1) return;
        // Anywhere else closes them; the rows are touched first.
        Tap(side == 0 ? new SKRect(-1, -a.Page.Spare, wheel.Disc.X, Floor) : new SKRect(wheel.Disc.X, -a.Page.Spare, a.Page.Width + 1, Floor), CloseRows);
    }

    private static float Outside(ChipArt a, int side) => side == 0 ? a.Page.Width + 10 : -10;

    /// <summary>Where a row begins at a height: on the rim, or in a line where the rim is further.</summary>
    private static float End(Shown wheel, float y)
    {
        var way = wheel.Side == 0 ? 1 : -1;
        var (line, rim) = (wheel.Disc.X + 89 * way, wheel.Disc.Edge(y, way, 9));
        return way > 0 ? MathF.Max(line, rim) : MathF.Min(line, rim);
    }

    private void PaintRow(ChipArt a, Shown wheel, int index, Row row, float top, float bottom, float slide, bool on)
    {
        var t = DialTone.Current;
        var way = wheel.Side == 0 ? 1 : -1;
        var points = new DialPoint[9];
        for (var i = 0; i <= 6; i++)
        {
            var at = bottom + (top - bottom) * i / 6;
            points[i] = new(End(wheel, at) + slide, at, i is 0 or 6 ? 4 : 0);
        }
        points[7] = new(Outside(a, wheel.Side) + slide, top);
        points[8] = new(Outside(a, wheel.Side) + slide, bottom);
        a.Plate(points, on ? DialPlate.Gloss : row.Can ? DialPlate.Cold : DialPlate.Rest, shadow: on);
        if (slide == 0) Tap(points, () => Choose(index));

        var y = (top + bottom) / 2;
        var near = way > 0 ? MathF.Max(MathF.Max(End(wheel, top), End(wheel, bottom)), End(wheel, y)) : MathF.Min(MathF.Min(End(wheel, top), End(wheel, bottom)), End(wheel, y));
        near += slide;
        a.IconAt(row.Icon, new(ChipArt.Round(near + 20 * way), ChipArt.Round(y)), 0, on ? t.Ink : row.Can ? t.ColdInk : Dim, 80 / 3f);
        var align = way > 0 ? SKTextAlign.Left : SKTextAlign.Right;
        var room = MathF.Abs((way > 0 ? a.Page.Width : 0) + slide - near) - 44;
        if (row.With is { } with && Front(with) is { } body)
        {
            var step = body.Step(62, 45, 3);
            var wide = body.Drawn.Width * step / 3;
            a.Body(body, new((way > 0 ? a.Page.Width - 5 - wide / 2 : 5 + wide / 2) + slide, bottom - 2), step);
            room -= wide + 4;
        }
        var ink = on || row.Can ? t.Ink : Dim;
        var size = DialShapes.SizeFor(row.Name, room, row.OfFile ? 20 : 24);
        a.Say(row.Name, near + 38 * way, y - (row.Note is null ? 0 : 7), ink, align, size);
        if (row.Note is { } note) a.Say(ChipArt.Fit(note, room), near + 39 * way, y + 13, on ? t.Value : row.Can ? Soft : Dim, align);
    }
}
