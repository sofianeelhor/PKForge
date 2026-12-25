using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>The widgets the menu offers, in tab order.</summary>
public enum HomeWidgetTab { Pokepark, Walker, Partner, Egg }

/// <summary>
/// The home-screen widgets menu (Settings › Look and feel, and the Poképark's options), painted by
/// <see cref="WidgetMenuPaint"/>: each widget on a tab with a live pixel preview (the real widget's
/// own frames, flipping as the launcher flips them), its settings, and "Add to home screen" through
/// the launcher's pin request, with how to add it by hand where the launcher cannot. Pad first:
/// L/R or Left/Right change widget, Up/Down a row, A acts, B leaves; a tap selects a row, a second
/// tap acts. Nothing here writes a save.
/// </summary>
public sealed class WidgetMenu : IPadHandler
{
    private sealed record RowDef(string Id, WidgetMenuRow Row);

    private static readonly string[] TabNames = ["Poképark", "Pokéwalker", "Partner", "Day Care egg"];

    private readonly TaskCompletionSource<bool> _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Grid _host;
    private readonly Grid _overlay;
    private readonly GamepadRouter? _router;
    private readonly SKCanvasView _canvas = new() { EnableTouchEvents = true };
    private readonly FingerTracker _finger = new();
    private readonly IDispatcherTimer? _timer;
    private readonly WidgetDesk _desk;
    private int _row;
    private bool _armed;
    private bool _busy;
    private bool _done;
    private WidgetMenuHits? _hits;

    /// <remarks>False when a row led to another screen: the menu it was opened from must not come back.</remarks>
    public static Task<bool> ShowAsync(Grid host, HomeWidgetTab start) =>
        TouchMode.On ? WidgetsPage.ShowAsync(host, start) : new WidgetMenu(host, start)._closed.Task;

    private const string HintKey = "widgets.hint-shown";

    /// <summary>
    /// Once ever, after the first walk or the first partner: says the widget exists and offers to open
    /// this menu at its tab. Never again after that, whichever was answered; never when that widget is
    /// already on the home screen.
    /// </summary>
    /// <returns>Whether it was offered now.</returns>
    public static async Task<bool> OfferOnceAsync(Grid host, HomeWidgetKind kind, string line)
    {
        try
        {
            if (Preferences.Default.Get(HintKey, false) || HomeWidgets.HasAny(kind)) return false;
            Preferences.Default.Set(HintKey, true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Java.Lang.Exception) { return false; }
        var tab = kind switch { HomeWidgetKind.Walker => HomeWidgetTab.Walker, HomeWidgetKind.Partner => HomeWidgetTab.Partner, _ => HomeWidgetTab.Egg };
        var choice = await PadMenu.ShowAsync(host, "Home-screen widgets", line,
            new PadOption("Show me", IconPath: "park"), new PadOption("Not now", IconPath: "close"));
        if (choice == "Show me") await ShowAsync(host, tab);
        return true;
    }

    private WidgetMenu(Grid host, HomeWidgetTab start)
    {
        _host = host;
        _desk = new(host, _canvas.InvalidateSurface, interval => { if (_timer is not null) _timer.Interval = interval; }) { Tab = start };
        _router = IPlatformApplication.Current?.Services.GetService<GamepadRouter>();
        _canvas.PaintSurface += PaintGuard.Wrap("WidgetMenu.OnPaint", OnPaint);
        _canvas.Touch += TouchGuard.Wrap("WidgetMenu.OnTouch", OnTouch);
        _overlay = Kit.AttachOverlay(host, _canvas);
        _overlay.Unloaded += (_, _) => Close();
        _router?.Push(this);
        // The preview flips its frames while the menu is open, as the launcher does; stopped on close.
        _timer = host.Dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(800);
        _timer.Tick += (_, _) =>
        {
            if (_router?.IsTop(this) == false) return;
            _desk.Flip();
        };
        _timer.Start();
        _ = _desk.RebuildAsync();
    }

    private List<RowDef> Rows()
    {
        var rows = new List<RowDef>();
        var size = new RowDef("size", new("Size", _desk.SizeValue,
            _desk.Choice is null
                ? "Auto follows the widget's size on your home screen."
                : $"The {HomeWidgetSizes.Label(_desk.Size)} layout, whatever the widget's size on your home screen."));
        var pin = new RowDef("pin", new("Add to home screen", _desk.Placed ? "On your home screen" : "", "", Action: true));
        switch (_desk.Tab)
        {
            case HomeWidgetTab.Pokepark:
                rows.Add(new("style", new("Style", _desk.ParkLiving ? "Living" : "Still picture",
                    _desk.ParkLiving
                        ? "Your residents move. Changes every half hour."
                        : "One picture, with the park's latest moments.")));
                rows.Add(size);
                rows.Add(pin);
                break;
            case HomeWidgetTab.Walker:
                rows.Add(new("big", new("Big number", _desk.Settings.WalkerBigNumber ? "Steps today" : "This walk", "")));
                rows.Add(new("alert", new("Search alert", _desk.Settings.WalkerAlert ? "On" : "Off",
                    "A red ! when you have enough watts to search.")));
                rows.Add(size);
                rows.Add(pin);
                rows.Add(new("open", new("Open the Pokéwalker", "", "", Action: true)));
                break;
            case HomeWidgetTab.Partner:
                rows.Add(new("partner", new("Partner", _desk.Settings.Partner?.Name ?? "None",
                    "You can also press X on any Pokémon and make it your widget partner.")));
                rows.Add(size);
                rows.Add(pin);
                break;
            default:
                var snapshot = _desk.Settings.EggSave is { } id && HomeWidgetStore.Eggs.TryGetValue(id, out var picked) ? picked : null;
                rows.Add(new("save", new("Save", _desk.Settings.EggSave is null ? "Last save opened" : snapshot?.SaveName ?? "A save",
                    "It updates when you open the save in PKForge.")));
                rows.Add(size);
                rows.Add(pin);
                break;
        }
        return rows;
    }

    // ── Preview ──────────────────────────────────────────────────────────────────────────────

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs args)
    {
        args.Surface.Canvas.Clear(SKColors.Transparent);
        if (_done) return;
        var rows = Rows();
        _row = Math.Clamp(_row, 0, Math.Max(0, rows.Count - 1));
        var caption = $"{_desk.Name} · {_desk.SizeValue}";
        var scene = new WidgetMenuScene(TabNames, (int)_desk.Tab, [.. rows.Select(r => r.Row)], _row,
            _desk.Frame, caption, _desk.Note.Length > 0 ? _desk.Note : _desk.Blurb, _armed);
        _hits = WidgetMenuPaint.Paint(args.Surface.Canvas, args.Info, scene, BoxBrowserPage.PixelTypeface());
    }

    // ── Input ────────────────────────────────────────────────────────────────────────────────

    private void OnTouch(object? sender, SKTouchEventArgs args)
    {
        if (_finger.Tap(_canvas, args) is not { } at || _hits is not { } hits) return;
        // The keys first: a finger just under one, past the panel's edge, still presses it.
        if (hits.Act.Contains(at)) { _ = ActAsync(); return; }
        if (hits.Back.Contains(at) || !hits.Panel.Contains(at)) { Close(); return; }
        for (var i = 0; i < hits.Tabs.Count; i++)
            if (hits.Tabs[i].Contains(at)) { SelectTab(i); return; }
        for (var i = 0; i < hits.Rows.Count; i++)
        {
            if (!hits.Rows[i].Contains(at)) continue;
            // A tap selects; a second tap on the same row acts.
            if (i == _row && _armed) _ = ActAsync();
            else { _row = i; _armed = true; _canvas.InvalidateSurface(); }
            return;
        }
    }

    public bool OnPadButton(PadButton button)
    {
        var was = (_desk.Tab, _row);
        var taken = Press(button);
        // The cursor is where it was: no tick.
        if ((_desk.Tab, _row) == was) _router?.Still();
        return taken;
    }

    private bool Press(PadButton button)
    {
        if (_busy) return true;
        switch (button)
        {
            case PadButton.Left or PadButton.L: SelectTab((int)_desk.Tab - 1); break;
            case PadButton.Right or PadButton.R: SelectTab((int)_desk.Tab + 1); break;
            case PadButton.Up: MoveRow(-1); break;
            case PadButton.Down: MoveRow(1); break;
            case PadButton.A: _ = ActAsync(); break;
            case PadButton.B: Close(); break;
        }
        return true; // the menu owns the pad while open
    }

    private void SelectTab(int index)
    {
        var count = TabNames.Length;
        _desk.Tab = (HomeWidgetTab)((index % count + count) % count);
        _row = 0;
        _armed = false;
        _desk.Note = "";
        _ = _desk.RebuildAsync();
        _canvas.InvalidateSurface();
    }

    private void MoveRow(int delta)
    {
        var count = Rows().Count;
        if (count == 0) return;
        _row = ((_row + delta) % count + count) % count;
        _armed = false;
        _canvas.InvalidateSurface();
    }

    private async Task ActAsync()
    {
        if (_busy || _done) return;
        var rows = Rows();
        if (rows.Count == 0) return;
        var row = rows[Math.Clamp(_row, 0, rows.Count - 1)];
        _busy = true;
        _armed = false;
        try
        {
            switch (row.Id)
            {
                case "size": _desk.SetSize(HomeWidgetSizes.Next(_desk.Choice)); break;
                case "style": _desk.ParkLiving = !_desk.ParkLiving; break;
                case "big": _desk.Save(_desk.Settings with { WalkerBigNumber = !_desk.Settings.WalkerBigNumber }); break;
                case "alert": _desk.Save(_desk.Settings with { WalkerAlert = !_desk.Settings.WalkerAlert }); break;
                case "pin": await _desk.PinAsync(); break;
                case "open":
                    // The Pokéwalker lives in the park.
                    Close(left: true);
                    await WidgetLinks.OpenAsync("walker");
                    return;
                case "partner": await _desk.ChoosePartnerAsync(); break;
                case "save": await _desk.ChooseSaveAsync(); break;
            }
        }
        finally { _busy = false; }
        if (_done) return;
        await _desk.RebuildAsync();
    }

    private void Close(bool left = false)
    {
        if (_done) return;
        _done = true;
        _timer?.Stop();
        _router?.Remove(this);
        _host.Remove(_overlay);
        _desk.Free();
        _closed.TrySetResult(!left);
    }
}
