using PKForge.App.Services;
using PKForge.App.Theme;
using PKForge.App.ViewModels;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The Saves section: every save file in one list (those on Home, those hidden, the backup
/// copies), told apart by trainer, folder and date, with what can be done to one without
/// opening it. Laid out as Home: the title, the filters as tabs on L/R, the saves as plates at
/// the left, and the save under the cursor at the right, its party as a roster of portraits.
/// </summary>
public sealed partial class SaveLibraryPage : ContentPage, IPadHandler
{
    private readonly SaveLibraryViewModel _viewModel;
    private readonly ISpriteService _sprites;
    private readonly SKCanvasView _tabs = new() { HeightRequest = 34, EnableTouchEvents = true, VerticalOptions = LayoutOptions.Center };
    private readonly SKCanvasView _list = new() { EnableTouchEvents = true, VerticalOptions = LayoutOptions.Fill };
    private readonly SKCanvasView _card = new() { VerticalOptions = LayoutOptions.Fill, InputTransparent = true };
    private readonly StatusToast _toast = new(top: 14); // over the page's title row
    private readonly Grid _hostGrid;
    private SKRect[] _tabHits = [];
    private int _index;
    // The first row shown; between two rows after a finger moved the list.
    private float _top;
    private int _visible = 7;
    private readonly FingerTracker _tabFinger = new();
    private readonly FingerTracker _finger = new();
    private readonly TouchScroller _scroller;
    private bool _onBar;

    // The card on the right: the save under the cursor, read from its file.
    private SaveLibraryRow? _shown;
    private SaveInsight? _insight;
    private bool _unreadable;
    private int _ficheTurn;

    /// <summary>Set by Home: opens a save in the box browser once this page has closed.</summary>
    public Func<DetectedSave, Task>? OpenSave { get; set; }

    public SaveLibraryPage(SaveLibraryViewModel viewModel, ISpriteService sprites)
    {
        _viewModel = viewModel;
        _sprites = sprites;
        BindingContext = viewModel;
        Title = "Saves";
        BackgroundColor = UiTokens.Housing;
        NavigationPage.SetHasNavigationBar(this, false);
        viewModel.ChipsChanged += Refresh;
        viewModel.ActionReported += _toast.Show;

        var title = new Label
        {
            Text = "Saves", FontFamily = DsChrome.PixelFont, FontSize = UiTokens.TextTitle,
            TextColor = UiTokens.Ink0, VerticalOptions = LayoutOptions.Center,
        };
        _tabs.PaintSurface += PaintGuard.Wrap("SaveLibraryPage.Tabs", PaintTabs);
        _tabs.Touch += TouchGuard.Wrap("SaveLibraryPage.TouchTabs", TouchTabs);
        var header = new Grid
        {
            ColumnSpacing = 16,
            ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)],
            Children = { title, _tabs },
        };
        Grid.SetColumn(_tabs, 1);

        _list.PaintSurface += PaintGuard.Wrap("SaveLibraryPage.List", PaintList);
        _list.Touch += TouchGuard.Wrap("SaveLibraryPage.TouchList", TouchList);
        _scroller = new TouchScroller(Dispatcher, () => _top * RowHeight(_list.CanvasSize), offset => ScrollTo(offset / RowHeight(_list.CanvasSize)),
            () => MostTop * RowHeight(_list.CanvasSize), () => _visible * RowHeight(_list.CanvasSize), () => SKRect.Empty, FingerTracker.Slop(), grabWidth: 0);
        _card.PaintSurface += PaintGuard.Wrap("SaveLibraryPage.Card", (_, args) =>
            SavesPaint.PaintCard(args.Surface.Canvas, args.Info, CardOf(_shown), _sprites, Redraw));
        var shelves = new Grid
        {
            ColumnSpacing = 12,
            ColumnDefinitions = [new(new GridLength(3, GridUnitType.Star)), new(new GridLength(2, GridUnitType.Star))],
            Children = { _list, _card },
        };
        Grid.SetColumn(_card, 1);

        var body = new Grid
        {
            Padding = new Thickness(14, 8, 14, 10),
            RowSpacing = 8,
            RowDefinitions = [new(GridLength.Auto), new(GridLength.Star)],
            Children = { header, shelves },
        };
        Grid.SetRow(shelves, 1);
        var bodyHost = new Grid { Children = { DsChrome.GridBackground(), body } };

        var footer = DsChrome.Footer(
            ("A", "Open", () => OnPadButton(PadButton.A)),
            ("X", "Card", () => OnPadButton(PadButton.X)),
            ("Y", "Snapshot", () => OnPadButton(PadButton.Y)),
            ("LR", "Filter", () => OnPadButton(PadButton.R)),
            ("+", "Hall of Fame", () => OnPadButton(PadButton.Start)),
            ("B", "Back", () => OnPadButton(PadButton.B)));

        var root = new Grid
        {
            RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)],
            Children = { DsChrome.TitleBar(), DsChrome.StatusStripWithClock("PKForge"), bodyHost, footer },
        };
        Grid.SetRow((View)root.Children[1], 1);
        Grid.SetRow(bodyHost, 2);
        Grid.SetRow(footer, 3);
        _hostGrid = new Grid { Children = { root } };
        _hostGrid.Add(_toast);
        _padPage = root;
        Dress();
        Content = _hostGrid;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        TouchMode.Changed += Dress;
        Dress();
        _ = _viewModel.LoadAsync();
        IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.Push(this);
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _scroller.Stop();
        TouchMode.Changed -= Dress;
        DropTouch();
        IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.Remove(this);
    }

    private SaveLibraryRow? Current => _index >= 0 && _index < _viewModel.Rows.Count ? _viewModel.Rows[_index] : null;

    /// <summary>The list was just refilled: the cursor stays on the row it was on, and the card follows it.</summary>
    private void Refresh()
    {
        _index = Math.Clamp(_index, 0, Math.Max(0, _viewModel.Rows.Count - 1));
        KeepInView();
        if (!ReferenceEquals(_shown, Current)) ShowFiche(Current);
        _tabs.InvalidateSurface();
        Redraw();
    }

    private void SelectChip(int index)
    {
        _index = 0;
        _top = 0;
        _reveal = true;
        _viewModel.SelectChip(index);
    }

    private void Redraw() => MainThread.BeginInvokeOnMainThread(() =>
    {
        _list.InvalidateSurface();
        _card.InvalidateSurface();
        RedrawTouch();
    });

    // ── The filter tabs ───────────────────────────────────────────────────────

    private void PaintTabs(object? sender, SKPaintSurfaceEventArgs args)
    {
        var canvas = args.Surface.Canvas;
        var size = new SKSize(args.Info.Width, args.Info.Height);
        var tabs = _viewModel.Chips.Select((chip, i) => new LivingDexPaint.GenTab($"{chip.Label} {chip.Count}", i == _viewModel.ChipIndex, false)).ToList();
        _tabHits = LivingDexPaint.PaintGenBar(canvas, size, tabs, alignEnd: true);
        // L and R turn the tabs: their key stands before them, when there is more than one.
        if (_tabHits.Length > 1)
        {
            var side = size.Height * 0.8f;
            Kit.PaintKey(canvas, "LR", SKRect.Create(_tabHits[0].Left - side - 6, (size.Height - side) / 2, side, side));
        }
    }

    private void TouchTabs(object? sender, SKTouchEventArgs args)
    {
        var result = _tabFinger.Handle(_tabs, args);
        if (result is FingerResult.SwipeLeft or FingerResult.SwipeRight)
        {
            SelectChip(_viewModel.ChipIndex + (result == FingerResult.SwipeLeft ? 1 : -1));
            return;
        }
        if (result != FingerResult.Tap) return;
        for (var i = 0; i < _tabHits.Length; i++)
            if (_tabHits[i].Contains(_tabFinger.Start))
            {
                if (i != _viewModel.ChipIndex) SelectChip(i);
                return;
            }
    }

    // ── The list ──────────────────────────────────────────────────────────────

    private static float Unit(SKSize size) => size.Width / SavesPaint.ListDesignWidth;

    private static SKRect ListArea(SKSize size)
    {
        var unit = Unit(size);
        return new SKRect(14f * unit, 14f * unit, size.Width - 40f * unit, size.Height - 14f * unit);
    }

    private static float RowHeight(SKSize size)
    {
        var area = ListArea(size);
        // Never none, even before the list has a size: offsets are divided by it.
        return Math.Max(1, area.Height / Math.Max(1, (int)(area.Height / (SavesPaint.RowDesign * Unit(size)))));
    }

    private static SKRect BarArea(SKSize size)
    {
        var (area, unit) = (ListArea(size), Unit(size));
        return new SKRect(size.Width - 50f * unit, area.Top, size.Width - 8f * unit, area.Bottom);
    }

    private void PaintList(object? sender, SKPaintSurfaceEventArgs args)
    {
        var canvas = args.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        var size = new SKSize(args.Info.Width, args.Info.Height);
        var unit = Unit(size);
        StoragePaint.WellPanel(canvas, new SKRect(0, 0, size.Width, size.Height), unit);
        var rows = _viewModel.Rows;
        if (rows.Count == 0)
        {
            // Said once the library is read: before, the well just waits.
            if (_viewModel.Status.Length == 0) return;
            canvas.Save();
            canvas.Scale(unit);
            var width = SavesPaint.ListDesignWidth;
            var lines = SummaryInk.Wrap(_viewModel.Status, 30, width - 120);
            var y = size.Height / unit / 2 - lines.Count * 20;
            foreach (var line in lines)
            {
                SummaryInk.Draw(canvas, line, width / 2, SummaryInk.Center(y + 18, 30), 30, Pksm.InkSoft, align: SKTextAlign.Center);
                y += 40;
            }
            canvas.Restore();
            return;
        }
        var area = ListArea(size);
        var rowHeight = RowHeight(size);
        var visible = Math.Max(1, (int)MathF.Round(area.Height / rowHeight));
        if (visible != _visible)
        {
            _visible = visible;
            KeepInView();
        }

        canvas.Save();
        var first = (int)_top;
        var between = _top - first;
        if (between > 0) canvas.ClipRect(new SKRect(0, area.Top, size.Width, area.Bottom));
        canvas.Translate(area.Left, area.Top - between * rowHeight);
        canvas.Scale(rowHeight / SavesPaint.RowDesign);
        var rowWidth = area.Width / (rowHeight / SavesPaint.RowDesign);
        for (var row = 0; row < _visible + (between > 0 ? 1 : 0) && first + row < rows.Count; row++)
        {
            var absolute = first + row;
            var save = rows[absolute];
            SavesPaint.PaintRow(canvas, new SKRect(0, row * SavesPaint.RowDesign, rowWidth, (row + 1) * SavesPaint.RowDesign),
                new SavesPaint.Row(save.Title, save.Who, save.Tag, save.Entry.Save), absolute == _index, Redraw);
        }
        canvas.Restore();
        // In hundredths of a row, so the bar follows a finger too.
        SearchListPaint.ScrollBar(canvas, BarArea(size), rows.Count * 100, (int)MathF.Round(_top * 100), _visible * 100, unit);
    }

    private int MostTop => Math.Max(0, _viewModel.Rows.Count - _visible);

    /// <summary>Whole rows again, with the cursor's among them.</summary>
    private void KeepInView()
    {
        _scroller.Stop();
        _reveal = true;
        _top = MathF.Round(_top);
        if (_index < _top) _top = _index;
        else if (_index >= _top + _visible) _top = _index - _visible + 1;
        _top = Math.Clamp(_top, 0, MostTop);
    }

    /// <summary>The list moves under the finger; the cursor and its card stay on their save.</summary>
    private void ScrollTo(float top)
    {
        top = Math.Clamp(top, 0, MostTop);
        // Less than a pixel from a whole row is that row.
        if (MathF.Abs(top - MathF.Round(top)) < 0.005f) top = MathF.Round(top);
        if (top == _top) return;
        _top = top;
        _list.InvalidateSurface();
    }

    private bool MoveCursor(int delta)
    {
        var count = _viewModel.Rows.Count;
        if (count == 0) return true;
        // A finger moved the list away from the cursor: it goes on from what is in sight.
        var (first, last) = TouchMode.On ? InSight() : ((int)MathF.Round(_top), (int)MathF.Round(_top) + _visible - 1);
        var index = Math.Clamp(_index < first ? first : _index > last ? last : _index + delta, 0, count - 1);
        if (index == _index) return true;
        _index = index;
        KeepInView();
        ShowFiche(Current);
        Redraw();
        return true;
    }

    /// <summary>A tap picks a save; a tap on the picked one shows its card. A drag scrolls, on the bar too; a sideways swipe turns the filters.</summary>
    private void TouchList(object? sender, SKTouchEventArgs args)
    {
        var size = _list.CanvasSize;
        if (args.ActionType == SKTouchAction.Pressed && _finger.Pressed is null && !_finger.Moving)
            _onBar = MostTop > 0 && args.Location.X >= BarArea(size).Left;
        var result = _finger.Handle(_list, args);
        if (_onBar)
        {
            _scroller.Stop();
            if (_finger.Pressed is null && !_finger.Moving) return;
            // The middle of the shown rows goes under the finger.
            var bar = BarArea(size);
            ScrollTo((_finger.At.Y - bar.Top) / Math.Max(1, bar.Height) * _viewModel.Rows.Count - _visible / 2f);
            return;
        }
        var tapped = _scroller.Handle(args);
        if (result is FingerResult.SwipeLeft or FingerResult.SwipeRight)
        {
            SelectChip(_viewModel.ChipIndex + (result == FingerResult.SwipeLeft ? 1 : -1));
            return;
        }
        if (tapped is not { } at) return;
        var area = ListArea(size);
        if (!area.Contains(at)) return;
        var hit = (int)(_top + (at.Y - area.Top) / RowHeight(size));
        if (hit >= _viewModel.Rows.Count) return;
        if (hit == _index)
        {
            ShowCardAsync(_viewModel.Rows[hit]).Observe("saves", ReportError);
            return;
        }
        _index = hit;
        ShowFiche(Current, atOnce: true);
        Redraw();
    }

    // ── The card ──────────────────────────────────────────────────────────────

    /// <summary>Fills the card for <paramref name="row"/>: what the list knows at once, then what the file says.</summary>
    private async void ShowFiche(SaveLibraryRow? row, bool atOnce = false)
    {
        try { await FillFicheAsync(row, atOnce); }
        catch (Exception error)
        {
            // async void: an escaping exception would close the app.
            AppLog.Error("saves", "The save details could not be shown", error);
            if (ReferenceEquals(_shown, row))
            {
                _unreadable = true;
                Redraw();
            }
        }
    }

    private async Task FillFicheAsync(SaveLibraryRow? row, bool atOnce)
    {
        var turn = ++_ficheTurn;
        _shown = row;
        _insight = null;
        _unreadable = false;
        Redraw();
        if (row is null) return;

        // A moment's pause: a cursor running down the list does not read every file. A finger chose this one.
        if (!atOnce) await Task.Delay(180);
        if (turn != _ficheTurn) return;
        var insight = await _viewModel.InsightAsync(row);
        if (turn != _ficheTurn) return;
        _insight = insight;
        _unreadable = insight is null;
        Redraw();
    }

    private static string Count(long value) => value.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// The card for a save: its party and its facts once the file is read, its name and file at once.
    /// What the save's own row says (trainer, play time, emulator) is not said again.
    /// </summary>
    private SavesPaint.Card? CardOf(SaveLibraryRow? row)
    {
        if (row is null) return null;
        var save = row.Entry.Save;
        var facts = new List<SavesPaint.Fact>();
        IReadOnlyList<SavesPaint.Member>? party = null;
        string? note = null;
        if (_insight is { } insight)
        {
            facts.Add(new("ID No.", insight.Ids.TidText));
            if (insight.Badges is { Total: > 0 } badges) facts.Add(new("Badges", $"{badges.Earned} of {badges.Total}"));
            if (insight.DexTotal > 0) facts.Add(new("Pokédex", Count(insight.DexCaught)));
            if (insight.Money > 0) facts.Add(new("Money", Count(insight.Money)));
            facts.Add(new("In boxes", Count(insight.Boxed)));
            facts.Add(new("Shiny", Count(insight.Shiny)));
            party = [.. (insight.PartyMembers ?? []).Select(MemberOf)];
        }
        else
        {
            note = _unreadable ? "PKForge couldn't read more from this file." : "Reading the save…";
        }
        var lines = new List<string>
        {
            $"Generation {save.Generation}" + (save.Language is { Length: > 0 } language ? $" · {language}" : ""),
            save.FolderHint is { Length: > 0 } folder ? $"{folder} · {save.FileName}" : save.FileName,
        };
        if (save.LastModified is { } modified) lines.Add($"Last changed {RestorePoints.When(modified, DateTimeOffset.Now)}");
        return new SavesPaint.Card(row.Title, party, facts, note, lines);
    }

    private SavesPaint.Member MemberOf(SlotSummary slot)
    {
        if (slot.IsEgg) return new SavesPaint.Member(slot.Look, "EGG", true, null);
        var species = slot.Species ?? 0;
        var type = HabitatCatalog.TypesFor(species, slot.Form).FirstOrDefault(t => t > 0);
        return new SavesPaint.Member(slot.Look, _viewModel.SpeciesName(species).ToUpperInvariant(), false, type > 0 ? type - 1 : null);
    }

    private async Task OpenAsync(DetectedSave save)
    {
        if (_leaving) return;
        _leaving = true;
        await Navigation.PopAsync(false);
        if (OpenSave is not null) await OpenSave(save);
    }

    /// <summary>What a button asked for stopped on an error: said at once, not left to look like a dead button.</summary>
    private void ReportError(Exception error) => _toast.Show(ErrorText.Plain(error), NoticeTone.Problem);

    public bool OnPadButton(PadButton button)
    {
        _touchBoard?.Drop();
        var was = _index;
        var taken = Press(button);
        // The cursor is where it was: no tick.
        if (_index == was) IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.Still();
        return taken;
    }

    private bool Press(PadButton button)
    {
        // The museum (or its loading screen) owns the pad while it opens and stays up.
        if (_museumOpen) return true;
        var row = Current;
        switch (button)
        {
            case PadButton.Up: return MoveCursor(-1);
            case PadButton.Down: return MoveCursor(1);
            case PadButton.A:
                if (row is not null) OpenAsync(row.Entry.Save).Observe("saves", ReportError);
                return true;
            case PadButton.Y:
                if (row is not null) SnapshotAsync(row).Observe("saves", ReportError);
                return true;
            case PadButton.X:
                if (row is not null) ShowCardAsync(row).Observe("saves", ReportError);
                return true;
            case PadButton.Start: MuseumAsync().Observe("saves", ReportError); return true;
            case PadButton.L: SelectChip(_viewModel.ChipIndex - 1); return true;
            case PadButton.R: SelectChip(_viewModel.ChipIndex + 1); return true;
            case PadButton.B: _ = Navigation.PopAsync(); return true;
            default: return true; // own the pad while this page is up
        }
    }

    /// <summary>The Hall of Fame of every save over this page; A on one opens it.</summary>
    private async Task MuseumAsync()
    {
        if (_museumOpen) return;
        _museumOpen = true;
        SaveLibraryRow? chosen;
        try { chosen = await HallTour.ShowAsync(_hostGrid, _viewModel, _sprites); }
        catch (Exception error)
        {
            AppLog.Error("museum", "The museum could not open", error);
            _toast.Show($"The museum couldn't open. {ErrorText.Plain(error)}");
            return;
        }
        finally { _museumOpen = false; }
        if (chosen is not null) await OpenAsync(chosen.Entry.Save);
    }

    private bool _museumOpen;

    /// <summary>The save's card over this page; L and R turn the saves of the list.</summary>
    private async Task ShowCardAsync(SaveLibraryRow row)
    {
        if (IPlatformApplication.Current?.Services.GetService<GameCardModel>() is not { } model) return;
        var end = await GameCard.ShowAsync(_hostGrid, _sprites, model, row.Entry.Save.DocumentId, () => [.. _viewModel.Rows.Select(shown => model.Find(shown.Entry.Save.DocumentId) ?? shown.Entry.Save)]);
        if (end.Open is { } save)
        {
            await OpenAsync(save);
            return;
        }
        await _viewModel.LoadAsync(keepStatus: true);
        // The cursor goes where the card was left, if the list still shows it.
        if (_viewModel.Rows.ToList().FindIndex(shown => shown.Entry.Save.DocumentId == end.LastSeen) is >= 0 and var at) _index = at;
        Refresh();
    }

    private async Task SnapshotAsync(SaveLibraryRow row)
    {
        var name = await TextPopup.ShowLineAsync(_hostGrid, $"Snapshot of {row.Title}", "A name, like: before the League", "");
        if (name is null) return;
        await _viewModel.SnapshotAsync(row, name);
    }
}
