using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Chrome;
using PKForge.Domain;
using PKHeX.Core;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;
using static PKForge.App.Views.GiftInk;

namespace PKForge.App.Views;

/// <summary>Where Mystery Gift is entered from.</summary>
internal enum GiftDoor { Menu, Database, InSave, Home }

/// <summary>
/// Mystery Gift, a world of its own: every distribution the games ever had, wound as one long ribbon
/// round the screen. The chosen gift is where its own ribbon, in the colours of its types, crosses the
/// white one. The page also holds the cards the save keeps and the gifts already received.
/// What a query answers lives in <see cref="WonderCardAlbum"/>, where each gift sits in <see cref="GiftSpool"/>.
/// </summary>
internal sealed partial class MysteryGiftPage : ISystemBackHandler
{
    private enum View { Menu, Generations, Database, Filters, Card, Reception, InSave, Numbers }

    private static int Places => TouchMode.On ? 10 : 9;
    private static readonly int[] AllGenerations = [4, 5, 6, 7, 8, 9];

    // ── Opening and closing ────────────────────────────────────────────────

    public static async Task ShowAsync(Grid host, BoxBrowserViewModel viewModel, ISaveEngineSession session, int? targetSlot, Action repaint, GiftDoor door = GiftDoor.Menu, WonderCardEntry? find = null)
    {
        var services = IPlatformApplication.Current?.Services;
        var service = services?.GetService<IEventDatabaseService>();
        if (services is null || service is null) return;

        // The first reading of the archive and the description of a thousand cards stay off the UI thread.
        var loading = LoadingOverlay.Show(host, "Mystery Gift", "Unrolling the ribbon…");
        MysteryGiftPage page;
        try
        {
            page = new MysteryGiftPage(host, viewModel, session, service, services, targetSlot, repaint, door);
            await Task.Run(page.LoadAsync);
            if (find is not null && page.Find(find)) page._find = find;
        }
        finally { loading.Close(); }

        if (page._own.All.Count == 0 && (door != GiftDoor.InSave || !page._keeps))
        {
            await PadMenu.ShowAsync(host, "Mystery Gift", door == GiftDoor.InSave
                ? "This game keeps no Mystery Gift cards that can be read."
                : "There are no gifts for this game.", "OK");
            return;
        }
        IsOpen = true;
        try { await page.RunAsync(); }
        finally { IsOpen = false; }
    }

    /// <summary>The page is on screen: its ribbon says what was received, so the box's own notice of the write stays quiet.</summary>
    internal static bool IsOpen { get; private set; }

    private readonly Grid _host;
    private readonly BoxBrowserViewModel _vm;
    private readonly ISaveEngineSession _session;
    private readonly IEventDatabaseService _service;
    private readonly ISpriteService _sprites;
    private readonly IGameDataService _data;
    private readonly InjectedGiftHistory _history;
    private readonly Action _repaintBox;
    private readonly GiftDoor _door;
    private readonly TaskCompletionSource _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SKCanvasView _canvas = new() { EnableTouchEvents = true };
    private readonly GiftCloth _cloth = new();
    private readonly long _openedAt = Environment.TickCount64;
    private EventGiftSaveProfile? _profile;
    private HashSet<int> _missing = [];
    private readonly VsyncLoop _moving;
    private IDispatcherTimer? _beat;
    private GamepadRouter? _router;
    private Grid? _overlay;
    private SecondScreenState? _second;
    private SecondScreenClaim? _claim;
    private View _seen;

    /// <summary>What is on the page. Going into something is heard opening, coming back is heard closing.</summary>
    private View Seen
    {
        get => _seen;
        set
        {
            var (from, to) = (Depth(_seen), Depth(value));
            // Receiving a gift is a scene of its own.
            var scene = View.Reception == _seen || View.Reception == value;
            // Another page has nothing of the turning of this one, but for a card that opens on it.
            if (_touch && value != _seen && value != View.Card) Halt();
            // What a finger was about to do was on the page that goes.
            if (value != _seen) _aimed = null;
            _seen = value;
            if (_router is null || scene) return;
            if (to > from) MenuSounds.Play(MenuSound.Open);
            else if (to < from) MenuSounds.Closed(value);
        }
    }

    private static int Depth(View view) => view switch { View.Menu => 0, View.Generations or View.InSave or View.Numbers => 1, View.Database => 2, _ => 3 };
    // Where a received Pokémon goes; null when there is no room. Let's Go fills its boxes one after the other, so not always the open one.
    private SlotRef? _place;
    private bool _busy, _closed;

    private MysteryGiftPage(Grid host, BoxBrowserViewModel viewModel, ISaveEngineSession session, IEventDatabaseService service,
        IServiceProvider services, int? targetSlot, Action repaint, GiftDoor door)
    {
        (_host, _vm, _session, _service, _repaintBox, _door) = (host, viewModel, session, service, repaint, door);
        _rows = Rows();
        _moving = new VsyncLoop(Step);
        _sprites = services.GetRequiredService<ISpriteService>();
        _data = services.GetRequiredService<IGameDataService>();
        _history = services.GetService<InjectedGiftHistory>() ?? new InjectedGiftHistory(null);
        _place = targetSlot is { } asked && !viewModel.OneList ? new(viewModel.BoxIndex, asked) : viewModel.FreeSlot();
        Seen = door switch { GiftDoor.Database => View.Database, GiftDoor.InSave => View.InSave, _ => View.Menu };
    }

    private async Task RunAsync()
    {
        _canvas.PaintSurface += PaintGuard.Wrap("MysteryGift.Paint", Paint);
        _canvas.Touch += TouchGuard.Wrap("MysteryGiftPage.OnTouch", OnTouch);
        _overlay = Kit.AttachOverlay(_host, _canvas);
        _beat = _canvas.Dispatcher.CreateTimer();
        _beat.Interval = TimeSpan.FromMilliseconds(100);
        _beat.Tick += (_, _) => Beat();
        _beat.Start();
        var services = IPlatformApplication.Current?.Services;
        _second = services?.GetService<SecondScreenState>();
        _claim = _second?.Routes.OpenOverlay(SecondScreenOwner.Gift);
        _router = services?.GetService<GamepadRouter>();
        _router?.Push(this);
        TouchMode.Changed += Restyle;
        _groundNow = GroundWanted;
        _rest = LoadRestAsync();
        Arrive();
        await _result.Task;
    }

    private void Close()
    {
        if (_closed) return;
        _closed = true;
        TouchMode.Changed -= Restyle;
        _beat?.Stop();
        _moving.Stop();
        _rows.Stop();
        _router?.Remove(this);
        _host.Remove(_overlay);
        _claim?.Release();
        if (_second is not null) _second.GiftLower = null;
        _result.TrySetResult();
    }

    private void Repaint() => MainThread.BeginInvokeOnMainThread(_canvas.InvalidateSurface);

    // ── The gifts ──────────────────────────────────────────────────────────

    /// <summary>A length of ribbon wound into turns.</summary>
    private sealed class Spool(WonderCardPage page)
    {
        public WonderCardPage Page { get; } = page;
        public IReadOnlyList<GiftPass> Turns { get; } = GiftSpool.Wind(page.Groups, page.Items.Count, Places);
        /// <summary>Set when it holds a choice (a search, the received ones): its end hangs free however long it is.</summary>
        public bool Loose { get; init; }
        public bool Endless => !Loose && Turns.Count >= GiftSpool.EndlessFrom;
        public int Around(int turn) => (turn % Turns.Count + Turns.Count) % Turns.Count;
        public string TitleOf(int group) => Page.Groups.Count == 0 ? "All" : Page.Groups[group].Title;
        public int CountOf(int group) => Page.Groups.Count == 0 ? Page.Items.Count : Page.Groups[group].Count;
    }

    private enum ShelfKind { Own, Generation, Everything, Received }

    /// <summary>A set of gifts, how it is asked about, and where the cursor is in it.</summary>
    private sealed class Shelf(ShelfKind kind, IReadOnlyList<WonderCardEntry> all, int generation = 0)
    {
        public ShelfKind Kind { get; } = kind;
        public int Generation { get; } = generation;
        public IReadOnlyList<WonderCardEntry> All { get; set; } = all;
        public WonderCardQuery Defaults { get; set; } = new();
        public WonderCardQuery Query { get; set; } = new();
        public Spool Spool { get; set; } = new(new WonderCardPage([], [], 0, 0));
        public int Index { get; set; }
    }

    // Where each gift is read from: the open save, or a blank one of its own games.
    private readonly List<(ISaveEngineSession Session, int Id)> _from = [];
    private readonly Dictionary<int, IReadOnlyList<WonderCardEntry>> _library = [];
    private readonly Dictionary<int, int> _events = [];
    private Shelf _own = new(ShelfKind.Own, []), _shelf = null!;
    private Task _rest = Task.CompletedTask;
    private bool _restReady;
    private (WonderCardEntry Entry, int Years, int DaysAgo)? _today;
    private IReadOnlyList<WonderCardEntry> _parade = [];

    private async Task LoadAsync()
    {
        await GiftArt.PreloadAsync();
        // Every generation at once: the tables these gifts are numbered in then never change under them.
        EventArchive.EnsureLoaded(AllGenerations);
        if (FromHome)
        {
            // No save: its own ribbon stays empty, the generations' are read with the first screen up.
            Wind(_own);
            _shelf = _own;
            return;
        }
        _profile = _service.GetSaveProfile(_session);
        _own = new Shelf(ShelfKind.Own, TakeOwn());
        try { _missing = [.. _session.GetMissingSpecies()]; }
        catch (Exception error) when (error is not OutOfMemoryException) { _missing = []; }
        _own.Defaults = WonderCardAlbum.DefaultQuery(_own.All);
        _own.Query = WonderCardQueryMemory.Restore(StoredQuery(), _own.Defaults) with { Missing = _missing };
        // Generations are for all the gifts at once, and "fits this save" for a save that says what fits it.
        if (_own.Query.Grouping == WonderCardGrouping.Generation) _own.Query = _own.Query with { Grouping = _own.Defaults.Grouping };
        if (_profile is null) _own.Query = _own.Query with { CompatibleOnly = false };
        Wind(_own);
        _shelf = _own;
        Select(0);
        var species = _own.All.Where(e => e.Gift.Kind == EventGiftKind.Pokemon && e.Gift.Details?.IsEgg != true).DistinctBy(e => e.Gift.Species).ToArray();
        _parade = ParadeOf(species);
        ReadInbox();
    }

    private static IReadOnlyList<WonderCardEntry> ParadeOf(WonderCardEntry[] species) =>
        [.. Enumerable.Range(0, Math.Min(24, species.Length)).Select(i => species[i * species.Length / Math.Min(24, species.Length)])];

    /// <summary>
    /// The gifts of the games other than the open one, kept for the life of the app: their cards are the same whichever
    /// save is open. Each opening of the page numbers them, and marks the received ones, for itself.
    /// </summary>
    private static class Archive
    {
        private static readonly Lock Gate = new();
        private static readonly Dictionary<(int Generation, int Game), IReadOnlyList<WonderCardEntry>> Known = [];
        // A gift's number is its place in these tables: a table read again starts all over.
        private static object[] _tables = [];

        private static object[] Tables() =>
        [
            EncounterEvent.EGDB_G4, EncounterEvent.EGDB_G5, EncounterEvent.EGDB_G6, EncounterEvent.EGDB_G7, EncounterEvent.EGDB_G7GG,
            EncounterEvent.EGDB_G8, EncounterEvent.EGDB_G8A, EncounterEvent.EGDB_G8B, EncounterEvent.EGDB_G9, EncounterEvent.EGDB_G9A,
        ];

        public static IReadOnlyList<WonderCardEntry> Of((int Generation, int Game) game, Func<IReadOnlyList<WonderCardEntry>> read)
        {
            lock (Gate)
            {
                var tables = Tables();
                if (!tables.SequenceEqual(_tables, ReferenceEqualityComparer.Instance))
                {
                    Known.Clear();
                    _tables = tables;
                }
                if (Known.TryGetValue(game, out var known)) return known;
                var gifts = read();
                if (Tables().SequenceEqual(tables, ReferenceEqualityComparer.Instance)) Known[game] = gifts;
                return gifts;
            }
        }
    }

    /// <summary>The gifts of another game, from the archive.</summary>
    private IReadOnlyList<WonderCardEntry> Take(ISaveEngineSession standIn, (int Generation, int Game) game)
    {
        var known = Archive.Of(game, () => WonderCardAlbum.CreateEntries(_service.GetGifts(standIn), SpeciesName, null, _ => false));
        int first;
        lock (_from)
        {
            first = _from.Count;
            _from.AddRange(known.Select(e => (standIn, e.Gift.Id)));
        }
        return [.. known.Select((e, i) => e with { Gift = e.Gift with { Id = first + i }, Received = _history.IsInjectedAnywhere(e.Gift) })];
    }

    /// <summary>The open save's gifts, renumbered so that those of several games never share a number.</summary>
    private IReadOnlyList<WonderCardEntry> TakeOwn()
    {
        var gifts = _service.GetGifts(_session);
        EventGift[] own;
        lock (_from)
        {
            own = [.. gifts.Select((g, i) => g with { Id = _from.Count + i })];
            _from.AddRange(gifts.Select(g => (_session, g.Id)));
        }
        return WonderCardAlbum.CreateEntries(own, SpeciesName, _profile, g => IsReceived(g, true));
    }

    private bool IsReceived(EventGift gift, bool ours) => !ours ? _history.IsInjectedAnywhere(gift)
        : _profile is { } p && (_history.IsInjected(InjectedGiftHistory.KeyFor(gift, p)) || _history.IsInjected(InjectedGiftHistory.KeyFor(gift, p with { GameLabel = InjectedGiftHistory.Bank })));

    /// <summary>The other generations' gifts, read while the first screen is already up.</summary>
    private async Task LoadRestAsync()
    {
        try
        {
            var (library, today) = await Task.Run(() =>
            {
                var formats = _own.All.Select(e => e.Gift.Details?.Format).ToHashSet();
                var read = new Dictionary<int, IReadOnlyList<WonderCardEntry>>();
                foreach (var generation in AllGenerations)
                {
                    var mine = generation == _profile?.Generation;
                    var gifts = new List<WonderCardEntry>(mine ? _own.All : []);
                    foreach (var (game, standIn) in _service.StandIns(_session, generation).Index())
                    {
                        // The open save already gives its own format's cards.
                        var others = Take(standIn, (generation, game));
                        if (!mine || !others.Any(e => formats.Contains(e.Gift.Details?.Format))) gifts.AddRange(others);
                    }
                    read[generation] = gifts;
                }
                var all = WonderCardAlbum.CollapseVariants([.. read.Values.SelectMany(g => g)], SaveLanguage);
                return (read, WonderCardAlbum.OfTheDay(all, DateOnly.FromDateTime(DateTime.Now)));
            });
            foreach (var (generation, gifts) in library)
            {
                _library[generation] = gifts;
                _events[generation] = gifts.DistinctBy(e => e.VariantKey).Count();
            }
            _today = today;
            if (FromHome)
                _parade = ParadeOf([.. library.Values.SelectMany(g => g).Where(e => e.Gift.Kind == EventGiftKind.Pokemon && e.Gift.Details?.IsEgg != true).DistinctBy(e => e.Gift.Species)]);
            _restReady = true;
            // Something was received while they were read.
            if (_written) Remark();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // The save's own gifts are there all the same.
            AppLog.Error("events", "The other generations' gifts could not be read", error);
        }
        Repaint();
    }

    private string? SaveLanguage => _profile is null ? null : GiftLanguages.TagFor(_profile.Language);
    private string SpeciesName(int species) => (uint)species < (uint)_data.SpeciesNames.Count ? _data.SpeciesNames[species] : $"#{species}";
    private ISaveEngineSession SourceOf(WonderCardEntry e)
    {
        lock (_from) return e.Gift.Id >= 0 && e.Gift.Id < _from.Count ? _from[e.Gift.Id].Session : _session;
    }
    private int GiftIdOf(WonderCardEntry e)
    {
        lock (_from) return _from[e.Gift.Id].Id;
    }
    /// <summary>The open save can take it; the others go to the Bank.</summary>
    private bool Ours(WonderCardEntry e) => ReferenceEquals(SourceOf(e), _session);
    private static bool IsItem(WonderCardEntry e) => e.Gift.Kind == EventGiftKind.Item;

    // ── What a gift looks like ─────────────────────────────────────────────

    private static bool Got(WonderCardEntry e) => e.Received;
    private bool Lacks(WonderCardEntry e) => !IsItem(e) && _missing.Contains(e.Gift.Species);
    private static SKImage ImageOf(SKBitmap bitmap) => GiftArt.ImageOf(bitmap);
    private static SKImage? FlagOf(string tag) => GiftArt.Flag(tag);
    private static GiftPicture? EggArt() => GiftArt.Egg;
    private GiftPicture? ItemOf(string name) => GiftArt.Item(name, Repaint);

    private static SpriteLook LookOf(EventGift gift) => new(gift.Species, gift.Details?.Form ?? 0, gift.Shiny);

    /// <summary>The large sprite, or the app's own art for a Pokémon that has none; null while it loads.</summary>
    private GiftPicture? BigOf(SpriteLook look)
    {
        if (!_sprites.TryGetShowdownFront(look, Repaint, out var front)) return null;
        if (front is null && (front = _sprites.GetSprite(look)) is null) { _sprites.Warm(look, Repaint); return null; }
        if (_large.TryGetValue(front, out var known)) return known;
        var drawn = StoragePaint.OpaqueBounds(front, new SKRectI(0, 0, front.Width, front.Height));
        var art = new GiftPicture(ImageOf(front), drawn.Width > 0 ? drawn : SKRect.Create(front.Width, front.Height), Math.Max(drawn.Width, drawn.Height) > 130);
        _large.AddOrUpdate(front, art);
        return art;
    }
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<SKBitmap, GiftPicture> _large = new();

    private readonly Dictionary<(ISaveEngineSession, int), IReadOnlyList<int>> _types = [];

    private IReadOnlyList<int> TypesOf(WonderCardEntry e)
    {
        if (IsItem(e) || e.Gift.Species <= 0) return [];
        var key = (SourceOf(e), e.Gift.Species);
        if (_types.TryGetValue(key, out var known)) return known;
        IReadOnlyList<int> types;
        try { types = [.. key.Item1.GetSpeciesTypes(e.Gift.Species).Where(TypeFacts.IsValid).Distinct()]; }
        catch (Exception error) when (error is not OutOfMemoryException) { types = []; }
        return _types[key] = types;
    }

    /// <summary>The stripes of its ribbon: its types, or its items' own colours.</summary>
    private IReadOnlyList<SKColor> Colours(WonderCardEntry e)
    {
        if (IsItem(e))
        {
            var items = e.Gift.Details?.Items ?? [];
            return items.Count == 0 ? [Dyes[0]] : [.. items.Take(5).Select(i => GiftArt.ItemColour(i.Name, Repaint))];
        }
        var types = TypesOf(e);
        return types.Count == 0 ? [Dyes[0]] : [.. types.Select(t => Mix(Type(t), Dark, 0.3f))];
    }

    private static string NameOf(WonderCardEntry e) => IsItem(e) ? e.Title
        : e.SpeciesName.Length == 0 ? e.Title : e.Gift.Details?.IsEgg == true ? $"{e.SpeciesName} Egg" : e.SpeciesName;

    /// <summary>The title printed on the card, when another is shown.</summary>
    private static string Printed(WonderCardEntry e) => e.TitleTranslated ? string.Join(' ', e.OriginalTitle.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) : "";

    /// <summary>The card's number, or its kind; and the region it was given in when the same card was in several.</summary>
    private static string NumberOf(WonderCardEntry e)
    {
        var number = e.Gift.CardId > 0 ? $"{e.Gift.CardId:0000}" : e.Gift.Details?.Format ?? "";
        return string.Join(", ", new[] { number, e.Source?.Region ?? "" }.Where(part => part.Length > 0));
    }

    private static string Given(WonderCardEntry e) => e.Date is { } d ? Day(d) : e.Year?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
    private static string Day(DateOnly d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static readonly string[] LanguageOrder = ["ENG", "FRE", "GER", "ITA", "SPA", "JPN", "KOR", "CHS", "CHT"];
    private static IReadOnlyList<string> LanguagesOf(WonderCardEntry e) =>
        [.. (e.Variants.Count > 0 ? e.Variants : [e]).Select(v => v.LanguageTag).OfType<string>().Distinct().OrderBy(t => Array.IndexOf(LanguageOrder, t) is var at and >= 0 ? at : 99)];

    private static int TypeOfMove(EventGiftDetails d, int i) => (i < d.MoveIds.Count ? DexFacts.Move(d.MoveIds[i])?.Type : null) ?? 0;
    private bool Searched(string move) => _shelf.Query.Search.Length > 2 && WonderCardAlbum.Normalize(move).Contains(WonderCardAlbum.Normalize(_shelf.Query.Search), StringComparison.Ordinal);

    /// <summary>The open box, called as the game calls it.</summary>
    private string Box
    {
        get
        {
            var box = _place?.Box ?? _vm.BoxIndex;
            try { if (_session.GetBoxName(box) is { Length: > 0 } name) return name; }
            catch (Exception error) when (error is not OutOfMemoryException) { /* its number says it as well */ }
            return $"Box {box + 1}";
        }
    }

    private string BoxName => _place is { Box: >= 0 } place ? $"{Box} · slot {place.Slot + 1}" : "Party";

    private string NoRoom => _vm.BoxIndex < 0 ? "Party full" : _vm.OneList ? "Boxes full" : $"{Box} full";

    /// <summary>Where a gift would go.</summary>
    private string Landing(WonderCardEntry e) =>
        FromHome ? HardcoreMode.Blocks(SaveAction.InjectEvent, out _) ? "Hardcore mode is on" : TakersLine(e)
        : !Ours(e) ? IsItem(e) ? $"Made for {GiftTargets.GamesOf(e.Gift.Details?.Format, e.Gift.Generation)}" : "Goes to the Bank"
        : HardcoreMode.Blocks(SaveAction.InjectEvent, out _) ? "Hardcore mode is on"
        : e.Gift.Details?.Opens is { Length: > 0 } opens ? $"Opens {opens}"
        : IsItem(e) ? "Goes in your Bag"
        : _place is null ? _vm.BoxIndex < 0 ? "Your party is full" : _vm.OneList ? "Your boxes are full" : $"{Box} is full"
        : _vm.BoxIndex < 0 ? "Joins your party" : $"Lands in {BoxName}";

    // ── Motion ─────────────────────────────────────────────────────────────

    private sealed record Motion(int Ms, Action<GiftCloth, float> Paint, Action? Then) { public long Start { get; set; } = Environment.TickCount64; }
    private Motion? _motion;
    private float _spun, _groundNow;
    private long _spunAt;
    private int _spunMs = 1;

    /// <summary>Plays a passage from 0 to 1, then goes on; at once when motion is off.</summary>
    private void Play(int ms, Action<GiftCloth, float> paint, Action? then = null)
    {
        if (!MotionSetting.Any) { _motion = null; then?.Invoke(); _canvas.InvalidateSurface(); return; }
        _motion = new Motion(ms, paint, then);
        Hurry();
    }

    /// <summary>A key pressed during a passage goes straight to its end.</summary>
    private void Finish()
    {
        while (_motion is { } motion)
        {
            _motion = null;
            motion.Then?.Invoke();
        }
    }

    private void Hurry()
    {
        if (!_closed) _moving.Start();
        _canvas.InvalidateSurface();
    }

    /// <summary>How far the ribbon still has to turn to reach the cursor.</summary>
    private float Spin
    {
        get
        {
            if (_spun == 0) return 0;
            var u = Math.Clamp((Environment.TickCount64 - _spunAt) / (float)_spunMs, 0, 1);
            return u >= 1 ? 0 : _spun * MathF.Pow(1 - u, 3);
        }
    }

    private float GroundWanted => Seen switch
    {
        View.Menu => 0,
        View.Generations or View.InSave or View.Numbers => 1,
        _ => _shelf.Spool.Turns.Count == 0 ? 0 : _shelf.Spool.Turns[TurnOf(_shelf)].Group % 4,
    };

    /// <summary>One frame of a passage, of the ribbon turning or of the ground changing colour; false once all is still.</summary>
    private bool Step(float elapsed)
    {
        if (_motion is { } motion)
        {
            var t = (Environment.TickCount64 - motion.Start) / (float)motion.Ms;
            // The gift waits in its ribbon, beating, until the save is written.
            if (Seen == View.Reception && !_written && t > 0.49f) motion.Start += (long)(0.08f * motion.Ms);
            else if (t >= 1)
            {
                _motion = null;
                motion.Then?.Invoke();
            }
            _canvas.InvalidateSurface();
            return true;
        }
        var ground = GroundWanted - _groundNow;
        var settling = Math.Abs(ground) > 0.01f;
        _groundNow = settling && MotionSetting.Any ? _groundNow + ground * (1 - MathF.Pow(0.92f, elapsed / 16)) : GroundWanted;
        if (_spun == 0 && !settling) return false;
        if (Spin == 0) (_spun, _running) = (0, false);
        _canvas.InvalidateSurface();
        return true;
    }

    private void Beat()
    {
        if (_moving.IsRunning) return;
        if (Math.Abs(GroundWanted - _groundNow) > 0.01f) Hurry();
        // Under a window, or with motion reduced, nothing is redrawn for nothing.
        else if (MotionSetting.Decorative && _router?.IsTop(this) != false) _canvas.InvalidateSurface();
    }

    private void Paint(object? sender, SKPaintSurfaceEventArgs args)
    {
        var g = _cloth;
        args.Surface.Canvas.Clear(SKColors.Black);
        if (_touch)
        {
            g.Begin(args.Surface.Canvas, args.Info.Width, args.Info.Height, 800, given: 160);
            ScreenEdge.Lean(-GiftCloth.Slope, 44 * g.Unit);
        }
        else g.Begin(args.Surface.Canvas, args.Info.Width, args.Info.Height);
        _touches.Clear();
        if (_motion is { } motion)
        {
            motion.Paint(g, Math.Clamp((Environment.TickCount64 - motion.Start) / (float)motion.Ms, 0, 1));
            g.Hits.Clear();
            _touches.Clear();
        }
        else Still(g);
        g.End();
        Publish();
    }

    private void Still(GiftCloth g)
    {
        switch (Seen)
        {
            case View.Menu: PaintMenu(g, 0); break;
            case View.Generations: PaintGenerations(g, 1); break;
            case View.Database: Scene(g, _shelf.Spool, TurnOf(_shelf) + Spin + _pull, Browsing()); break;
            case View.Filters when _touch: TouchFilters(g, 1); break;
            case View.Filters: Scene(g, _shelf.Spool, TurnOf(_shelf), Filtering(1)); break;
            case View.Card: Scene(g, _shelf.Spool, TurnOf(_shelf), Opened()); break;
            case View.Reception: PaintReception(g, 1); break;
            case View.InSave: PaintInSave(g, 0); break;
            case View.Numbers: PaintNumbers(g); break;
        }
    }

    private void Arrive()
    {
        switch (Seen)
        {
            case View.Menu: Play(520, (g, u) => PaintMenu(g, 0, u)); break;
            case View.InSave: Play(420, (g, u) => PaintInSave(g, 1 - u)); break;
            default: Play(520, (g, u) => Scene(g, _shelf.Spool, TurnOf(_shelf), Browsing() with { Dx = Winding(u), Facts = false, Mon = Math.Clamp(u * 2 - 1, 0, 1), Live = false }), _find is null ? null : OpenFound); break;
        }
    }

    /// <summary>The other turns winding on from the right, the nearest first.</summary>
    private Func<int, float> Winding(float u, bool all = false)
    {
        var far = 40 + _cloth.W;
        return j => j == 0 && !all ? 0 : far * (1 - Ease(Math.Clamp(u * 1.5f - 0.1f * Math.Abs(j), 0, 1)));
    }

    // ── Keys and touch ─────────────────────────────────────────────────────

    private (SKRect Area, int Turns) _threads;
    private readonly FingerTracker _finger = new();
    private readonly RowTouchScroller _rows;
    // How far, in turns, a finger holds the ribbon from the turn it shows.
    private float _pull;
    // This touch is on the threads; it stopped a ribbon running on; it goes sideways, once that is known.
    private bool _onThreads, _caught;
    private bool? _sideways;
    // The ribbon runs on after a finger let it go.
    private bool _running;

    /// <summary>Where the cursor is, whichever the view. Busy counts: a filter that opens its list is a step too.</summary>
    private (View, bool, int, int, WonderCardQuery, int, int, int, int, int) Spot =>
        (Seen, _busy, _corner, _shelf.Index, _shelf.Query, _filter, _act, _kept, _number, _generation);

    public bool OnPadButton(PadButton button)
    {
        // A key takes over from the finger: nothing comes of what it did so far.
        if (_touch) (_byPad, _aimed) = (true, null);
        if (_touch && (_finger.Pressed is not null || _finger.Moving)) LetGo();
        return Do(button);
    }

    /// <summary>What one of the buttons does, whoever asks.</summary>
    private bool Do(PadButton button)
    {
        if (_busy || _closed) { _router?.Still(); return true; }
        if (Seen == View.Reception && _motion is not null)
        {
            _router?.Still();
            // The first press only skips to what was received.
            if (_written) { Finish(); _canvas.InvalidateSurface(); }
            return true;
        }
        Finish();
        _rows.Stop();
        var was = Spot;
        switch (Seen)
        {
            case View.Menu: OnMenu(button); break;
            case View.Generations: OnGenerations(button); break;
            case View.Database: OnDatabase(button); break;
            case View.Filters: OnFilters(button); break;
            case View.Card: OnCard(button); break;
            case View.Reception: if (button is PadButton.A or PadButton.B) LeaveReception(); break;
            case View.InSave: OnInSave(button); break;
            case View.Numbers: OnNumbers(button); break;
        }
        // The cursor is where it was: no tick.
        if (Spot == was) _router?.Still();
        if (!_closed) _canvas.InvalidateSurface();
        return true; // the page owns the pad while it is open
    }

    private void OnTouch(object? sender, SKTouchEventArgs args)
    {
        args.Handled = true;
        if (_touch) { Fingered(args); return; }
        if (_busy || _closed)
        {
            _finger.Drop();
            if (_pull != 0) Unhand(0);
            return;
        }
        var held = _finger.Pressed is not null || _finger.Moving;
        var result = _finger.Handle(_canvas, args);
        var browsing = Seen == View.Database && _motion is null && _asking is null;
        if (args.ActionType == SKTouchAction.Pressed && _finger.Pressed is { } pressed && (!held || result == FingerResult.Cancelled))
        {
            _onThreads = browsing && _threads.Area.Contains(pressed);
            _sideways = null;
            // A finger on a ribbon still running stops it: that touch chooses nothing.
            _caught = browsing && !_onThreads && _running && Spin != 0;
            if (_caught) Pull(0);
        }
        if (_onThreads)
        {
            if (browsing && (_finger.Pressed is not null || _finger.Moving)) ToThread(_finger.At.Y);
            return;
        }
        // Six places or eight numbers to a turn: these go a turn at a time.
        var tapped = Seen is View.InSave or View.Numbers ? _rows.Handle(args) : result == FingerResult.Tap && !_caught ? _finger.Start : null;
        switch (result)
        {
            case FingerResult.Drag:
                _sideways ??= Math.Abs(_finger.At.X - _finger.Start.X) > Math.Abs(_finger.At.Y - _finger.Start.Y);
                if (browsing && (_sideways == false || _caught)) Pull(-_finger.Delta.Y / _cloth.Unit / Pitch);
                return;
            case FingerResult.SwipeLeft or FingerResult.SwipeRight when _sideways == true && !_caught && _motion is null && _asking is null && Seen is View.Database or View.Generations or View.Card or View.InSave or View.Numbers:
                OnPadButton(result == FingerResult.SwipeLeft ? PadButton.R : PadButton.L);
                return;
        }
        if (_finger.Pressed is not null || _finger.Moving) return;
        if (_pull != 0) Unhand(result == FingerResult.Cancelled ? 0 : -_finger.Speed.Y / _cloth.Unit / Pitch);
        if (tapped is { } at) Tapped(at);
    }

    private void Tapped(SKPoint at)
    {
        if (_motion is not null)
        {
            // While the save is being written, or before what was received is shown, a tap only skips. A card's
            // actions come up right where it was tapped, and one of them writes: a second tap there is no answer.
            var skips = Seen is View.Reception or View.Card;
            OnPadButton(PadButton.R3);
            if (skips || Seen == View.Card || _busy || _closed) return;
            _cloth.Lay(Still);
        }
        for (var i = _cloth.Hits.Count - 1; i >= 0; i--)
            if (_cloth.Hits[i].Area.Contains(at)) { _cloth.Hits[i].Tap(); _canvas.InvalidateSurface(); return; }
        if (Seen is View.Card or View.Filters) OnPadButton(PadButton.B);
        else if (Seen == View.Reception) OnPadButton(PadButton.A);
    }

    /// <summary>The ribbon follows the finger; the turn nearest its place is the white one.</summary>
    private void Pull(float by)
    {
        var (turns, turn, endless) = Ring;
        if (turns == 0) return;
        (_pull, _spun, _running) = (_pull + Spin + by, 0, false);
        if (!endless) _pull = Math.Clamp(_pull, -turn, turns - 1 - turn);
        var whole = (int)MathF.Round(_pull);
        if (whole != 0)
        {
            _told = null;
            Lie(turn + whole);
            _pull -= whole;
        }
        _canvas.InvalidateSurface();
    }

    /// <summary>The finger lets go: the ribbon runs on by its speed (turns per ms), and stops on a turn.</summary>
    private void Unhand(float speed)
    {
        var (turns, turn, endless) = Ring;
        if (turns == 0 || !MotionSetting.Any) { Halt(); _canvas.InvalidateSurface(); return; }
        // As far as the app's lists run on, all their glides added up.
        var to = (int)MathF.Round(Math.Clamp(_pull + speed * 320, -60, 60));
        if (!endless) to = Math.Clamp(to, -turn, turns - 1 - turn);
        if (to != 0)
        {
            _told = null;
            Lie(turn + to);
        }
        (_spun, _pull) = (_pull - to, 0);
        _running = Math.Abs(_spun) > 1;
        // It leaves the finger at the finger's speed: the easing starts three times as fast as it goes on average.
        _spunMs = _running ? (int)Math.Clamp(3 * Math.Abs(_spun / speed), 260, 1600) : 260;
        _spunAt = Environment.TickCount64;
        Hurry();
    }

    /// <summary>The ribbon is where its cursor is, at once.</summary>
    private void Halt() => (_spun, _pull, _running) = (0, 0, false);

    private RowTouchScroller Rows() => new(_canvas.Dispatcher,
        () => Seen == View.Numbers ? _number / NumbersPerTurn : _kept / KeptPerTurn,
        row =>
        {
            _told = null;
            if (Seen == View.Numbers) _number = Math.Clamp(row * NumbersPerTurn + _number % NumbersPerTurn, 0, Math.Max(0, _flagged.Count - 1));
            else if (Seen == View.InSave) _kept = Math.Clamp(row * KeptPerTurn + _kept % KeptPerTurn, 0, Math.Max(0, _cards.Count - 1));
            _canvas.InvalidateSurface();
        },
        () => _busy || _asking is not null || _motion is not null ? 0
            : Seen == View.Numbers ? (_flagged.Count - 1) / NumbersPerTurn : Seen == View.InSave ? (_cards.Count - 1) / KeptPerTurn : 0,
        () => Pitch * _cloth.Unit, _ => true, FingerTracker.Slop());

    private void ToThread(float y)
    {
        var (area, turns) = _threads;
        if (turns == 0 || area.Height <= 0) return;
        GoTo((int)Math.Clamp((y - area.Top) / area.Height * turns, 0, turns - 1), 0);
    }
}
