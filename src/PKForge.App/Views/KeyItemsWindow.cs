using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The key item events for two thumbs: a line for each, the chosen one open with the two things the game asks for, the item
/// and the flags, and which of them is missing.
/// </summary>
internal sealed class KeyItemsWindow : SaveWindow
{
    private const float Shut = 53;

    // The open one takes the room there is.
    private float _opened = 140;

    private readonly IReadOnlyList<string> _species = IPlatformApplication.Current?.Services.GetService<IGameDataService>()?.SpeciesNames ?? [];
    private IReadOnlyList<KeyItemEventStatus> _events = [];
    private TouchList? _rows;
    private WheelRail? _rail;
    private string _aimed = "";

    public static async Task<Sister?> ShowAsync(Grid host, ISaveEngineSession session, BoxBrowserViewModel viewModel)
    {
        var window = new KeyItemsWindow(host, IPlatformApplication.Current!.Services.GetRequiredService<ISpriteService>(), session, viewModel);
        await window.Completion;
        return window.Next;
    }

    protected override Sister? World => Sister.KeyItems;

    private KeyItemsWindow(Grid host, ISpriteService sprites, ISaveEngineSession session, BoxBrowserViewModel viewModel)
        : base(host, sprites, session, viewModel, SaveAction.InjectEvent) => Open();

    protected override IReadOnlyList<(string Name, string Icon)> Pages => [("Key item events", "art_tickets")];

    private int Chosen => Math.Clamp(At("k") ?? 0, 0, Math.Max(0, _events.Count - 1));

    /// <summary>Who waits there, when the place says it.</summary>
    private SpriteLook? LookOf(KeyItemEventStatus e)
    {
        // Between brackets, or the place is named after it: Rotom's Room.
        var at = e.Destination.IndexOf('(');
        var name = at > 0 ? e.Destination[(at + 1)..].TrimEnd(')').Split('/')[0] : e.Destination.IndexOf("'s ", StringComparison.Ordinal) is > 0 and var of ? e.Destination[..of] : "";
        for (var i = 1; i < _species.Count && name.Length > 0; i++) if (_species[i] == name) return new(i, 0, false);
        return null;
    }

    protected override void Lay()
    {
        _events = KeyItemEventService.GetEvents(Session);
        Many("k", _events.Count, 1, 44, SaveDial.EditFoot, 44, i => (Cell("", EditKind.Line) with { Value = _events[i].Title, End = KeyItemEventsEditor.StateLabel(_events[i].State), Look = LookOf(_events[i]) },
            new Stop(null, _events[i].Title, KeyItemEventsEditor.StateDetail(_events[i].State))));
        if (_events.Count == 0) return;
        var on = _events[Chosen];
        if (on.HasItem || on.EventArmed) Do("Disable event", "art_illegal", () => SetAsync(on, false), "X", "Disable", ReadOnly);
        if (on.State != KeyItemEventState.Enabled) Do("Enable event", "art_legal", () => SetAsync(on, true), "Y", "Enable", ReadOnly);
    }

    private async Task SetAsync(KeyItemEventStatus status, bool on)
    {
        if (!on && !await SureAsync("Disable event?", "Disable", status.NeedsItem ? $"Removes the {status.ItemName} and clears the event flags." : "Clears the event flags.")) return;
        var id = status.Id;
        // Refused: the save was reopened, this page read the one from before.
        if (!await ViewModel.RunMutationAsync(s => on ? KeyItemEventService.Enable(s, id) : KeyItemEventService.Disable(s, id), Math.Max(0, ViewModel.SelectedSlot), refreshSlot: false, action: SaveAction.InjectEvent)) { Close(Changed); return; }
        Changed = true;
    }

    protected override EditScene Dress(EditScene scene) => scene;

    protected override void Closing() => _rows?.Free();

    // ── For two thumbs ─────────────────────────────────────────────────────

    protected override TouchPlan PlanTouch(TouchPage p) => base.PlanTouch(p) with { RightWheel = true };

    protected override IReadOnlyList<TouchSlice> Slices() => [.. _deeds.Select((d, i) => new TouchSlice(d.Shown.Name, d.Shown.Icon, DeedNamed(d.Shown.Name),
        d.Shown.Off ? TouchLook.Off : d.Shown.Name.StartsWith("Dis", StringComparison.Ordinal) ? TouchLook.Red : TouchLook.Lit) { Hot = ByPad && _cursor == $"act{i}" })];

    protected override void TouchCard(TouchArt a, EditScene s) { }

    protected override void TouchMiddle(TouchArt a, EditScene s)
    {
        if (_events.Count == 0) return;
        var on = Chosen;
        // Why nothing can be changed here is said in place of a line of its own.
        var top = Parts.Top + (ReadOnly ? 20 : 0);
        if (ReadOnly) a.A.Text(ChipArt.Fit(Refused, a.P.Width - 260), 20, Parts.Top + 6, TouchArt.DangerInk);
        _opened = Math.Clamp(a.P.Height - top - 8 - (_events.Count - 1) * (Shut + TouchPage.Gap), 140, 214);
        var edges = new List<float> { 0 };
        for (var i = 0; i < _events.Count; i++) edges.Add(edges[^1] + (i == on ? _opened : Shut) + TouchPage.Gap);
        var scrolls = edges[^1] - TouchPage.Gap > a.P.Height - top;
        var rows = new TouchRows(Parts.Left - 100, a.P.Width + 100, top, a.P.Height, _events.Count, 1, i => (_events, i == on, i, _opened), (b, i, y) => PaintEvent(b, i, y, i == on, scrolls)) { Edges = edges, Tail = scrolls ? 6 : 0 };
        _rows ??= new(_host.Dispatcher);
        if (_aimed != $"{on}") _rows.Reveal(rows, on);
        _aimed = $"{on}";
        _rows.Paint(a, rows);
        (_rail ??= new(_rows)).Paint(a, rows);
    }

    private void PaintEvent(TouchArt a, int i, float y, bool on, bool scrolls)
    {
        var (p, t, e) = (a.P, DialTone.Current, _events[i]);
        var bottom = y + (on ? _opened : Shut);
        var shape = TouchPage.Band(v => Parts.Left + p.E(v), v => p.Before(v, 8 + (scrolls ? TouchList.ThumbRoom : 0)), y, bottom);
        a.A.Plate(shape, on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
        var state = KeyItemEventsEditor.StateLabel(e.State);
        float At(float v) => TouchArt.Across(shape, v).Left;
        if (!on)
        {
            var m = (y + bottom) / 2;
            if (LookOf(e) is { } face) _dial.Small(a, face, At(m) + 32, m);
            else SaveDial.Icon(a.A, "art_tickets", At(m) + 32, m, t.ColdInk, 5 / 3f);
            var end = TouchArt.Across(shape, m).Right - 16;
            a.A.Text(state, end, m + 1, e.State switch { KeyItemEventState.Enabled => TouchArt.FineInk, KeyItemEventState.Partial => TouchArt.DangerInk, _ => TouchArt.Soft }, 24, SKTextAlign.Right, t.Shade);
            var room = end - ChipArt.Measure(state, 24) - 12 - At(m) - 62;
            var (word, size) = TouchArt.Sized(e.Title, room);
            a.A.Text(word, At(m - 9) + 62, m - 9, t.Rim, size, shade: t.Shade);
            a.A.Text(ChipArt.Fit(e.Destination, room), At(m + 14) + 62, m + 14, TouchArt.Soft);
            a.Hit(shape, () => Safely(() => { if (i < _events.Count && _events[i].Id == e.Id) { _cursor = _spot = $"k{i}"; _status = ""; Build(); } }));
            return;
        }
        if (LookOf(e) is { } look) _dial.Stand(a, look, TouchArt.Across(shape, y + 90).Right - 80, bottom - 8, 150, _opened - 22);
        else SaveDial.Icon(a.A, "art_tickets", TouchArt.Across(shape, y + 70).Right - 80, y + 70, t.Ink, 4);
        a.A.Text(e.Title, At(y + 21) + 16, y + 21, t.Ink, 24, shade: SaveDial.Under);
        a.A.Text(e.Destination, At(y + 44) + 16, y + 44, t.Ink, shade: SaveDial.Under);
        // What the game asks for, and the link that is missing between the two.
        var mid = y + 78;
        var x = 14f;
        if (e.NeedsItem)
        {
            Link("Item in bag", e.HasItem);
            foreach (var k in (float[])[1, 19]) a.A.Plate(TouchPage.Band(v => At(v) + x + k, v => At(v) + x + k + (e.HasItem && e.EventArmed ? 27 : 8), mid - 3, mid + 3, 0), DialPlate.Flat(t.Rim));
            x += 28;
        }
        Link("Event flags", e.EventArmed);
        var detail = KeyItemEventsEditor.StateDetail(e.State) + (e.NeedsItem ? "" : $" The {e.ItemName} is handed over in the game.") + (e.Prerequisite is { } first ? $" {first}" : "");
        var line = y + 112;
        foreach (var words in TouchArt.Words(detail, 300 + (p.Width - TouchPage.Wide), _opened > 160 ? 3 : 2)) { a.A.Text(words, At(line) + 16, line, t.Ink, shade: SaveDial.Under); line += 15; }

        void Link(string name, bool yes)
        {
            var from = x;
            var plate = TouchPage.Band(v => At(v) + from, v => At(v) + from + 140, mid - 20, mid + 20);
            a.A.Plate(plate, yes ? TouchArt.Fine : TouchArt.Danger);
            a.A.Text(name, At(mid) + from + 12, mid + 1, yes ? TouchArt.FineInk : TouchArt.DangerInk);
            a.A.Text(yes ? "Yes" : "No", At(mid) + from + 128, mid, t.Light ? (yes ? TouchArt.FineInk : TouchArt.DangerInk) : t.Rim, 24, SKTextAlign.Right, t.Shade);
            x += 140;
        }
    }
}
