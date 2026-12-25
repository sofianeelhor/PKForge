using PKForge.App.Services;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// Full editor for a stored bank Pokémon: one painted screen in the lab's look, eight pages
/// (Info, Stats, Moves, Met, Potential, Awards, Form &amp; shiny, Trainers) turned with L and R.
/// The mon is opened in its own throwaway save context so every capability the in-save editor
/// has - legality, ability tables, stat maths - works here too. Edits stay in memory until
/// "Save" writes them back in place (same box, slot and id).
/// </summary>
public static partial class BankEntryEditor
{
    public static async Task<bool> ShowAsync(Grid host, IBankService bank, ISaveEngine engine, BankEntry entry)
    {
        var services = IPlatformApplication.Current!.Services;
        var data = services.GetRequiredService<IGameDataService>();
        var legalizer = services.GetService<ILegalizerService>();
        var sprites = services.GetRequiredService<ISpriteService>();

        // A ROM hack's record keeps fields no PKHeX editor knows; saving from here would
        // rewrite it. Its Summary stays available.
        if (PKForge.Engine.EntityBytes.RomHackGame(entry.Info.Format) is { } hack)
        {
            await EditorMenu.ShowAsync(host, "Can't edit",
                $"Pokémon from {hack} can only be edited in their own game.", "OK");
            return false;
        }

        ISaveEngineSession? session;
        try
        {
            var bytes = bank.GetData(entry.Id);
            session = engine.OpenEntitySession(bytes, entry.Info.Nickname, entry.Info.Format);
        }
        catch (Exception error)
        {
            await EditorMenu.ShowAsync(host, "Can't edit", error.Message, "OK");
            return false;
        }
        if (session is null)
        {
            await EditorMenu.ShowAsync(host, "Can't edit",
                "PKForge doesn't know this kind of Pokémon.", "OK");
            return false;
        }

        using (session)
        {
            SummaryWindow window;
            try
            {
                window = new SummaryWindow(host, bank, engine, entry, session, data, legalizer, sprites);
            }
            catch (Exception error)
            {
                await EditorMenu.ShowAsync(host, "Edit error", error.Message, "OK");
                return false;
            }

            var saved = await window.Completion;
            if (window.Failure is { } failure)
            {
                await EditorMenu.ShowAsync(host, "Edit error", failure.Message, "OK");
                return false;
            }
            return saved;
        }
    }

    /// <summary>Held-item list with sprites for anything already cached (misses show name only).</summary>
    private static List<PickItem> ItemIcons(IReadOnlyList<string> names)
    {
        var directory = System.IO.Path.Combine(FileSystem.AppDataDirectory, "items");
        var items = new List<PickItem> { new(0, "(none)") };
        for (var id = 1; id < names.Count; id++)
        {
            if (names[id].Length == 0) continue;
            var cached = System.IO.Path.Combine(directory, ItemArt.Slug(names[id]) + ".png");
            items.Add(new PickItem(id, names[id], File.Exists(cached) ? cached : null));
        }
        return items;
    }

    internal static List<PickItem> BallIcons(IReadOnlyList<string> names)
    {
        var items = new List<PickItem>();
        for (var id = 1; id < names.Count; id++)
        {
            if (names[id].Length == 0) continue;
            items.Add(new PickItem(id, names[id], BallIconPath(id)));
        }
        return items;
    }

    private static string? BallIconPath(int ball)
    {
        var cache = System.IO.Path.Combine(FileSystem.CacheDirectory, $"ballicon-{ball}.png");
        if (File.Exists(cache)) return cache;
        try
        {
            using var asset = FileSystem.OpenAppPackageFileAsync($"balls/_ball{ball}.png").GetAwaiter().GetResult();
            using var output = File.Create(cache);
            asset.CopyTo(output);
            return cache;
        }
        catch { return null; }
    }

    /// <summary>
    /// The editor itself: one painted screen (<see cref="EditorLab"/>) over the Bank. Eight pages
    /// turn with L and R; the cursor walks whatever the open page laid out, Save and the page's
    /// tools on the right included. A opens the existing pickers and number windows; edits stay in
    /// memory until Save writes them back in place.
    /// </summary>
    private sealed partial class SummaryWindow : IPadHandler
    {
        private static readonly (string Icon, string Name)[] Pages =
        [
            ("info", "Info"), ("stats", "Stats"), ("moves", "Moves"), ("map", "Met"),
            ("train", "Potential"), ("achievements", "Awards"), ("star", "Form & shiny"), ("profile", "Trainers"),
        ];
        private static readonly string[] StatNames = ["HP", "Attack", "Defense", "Sp. Atk", "Sp. Def", "Speed"];
        private static readonly string[] StatShort = ["HP", "Atk", "Def", "SpA", "SpD", "Spe"];

        private sealed record Stop(string Key, Func<Task> Activate, string? Title = null, Func<string?>? Note = null);

        private readonly Grid _host;
        private readonly IBankService _bank;
        private readonly ISaveEngine _engine;
        private readonly BankEntry _entry;
        private ISaveEngineSession _session;
        private readonly IGameDataService _data;
        private readonly ILegalizerService? _legalizer;
        private readonly ISpriteService _sprites;
        private readonly TaskCompletionSource<bool> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Grid _overlay;
        private readonly GamepadRouter? _router;
        private readonly SKCanvasView _canvas = new();
        private readonly List<Stop> _stops = [];
        private readonly Dictionary<string, string?> _itemNotes = new(StringComparer.Ordinal);
        private EntityDetail _detail;
        private LabScene? _scene;
        private LabHits? _hits;
        private readonly FingerTracker _finger = new();
        private float _ribbonPull;
        private string _cursor = "nickname";
        private int _page, _ribbonRow, _legalRun;
        private bool? _legal;
        private string? _game;
        private bool _dirty, _closed, _busy, _cryPlaying;
        private Exception? _failure;

        public Task<bool> Completion => _result.Task;
        public Exception? Failure => _failure;

        public SummaryWindow(Grid host, IBankService bank, ISaveEngine engine, BankEntry entry,
            ISaveEngineSession session, IGameDataService data, ILegalizerService? legalizer, ISpriteService sprites)
        {
            _host = host;
            _bank = bank;
            _engine = engine;
            _entry = entry;
            _session = session;
            _data = data;
            _legalizer = legalizer;
            _sprites = sprites;
            _router = IPlatformApplication.Current?.Services.GetService<GamepadRouter>();
            _detail = session.ReadEntity(0, 0);
            PickerMenu.About = new(_detail.Look, _detail.Types ?? []);
            Build();
            _canvas.PaintSurface += PaintGuard.Wrap("BankEntryEditor.OnPaint", OnPaint);
            _canvas.EnableTouchEvents = true;
            _canvas.Touch += TouchGuard.Wrap("BankEntryEditor.OnTouch", OnTouch);
            _overlay = Kit.AttachOverlay(host, _canvas);
            TouchMode.Changed += OnStyleChanged;
            _router?.Push(this);
            CheckLegality();
        }

        private void OnPaint(object? sender, SKPaintSurfaceEventArgs args)
        {
            if (TouchMode.On) { PaintTouch(args.Surface.Canvas, args.Info); return; }
            args.Surface.Canvas.Clear(SKColors.Black);
            if (_scene is { } scene)
                _hits = EditorLab.Paint(args.Surface.Canvas, args.Info, scene, _sprites, () => MainThread.BeginInvokeOnMainThread(_canvas.InvalidateSurface));
        }

        // ── What the open page shows ─────────────────────────────────────────────

        private string NameOf(IReadOnlyList<string> names, int id) =>
            (uint)id < (uint)names.Count && names[id].Length > 0 ? names[id]
            : (uint)id < (uint)_data.ItemNames.Count && _data.ItemNames[id].Length > 0 ? _data.ItemNames[id]
            : $"#{id}";

        /// <summary>Reads the session again and lays the open page out: its content, its stops, its tools.</summary>
        private void Build()
        {
            _stops.Clear();
            var tools = new List<(string Key, string Icon, string Label)>();
            void Tool(string key, string icon, string label, Func<Task> activate)
            {
                if (tools.Count >= 4) return;
                tools.Add((key, icon, label));
                _stops.Add(new Stop(key, activate));
            }
            void Legalize() { if (_legalizer is not null) Tool("legalize", "fix", "Legalize", LegalizeAsync); }

            LabPage content;
            string? empty = null;
            try
            {
                switch (_page)
                {
                    case 1:
                        content = StatsPage();
                        var limits = _session.GetTuneLimits(0, 0);
                        Tool("maxivs", "fill", limits.GameBoy ? "Max DVs" : "Max IVs", MaxIvsAsync);
                        Tool("clearevs", "clear", $"Clear {TrainingName(limits)}{(limits.Kind is TrainingKind.EVs or TrainingKind.Awakening ? "s" : "")}", ClearEvsAsync);
                        Tool("lv100", "level", "Lv. 100", Level100Async);
                        Legalize();
                        break;
                    case 2:
                        content = MovesPage();
                        if (MonFieldService.IsSupported(_session) && MonFieldService.GetTechRecords(_session, 0, 0) is not null)
                            Tool("records", "records", "Tech records", () => SubEditorAsync(MonFieldsEditor.TechRecordsAsync));
                        Legalize();
                        Tool("mine", "profile", "Make mine", MakeMineAsync);
                        Tool("qr", "qr", "QR code", QrAsync);
                        break;
                    case 3:
                        content = MetPage(out var egg);
                        if (_session.SupportsLegalityAnalysis)
                        {
                            Tool("suggestmet", "map", "Suggest met", () => SuggestAsync(LegalityFix.MetInfo));
                            Tool("suggestball", "ball", "Suggest ball", () => SuggestAsync(LegalityFix.Ball));
                            if (egg) Tool("suggestegg", "egg", "Suggest egg", () => SuggestAsync(LegalityFix.EggLocation));
                        }
                        Tool("mine", "profile", "Make mine", MakeMineAsync);
                        Legalize();
                        break;
                    case 4:
                        content = PotentialPage(out var hyper, out empty);
                        if (hyper)
                        {
                            Tool("trainall", "train", "Train all", () => HyperAsync([true, true, true, true, true, true]));
                            Tool("trainnone", "clear", "Clear all", () => HyperAsync([false, false, false, false, false, false]));
                        }
                        Tool("lv100", "level", "Lv. 100", Level100Async);
                        Legalize();
                        break;
                    case 5:
                        content = AwardsPage(out var any, out empty);
                        if (any) Tool("removeall", "delete", "Remove all", RemoveAllRibbonsAsync);
                        Legalize();
                        Tool("mine", "profile", "Make mine", MakeMineAsync);
                        Tool("qr", "qr", "QR code", QrAsync);
                        break;
                    case 6:
                        content = FormPage();
                        Legalize();
                        Tool("lv100", "level", "Lv. 100", Level100Async);
                        Tool("mine", "profile", "Make mine", MakeMineAsync);
                        Tool("qr", "qr", "QR code", QrAsync);
                        break;
                    case 7:
                        content = TrainersPage();
                        Tool("mine", "profile", "Make mine", MakeMineAsync);
                        Legalize();
                        Tool("lv100", "level", "Lv. 100", Level100Async);
                        Tool("qr", "qr", "QR code", QrAsync);
                        break;
                    default:
                        content = InfoPage();
                        Legalize();
                        Tool("lv100", "level", "Lv. 100", Level100Async);
                        Tool("mine", "profile", "Make mine", MakeMineAsync);
                        Tool("qr", "qr", "QR code", QrAsync);
                        break;
                }
            }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException or NotSupportedException)
            {
                // A block this format can't describe is said on the page, never a crash.
                AppLog.Warn("editor", $"Bank editor page {_page} can't be read: {error.Message}");
                content = new LabInfo([]);
                empty = ErrorText.Plain(error);
            }
            _stops.Add(new Stop("save", SaveAsync));
            if (_stops.All(stop => stop.Key != _cursor)) _cursor = _stops[0].Key;

            var d = _detail;
            var info = _entry.Info;
            var gigantamax = info.Traits?.Gigantamax == true;
            _scene = new LabScene(_page, Pages, d.Species,
                string.IsNullOrWhiteSpace(d.Nickname) ? NameOf(_data.SpeciesNames, d.Species) : d.Nickname,
                d.Types ?? [], d.Level, _legal, _game ??= OriginGame(),
                CryButton.Shows(d.Species, d.Form, info.Generation, gigantamax, false), _cryPlaying, d.Look,
                content, _cursor, _dirty, tools, NoteFor(_cursor), empty,
                [("A", "Edit"), ("LR", "Page"), ("+", "Save"), ("B", "Close")]);
            _made++;
            _canvas.InvalidateSurface();
        }

        /// <summary>The game it comes from, for the art by its name; none when the format can't say.</summary>
        private string OriginGame()
        {
            try { return _session.GetMetInfo(0, 0).VersionName; }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException or NotSupportedException) { return ""; }
        }

        private (string Title, IReadOnlyList<string> Lines)? NoteFor(string key)
        {
            if (_stops.FirstOrDefault(stop => stop.Key == key) is not { Title: { } title } stop) return null;
            var text = stop.Note?.Invoke();
            if (string.IsNullOrWhiteSpace(text)) return (title, []);
            // A note may bring its own two lines; one long line is wrapped onto two.
            var given = text!.Split('\n');
            return (title, given.Length > 1 ? [.. given.Take(2).Select(line => SummaryInk.Fit(line, 36, 960))] : Wrap(text, 36, 960, 2));
        }

        private static List<string> Wrap(string text, float size, float width, int lines)
        {
            var result = new List<string>();
            var line = "";
            foreach (var word in text.Replace('\n', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var next = line.Length == 0 ? word : line + " " + word;
                if (SummaryInk.Width(next, size) <= width) { line = next; continue; }
                result.Add(line);
                line = word;
                if (result.Count == lines) break;
            }
            if (result.Count < lines && line.Length > 0) result.Add(line);
            else if (result.Count == lines && line.Length > 0) result[^1] = SummaryInk.Fit(result[^1] + " " + line, size, width);
            return result;
        }

        private LabPage InfoPage()
        {
            var d = _detail;
            var nature = _session.Generation >= 3;
            string? Short(int? stat) => stat is { } i && (uint)i < 6 ? StatShort[i] : null;
            var card = InfoPickers.Info?.GetSpeciesCard(_session, d.Species, d.Form);
            var item = d.HeldItem == 0 ? "None" : NameOf(_data.ItemNames, d.HeldItem);
            LabField[] fields =
            [
                new("nickname", "Nickname", d.Nickname),
                new("species", "Species", NameOf(_data.SpeciesNames, d.Species)),
                new("level", "Level", d.Level.ToString()),
                new("nature", "Nature", nature ? NameOf(_data.NatureNames, d.Nature) : "None",
                    nature ? Short(NatureFacts.Raised(d.Nature)) : null, nature ? Short(NatureFacts.Lowered(d.Nature)) : null),
                new("ability", "Ability", d.AbilityName ?? NameOf(_data.AbilityNames, d.Ability)),
                new("item", "Held item", item),
                new("ball", "Ball", NameOf(_data.BallNames, d.Ball)),
                new("gender", "Gender", d.Gender switch { 0 => "♂ Male", 1 => "♀ Female", _ => "Genderless" }),
                new("friendship", "Friendship", d.Friendship.ToString()),
                new("ot", "Trainer", d.OriginalTrainer),
                new("shiny", "Shiny", d.IsShiny ? "★ Yes" : "No", Gold: d.IsShiny),
            ];
            _stops.Add(new Stop("nickname", EditNicknameAsync));
            _stops.Add(new Stop("species", EditSpeciesAsync));
            _stops.Add(new Stop("level", () => TuneAsync(TunePage.Level)));
            _stops.Add(new Stop("nature", EditNatureAsync));
            _stops.Add(new Stop("ability", EditAbilityAsync, fields[4].Value, () => card?.Abilities.FirstOrDefault(a => a.Id == d.Ability)?.Effect));
            _stops.Add(new Stop("item", EditItemAsync, d.HeldItem == 0 ? null : item, () => ItemNote(item)));
            _stops.Add(new Stop("ball", EditBallAsync));
            _stops.Add(new Stop("gender", EditGenderAsync));
            _stops.Add(new Stop("friendship", EditFriendshipAsync));
            _stops.Add(new Stop("ot", EditOtAsync));
            _stops.Add(new Stop("shiny", ToggleShinyAsync));
            return new LabInfo(fields);
        }

        /// <summary>What an item does, in the games' words: fetched once, then shown.</summary>
        private string? ItemNote(string name)
        {
            if (_itemNotes.TryGetValue(name, out var known)) return known;
            _itemNotes[name] = null;
            _ = LoadAsync();
            return null;

            async Task LoadAsync()
            {
                try { _itemNotes[name] = await ItemText.GetAsync(name); }
                catch (Exception error) { AppLog.Warn("editor", $"No description for {name}: {error.Message}"); return; }
                if (!_closed && _scene is { } scene) MainThread.BeginInvokeOnMainThread(() => Aim(_cursor));
            }
        }

        private static string TrainingName(TuneLimits limits) => limits.Kind switch { TrainingKind.StatExp => "Exp", TrainingKind.Awakening => "AV", TrainingKind.Grit => "Grit", _ => "EV" };

        private LabPage StatsPage()
        {
            var d = _detail;
            var limits = _session.GetTuneLimits(0, 0);
            var training = TuneValues.Of(_session, 0, 0, d, limits.Kind).Training;
            var b = _session.GetBaseStatsAt(0, 0);
            int[] bases = [b.Hp, b.Atk, b.Def, b.SpA, b.SpD, b.Spe];
            var (ivHead, evHead) = (limits.GameBoy ? "DV" : "IV", TrainingName(limits));
            var hidden = InfoPickers.Info?.GetHiddenPowerType(_session, d.IVs) is { } type && TypeFacts.IsValid(type) ? TypeFacts.Name(type) : null;
            var tail = $"Base total {bases.Sum()}" + (hidden is null ? "" : $"  ·  Hidden Power {hidden}");
            for (var i = 0; i < 6; i++)
            {
                var stat = i;
                string Line() => $"Base {bases[stat]}  ·  {ivHead} {d.IVs[stat]} of {limits.IvMax}  ·  {evHead} {training[stat]}";
                _stops.Add(new Stop($"iv{i}", () => TuneAsync(TunePage.IVs, stat), StatNames[i], () => Line() + "\n" + tail));
                _stops.Add(new Stop($"ev{i}", () => TuneAsync(TunePage.Training, stat), StatNames[i], () => Line() + "\n" + tail));
            }
            var natured = _session.Generation >= 3;
            return new LabStats(bases, d.IVs, training, d.Stats, limits.IvMax, limits.TrainingMax,
                natured ? NatureFacts.Raised(d.Nature) : null, natured ? NatureFacts.Lowered(d.Nature) : null, ivHead, evHead) { Hidden = hidden };
        }

        private LabPage MovesPage()
        {
            var d = _detail;
            int[] ids = [d.Move1, d.Move2, d.Move3, d.Move4];
            var moves = new List<LabMove>();
            for (var i = 0; i < 4; i++)
            {
                var slot = i;
                var named = d.MoveNames is { } names && i < names.Count ? names[i] : null;
                var name = named ?? (ids[i] == 0 ? "Empty" : NameOf(_data.MoveNames, ids[i]));
                var facts = ids[i] == 0 ? null : InfoPickers.Info?.GetMove(_session, ids[i]);
                moves.Add(new LabMove($"move{i}", name, facts));
                _stops.Add(new Stop($"move{i}", () => EditMoveAsync(slot), facts is null ? null : name, () => facts?.Effect));
            }
            return new LabMoves(moves);
        }

        private LabPage MetPage(out bool egg)
        {
            var m = _session.GetMetInfo(0, 0);
            egg = m.IsEgg || m.WasEgg;
            var rows = new List<LabField>
            {
                new("metloc", "Location", m.MetLocationName),
                new("metdate", "Met date", m.MetDate.Length == 0 ? "Unset" : m.MetDate),
            };
            _stops.Add(new Stop("game", async () =>
            {
                if (await MetOriginEditor.PickChoiceAsync(_host, "Origin game", _session.GetVersionChoices(), m.Version) is { } v) Met(new MetEdit(Version: v));
            }));
            _stops.Add(new Stop("language", async () =>
            {
                if (await MetOriginEditor.PickChoiceAsync(_host, "Language", _session.GetLanguageChoices(0, 0), m.Language) is { } v) Met(new MetEdit(Language: v));
            }));
            _stops.Add(new Stop("fateful", () => { Met(new MetEdit(Fateful: !m.Fateful)); return Task.CompletedTask; }));
            var hatched = m.SupportsWasEgg && !m.IsEgg;
            if (hatched) _stops.Add(new Stop("wasegg", () => { Met(new MetEdit(WasEgg: !m.WasEgg)); return Task.CompletedTask; }));
            _stops.Add(new Stop("metloc", async () =>
            {
                if (await MetOriginEditor.PickChoiceAsync(_host, "Met location", _session.GetLocationChoices(0, 0, egg: false), m.MetLocation) is { } v) Met(new MetEdit(MetLocation: v));
            }));
            _stops.Add(new Stop("metdate", async () =>
            {
                if (await MetOriginEditor.EditDateAsync(_host, "Met date", m.MetDate) is { } date) Met(new MetEdit(MetDate: date));
            }));
            if (egg)
            {
                rows.Add(new("eggloc", "Egg location", m.EggLocationName));
                rows.Add(new("eggdate", "Egg date", m.EggDate.Length == 0 ? "Unset" : m.EggDate));
                _stops.Add(new Stop("eggloc", async () =>
                {
                    if (await MetOriginEditor.PickChoiceAsync(_host, "Egg location", _session.GetLocationChoices(0, 0, egg: true), m.EggLocation) is { } v) Met(new MetEdit(EggLocation: v));
                }));
                _stops.Add(new Stop("eggdate", async () =>
                {
                    if (await MetOriginEditor.EditDateAsync(_host, "Egg date", m.EggDate) is { } date) Met(new MetEdit(EggDate: date));
                }));
            }
            rows.Add(new("tid", "Trainer ID", m.Ids.TidText));
            rows.Add(new("sid", "Secret ID", m.Ids.SidText));
            _stops.Add(new Stop("tid", async () =>
            {
                if (await StatsPopup.ShowSingleAsync(_host, "Trainer ID (TID)", m.Ids.ShownTid, m.Ids.MaxShownTid, $"0 - {m.Ids.MaxShownTid}") is { } v)
                {
                    var ids = m.Ids.WithShownTid(v);
                    Met(new MetEdit(TID: ids.Tid, SID: ids.Sid));
                }
            }));
            _stops.Add(new Stop("sid", async () =>
            {
                if (await StatsPopup.ShowSingleAsync(_host, "Secret ID (SID)", m.Ids.ShownSid, m.Ids.MaxShownSid, $"0 - {m.Ids.MaxShownSid}") is { } v)
                {
                    var ids = m.Ids.WithShownSid(v);
                    Met(new MetEdit(TID: ids.Tid, SID: ids.Sid));
                }
            }));
            _stops.Add(new Stop("metlevel", async () =>
            {
                if (await StatsPopup.ShowSingleAsync(_host, "Met level", m.MetLevel, 100, unit: "Lv.") is { } v) Met(new MetEdit(MetLevel: v));
            }));
            return new LabMet(m.VersionName, m.LanguageName, m.Fateful, hatched ? m.WasEgg : null, rows, m.MetLevel, _detail.Level);
        }

        private void Met(MetEdit edit)
        {
            _session.ApplyMetEdit(0, 0, edit);
            _dirty = true;
        }

        private async Task SuggestAsync(LegalityFix fix)
        {
            if (await LegalityAssistUi.OfferAsync(_host, _session, 0, 0, fix)) _dirty = true;
        }

        private LabPage PotentialPage(out bool hyper, out string? empty)
        {
            var p = _session.GetPotential(0, 0);
            hyper = p.SupportsHyperTrain;
            var rows = new List<LabField>();
            if (hyper)
                for (var i = 0; i < 6; i++)
                {
                    var stat = i;
                    _stops.Add(new Stop($"hyper{i}", () =>
                    {
                        var next = p.HyperTrained.ToArray();
                        next[stat] = !next[stat];
                        return HyperAsync(next);
                    }, p.HyperTrained[stat] ? StatNames[i] : null, () => "Hyper trained: it counts as a perfect IV in battle. Its real IV stays the same."));
                }
            if (p.SupportsTera)
            {
                rows.Add(new("tera", "Tera Type", p.TeraTypeName + (p.TeraLocked ? " (fixed)" : "")));
                _stops.Add(new Stop("tera", async () =>
                {
                    if (p.TeraLocked)
                    {
                        await EditorMenu.ShowAsync(_host, "Tera Type", "This Pokémon's Tera Type is fixed by its form and can't be changed.", "OK");
                        return;
                    }
                    var own = InfoPickers.Info?.GetSpeciesCard(_session, _detail.Species, _detail.Form)?.Types ?? _session.GetSpeciesTypes(_detail.Species);
                    if ((await InfoPickers.ShowTeraAsync(_host, _session.GetTeraTypeChoices(), p.TeraType, own))?.Id is { } v && v != p.TeraType)
                    {
                        _session.ApplyPotentialEdit(0, 0, new PotentialEdit(TeraType: v));
                        _dirty = true;
                    }
                }));
            }
            if (p.SupportsAwakening)
            {
                rows.Add(new("awakening", "Awakening Values", $"{p.Awakening.Sum()} of 1200"));
                _stops.Add(new Stop("awakening", async () => { if (await PotentialEditor.EditTrainingAsync(_host, _session, 0, 0, awakening: true)) _dirty = true; }));
            }
            if (p.SupportsGanbaru)
            {
                rows.Add(new("ganbaru", "Grit Effort Levels", $"{p.Ganbaru.Sum()} of {p.GanbaruMaximums.Sum()}"));
                _stops.Add(new Stop("ganbaru", async () => { if (await PotentialEditor.EditTrainingAsync(_host, _session, 0, 0, awakening: false)) _dirty = true; }));
            }
            if (p.SupportsAbilitySlot)
            {
                rows.Add(new("slot", "Ability slot", p.AbilitySlots[p.AbilitySlot].Name));
                _stops.Add(new Stop("slot", async () =>
                {
                    if (await PotentialEditor.PickChoiceAsync(_host, "Ability slot (capsule / patch)", p.AbilitySlots, p.AbilitySlot) is { } v)
                    {
                        _session.ApplyPotentialEdit(0, 0, new PotentialEdit(AbilitySlot: v));
                        _dirty = true;
                    }
                }));
            }
            empty = hyper || rows.Count > 0 ? null : "This Pokémon has no Tera Type, Hyper Training or ability slot.";
            return new LabPotential(hyper ? p.HyperTrained : null, rows);
        }

        private Task HyperAsync(bool[] trained)
        {
            _session.ApplyPotentialEdit(0, 0, new PotentialEdit(HyperTrained: trained));
            _dirty = true;
            return Task.CompletedTask;
        }

        private LabPage AwardsPage(out bool any, out string? empty)
        {
            var pokerus = _session.GetPokerus(0, 0);
            var ribbons = _session.GetRibbons(0, 0);
            var affixed = _session.GetAffixedRibbon(0, 0);
            var training = SuperTrainingService.GetMedals(_session, 0, 0);
            any = ribbons.Any(r => !r.IsReadOnly && r.Value != 0);
            for (var i = 0; i < ribbons.Count; i++)
            {
                var (index, ribbon) = (i, ribbons[i]);
                _stops.Add(new Stop($"ribbon{i}", () => RibbonAsync(ribbon), ribbon.Name + (ribbon.IsMark ? " (mark)" : ""),
                    () => ribbon.IsReadOnly ? "The game counts this from the other ribbons."
                        : ribbon.MaxValue > 1 ? $"{ribbon.Value} of {ribbon.MaxValue}" : null));
            }
            var rows = new List<LabField>();
            if (affixed.Supported)
            {
                rows.Add(new("title", "Title", affixed.SelectedName));
                _stops.Add(new Stop("title", async () => { if (await AwardsEditor.EditAffixedRibbonAsync(_host, _session, 0, 0)) _dirty = true; }));
            }
            if (pokerus.Supported || pokerus.Status != PokerusStatus.Susceptible)
            {
                rows.Add(new("pokerus", "Pokérus", pokerus.Status switch
                {
                    PokerusStatus.Infectious => $"{pokerus.Days} day{(pokerus.Days == 1 ? "" : "s")}",
                    PokerusStatus.Cured => "Cured",
                    _ => "None",
                }));
                _stops.Add(new Stop("pokerus", async () => { if (await AwardsEditor.EditPokerusAsync(_host, _session, 0, 0)) _dirty = true; },
                    "Pokérus", () => "Doubles the EVs it earns in battle."));
            }
            if (training is not null)
            {
                rows.Add(new("medals", "Medals", $"{training.Medals} of {MonSuperTraining.RegularCount + MonSuperTraining.SecretCount}"));
                _stops.Add(new Stop("medals", async () => { if (await AwardsEditor.EditSuperTrainingAsync(_host, _session, 0, 0)) _dirty = true; },
                    "Super Training"));
            }
            empty = ribbons.Count == 0 && rows.Count == 0 ? "This Pokémon can't have Pokérus or ribbons." : null;
            var rowCount = (ribbons.Count + EditorLab.RibbonColumns - 1) / EditorLab.RibbonColumns;
            _ribbonRow = Math.Clamp(_ribbonRow, 0, Math.Max(0, rowCount - EditorLab.RibbonRows));
            return new LabAwards([.. ribbons.Select(r => new LabRibbon(r.Name, r.Value, r.MaxValue, r.IsReadOnly, AwardsEditor.RibbonIconPath(r.Id, r.MaxValue, r.Value)))],
                _ribbonRow, rows, training is null ? null : (training.Medals, MonSuperTraining.RegularCount + MonSuperTraining.SecretCount));
        }

        /// <summary>A on a ribbon: on or off, or how many for a counted one.</summary>
        private async Task RibbonAsync(RibbonEntry ribbon)
        {
            if (ribbon.IsReadOnly)
            {
                await EditorMenu.ShowAsync(_host, ribbon.Name, "The game counts this from the other ribbons. Change those instead.", "OK");
                return;
            }
            int value;
            if (ribbon.MaxValue == 1) value = ribbon.Value == 0 ? 1 : 0;
            else
            {
                if (await StatsPopup.ShowSingleAsync(_host, ribbon.Name, ribbon.Value, ribbon.MaxValue) is not { } chosen || chosen == ribbon.Value) return;
                value = chosen;
            }
            if (AwardsEditor.TryEdit(() => { _session.SetRibbon(0, 0, ribbon.Id, value); return 1; }, out _, out var refusal)) _dirty = true;
            else await EditorMenu.ShowAsync(_host, ribbon.Name, refusal, "OK");
        }

        private async Task RemoveAllRibbonsAsync()
        {
            var keeps = _session.SupportsLegalityAnalysis ? "An event Pokémon keeps its own ribbon." : null;
            if (!await PadMenu.ConfirmAsync(_host, "Remove all ribbons?", keeps, "Remove all")) return;
            if (!AwardsEditor.TryEdit(() => _session.RemoveAllRibbons(0, 0), out var removed, out var refusal))
            {
                await EditorMenu.ShowAsync(_host, "Ribbons", refusal, "OK");
                return;
            }
            if (removed > 0) _dirty = true;
            var kept = _session.GetRibbons(0, 0).Count(r => !r.IsReadOnly && r.Value != 0);
            if (removed == 0 || kept > 0)
                await EditorMenu.ShowAsync(_host, "Ribbons",
                    (removed == 0 ? "Nothing could be removed." : $"{removed} ribbon{(removed == 1 ? "" : "s")} removed.")
                    + (kept > 0 ? $" {kept} stay{(kept == 1 ? "s" : "")}: its legality needs {(kept == 1 ? "it" : "them")}." : ""), "OK");
        }

        private LabPage FormPage()
        {
            var d = _detail;
            var supported = MonFieldService.IsSupported(_session);
            var shiny = supported && _session.Generation >= 3 ? MonFieldService.GetShiny(_session, 0, 0) : null;
            _stops.Add(new Stop("normal", () => ShinyAsync(false, shiny)));
            _stops.Add(new Stop("shiny", () => ShinyAsync(true, shiny)));
            var rows = new List<LabField>();
            void Row(string key, string label, string value, Func<Task<bool>> edit, string? note = null)
            {
                rows.Add(new(key, label, value));
                _stops.Add(new Stop(key, async () => { if (await edit()) _dirty = true; }, note is null ? null : label, note is null ? null : () => note));
            }
            if (supported)
            {
                if (MonFieldService.GetForm(_session, 0, 0) is { } form)
                    Row("form", "Form", form.Choices[Math.Min(form.Form, form.Choices.Count - 1)].Name, () => MonFieldsEditor.PickFormAsync(_host, _session, 0, 0, form));
                if (MonFieldService.GetFormArgument(_session, 0, 0) is { } argument)
                    Row("arg", argument.Label, MonFieldsEditor.ArgumentValue(argument), () => MonFieldsEditor.EditArgumentAsync(_host, _session, 0, 0, argument));
                if (MonFieldService.GetStatNature(_session, 0, 0) is { } mint)
                    Row("mint", "Stat nature (mint)", NameOf(_data.NatureNames, mint), () => MonFieldsEditor.PickMintAsync(_host, _session, 0, 0, _data),
                        "Its stats follow this nature.");
                if (shiny is not null)
                {
                    Row("pid", "PID", MonFieldsEditor.Hex(shiny.Pid), () => MonFieldsEditor.EditPidAsync(_host, _session, 0, 0, shiny), "Decides whether it is shiny.");
                    if (shiny.EncryptionConstant is { } ec)
                        Row("ec", "Encryption constant", MonFieldsEditor.Hex(ec), () => MonFieldsEditor.EditEcAsync(_host, _session, 0, 0, shiny));
                }
            }
            return new LabForm(new SpriteLook(d.Species, d.Form, false, d.Traits), new SpriteLook(d.Species, d.Form, true, d.Traits), d.IsShiny,
                shiny is { Kind: ShinyKind.Square, SupportsKind: true } ? "Square" : "Shiny", rows);
        }

        private async Task ShinyAsync(bool shiny, ShinyField? field)
        {
            if (field is { SupportsKind: true } && shiny)
            {
                if (await MonFieldsEditor.PickShinyAsync(_host, _session, 0, 0, field)) _dirty = true;
                return;
            }
            if (shiny == _detail.IsShiny) return;
            if (field is not null) { if (MonFieldService.SetShinyKind(_session, 0, 0, shiny ? ShinyKind.Star : ShinyKind.None)) _dirty = true; }
            else
            {
                _session.ApplyEdit(0, 0, new EntityEdit(IsShiny: shiny));
                _dirty = true;
            }
        }

        private LabPage TrainersPage()
        {
            var d = _detail;
            _stops.Add(new Stop("ot", EditOtAsync));
            if (!MonFieldService.IsSupported(_session))
            {
                _stops.Add(new Stop("friendship", EditFriendshipAsync));
                return new LabTrainers(d.OriginalTrainer, null, [new("friendship", "Friendship", d.Friendship.ToString())], false, "", [], 0, d.Friendship);
            }
            var t = MonFieldService.GetTrainers(_session, 0, 0);
            var otMemory = MonFieldService.GetMemory(_session, 0, 0, handler: false);
            var htMemory = MonFieldService.GetMemory(_session, 0, 0, handler: true);
            var named = t.HandlerName.Length > 0;
            var languages = t.HandlerLanguage is null ? [] : MonFieldService.GetHandlerLanguageChoices(_session, 0, 0);
            void Trainer(TrainerFieldsEdit? edit)
            {
                if (edit is null) return;
                MonFieldService.ApplyTrainerEdit(_session, 0, 0, edit);
                _dirty = true;
            }
            void Memory(List<LabField> rows, string key, MemoryField memory)
            {
                rows.Add(new(key, "Memory", !memory.Editable ? "-" : memory.Memory == 0 ? "None" : "Set"));
                _stops.Add(new Stop(key, async () => { if (await MonFieldsEditor.EditMemoryAsync(_host, _session, 0, 0, memory)) _dirty = true; },
                    memory.Handler ? "Handler memory" : "OT memory", () => memory.Editable ? memory.Text : memory.Reason));
            }

            var otRows = new List<LabField>();
            if (t.OtGender is { } otGender)
            {
                otRows.Add(new("otg", "Gender", MonFieldsEditor.Gender(otGender)));
                _stops.Add(new Stop("otg", async () => Trainer(await MonFieldsEditor.AskGenderAsync(_host, "OT gender") is { } g ? new TrainerFieldsEdit(OtGender: g) : null)));
            }
            if (t.HasHandler)
            {
                otRows.Add(new("otf", "Friendship", t.OtFriendship.ToString()));
                _stops.Add(new Stop("otf", async () => Trainer(await StatsPopup.ShowSingleAsync(_host, "OT friendship", t.OtFriendship, 255, "0 - 255") is { } f ? new TrainerFieldsEdit(OtFriendship: f) : null)));
            }
            else
            {
                otRows.Add(new("friendship", "Friendship", d.Friendship.ToString()));
                _stops.Add(new Stop("friendship", EditFriendshipAsync));
            }
            if (otMemory is not null) Memory(otRows, "otm", otMemory);

            var handlerRows = new List<LabField>();
            if (t.HasHandler)
            {
                _stops.Add(new Stop("handler", async () =>
                {
                    var name = await TextPopup.ShowLineAsync(_host, "Handling trainer", "Empty if it was never traded.", t.HandlerName, maxLength: t.MaxNameLength);
                    if (name is not null && name.Length > t.MaxNameLength)
                        await EditorMenu.ShowAsync(_host, "Handling trainer", $"Names can have {t.MaxNameLength} characters at most.", "OK");
                    else if (name is not null && name != t.HandlerName) Trainer(new TrainerFieldsEdit(HandlerName: name));
                }, "Handling trainer", () => "The last trainer it was traded to."));
                if (named)
                {
                    handlerRows.Add(new("htg", "Gender", MonFieldsEditor.Gender(t.HandlerGender)));
                    _stops.Add(new Stop("htg", async () => Trainer(await MonFieldsEditor.AskGenderAsync(_host, "Handler gender") is { } g ? new TrainerFieldsEdit(HandlerGender: g) : null)));
                    if (t.HandlerLanguage is { } language)
                    {
                        handlerRows.Add(new("htl", "Language", languages.FirstOrDefault(l => l.Id == language)?.Name ?? "None"));
                        _stops.Add(new Stop("htl", async () =>
                        {
                            var pick = await PickerMenu.ShowAsync(_host, "Handler language", languages.Select(l => new PickItem(l.Id, l.Name)).ToList(), t.HandlerLanguage);
                            Trainer(pick is null ? null : new TrainerFieldsEdit(HandlerLanguage: pick.Id));
                        }));
                    }
                    handlerRows.Add(new("htf", "Friendship", t.HandlerFriendship.ToString()));
                    _stops.Add(new Stop("htf", async () => Trainer(await StatsPopup.ShowSingleAsync(_host, "Handler friendship", t.HandlerFriendship, 255, "0 - 255") is { } f ? new TrainerFieldsEdit(HandlerFriendship: f) : null)));
                    if (htMemory is not null) Memory(handlerRows, "htm", htMemory);
                    handlerRows.Add(new("cur", "Now with", t.CurrentHandler == 1 ? t.HandlerName : "Its OT"));
                    _stops.Add(new Stop("cur", async () =>
                    {
                        var holder = await EditorMenu.ShowAsync(_host, "Now with", "Friendship and memories follow this trainer.",
                            new PadOption("Its original trainer", IconPath: "trainer"), new PadOption(t.HandlerName, IconPath: "link"));
                        Trainer(holder is null ? null : new TrainerFieldsEdit(CurrentHandler: holder == t.HandlerName ? 1 : 0));
                    }));
                }
            }
            return new LabTrainers(d.OriginalTrainer, t.OtGender, otRows, t.HasHandler, t.HandlerName, handlerRows,
                named ? t.CurrentHandler : 0, t.CurrentHandler == 1 ? t.HandlerFriendship : t.OtFriendship);
        }

        // ── The cursor ───────────────────────────────────────────────────────────

        private void Aim(string key)
        {
            if (_scene is not { } scene || _stops.All(stop => stop.Key != key)) return;
            _cursor = key;
            _scene = scene with { Cursor = key, Note = NoteFor(key) };
            _canvas.InvalidateSurface();
        }

        private void TurnPage(int page)
        {
            _page = (page + Pages.Length) % Pages.Length;
            _cursor = "";
            Build();
        }

        /// <summary>To the nearest stop that way, as the page laid them out.</summary>
        private void Move(int dx, int dy)
        {
            if (_cursor.StartsWith("ribbon", StringComparison.Ordinal) && MoveRibbon(dx, dy)) return;
            if (_hits is not { } hits || !hits.Stops.TryGetValue(_cursor, out var from)) return;
            static float Apart(float a0, float a1, float b0, float b1) => MathF.Max(0, MathF.Max(b0 - a1, a0 - b1));
            string? best = null;
            var least = float.MaxValue;
            foreach (var (key, r) in hits.Stops)
            {
                if (key == _cursor) continue;
                var along = dx != 0 ? (r.MidX - from.MidX) * dx : (r.MidY - from.MidY) * dy;
                if (along < 8) continue;
                var aside = dx != 0 ? Apart(from.Top, from.Bottom, r.Top, r.Bottom) : Apart(from.Left, from.Right, r.Left, r.Right);
                var score = along + aside * 4;
                if (score >= least) continue;
                (best, least) = (key, score);
            }
            if (best is not null) Aim(best);
        }

        /// <summary>Among the ribbons the cursor walks the whole list, and the grid scrolls under it.</summary>
        private bool MoveRibbon(int dx, int dy)
        {
            if (_scene?.Content is not LabAwards awards || !int.TryParse(_cursor.AsSpan(6), out var index)) return false;
            var columns = TouchMode.On ? EditorLab.TouchRibbons : EditorLab.RibbonColumns;
            var next = index + dx + dy * columns;
            if (dx != 0 && next / columns != index / columns) return false;
            if (next < 0) return false;
            if (next >= awards.Ribbons.Count)
            {
                if (dy <= 0 || index / columns == (awards.Ribbons.Count - 1) / columns) return false;
                next = awards.Ribbons.Count - 1;
            }
            var row = next / columns;
            var first = Math.Clamp(_ribbonRow, row - EditorLab.RibbonRows + 1, row);
            _cursor = $"ribbon{next}";
            if (first != _ribbonRow) { _ribbonRow = first; Build(); }
            else Aim(_cursor);
            return true;
        }

        public bool OnPadButton(PadButton button)
        {
            var before = _cursor;
            var taken = Answer(button);
            if (_cursor == before) _router?.Still();
            return taken;
        }

        private bool Answer(PadButton button)
        {
            if (_busy || _closed) return true;
            _byPad = true;
            switch (button)
            {
                case PadButton.Up: Move(0, -1); return true;
                case PadButton.Down: Move(0, 1); return true;
                case PadButton.Left: Move(-1, 0); return true;
                case PadButton.Right: Move(1, 0); return true;
                case PadButton.L: TurnPage(_page - 1); return true;
                case PadButton.R: TurnPage(_page + 1); return true;
                case PadButton.A: Activate(_cursor); return true;
                case PadButton.Start: Run(SaveAsync); return true;
                case PadButton.R3: PlayCry(); return true;
                case PadButton.B: RequestClose(); return true;
                default: return true; // the editor owns the pad while open
            }
        }

        private void Activate(string key)
        {
            if (_stops.FirstOrDefault(stop => stop.Key == key) is { } stop) Run(stop.Activate);
        }

        // ── Touch ────────────────────────────────────────────────────────────────

        private void OnTouch(object? sender, SKTouchEventArgs args)
        {
            args.Handled = true;
            if (TouchMode.On) { _byPad = false; Board.Touch(args); return; }
            if (_hits is not { } hits || _busy || _closed) return;
            var result = _finger.Handle(_canvas, args);
            var ribbons = hits.Ribbons.Contains(_finger.Start) && _scene?.Content is LabAwards { Ribbons.Count: > EditorLab.RibbonColumns * EditorLab.RibbonRows };
            switch (result)
            {
                case FingerResult.Tap:
                    OnTap(hits, _finger.Start);
                    return;
                // More ribbons than the grid shows: they follow the finger, row by row.
                case FingerResult.Drag when ribbons: PullRibbons(hits.RibbonStep); return;
                case FingerResult.SwipeLeft: TurnPage(_page + 1); break;
                case FingerResult.SwipeRight: TurnPage(_page - 1); break;
            }
            if (result is not (FingerResult.None or FingerResult.Drag)) _ribbonPull = 0;
        }

        private void PullRibbons(float step)
        {
            _ribbonPull += _finger.Delta.Y;
            var passed = (int)MathF.Round(_ribbonPull / step);
            if (passed == 0 || _scene?.Content is not LabAwards awards) return;
            _ribbonPull -= passed * step;
            var row = _ribbonRow - passed;
            var rows = (awards.Ribbons.Count + EditorLab.RibbonColumns - 1) / EditorLab.RibbonColumns;
            row = Math.Clamp(row, 0, Math.Max(0, rows - EditorLab.RibbonRows));
            if (row == _ribbonRow) return;
            _ribbonRow = row;
            Build();
        }

        private void OnTap(LabHits hits, SKPoint at)
        {
            foreach (var (key, rect) in hits.Keys)
            {
                if (!rect.Contains(at)) continue;
                switch (key)
                {
                    case "A": Activate(_cursor); break;
                    case "L": TurnPage(_page - 1); break;
                    case "LR": TurnPage(_page + 1); break;
                    case "+": Run(SaveAsync); break;
                    default: RequestClose(); break;
                }
                return;
            }
            if (hits.Cry.Contains(at)) { PlayCry(); return; }
            if (hits.PageBack.Contains(at)) { TurnPage(_page - 1); return; }
            if (hits.PageNext.Contains(at)) { TurnPage(_page + 1); return; }
            for (var i = 0; i < hits.Tabs.Count; i++)
                if (hits.Tabs[i].Contains(at)) { if (i != _page) TurnPage(i); return; }
            foreach (var (key, rect) in hits.Stops)
            {
                if (!rect.Contains(at)) continue;
                Aim(key);
                Activate(key);
                return;
            }
        }

        // ── Cry and legality ─────────────────────────────────────────────────────

        private async void PlayCry()
        {
            var info = _entry.Info;
            var d = _detail;
            var gigantamax = info.Traits?.Gigantamax == true;
            if (_cryPlaying || !CryButton.Shows(d.Species, d.Form, info.Generation, gigantamax, false)) return;
            try
            {
                if (!await CryButton.PlayAsync(d.Species, d.Form, info.Generation, gigantamax, false, _ => { }) || _closed) return;
                _cryPlaying = true;
                Build();
                await Task.Delay(CryButton.WavesMs);
                _cryPlaying = false;
                if (!_closed) Build();
            }
            catch (Exception error)
            {
                // async void: a cry that can't play is logged, never a crash.
                _cryPlaying = false;
                AppLog.Warn("editor", $"Cry not played: {error.Message}");
            }
        }

        /// <summary>The legality check is heavy: it runs off the main thread, and only the latest answer is shown.</summary>
        private async void CheckLegality()
        {
            if (!_session.SupportsLegalityAnalysis) return;
            if (IPlatformApplication.Current?.Services.GetService<IMonSummaryService>() is not { } summaries) return;
            var run = ++_legalRun;
            try
            {
                var legal = await Task.Run(() => summaries.Build(_session, 0, 0, analyzeLegality: true)?.Legal);
                if (run != _legalRun || _closed) return;
                _legal = legal;
                if (_scene is { } scene)
                {
                    _scene = scene with { Legal = legal };
                    _canvas.InvalidateSurface();
                }
            }
            catch (Exception error)
            {
                AppLog.Warn("editor", $"Legality not checked: {error.Message}");
            }
        }

        // ── Command plumbing ─────────────────────────────────────────────────────

        private async void Run(Func<Task> activate)
        {
            if (_busy) return;
            _busy = true;
            var before = Taken();
            try
            {
                await activate();
                if (_closed) return;
                Remember(ref before);
                _detail = _session.ReadEntity(0, 0);
                PickerMenu.About = new(_detail.Look, _detail.Types ?? []);
                _game = null;
                Build();
                CheckLegality();
            }
            catch (PKForge.Engine.NameNotStorableException refused)
            {
                // Refused before anything was written: say why and stay in the editor.
                await PadMenu.ShowAsync(_host, "Name not changed", refused.Message, "OK");
            }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException or NotSupportedException)
            {
                // A change the format refuses is said, never a crash.
                AppLog.Warn("editor", $"Bank editor refused a change: {error.Message}");
                await EditorMenu.ShowAsync(_host, "Not changed", $"This change can't be made. {ErrorText.Plain(error)}", "OK");
            }
            catch (Exception error)
            {
                _failure = error;
                Close(false);
            }
            finally
            {
                if (!_closed) Remember(ref before);
                _busy = false;
            }
        }

        private async void RequestClose()
        {
            if (!_dirty)
            {
                Close(false);
                return;
            }
            const string save = "Save", keep = "Keep editing";
            var discard = TouchMode.On ? "Don't save" : "Discard";
            try
            {
                var choice = await EditorMenu.ShowAsync(_host, "Save your changes?",
                    "This Pokémon has unsaved changes.", save, discard, keep);
                if (choice == save) Run(SaveAsync);
                else if (choice == discard) Close(false);
            }
            catch (Exception error)
            {
                // async void: reported the way Run reports a failed command, never a crash.
                _failure = error;
                Close(false);
            }
        }

        private void Close(bool result)
        {
            if (_closed) return;
            _closed = true;
            _legalRun++;
            PickerMenu.About = null;
            FreeTouch();
            if (_router is not null) _router.Remove(this);
            _host.Remove(_overlay);
            _result.TrySetResult(result);
        }

        // ── The commands ─────────────────────────────────────────────────────────

        private async Task EditNicknameAsync()
        {
            var text = await TextPopup.ShowLineAsync(_host, "Nickname", "", _detail.Nickname);
            if (!string.IsNullOrWhiteSpace(text) && text.Trim() != _detail.Nickname) { _session.ApplyEdit(0, 0, new EntityEdit(Nickname: text.Trim())); _dirty = true; }
        }

        private async Task EditSpeciesAsync()
        {
            var picked = await PokedexPicker.ShowAsync(_host, _data, _session);
            if (picked is not null) { _session.ApplyEdit(0, 0, new EntityEdit(Species: picked.Id)); _dirty = true; }
        }

        private Task TuneAsync(TunePage page, int stat = 0) => TuneWheel.ShowAsync(_host, _sprites, new(_session, 0, 0, _detail, _session.GetMetInfo(0, 0).IsEgg, change =>
        {
            if (change.Edit is { } edit) { _session.ApplyEdit(0, 0, edit); _dirty = true; }
            if (change.Potential is { } potential) { _session.ApplyPotentialEdit(0, 0, potential); _dirty = true; }
        }), page, stat);

        // Generations 1 and 2 have no natures.
        private Task EditNatureAsync() => _session.Generation <= 2 ? Task.CompletedTask : TuneAsync(TunePage.Nature);

        private async Task EditAbilityAsync()
        {
            // The same rows as the save editor: HaX widens the list only where the format
            // stores the ability itself. Gen 3 and its hacks keep a slot, so an ability from
            // outside the species (Insomnia on a Jynx) was offered here and could never stick.
            var choices = InfoPickers.AbilityItems(_data, _session, _detail.Species, _detail.Form);
            var pick = await PickerMenu.ShowAsync(_host, "Ability", choices, _detail.Ability);
            if (pick is not null)
            {
                _session.ApplyEdit(0, 0, new EntityEdit(Ability: pick.Id));
                var applied = _session.ReadEntity(0, 0).Ability;
                _dirty = true;
                if (applied != pick.Id)
                    await EditorMenu.ShowAsync(_host, "Ability not changed",
                        $"This game can't store {NameOf(_data.AbilityNames, pick.Id)} on this Pokémon: " +
                        $"it keeps {NameOf(_data.AbilityNames, applied)}.", "OK");
            }
        }

        private async Task EditItemAsync()
        {
            var pick = await PickerMenu.ShowAsync(_host, "Held item", ItemIcons(_data.ItemNames), _detail.HeldItem);
            if (pick is not null) { _session.ApplyEdit(0, 0, new EntityEdit(HeldItem: pick.Id)); _dirty = true; }
        }

        private async Task EditBallAsync()
        {
            var pick = await PickerMenu.ShowAsync(_host, "Ball", BallIcons(_data.BallNames), _detail.Ball);
            if (pick is not null) { _session.ApplyEdit(0, 0, new EntityEdit(Ball: pick.Id)); _dirty = true; }
        }

        private async Task EditGenderAsync()
        {
            var g = await EditorMenu.ShowAsync(_host, "Gender", null,
                new PadOption("Male", IconPath: "male"),
                new PadOption("Female", IconPath: "female"),
                new PadOption("Genderless", IconPath: "genderless"));
            var gender = g switch { "Male" => 0, "Female" => 1, "Genderless" => 2, _ => (int?)null };
            if (gender is { } value) { _session.ApplyEdit(0, 0, new EntityEdit(Gender: value)); _dirty = true; }
        }

        private async Task EditFriendshipAsync()
        {
            var f = await StatsPopup.ShowSingleAsync(_host, "Friendship", _detail.Friendship, 255);
            if (f is { } v) { _session.ApplyEdit(0, 0, new EntityEdit(Friendship: v)); _dirty = true; }
        }

        private async Task EditOtAsync()
        {
            var text = await TextPopup.ShowLineAsync(_host, "Original trainer", "", _detail.OriginalTrainer);
            if (!string.IsNullOrWhiteSpace(text) && text.Trim() != _detail.OriginalTrainer) { _session.ApplyEdit(0, 0, new EntityEdit(OriginalTrainer: text.Trim())); _dirty = true; }
        }

        private Task ToggleShinyAsync()
        {
            _session.ApplyEdit(0, 0, new EntityEdit(IsShiny: !_detail.IsShiny));
            _dirty = true;
            return Task.CompletedTask;
        }

        private Task MaxIvsAsync()
        {
            var max = _session.GetTrainingCaps().IvMax;
            _session.ApplyEdit(0, 0, new EntityEdit(IVs: Enumerable.Repeat(max, 6).ToArray()));
            _dirty = true;
            return Task.CompletedTask;
        }

        private async Task MakeMineAsync()
        {
            var services = IPlatformApplication.Current!.Services;
            var profiles = services.GetRequiredService<TrainerProfileStore>().Profiles;
            TrainerInfo? current = null;
            try { current = services.GetService<ISaveSessionService>()?.CurrentSession?.GetTrainer(); }
            catch { current = null; }

            var labels = new List<string>();
            if (current is not null)
                labels.Add($"Current trainer · {current.Name} · {current.Ids}");
            labels.AddRange(profiles.Select(p => $"{p.DisplayName} · {p.OriginalTrainer} · {p.Ids}"));
            if (labels.Count == 0)
            {
                await EditorMenu.ShowAsync(_host, "Make mine",
                    "Open a game and save its trainer as a profile first.", "OK");
                return;
            }

            var choice = await PadMenu.ShowAsync(_host, "Make mine", null, labels.ToArray());
            if (choice is null) return;
            var index = labels.IndexOf(choice);
            var profile = index == 0 && current is not null
                ? new TrainerProfile("current", "Current trainer", current.Name, current.TID, current.SID, current.Gender, current.SixDigitIds)
                : profiles[index - (current is not null ? 1 : 0)];
            var outcome = _session.MakeMine(0, 0, profile);
            if (!outcome.Success)
            {
                await EditorMenu.ShowAsync(_host, "Make mine", outcome.Message, "OK");
                return;
            }

            _dirty = true;
        }

        private Task ClearEvsAsync()
        {
            int[] none = [0, 0, 0, 0, 0, 0];
            switch (_session.GetTuneLimits(0, 0).Kind)
            {
                case TrainingKind.Awakening: _session.ApplyPotentialEdit(0, 0, new PotentialEdit(Awakening: none)); break;
                case TrainingKind.Grit: _session.ApplyPotentialEdit(0, 0, new PotentialEdit(Ganbaru: none)); break;
                default: _session.ApplyEdit(0, 0, new EntityEdit(EVs: none)); break;
            }
            _dirty = true;
            return Task.CompletedTask;
        }

        private Task Level100Async()
        {
            _session.ApplyEdit(0, 0, new EntityEdit(Level: 100));
            _dirty = true;
            return Task.CompletedTask;
        }

        /// <summary>A move for one slot, from the moves this Pokémon's game can hold.</summary>
        private async Task EditMoveAsync(int which)
        {
            int[] current = [_detail.Move1, _detail.Move2, _detail.Move3, _detail.Move4];
            // The save editor's move list: only moves this Pokémon's game can hold (a FireRed
            // mon stops at Psycho Boost, Unbound has its own table), with their learn marks.
            var pick = await InfoPickers.ShowMovesAsync(_host, $"Move {which + 1}", _data, _session, 0, 0, current[which]);
            if (pick is null) return;
            _session.ApplyEdit(0, 0, which switch
            {
                0 => new EntityEdit(Move1: pick.Id),
                1 => new EntityEdit(Move2: pick.Id),
                2 => new EntityEdit(Move3: pick.Id),
                _ => new EntityEdit(Move4: pick.Id),
            });
            _dirty = true;
        }

        private async Task SubEditorAsync(Func<Grid, ISaveEngineSession, int, int, Task<bool>> editor)
        {
            try
            {
                if (await editor(_host, _session, 0, 0)) _dirty = true;
            }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException or NotSupportedException)
            {
                // A change the format refuses is said, never a crash.
                AppLog.Warn("editor", $"Bank sub-editor refused a change: {error.Message}");
                await EditorMenu.ShowAsync(_host, "Not changed", $"This change can't be made. {ErrorText.Plain(error)}", "OK");
            }
        }

        private async Task LegalizeAsync()
        {
            var legalizer = _legalizer;
            if (legalizer is null) return;
            var overlay = LoadingOverlay.Show(_host, "Legalizing…", "Finding the closest real, legal version.");
            try
            {
                var outcome = await Task.Run(() => legalizer.LegalizeSlot(_session, 0, 0));
                _dirty = true;
                overlay.Close();
                // What it had to change is said; "Legalized." alone shows on the card.
                if (!outcome.Success || outcome.Message.Contains(' '))
                    await EditorMenu.ShowAsync(_host, "Legalize", outcome.Message, "OK");
            }
            catch (Exception error)
            {
                overlay.Close();
                await EditorMenu.ShowAsync(_host, "Legalize", error.Message, "OK");
            }
        }

        private async Task SaveAsync()
        {
            // Hardcore mode: the stored mon may be inspected here but never rewritten.
            if (HardcoreMode.Blocks(SaveAction.EditMon, out var status))
            {
                await EditorMenu.ShowAsync(_host, "Hardcore mode", status, "OK");
                return;
            }
            var export = _session.ExportSlot(0, 0);
            var info = _engine.TryDescribeEntity(export.Data, _entry.Info.SourceName, export.Format) ?? _entry.Info;
            await StoreAsync(export.Data, info);
        }

        /// <summary>Into the Bank, in its own place. When it can't be written the editor stays open, with every change still there.</summary>
        private async Task StoreAsync(byte[] data, BankEntryInfo info)
        {
            try
            {
                _bank.Replace(_entry.Id, data, info);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                AppLog.Warn("editor", $"Not stored in the Bank: {error.Message}");
                await EditorMenu.ShowAsync(_host, "Not changed", ErrorText.Plain(error), "OK");
                return;
            }
            Close(true);
        }

        // ── QR transfer ──────────────────────────────────────────────────────────

        /// <summary>PKF1 .pk QR: show this mon as a scannable code, or receive one in its place.</summary>
        private async Task QrAsync()
        {
            var choice = await EditorMenu.ShowAsync(_host, "QR transfer", null,
                new PadOption("Show as .pk QR", IconPath: "qr"),
                new PadOption("Scan a .pk QR", IconPath: "scan", Detail: "It replaces this Pokémon."));
            if (choice == "Show as .pk QR") await ShowEntityQrAsync();
            else if (choice == "Scan a .pk QR") await ScanEntityQrAsync();
        }

        private async Task ShowEntityQrAsync()
        {
            var detail = _session.ReadEntity(0, 0);
            var export = _session.ExportSlot(0, 0);
            var front = _sprites.TryGetShowdownFront(detail.Look, () => { }, out var shown) ? shown : null;
            var art = (front ?? _sprites.GetSprite(detail.Look)) is { } bitmap ? Services.SpriteImages.Of(bitmap) : null;
            await QrPopup.ShowBinaryAsync(_host, QrPopup.Subject(detail, art, _entry.Info.Generation, _entry.Info.SourceName),
                QrEntityService.MakePayload(export.Data, _entry.Info.Generation, detail.SpeciesName));
        }

        /// <summary>
        /// Receives a scanned mon over this entry. The scan preview is the confirmation,
        /// so the replace is immediate - same shape as the bank's own file import.
        /// </summary>
        private async Task ScanEntityQrAsync()
        {
            // A scan over this entry fabricates its replacement: creation, not a move.
            if (HardcoreMode.Blocks(SaveAction.CreateMon, out var status))
            {
                await EditorMenu.ShowAsync(_host, "Hardcore mode", status, "OK");
                return;
            }
            var received = await QrEntityService.ScanAsync(_host, _engine,
                "It replaces the Pokémon open in this editor.");
            if (received is null) return;
            await StoreAsync(received.Data, received.Info);
        }
    }
}
