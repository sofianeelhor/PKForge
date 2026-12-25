using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The home-screen widgets for the fingers, at the right of a page's cut: the widget as the launcher shows it,
/// its choices side by side, and the way to the home screen.
/// </summary>
internal sealed class WidgetSheet
{
    public static readonly (string Icon, string Name)[] Tabs = [("art_park", "Poképark"), ("art_origin", "Pokéwalker"), ("art_friendship", "Partner"), ("art_egg", "Day Care egg")];
    private static readonly HomeWidgetSizeHint?[] Sizes = [null, .. Enum.GetValues<HomeWidgetSizeHint>().Cast<HomeWidgetSizeHint?>()];

    private readonly WidgetDesk _desk;
    private readonly Action _redraw;
    private readonly Func<Func<Task>, Task> _run;
    private readonly Action _leaves;
    private int _version, _awake;
    private TimeSpan _pace = TimeSpan.FromMilliseconds(800);

    /// <param name="run">Runs what a touch started while the page answers nothing else.</param>
    /// <param name="leaves">Another page was asked for: this one is in its way.</param>
    public WidgetSheet(Grid host, HomeWidgetTab tab, Action redraw, Func<Func<Task>, Task> run, Action leaves)
    {
        (_redraw, _run, _leaves) = (redraw, run, leaves);
        _desk = new(host, redraw, pace => _pace = pace) { Tab = tab };
    }

    public HomeWidgetTab Tab => _desk.Tab;

    public void Wake()
    {
        _version++;
        _ = FlipAsync(++_awake);
        _ = _desk.RebuildAsync();
    }

    public void Rest() => _awake++;

    /// <summary>The picture moves as the launcher moves it, while it is on the page.</summary>
    private async Task FlipAsync(int awake)
    {
        while (true)
        {
            await Task.Delay(_pace);
            if (awake != _awake) return;
            _desk.Flip();
        }
    }

    public void Free()
    {
        Rest();
        _desk.Free();
    }

    public void Turn(int tab)
    {
        if (tab < 0 || tab >= Tabs.Length || tab == (int)_desk.Tab) return;
        (_desk.Tab, _desk.Note) = ((HomeWidgetTab)tab, "");
        Changed();
    }

    private void Changed()
    {
        _version++;
        _ = _desk.RebuildAsync();
        _redraw();
    }

    private Action Set(Action change) => () => { change(); Changed(); };

    private Action Run(Func<Task> deed) => () => _ = _run(async () => { await deed(); Changed(); });

    // ── The page ───────────────────────────────────────────────────────────

    /// <param name="x">Where its plates begin at the page's foot.</param>
    /// <param name="tabs">The widgets are chosen here; else the page is cut in them already.</param>
    public void Paint(TouchArt a, float x, bool tabs)
    {
        // Under the picture, not over it: everything but the picture stands still.
        a.Layer("widget", (_version, tabs, Picture(a).Right), b => Still(new LeanSheet(b), x, tabs));
        var box = Picture(a);
        var t = DialTone.Current;
        a.A.Rect(box.Left - 1, box.Top - 1, box.Right + 1, box.Bottom + 1, t.Light ? t.Rim : t.Dark);
        if (_desk.Frame is { } frame) a.A.Canvas.DrawImage(frame, box, ChipArt.Nearest);
    }

    private static readonly SKRect Unknown = new(0, 0, 200, 100);

    /// <summary>Where the picture stands: on whole steps of its own pixels, which are drawn at two.</summary>
    private SKRect Picture(TouchArt a)
    {
        var s = new LeanSheet(a);
        var u = a.P.Unit;
        var (left, top) = (LeanSheet.Q(146, 56) + 16, s.V(56));
        var high = s.V(_desk.Tab == HomeWidgetTab.Walker ? 165 : 233) - top;
        var wide = MathF.Max(376, (s.Width - left) * 0.68f);
        var (w, h) = _desk.Frame is { } frame ? (frame.Width / 2f, frame.Height / 2f) : (Unknown.Width, Unknown.Height);
        var k = MathF.Max(1, MathF.Floor(MathF.Min(wide * u / w, high * u / h)));
        (left, top) = (MathF.Round(left * u) / u, MathF.Round(top * u) / u);
        return SKRect.Create(left, top, w * k / u, h * k / u);
    }

    private void Still(LeanSheet s, float x, bool tabs)
    {
        var (a, t) = (s.A, DialTone.Current);
        if (tabs)
        {
            var w = (s.End(26) - x) / Tabs.Length;
            for (var pass = 0; pass < 2; pass++)
                for (var i = 0; i < Tabs.Length; i++)
                {
                    var (lit, to) = (i == (int)_desk.Tab, i);
                    if (lit != (pass == 1)) continue;
                    var (x0, x1) = (x + i * w, i < Tabs.Length - 1 ? x + (i + 1) * w - 3 : s.Out);
                    s.Plate(x0, x1, 4, 48, lit ? TouchLook.Lit : TouchLook.Cold, () => Turn(to));
                    var look = lit ? TouchLook.Lit : TouchLook.Cold;
                    var at = LeanSheet.Q(x0, 26);
                    s.Emblem(Tabs[i].Icon, at + 21, 26, TouchArt.InkOf(look), 16);
                    a.Text(ChipArt.Fit(Tabs[i].Name, s.Seen(x0, x1, 26).Right - at - 40), at + 36, s.V(26) + 1, TouchArt.InkOf(look), shade: LeanSheet.Shade(look));
                }
        }
        Told(s, tabs);

        var end = x + 264 + MathF.Max(0, s.Width - 800) * 0.6f;
        if (_desk.Tab == HomeWidgetTab.Walker)
        {
            var open = s.V(105) > Picture(s.Art).Bottom ? x : MathF.Max(x, Picture(s.Art).Right + 12 - (360 - 110) / 3f);
            s.Act(open, s.Out, 110, 158, "art_origin", "Open the Pokéwalker", Run(async () =>
            {
                // It lives in the park.
                _leaves();
                await WidgetLinks.OpenAsync("walker");
            }), large: true);
            Option(s, x, s.Out, 170, 220, "Big number", 100, ["Steps today", "This walk"], _desk.Settings.WalkerBigNumber ? 0 : 1,
                i => _desk.Save(_desk.Settings with { WalkerBigNumber = i == 0 }));
            s.Act(x, s.Out, 225, 275, null, "Search alert", Set(() => _desk.Save(_desk.Settings with { WalkerAlert = !_desk.Settings.WalkerAlert })),
                "A red ! when you have enough watts to search.", on: _desk.Settings.WalkerAlert);
            Size(s, x, end, 280);
            Adder(s, end + 3, 280);
            return;
        }
        switch (_desk.Tab)
        {
            case HomeWidgetTab.Pokepark:
                Option(s, x, end, 241, 291, "Style", 76, ["Living", "Still picture"], _desk.ParkLiving ? 0 : 1, i => _desk.ParkLiving = i == 0);
                break;
            case HomeWidgetTab.Partner:
                s.Act(x, end, 241, 291, "art_friendship", "Partner", Run(_desk.ChoosePartnerAsync), small: _desk.Settings.Partner?.Name ?? "Nobody yet");
                break;
            default:
                var picked = _desk.Settings.EggSave is { } id ? HomeWidgetStore.Eggs.TryGetValue(id, out var known) ? known.SaveName : "A save" : "Last save opened";
                s.Act(x, end, 241, 291, "px_game", "Save", Run(_desk.ChooseSaveAsync), small: picked);
                break;
        }
        Size(s, x, end, 296);
        Adder(s, end + 3, 241);
    }

    /// <summary>What the widget is, beside its picture.</summary>
    private void Told(LeanSheet s, bool tabs)
    {
        var (a, t) = (s.A, DialTone.Current);
        var x = Picture(s.Art).Right + 11;
        var room = s.Width - 8 - x;
        var y = s.V(56) + 13;
        if (tabs)
            foreach (var line in TouchArt.Words(_desk.Name, room, 2, 24))
            {
                a.Text(line, x, y, t.Rim, 24, shade: t.Shade);
                y += 23;
            }
        else a.Text(_desk.Name, LeanSheet.Q(160, 26) + 4, s.V(26), t.Rim, 24, shade: t.Shade);
        var small = _desk.Tab == HomeWidgetTab.Walker;
        if (_desk.Note.Length > 0) { Lines(_desk.Note, t.Rim); if (small) return; }
        else if (small) { Lines("Tap it to open the Pokéwalker.", t.ColdInk); return; }
        Lines(_desk.SizeValue, TouchArt.Soft);
        if (_desk.Placed) Lines("On your home screen", TouchArt.FineInk);
        y += 6;
        Lines(_desk.Tab switch
        {
            HomeWidgetTab.Pokepark => _desk.ParkLiving ? "Your residents move. Changes every half hour." : "One picture, with the park's latest moments.",
            HomeWidgetTab.Partner => "You can also choose it in a Pokémon's menu.",
            _ => "It updates when you open the save in PKForge.",
        }, t.ColdInk);
        y += 6;
        if (_desk.Note.Length == 0) Lines(_desk.Blurb, t.ColdInk);

        void Lines(string text, SKColor ink)
        {
            foreach (var line in TouchArt.Words(text, room, 4))
            {
                a.Text(line, x, y, ink, shade: t.Shade);
                y += 15;
            }
        }
    }

    /// <summary>One choice: its name on the dark end, every value beside it.</summary>
    private void Option(LeanSheet s, float x0, float x1, float y0, float y1, string name, float dark, IReadOnlyList<string> values, int chosen, Action<int> pick)
    {
        s.Plate(x0, MathF.Min(x1, x0 + dark + 30), y0, y1, TouchLook.Read, null, LeanSheet.Bed);
        var m = (y0 + y1) / 2;
        s.A.Text(name, LeanSheet.Q(x0, m) + 12, s.V(m) + 1, DialTone.Current.Rim, shade: DialTone.Current.Shade);
        s.Values(x0 + dark, x1, y0, y1, values, chosen, i => Set(() => pick(i))());
    }

    private void Size(LeanSheet s, float x0, float x1, float y0) =>
        Option(s, x0, x1, y0, 346, "Size", 76, [.. Sizes.Select(size => size is { } z ? HomeWidgetSizes.Label(z) : "Auto")], Array.IndexOf(Sizes, _desk.Choice), i => _desk.SetSize(Sizes[i]));

    private void Adder(LeanSheet s, float x0, float y0)
    {
        var (a, t, m) = (s.A, DialTone.Current, (y0 + 346) / 2);
        s.Plate(x0, s.Out, y0, 346, TouchLook.Lit, Run(_desk.PinAsync));
        var x = LeanSheet.Q(x0, m);
        s.Emblem("px_create", x + 34, m, t.Ink);
        a.Text("Add to", x + 62, s.V(m) - 11, t.Ink, 24, shade: SaveDial.Under);
        a.Text("home screen", x + 62, s.V(m) + 13, t.Ink, 24, shade: SaveDial.Under);
    }
}

/// <summary>The widgets on a page of their own: asked for by the park, or once offered.</summary>
internal sealed class WidgetsPage : TouchOverlay
{
    private const float Foot = 146;
    private readonly TaskCompletionSource<bool> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly WidgetSheet _sheet;
    private bool _left;

    private WidgetsPage(Grid host, HomeWidgetTab tab) : base(host)
    {
        _sheet = new(host, tab, Board.Redraw, RunAsync, () => { _left = true; Close(); });
        Board.Swiped = way => _sheet.Turn((int)_sheet.Tab + way);
    }

    /// <returns>False when it led to another page: what it was opened from must not come back.</returns>
    public static Task<bool> ShowAsync(Grid host, HomeWidgetTab tab)
    {
        var page = new WidgetsPage(host, tab);
        page.Open();
        page._sheet.Wake();
        return page._done.Task;
    }

    protected override void Leave() => Close();

    protected override void Close()
    {
        if (Closed) return;
        base.Close();
        _sheet.Free();
        _done.TrySetResult(!_left);
    }

    protected override bool Pressed(PadButton button)
    {
        if (button is not (PadButton.L or PadButton.R)) return false;
        _sheet.Turn((int)_sheet.Tab + (button == PadButton.L ? -1 : 1));
        return true;
    }

    protected override void Paint(TouchArt a)
    {
        a.Ground();
        a.Layer("side", _sheet.Tab, b =>
        {
            var s = new LeanSheet(b);
            s.Ground(Foot, LeanSheet.Deep);
            b.Title("Widgets", 62, LeanSheet.Q(Foot, 24) - 78);
            s.Parts(Foot, WidgetSheet.Tabs, (int)_sheet.Tab, _sheet.Turn);
        });
        _sheet.Paint(a, Foot + 14, false);
        a.Back(Leave);
    }
}
