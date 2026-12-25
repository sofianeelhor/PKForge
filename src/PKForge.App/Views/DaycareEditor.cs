using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// Safe Day Care / Nursery view, as one painted screen (<see cref="DaycarePaint"/>): the screen
/// cut on a diagonal, one half per deposited Pokémon in its type's colour, the egg on the seam
/// and large on the lower screen. Left/right pick a slot, A (or a second tap) withdraws it to the
/// first empty PC slot, L/R turn to the other facility, B leaves. Deposits, eggs, and RNG state
/// remain game-owned.
/// </summary>
public sealed partial class DaycareEditor : IPadHandler
{
    private readonly Grid _host;
    private readonly ISaveEngineSession _session;
    private readonly BoxBrowserViewModel _viewModel;
    private readonly ISpriteService? _sprites;
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SKCanvasView _canvas = new() { EnableTouchEvents = true };
    private readonly FingerTracker _finger = new();
    private readonly Dictionary<(int, int, bool), SKImage?> _art = [];
    private readonly SKTypeface _face = BoxBrowserPage.PixelTypeface();
    private Grid _overlay = null!;
    private readonly GamepadRouter? _router = IPlatformApplication.Current?.Services.GetService<GamepadRouter>();
    private DaycareInfo _info = new(false, []);
    private DaycareHits? _hits;
    private int _facility;
    private int _cursor;
    private string _status = "";
    private bool _busy;

    public static async Task ShowAsync(Grid host, ISaveEngineSession session, BoxBrowserViewModel viewModel)
    {
        var info = session.GetDaycare();
        if (!info.Supported || info.Facilities.Count == 0)
        {
            await EditorMenu.ShowAsync(host, "Day Care", "This game has no Day Care.", "OK");
            return;
        }
        await new DaycareEditor(host, session, viewModel, info).RunAsync();
    }

    private DaycareEditor(Grid host, ISaveEngineSession session, BoxBrowserViewModel viewModel, DaycareInfo info)
    {
        _host = host;
        _session = session;
        _viewModel = viewModel;
        _info = info;
        _sprites = IPlatformApplication.Current?.Services.GetService<ISpriteService>();
        _cursor = Math.Max(0, Facility.Slots.ToList().FindIndex(slot => slot.Occupied));
        _canvas.PaintSurface += PaintGuard.Wrap("DaycareEditor.OnPaint", OnPaint);
        _canvas.Touch += TouchGuard.Wrap("DaycareEditor.OnTouch", OnTouch);
        var footer = DsChrome.Footer(
            ("A", "Withdraw", () => OnPadButton(PadButton.A)),
            ("<>", "Slot", () => OnPadButton(PadButton.Right)),
            ("LR", "Facility", () => OnPadButton(PadButton.R)),
            ("B", "Back", () => OnPadButton(PadButton.B)));
        var screen = new Grid
        {
            Padding = new Thickness(14, 12, 14, 0),
            RowSpacing = 10,
            RowDefinitions = [new(GridLength.Star), new(GridLength.Auto)],
            Children = { _canvas, footer },
        };
        Grid.SetRow(footer, 1);
        (_screen, _footer) = (screen, footer);
        Style();
        _overlay = Kit.AttachOverlay(host, new Grid { Children = { DsChrome.GridBackground(), screen } });
        _second = IPlatformApplication.Current?.Services.GetService<SecondScreenState>();
        _claim = _second?.Routes.OpenOverlay(SecondScreenOwner.Daycare);
    }

    private readonly SecondScreenState? _second;
    private readonly SecondScreenClaim? _claim;
    private string _published = "";
    private readonly Dictionary<int, SKColor?> _tints = [];

    /// <summary>The colour of a species' first type, for its half of the screen.</summary>
    private SKColor? Tint(DaycareSlot slot)
    {
        if (!slot.Occupied || slot.Species <= 0) return null;
        if (_tints.TryGetValue(slot.Species, out var known)) return known;
        var type = _session.GetSpeciesTypes(slot.Species).Select(t => (int?)t).FirstOrDefault();
        return _tints[slot.Species] = type is { } first ? InfoKit.TypeColor(first).ToSKColor() : null;
    }

    private DaycareFacility Facility => _info.Facilities[Math.Clamp(_facility, 0, _info.Facilities.Count - 1)];

    // The egg rocks now and then while it waits: a rest, then left, middle, right, middle.
    private static readonly string[] Rock = ["mid", "mid", "mid", "mid", "mid", "mid", "mid", "mid", "left", "mid", "right", "mid", "left", "mid"];
    private int _tick;

    private SKImage? EggFrame(bool ready) =>
        EggSprite.Get("wobble-" + (ready && MotionSetting.Decorative ? Rock[_tick % Rock.Length] : "mid"));

    private async Task RunAsync()
    {
        _router?.Push(this);
        TouchMode.Changed += Style;
        var timer = _canvas.Dispatcher.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(170);
        timer.Tick += (_, _) =>
        {
            if (!MotionSetting.Decorative || !Facility.EggAvailable || _router?.IsTop(this) == false) return;
            _tick++;
            _canvas.InvalidateSurface();
        };
        timer.Start();
        try { await _closed.Task; }
        finally
        {
            timer.Stop();
            TouchMode.Changed -= Style;
            _board?.Free();
            _router?.Remove(this);
            _host.Remove(_overlay);
            _claim?.Release();
            if (_second is not null) _second.DaycareLower = null;
        }
    }

    private void Invalidate() => MainThread.BeginInvokeOnMainThread(_canvas.InvalidateSurface);

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs args)
    {
        var c = args.Surface.Canvas;
        c.Clear(SKColors.Transparent);
        var facility = Facility;
        var slots = facility.Slots.Select(slot => new DaycareSceneSlot(slot.Index, slot.Occupied, DisplayName(slot), slot.SpeciesName,
            slot.Level, slot.Experience is { } exp ? "EXP " + exp.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) : null, slot.Occupied ? Art(slot) : null, Tint(slot))).ToList();
        var name = facility.Name;
        var scene = new DaycareScene(_info.Facilities.Count > 1 ? $"{name} ({_facility + 1}/{_info.Facilities.Count})" : name,
            _facility > 0, _facility < _info.Facilities.Count - 1, facility.EggAvailable, slots, _cursor,
            HardcoreMode.Guard.Allows(SaveAction.Move), _status, EggFrame(facility.EggAvailable));
        if (TouchMode.On) Board.Paint(c, args.Info, a => PaintTouch(a, scene));
        else _hits = DaycarePaint.Paint(c, args.Info, scene, _face);

        // The lower screen keeps the egg still: sent again only when what it shows changes.
        if (_second is null || _claim is null) return;
        var key = $"{_facility}:{facility.EggAvailable}:{string.Join(',', slots.Select(s => s.Tint?.ToString() ?? "-"))}";
        if (key == _published) return;
        _published = key;
        var still = scene with { Egg = EggSprite.Get("wobble-mid") };
        var face = _face;
        _second.DaycareLower = (canvas, r) => DaycarePaint.PaintLower(canvas, r, still, face);
    }

    private SKImage? Art(DaycareSlot slot)
    {
        if (_sprites is null || slot.Species <= 0) return null;
        var key = (slot.Species, slot.Form, slot.Shiny);
        if (_art.TryGetValue(key, out var known)) return known;
        // The large front sprite the Bank and the box show, already cut to the Pokémon; PKHeX's small art while it loads or when there is none.
        var look = new SpriteLook(slot.Species, slot.Form, slot.Shiny);
        if (_sprites.TryGetShowdownFront(look, Invalidate, out var front) && front is not null)
            return _art[key] = SKImage.FromBitmap(front);
        if (_sprites.GetSprite(slot.Species, slot.Form, slot.Shiny) is not { } bitmap)
        {
            _sprites.Warm(slot.Species, slot.Form, slot.Shiny, Invalidate);
            return null;
        }
        // Not kept: the front sprite replaces it once it is in.
        var area = StoragePaint.OpaqueBounds(bitmap, new SKRectI(0, 0, bitmap.Width, bitmap.Height));
        using var all = SKImage.FromBitmap(bitmap);
        return area.Width > 0 && area.Height > 0 ? Kit.SubsetOf(all, area) : SKImage.FromBitmap(bitmap);
    }

    private void MoveCursor(int delta)
    {
        var count = Math.Min(2, Facility.Slots.Count);
        var to = Math.Clamp(_cursor + delta, 0, Math.Max(0, count - 1));
        if (count == 0 || to == _cursor) _router?.Still();
        if (count == 0) return;
        _cursor = to;
        _status = "";
        Invalidate();
    }

    private void TurnFacility(int delta)
    {
        var next = Math.Clamp(_facility + delta, 0, _info.Facilities.Count - 1);
        if (next == _facility) return;
        _facility = next;
        _cursor = Math.Max(0, Facility.Slots.ToList().FindIndex(slot => slot.Occupied));
        _status = "";
        Invalidate();
    }

    private async Task WithdrawAsync()
    {
        if (_busy || _cursor >= Facility.Slots.Count) return;
        var slot = Facility.Slots[_cursor];
        if (!slot.Occupied)
        {
            _status = "This slot is empty.";
            Invalidate();
            return;
        }
        _busy = true;
        try
        {
            var confirmed = await PadMenu.ConfirmAsync(_host, "Take it out?",
                $"{FullName(slot)} moves to the first empty box slot.", "Withdraw");
            if (!confirmed) return;
            var facilityIndex = _facility;
            var message = "";
            var saved = await _viewModel.RunMutationAsync(s =>
            {
                var result = s.WithdrawDaycareToFirstEmptyBox(facilityIndex, slot.Index);
                message = $"{result.SpeciesName} moved to Box {result.Box + 1}, Slot {result.Slot + 1}.";
                return new GenerationOutcome(true, message);
            }, Math.Max(0, _viewModel.SelectedSlot), refreshSlot: false, action: SaveAction.Move);
            if (!saved)
            {
                // A refused write leaves the Day Care screen.
                _closed.TrySetResult();
                return;
            }
            _info = _session.GetDaycare();
            if (_info.Facilities.Count == 0) { _closed.TrySetResult(); return; }
            _status = message;
            Invalidate();
        }
        finally { _busy = false; }
    }

    private void OnTouch(object? sender, SKTouchEventArgs args)
    {
        if (TouchMode.On) { Board.Touch(args); return; }
        if (_finger.Tap(_canvas, args) is not { } at || _hits is not { } hits || _busy) return;
        if (hits.Previous.Contains(at)) { TurnFacility(-1); return; }
        if (hits.Next.Contains(at)) { TurnFacility(1); return; }
        for (var i = 0; i < hits.Withdraw.Count; i++)
            if (hits.Withdraw[i].Contains(at)) { _cursor = i; Invalidate(); _ = WithdrawAsync(); return; }
        for (var i = 0; i < hits.Slots.Count; i++)
        {
            if (!hits.Slots[i].Contains(at)) continue;
            // A tap picks the slot; a second tap withdraws it.
            if (i == _cursor) _ = WithdrawAsync();
            else { _cursor = i; _status = ""; Invalidate(); }
            return;
        }
    }

    public bool OnPadButton(PadButton button)
    {
        if (_busy) { _router?.Still(); return true; }
        switch (button)
        {
            case PadButton.Left: MoveCursor(-1); return true;
            case PadButton.Right: MoveCursor(1); return true;
            case PadButton.L: TurnFacility(-1); return true;
            case PadButton.R: TurnFacility(1); return true;
            case PadButton.A: _ = WithdrawAsync(); return true;
            case PadButton.B: _closed.TrySetResult(); return true;
            default: _router?.Still(); return true;
        }
    }

    private static string FullName(DaycareSlot slot) => DisplayName(slot) == slot.SpeciesName
        ? slot.SpeciesName
        : $"{slot.Nickname} ({slot.SpeciesName})";

    private static string DisplayName(DaycareSlot slot) => string.IsNullOrWhiteSpace(slot.Nickname) || slot.Nickname == slot.SpeciesName
        ? slot.SpeciesName
        : slot.Nickname;
}
