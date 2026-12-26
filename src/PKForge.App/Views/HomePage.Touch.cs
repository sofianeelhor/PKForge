using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// Home for the fingers, painted on one canvas over the pad's own: what is about the whole shelf along the top,
/// the games between, the places PKForge leads to along the foot. A game opens with a touch; its card is on its
/// own plate, and under a finger that rests.
/// </summary>
public sealed partial class HomePage
{
    private Grid _padHome = null!;
    private SKCanvasView? _touch;
    private TouchBoard? _touchBoard;
    private SideGrip? _shelfGrip;
    private readonly TouchStrips<int> _tiles = new();
    private readonly TouchCovers _covers = new();
    private ICustomGameArtStore? _artStore;
    /// <summary>The last press was a pad's: its cursor shows.</summary>
    private bool _padded;
    private string? _bankNews, _parkNews, _settingsNews;
    private float _shelfRoom, _tileStep;

    /// <summary>The places as they stand along the foot, and Settings above: the pad's cursor goes from one to the next of these.</summary>
    private static readonly int[] TouchOrder = [0, 1, 4, 3, 2, 5];

    /// <summary>Puts on the look the player chose: the pad's page, or the fingers'.</summary>
    private void Dress()
    {
        var touch = TouchMode.On;
        _padHome.IsVisible = !touch;
        if (_touch is not null) _touch.IsVisible = touch;
        // The cartridges of the page out of sight are not built.
        if (!ReferenceEquals(BindableLayout.GetItemsSource(_shelfItems), touch ? null : _viewModel.Groups))
            BindableLayout.SetItemsSource(_shelfItems, touch ? null : _viewModel.Groups);
        if (!touch)
        {
            DropTouch();
            CenterShelf();
            return;
        }
        if (_touch is null)
        {
            var canvas = _touch = new SKCanvasView { EnableTouchEvents = true };
            var frame = new FrameInvalidator(canvas);
            _touchBoard = new TouchBoard(canvas, frame.Request)
            {
                Busy = () => _opening is not null || IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.IsTop(this) == false,
            };
            canvas.PaintSurface += PaintGuard.Wrap("HomePage.Touch", (_, args) => PaintTouch(args.Surface.Canvas, args.Info));
            canvas.Touch += TouchGuard.Wrap("HomePage.Touch", (_, args) =>
            {
                _lastPressMs = Environment.TickCount64;
                if (args.ActionType == SKTouchAction.Pressed) _padded = false;
                _touchBoard.Touch(args);
            });
            _hostGrid.Insert(1, canvas);
        }
        _touchBoard!.Redraw();
    }

    private void OnStyleChanged()
    {
        // The cursor starts over on the shelf: the two pages do not stand their places in the same order.
        FocusAchievements(false);
        ClearCardFocus();
        Dress();
    }

    /// <summary>Home comes to the front.</summary>
    private void WakeTouch()
    {
        TouchMode.Changed += OnStyleChanged;
        _artStore = GameArt.Custom;
        if (_artStore is not null) _artStore.Changed += OnArtChanged;
        Dress();
    }

    private void RestTouch()
    {
        TouchMode.Changed -= OnStyleChanged;
        if (_artStore is not null) _artStore.Changed -= OnArtChanged;
        DropTouch();
    }

    private void DropTouch()
    {
        _touchBoard?.Drop();
        _shelfGrip?.Stop();
    }

    /// <summary>This Home is closed for good: another one took its place.</summary>
    private void FreeTouch()
    {
        DropTouch();
        _tiles.Free();
        _touchBoard?.Free();
    }

    private void OnArtChanged(string key) => MainThread.BeginInvokeOnMainThread(() =>
    {
        _covers.Forget();
        _artChanges++;
        RedrawTouch();
    });

    private int _artChanges;

    private void RedrawTouch()
    {
        if (TouchMode.On) _touchBoard?.Redraw();
    }

    // ── What is asked for by a touch ───────────────────────────────────────

    /// <summary>A touch takes the cursor to its game: the lower screen, and what is asked for next, are about it.</summary>
    private void TakeGame(SaveCard card)
    {
        FocusAchievements(false);
        ClearCardFocus();
        if (_viewModel.Groups.IndexOf(card) is >= 0 and var at) _shelfIndex = at;
        foreach (var group in _viewModel.Groups) group.IsSelected = ReferenceEquals(group, card);
        UpdateShelfCount();
        if (IPlatformApplication.Current?.Services.GetService<SecondScreenState>() is { } state) state.PreviewGame = card.Save;
    }

    private void OpenTouched(SaveCard card)
    {
        TakeGame(card);
        OpenCardAsync(card).Observe("home", ReportError);
    }

    private void CardTouched(SaveCard card)
    {
        TakeGame(card);
        ShowGameCardAsync(card).Observe("home", ReportError);
    }

    /// <summary>The place beside the cursor's, as the fingers' page lays them out.</summary>
    private int BesideCard(int way) => TouchOrder[Math.Clamp(Array.IndexOf(TouchOrder, _cardIndex) + way, 0, TouchOrder.Length - 1)];

    /// <summary>The pad's cursor went to a game: it comes into sight.</summary>
    private void RevealGame()
    {
        if (!TouchMode.On || _shelfGrip is not { } grip || _tileStep <= 0) return;
        grip.Set(_shelfIndex * _tileStep - (_shelfRoom - _tileStep) / 2);
        RedrawTouch();
    }

    // ── The page ───────────────────────────────────────────────────────────

    private static DialTone Tone => DialTone.Current;

    private void PaintTouch(SKCanvas c, SKImageInfo info) => _touchBoard!.Paint(c, info, a =>
    {
        var p = a.P;
        a.Ground();
        PaintTop(a);
        var more = p.Height - TouchPage.Tall;
        var tall = 102 + more * .25f;
        var foot = p.Height - 8 - tall;
        PaintGames(a, 54, foot - 10, 124 + more * .3f);
        if (!_placesHeld) PaintPlaces(a, foot, tall);
    });

    private void PaintTop(TouchArt a)
    {
        var (count, reading) = (_viewModel.Groups.Count, _viewModel.IsBusy);
        var games = count == 0 ? "" : count == 1 ? "1 game" : $"{count} games";
        (string Icon, string Word, Action Act, int Card)[] plates =
        [
            ("art_achievements", _achievementsCount.Text ?? "", () => ShowAchievementsAsync().Observe("home", ReportError), -1),
            ("px_filter", _viewModel.Filter.Caption, () => ShowFilterMenuAsync().Observe("home", ReportError), -2),
            ("px_create", "Add", () => ShowLinkMenuAsync().Observe("home", ReportError), -2),
            ("art_reset", "Restore points", () => PushRestorePointsAsync().Observe("home", ReportError), -2),
            ("art_settings", "", () => ShowSettingsAsync().Observe("home", ReportError), 5),
        ];
        var aimed = !_padded ? 0 : _zone == 2 ? -1 : _zone == 1 && _cardIndex == 5 ? 5 : 0;
        a.Layer("top", (games, reading, _achievementsCount.Text, _viewModel.Filter.Caption, aimed, _achievementsNews.Text, _settingsNews), b =>
        {
            b.A.Text("PKForge", 16, 24, Tone.Rim, 24, shade: Tone.Shade);
            b.A.Text(games, 28 + ChipArt.Measure("PKForge", 24), 26, TouchArt.Soft, shade: Tone.Shade);
            // Laid from the right, each as wide as its word asks.
            var x = b.P.Width - 42;
            for (var i = plates.Length - 1; i >= 0; i--)
            {
                var (icon, word, act, card) = plates[i];
                var wide = word.Length == 0 ? 46 : 52 + ChipArt.Measure(word);
                x -= wide;
                var lit = aimed != 0 && aimed == card;
                var ink = TouchArt.InkOf(lit ? TouchLook.Lit : TouchLook.Cold);
                var shape = DialArt.Lean(x + 8, x + wide + 8, 2, 44, -8, 2);
                b.A.Plate(shape, lit ? DialPlate.Gloss : DialPlate.Cold, shadow: lit);
                SaveDial.Icon(b.A, icon, word.Length == 0 ? x + wide / 2 + 4 : x + 21, 23, ink, 1);
                b.A.Text(word, x + 36, 24, Tone.Light ? ink : Tone.Rim, shade: lit ? SaveDial.Under : Tone.Shade);
                // What stands between two of them belongs to the nearer one.
                b.Hit(DialArt.Lean(x + 3, x + wide + 14, 0, 48, -8, 0), act);
                if ((card == -1 ? _achievementsNews.Text : card == 5 ? _settingsNews : null) is { Length: > 0 } news) News(b, news, x + wide + 6, 36);
                x -= 13;
            }
        }, new(0, 0, a.P.Width + 1, 56));
    }

    /// <summary>What is new somewhere: the gold tag the pad's page hangs on its cards. Its right end and its top.</summary>
    private static void News(TouchArt a, string text, float right, float top)
    {
        var (wide, ink) = (ChipArt.Measure(text) + 18, new SKColor(0x14, 0x0E, 0x16));
        a.A.Plate(DialArt.Lean(right - wide + 4, right, top, top + 18, -4, 0), new DialPlate(new SKColor(0xFF, 0xCE, 0x46), null, ink, 1.5f));
        a.A.Text(text, right - wide / 2 - 1, top + 9, ink, align: SKTextAlign.Center);
    }

    private void PaintPlaces(TouchArt a, float top, float tall)
    {
        (string Picture, Action Act)[] places =
        [
            (HomeTitleView.Bank, () => PushAsync<BankPage>().Observe("home", ReportError)), (HomeTitleView.Saves, () => PushSavesAsync().Observe("home", ReportError)),
            (HomeTitleView.Events, () => OpenGiftsAsync().Observe("home", ReportError)), (HomeTitleView.Park, () => PushParkAsync().Observe("home", ReportError)),
            (HomeTitleView.Dex, () => OpenAutopilotAsync().Observe("home", ReportError)),
        ];
        var aimed = _padded && _zone == 1 ? Array.IndexOf(TouchOrder, _cardIndex) : -1;
        a.Layer("places", (aimed, _bankNews, _parkNews), b =>
        {
            var step = (b.P.Width - 15) / places.Length;
            var slant = -tall * .12f;
            // One size for them all, the widest one's.
            var most = places.Max(place => HomeTitleView.Picture(place.Picture)?.Item2.Width ?? 0);
            var size = most > 0 ? (step - 18) * b.P.Unit * HomeTitleView.FilePixel / most : 0;
            for (var i = 0; i < places.Length; i++)
            {
                var x = 2 - slant + i * step;
                var shape = DialArt.Lean(x, x + step - 8, top, top + tall, slant, 3);
                b.A.Plate(shape, i == aimed ? DialPlate.Gloss : DialPlate.Cold, shadow: i == aimed);
                if (HomeTitleView.Picture(places[i].Picture) is var (image, ink)) Lettering(b, image, ink, x + (step - 8 + slant) / 2, top + tall / 2, size);
                b.Hit(shape, places[i].Act);
                if ((i == 0 ? _bankNews : i == 3 ? _parkNews : null) is { Length: > 0 } news) News(b, news, x + step - 12, top - 7);
            }
        }, new(0, top - 10, a.P.Width + 1, a.P.Height + 1));
    }

    /// <summary>The artist's lettering, <paramref name="size"/> screen pixels to each of its own: whole ones, unless that leaves it far too small.</summary>
    private static void Lettering(TouchArt a, SKImage image, SKRectI ink, float x, float y, float size)
    {
        var u = a.P.Unit;
        var whole = MathF.Floor(size) >= size * .75f;
        var step = (whole ? MathF.Floor(size) : size) / HomeTitleView.FilePixel / u;
        var (left, top) = (MathF.Round((x - ink.Width * step / 2) * u) / u, MathF.Round((y - ink.Height * step / 2) * u) / u);
        a.A.Canvas.DrawImage(image, ink, SKRect.Create(left, top, ink.Width * step, ink.Height * step), whole ? ChipArt.Nearest : ChipArt.Soft);
    }

    // ── The games ──────────────────────────────────────────────────────────

    private void PaintGames(TouchArt a, float top, float bottom, float wide)
    {
        const float between = 19, side = 14;
        var (p, games) = (a.P, _viewModel.Groups);
        _tileStep = wide + between;
        _shelfRoom = p.Width - side * 2 + between;
        if (games.Count == 0)
        {
            PaintNoGames(a, (top + bottom) / 2);
            return;
        }
        var row = games.Count * _tileStep;
        _shelfGrip ??= new SideGrip(Dispatcher, () => MathF.Max(0, _viewModel.Groups.Count * _tileStep - _shelfRoom), () => _shelfRoom, RedrawTouch);
        // A scan or a filter may have left fewer games than the row was pushed by.
        var offset = MathF.Min(_shelfGrip.Offset, MathF.Max(0, row - _shelfRoom));
        // Few games stand in the middle.
        var start = side + MathF.Max(0, (_shelfRoom - row) / 2) - offset;
        _tiles.Begin(a);
        a.Cut(top - 2, bottom + 2);
        var within = new SKRect(-1, top - 2, p.Width + 1, bottom + 3);
        for (var i = 0; i < games.Count; i++)
        {
            var x = start + i * _tileStep;
            if (x + wide < -4 || x > p.Width + 4) continue;
            var (card, lit) = (games[i], _padded && _zone == 0 && i == _shelfIndex);
            // Painted at the screen's left, whichever place it takes.
            _tiles.Lay(a, i, (card, lit, top, bottom, wide, _artChanges), new(0, top - 3, wide + 6, bottom + 3), new(x - 3, 0), within, b => PaintGame(b, card, lit, 3, top, bottom, wide));
        }
        if (row > _shelfRoom) a.Grip([new(0, top), new(p.Width, top), new(p.Width, bottom), new(0, bottom)], _shelfGrip);
    }

    private void PaintNoGames(TouchArt a, float y)
    {
        var x = a.P.Width / 2;
        var (said, word, icon, act) = _viewModel.IsBusy ? ("Reading your games…", "", "", null)
            : _viewModel.Saves.Count > 0 ? ("None of your games is here.", "All games", "px_all", () => { _viewModel.ApplyFilter(ShelfFilter.Default); MoveShelf(0); })
            : ("No games yet.", "Add games", "px_create", (Action)(() => ShowLinkMenuAsync().Observe("home", ReportError)));
        a.A.Text(said, x, act is null ? y : y - 34, Tone.Rim, 24, SKTextAlign.Center, Tone.Shade);
        if (act is not null) a.Button(DialArt.Lean(x - 82, x + 98, y - 4, y + 50, -11, 2), word, icon, act, TouchLook.Lit, 24, scale: 1.6667f);
    }

    private void PaintGame(TouchArt a, SaveCard card, bool lit, float x, float top, float bottom, float wide)
    {
        var t = Tone;
        var (right, cut) = (x + wide, bottom - 40 - MathF.Min(6, (wide - 124) * .3f));
        var body = lit ? DialPlate.Gloss : new DialPlate(PksmPaint.Mix(t.PlaceTop, t.Panel, .3f), t.Panel, PksmPaint.Mix(t.Line, t.Edge, .15f), 1);
        a.A.Plate([new(x, top, 2), new(right, top, 2), new(right, bottom, 2), new(x, bottom, 2)], body, shadow: lit);

        // A third line, how it is played and when last, where there is room for it.
        var three = bottom - top >= 215;
        var name = cut - (three ? 54 : 37);
        var middle = x + wide / 2;
        var (ink, soft) = lit ? (t.Ink, t.Light ? t.Ink : t.ColdInk) : (t.Rim, TouchArt.Soft);
        a.A.Text(ChipArt.Fit(card.ShelfTitle, wide - 10), middle, name, ink, align: SKTextAlign.Center, shade: t.Shade);
        a.A.Text(ChipArt.Fit(card.TrainerLine, wide - 10), middle, name + 17, soft, align: SKTextAlign.Center);
        if (three) a.A.Text(ChipArt.Fit(card.DetailLine, wide - 10), middle, name + 34, soft, align: SKTextAlign.Center);
        Cartridge(a, card, middle - (card.HasSeveralSaves ? 2 : 0), (top + name - 12) / 2, MathF.Min((name - top - 36) / 72, (wide - 52) / 72), right - 4);
        a.Hit(new SKRect(x - 8, top - 4, right + 8, cut), () => OpenTouched(card), hold: _ => { CardTouched(card); return DoneGrip.One; });

        DialPoint[] plate = [new(x + 1, cut), new(right - 1, cut), new(right - 1, bottom - 1, 1), new(x + 1, bottom - 1, 1)];
        a.A.Plate(plate, new DialPlate(t.ColdTop, t.ColdBottom, null, 0));
        a.A.Rect(x + 1, cut, right, cut + 1, PksmPaint.Mix(t.Line, t.Edge, .35f));
        var word = ChipArt.Measure("Card");
        SaveDial.Icon(a.A, "card", middle - word / 2 - 7, (cut + bottom) / 2, t.ColdInk, 1);
        a.A.Text("Card", middle - word / 2 + 8, (cut + bottom) / 2 + 1, t.ColdInk, shade: t.Shade);
        a.Hit(new SKRect(x - 8, cut, right + 8, bottom + 4), () => CardTouched(card));
    }

    /// <summary>The game as its cartridge, in its save's colour; the others of the same game behind it.</summary>
    private void Cartridge(TouchArt a, SaveCard card, float x, float y, float k, float right)
    {
        var plastic = SaveColors.For(card.ColorKey, card.Generation);
        var (body, edge) = (plastic.ToSKColor(), plastic.AddLuminosity(-0.15f).ToSKColor());
        var dark = new SKColor(16, 20, 36);
        if (card.HasManySaves) Shell(-9, -9);
        if (card.HasSeveralSaves) Shell(8, 9);
        Shell(0, 0);
        DialPoint[] sticker = [At(-25, -22, 3), At(25, -22, 3), At(25, 30, 3), At(-25, 30, 3)];
        a.A.Plate(sticker, new DialPlate(dark, dark, SKColors.Black.WithAlpha(120), 1));
        _covers.Paint(a, card.Save, x, y + 4 * k, 45 * k, Tone.Light ? new SKColor(150, 214, 255) : Tone.Best);
        if (!card.HasSeveralSaves) return;
        var wide = ChipArt.Measure(card.CountBadge) + 12;
        var (left, top) = (MathF.Min(x + 45 * k - wide / 2 + 2, right - wide), y + 16 * k);
        a.A.Plate([new(left, top, 2), new(left + wide, top, 2), new(left + wide, top + 18, 2), new(left, top + 18, 2)], new DialPlate(dark, dark, null, 0));
        a.A.Text(card.CountBadge, left + wide / 2, top + 9, SKColors.White, align: SKTextAlign.Center);

        DialPoint At(float dx, float dy, float round) => new(x + dx * k, y + dy * k, round * k);

        void Shell(float degrees, float aside)
        {
            using var path = DialArt.Path([At(-32.5f, -36, 6), At(32.5f, -36, 6), At(32.5f, 36, 6), At(-32.5f, 36, 6)]);
            using var strip = DialArt.Path([At(-31, -34.5f, 5), At(31, -34.5f, 5), At(31, -27.5f, 0), At(-31, -27.5f, 0)]);
            if (degrees != 0)
            {
                var turned = SKMatrix.CreateRotationDegrees(degrees, x, y).PostConcat(SKMatrix.CreateTranslation(aside * k, 0));
                path.Transform(turned);
                strip.Transform(turned);
            }
            a.A.Plate(path, new DialPlate(body, body, edge, 1.5f));
            a.A.Plate(strip, new DialPlate(dark, dark, null, 0));
        }
    }
}
