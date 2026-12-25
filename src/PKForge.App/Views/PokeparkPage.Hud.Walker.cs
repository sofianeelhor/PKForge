using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>The Pokéwalker in the park: the artist's device in the hand, its pages as a list, the course as a road under it.</summary>
public sealed partial class PokeparkPage
{
    private sealed partial class WalkerWindow : ParkWindow
    {
        private static readonly WalkerPage[] Pages = [WalkerPage.Walk, WalkerPage.Radar, WalkerPage.Dowsing, WalkerPage.Bag, WalkerPage.Sync, WalkerPage.Info];
        private static readonly string[] Names = ["The walk", "Poké Radar", "Dowsing", "Finds", "HeartGold and SoulSilver", "Count with the app closed"];
        private const int CountEvery = 30_000;

        private readonly PokewalkerStrolls _strolls = IPlatformApplication.Current!.Services.GetRequiredService<PokewalkerStrolls>();
        private readonly ISaveSessionService? _saves = IPlatformApplication.Current?.Services.GetService<ISaveSessionService>();
        private WalkerState _state = new();
        private WalkerBackgroundSettings _background = new();
        private WalkerStepSource _source = WalkerSteps.Source;
        private WalkerDeviceArt? _device;
        private bool _ready, _busy, _resumed, _closed;
        private bool _askHome;
        private long _countAt;
        private IDisposable? _held;

        // The search on the LCD, if any.
        private WalkerRadarRound? _radar;
        private WalkerDowsingRound? _dowsing;
        private int _target = -1, _rustle = -1;
        private long _rustleUntil;

        // Who goes, then where.
        private sealed class Setup { public int Mon, Course; public bool Where; }
        private Setup? _setup;

        private sealed record Question(string Head, string Text, string Yes, Func<Task> Go, Func<Task>? Else, long At);
        private Question? _ask;

        private string _lcd = "", _line = "";
        private long _saidAt = -100_000, _pressedAt = -1000;
        private int _down = -1;

        // The walking Pokémon in LCD tones, and the LCD's picture while it stays the same.
        private WalkerSprite? _art;
        private (int, int, bool) _artKey;
        private SKImage? _picture;
        private int _pictureKey;
        private IReadOnlyList<SKRectI> _targets = [];

        public WalkerWindow(PokeparkPage page, bool home) : base(page)
        {
            _askHome = home;
            Look(505, 868, 4);
            Run(async () =>
            {
                var device = await Task.Run(LoadDevice);
                var state = await Task.Run(_strolls.Load);
                var background = await Task.Run(() => WalkerClosedCounting.Settings);
                Set(() => (_device, _state, _background, _ready) = (device, state, background, true));
                await CountAsync();
                Set(() => { if (_askHome) AskHome(); });
            });
        }

        public override float Dim => 0.3f;
        public override bool Moving => true;
        public override bool OwnLower => true;
        public override object? Cursor => (Sel, _target, _setup?.Mon, _setup?.Course);
        public override int Inside => _ask is not null ? 3 : _setup is { } setup ? setup.Where ? 2 : 1 : 0;
        private bool Searching => _radar is not null || _dowsing is not null;
        private WalkerPage Page => Pages[Math.Clamp(Sel, 0, Pages.Length - 1)];
        private IReadOnlyList<ParkPokemon> Folk => P._scene.Residents;
        private static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

        public override void Closed()
        {
            _closed = true;
            _held?.Dispose();
            _held = null;
            _picture?.Dispose();
            _picture = null;
        }

        // ── Work off the drawing ───────────────────────────────────────────

        private void Set(Action change)
        {
            lock (P._renderGate) if (!_closed) change();
            P._canvas.InvalidateSurface();
        }

        private void Run(Func<Task> work)
        {
            if (_busy) return;
            _busy = true;
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try { await work(); }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    AppLog.Error("walker", "The Pokéwalker could not finish", error);
                    Set(() => Say(Domain.ErrorText.Plain(error)));
                }
                finally { lock (P._renderGate) _busy = false; }
            });
        }

        // The walk file is written off the UI thread, one write at a time, the latest state last.
        private Task _writing = Task.CompletedTask;
        private void Persist()
        {
            var state = _state;
            _writing = _writing.ContinueWith(_ => _strolls.Save(state), TaskScheduler.Default);
        }

        /// <summary>Done when every queued write is, a failed one included.</summary>
        private Task Written() => _writing.ContinueWith(static _ => { }, TaskScheduler.Default);

        /// <summary>
        /// Adds the steps walked since the last look. A search, a sync or a walk home made meanwhile wins: the window
        /// keeps its own state, whose save carries its own anchor, so no step is lost or counted twice.
        /// </summary>
        private async Task CountAsync()
        {
            if (!_resumed)
            {
                _resumed = true;
                try
                {
                    // A homecoming the app was closed in the middle of is finished first, once.
                    if (await _strolls.ResumeAsync() is { } finished)
                    {
                        var state = await Task.Run(_strolls.Load);
                        Set(() => { _state = state; Say(finished); });
                    }
                }
                catch (Exception error) when (error is IOException or InvalidOperationException or InvalidDataException or UnauthorizedAccessException)
                {
                    // Kept for the next look: every step already done is recorded, nothing is banked twice.
                    Set(() => Say($"The walk could not end yet. {Domain.ErrorText.Plain(error)}"));
                }
            }
            if (_closed) return;
            var source = WalkerSteps.Source;
            if (source != _source || _held is null)
            {
                var held = WalkerSteps.Hold();
                var kept = false;
                Set(() => { _held?.Dispose(); (_source, _held, kept) = (source, held, true); });
                if (!kept) { held?.Dispose(); return; }
            }
            var before = _state;
            await Written();
            var (counted, changed) = await PokewalkerStrolls.CountSavedAsync();
            Set(() => { if (changed && ReferenceEquals(_state, before)) _state = counted; });
        }

        public override void Step(long now)
        {
            if (_rustle >= 0 && now > _rustleUntil) (_rustle, _target) = (-1, 0);
            if (_countAt == 0) _countAt = now;
            if (now - _countAt < CountEvery || _busy || Searching || _setup is not null || _ask is not null) return;
            _countAt = now;
            Run(CountAsync);
        }

        private void Say(string line, string lcd = "") => (_line, _lcd, _saidAt) = (line, lcd, Clock);

        /// <summary>The walk notification's "Come home": the finds, and the usual question.</summary>
        public void AskHome()
        {
            _askHome = !_ready;
            if (!_ready || Searching || _state.Walk is null) return;
            Sel = 3;
            _setup = null;
            Home();
        }

        // ── Keys ───────────────────────────────────────────────────────────

        private void Push(int button) => (_down, _pressedAt) = (button, Clock);

        public override void Press(PadButton button, int way)
        {
            if (button is PadButton.L or PadButton.R) way = button == PadButton.L ? 3 : 1;
            if (_ask is { } ask)
            {
                if (button is not (PadButton.A or PadButton.B)) return;
                _ask = null;
                if (button == PadButton.A) Run(ask.Go);
                else if (ask.Else is { } not) Run(not);
                return;
            }
            if (_setup is { } setup) { PressSetup(setup, button, way); return; }
            if (Searching)
            {
                if (_rustle >= 0) return;
                var count = _radar is not null ? WalkerRules.Bushes : WalkerRules.Patches;
                var row = count / 2;
                if (button == PadButton.B)
                {
                    (_radar, _dowsing, _target) = (null, null, -1);
                    Say("You stop searching. The watts are spent.");
                }
                else if (way is 1 or 3) { Push(way == 1 ? 2 : 0); _target = (_target + (way == 1 ? 1 : count - 1)) % count; }
                else if (way >= 0) { Push(way == 2 ? 2 : 0); _target = (_target + row) % count; }
                else if (button == PadButton.A) { Push(1); Pick(_target); }
                return;
            }
            if (button == PadButton.B) { Back(PageMore, 0); return; }
            if (way >= 0)
            {
                Push(way is 1 or 2 ? 2 : 0);
                Sel = (Sel + (way is 1 or 2 ? 1 : Pages.Length - 1)) % Pages.Length;
                (_line, _lcd) = ("", "");
                return;
            }
            if (button == PadButton.Y)
            {
                P.Speak(null, "Send a resident on a walk and take real steps: 20 make a watt. Watts open new courses. " +
                    "Courses 9 to 20 also need a synced HeartGold or SoulSilver save with the National Dex. " +
                    "The Pokémon gains one EXP a step, up to one level, when it comes home.", "Normal");
                return;
            }
#if DIAGNOSTIC
            // The emulator has no pedometer to feed: steps by hand, in diagnostic builds only.
            if (button == PadButton.X && _state.Walk is not null && !_busy) { _state = WalkerRules.AddSteps(_state, 1000); Persist(); return; }
#endif
            if (button != PadButton.A || !_ready || _busy) return;
            Push(1);
            switch (Page)
            {
                case WalkerPage.Walk:
                    if (_state.Walk is not null) { if (_source == WalkerStepSource.NeedsPermission) AskSteps(null); }
                    else if (Folk.Count == 0) P.Refuse("The park is empty. Invite a Pokémon first.");
                    else _setup = new Setup { Mon = Math.Max(0, Folk.ToList().FindIndex(r => r.Id == P._aim)) };
                    break;
                case WalkerPage.Radar: Radar(); break;
                case WalkerPage.Dowsing: Dowse(); break;
                case WalkerPage.Bag: if (_state.Walk is null) NeedWalk(); else Home(); break;
                case WalkerPage.Sync:
                    if (!PokewalkerStrolls.CanSync(_saves?.CurrentSession)) { P.Refuse("Open a HeartGold or SoulSilver save first."); break; }
                    Run(async () =>
                    {
                        await Written(); // the sync starts from the file: the last search is in it first
                        var (synced, line) = await _strolls.SyncAsync();
                        var state = await Task.Run(_strolls.Load);
                        Set(() => { _state = state; if (synced) Say(line, "SYNCED!"); else P.Refuse(line); });
                    });
                    break;
                default:
                    Run(async () =>
                    {
                        var on = _background.CountsClosed(_state);
                        await Task.Run(() => WalkerClosedCounting.Set(!on));
                        var background = await Task.Run(() => WalkerClosedCounting.Settings);
                        Set(() => _background = background);
                    });
                    break;
            }
        }

        private void NeedWalk() => P.Refuse("Send a Pokémon on a walk first.");

        private IReadOnlyList<WalkerCourse> Open => WalkerRules.Unlocked(_state);

        private void PressSetup(Setup s, PadButton button, int way)
        {
            var open = Open;
            var count = s.Where ? open.Count : Folk.Count;
            if (button == PadButton.B || count == 0) { if (s.Where) s.Where = false; else _setup = null; return; }
            if (way is 1 or 3)
            {
                ref var at = ref s.Where ? ref s.Course : ref s.Mon;
                at = (at + (way == 1 ? 1 : count - 1)) % count;
                return;
            }
            if (button != PadButton.A) return;
            if (!s.Where) { s.Where = true; return; }
            var mon = Folk[Math.Min(s.Mon, Folk.Count - 1)];
            var course = open[Math.Min(s.Course, open.Count - 1)];
            _setup = null;
            if (_source == WalkerStepSource.NeedsPermission) AskSteps(() => StartAsync(mon, course));
            else Run(() => StartAsync(mon, course));
        }

        private async Task StartAsync(ParkPokemon mon, WalkerCourse course)
        {
            await Written();
            var state = await _strolls.StartAsync(mon, course);
            var background = await Task.Run(() => WalkerClosedCounting.Settings);
            Set(() =>
            {
                (_state, _background, _source, Sel) = (state, background, WalkerSteps.Source, 0);
                Say($"{mon.Name} sets off on {course.Name}!");
                // Android 13 and later: asked once, as the first walk counted with the app closed starts.
                if (!WalkerClosedCounting.ShouldAskNotifications || !_background.CountsClosed(_state) || _source != WalkerStepSource.Pedometer) return;
                _ask = new Question("Show the walk in your notifications?", $"A silent notification shows {mon.Name}'s steps and watts while PKForge is closed.", "Allow",
                    async () => { await WalkerClosedCounting.RequestNotificationsAsync(); await Task.Run(WalkerClosedCounting.Sync); },
                    () => Task.Run(() => { WalkerClosedCounting.Save(WalkerClosedCounting.Settings with { NotificationsAsked = true }); WalkerClosedCounting.Sync(); }), Clock);
            });
            if (_ask is null) P.Outside(() => WidgetMenu.OfferOnceAsync(P._host, HomeWidgetKind.Walker, $"The Pocket Pokéwalker widget shows {mon.Name}'s steps and watts on your home screen."));
        }

        /// <summary>Asks for the physical activity permission; granted, the walk counts from now on.</summary>
        private void AskSteps(Func<Task>? then) => _ask = new Question("Count your steps?", "PKForge reads the number of steps and nothing else. It stays on your device.", "Allow", async () =>
        {
            await WalkerSteps.RequestAsync();
            Set(() => { _source = WalkerSteps.Source; Say(WalkerRules.StepSourceProblem(_source) ?? ""); });
            if (then is not null) await then();
            if (_state.Walk is null || _source != WalkerStepSource.Pedometer) return;
            await CountAsync();
            await Task.Run(WalkerClosedCounting.Sync);
        }, then, Clock);

        private void Home()
        {
            if (_state.Walk is not { } walk) return;
            var held = walk.Catches.Count + walk.Items.Count;
            _ask = new Question($"Bring {walk.Name} home?",
                $"{Number(walk.Steps)} steps on {WalkerCourses.Find(walk.Course)?.Name}{(held > 0 ? $", with {held} find{(held == 1 ? "" : "s")}" : "")}. The walk ends here.", "Come home", async () =>
                {
                    await Written(); // the last search lands before the walk ends, never after
                    var line = await _strolls.ComeHomeAsync(Folk.FirstOrDefault(r => r.Id == walk.ResidentId));
                    var state = await Task.Run(_strolls.Load);
                    Set(() =>
                    {
                        (_state, Sel, _line, _lcd) = (state, 0, "", "");
                        P.Speak(null, line, "Happy");
                    });
                }, null, Clock);
        }

        // ── The Poké Radar and Dowsing ─────────────────────────────────────

        private void Radar()
        {
            if (_state.Walk is null) { NeedWalk(); return; }
            if (WalkerRules.Radar(_state) is not { } started)
            {
                P.Refuse(_state.Walk.Catches.Count >= WalkerRules.MaxHeld ? "It carries three already. Bring it home." : "Not enough watts.");
                return;
            }
            (_state, _radar) = started;
            Persist();
            // The bush rustles for a moment, then the player picks.
            (_target, _rustle, _rustleUntil, _line, _lcd) = (-1, _radar.Bush, Clock + 1400, "", "");
        }

        private void Dowse()
        {
            if (_state.Walk is null) { NeedWalk(); return; }
            if (WalkerRules.Dowse(_state) is not { } started)
            {
                P.Refuse(_state.Walk.Items.Count >= WalkerRules.MaxHeld ? "It carries three already. Bring it home." : "Not enough watts.");
                return;
            }
            (_state, _dowsing) = started;
            Persist();
            (_target, _line, _lcd) = (0, "", "");
        }

        private void Pick(int target)
        {
            if (target < 0) return;
            if (_radar is { } round)
            {
                var name = _state.Walk is { } walk ? WalkerService.SlotName(walk.Course, round.Slot) : "?";
                (_state, var outcome) = WalkerRules.Search(_state, round, target);
                _radar = null;
                switch (outcome)
                {
                    case WalkerRadarOutcome.Caught: Say($"Caught {name}! It goes to your Bank when the walk ends.", $"CAUGHT {name}!"); break;
                    case WalkerRadarOutcome.Fled: Say($"{name} got away.", $"{name} FLED..."); break;
                    case WalkerRadarOutcome.Full: Say("It carries three already.", "NO ROOM"); break;
                    default: Say("Nothing in that bush.", "NOTHING THERE"); break;
                }
            }
            else if (_dowsing is { } dig)
            {
                (_state, var left, var outcome) = WalkerRules.Dig(_state, dig, target);
                _dowsing = outcome is WalkerDowsingOutcome.Close or WalkerDowsingOutcome.Far ? left : null;
                switch (outcome)
                {
                    case WalkerDowsingOutcome.Found: Say($"Found {dig.Item}! It goes to your Item Bank when the walk ends.", $"FOUND {dig.Item}!"); break;
                    case WalkerDowsingOutcome.Close: Say("Close: it's in the next patch.", "CLOSE! 1 TRY LEFT"); break;
                    case WalkerDowsingOutcome.Far: Say("Far from it.", "FAR... 1 TRY LEFT"); break;
                    case WalkerDowsingOutcome.Full: Say("It carries three already.", "NO ROOM"); break;
                    default: Say($"It was {dig.Item}, hidden in another patch.", "NOTHING FOUND"); break;
                }
            }
            Persist();
            if (!Searching) _target = -1;
        }

        // ── Drawing ────────────────────────────────────────────────────────

        private string ValueOf(WalkerPage page) => page switch
        {
            WalkerPage.Walk => _state.Walk is { } w ? _source == WalkerStepSource.NeedsPermission ? "Not counting" : $"{Number(w.Steps)} steps" : "Start",
            WalkerPage.Radar => $"{WalkerRules.RadarCost} W",
            WalkerPage.Dowsing => $"{WalkerRules.DowsingCost} W",
            WalkerPage.Bag => $"{(_state.Walk is { } w ? w.Catches.Count + w.Items.Count : 0)} of {2 * WalkerRules.MaxHeld}",
            WalkerPage.Sync => PokewalkerStrolls.CanSync(_saves?.CurrentSession) ? "Sync" : "No save open",
            _ => !_background.CountWhenClosed ? "Off" : _background.StoppedForWalk(_state) ? "Off for this walk" : "On",
        };

        /// <summary>What the page needs said, when its name and value don't.</summary>
        private string Hint()
        {
            if (_line.Length > 0 && (Searching || Clock - _saidAt < 9000)) return _line;
            if (_rustle >= 0) return "Watch which bush rustles…";
            if (_radar is not null) return "Which one rustled?";
            if (_dowsing is not null) return "Pick a patch of grass.";
            return Page switch
            {
                WalkerPage.Walk when _source == WalkerStepSource.NoSensor => "This device has no step counter.",
                WalkerPage.Walk when _state.Walk is { } w => $"{w.Name} is on {WalkerCourses.Find(w.Course)?.Name}.",
                WalkerPage.Radar => "Rarer Pokémon show after more steps.",
                WalkerPage.Bag when _state.Walk is { } w && w.Catches.Count + w.Items.Count > 0 =>
                    string.Join(", ", w.Catches.Select(slot => WalkerService.SlotName(w.Course, slot)).Concat(w.Items)),
                WalkerPage.Sync => "Gives it your steps, your watts and one course.",
                WalkerPage.Info when _source == WalkerStepSource.NoSensor => "This device has no step counter.",
                WalkerPage.Info when _background.CountsClosed(_state) => "Shows a silent notification.",
                _ => "",
            };
        }

        public override void Draw()
        {
            Pen.Headline("Pokéwalker", $"{Number(_state.Watts)} watts · {Number(_state.LifetimeSteps)} steps in all", Come(0));
            var y = 62f;
            for (var i = 0; i < Pages.Length; i++)
            {
                var index = i;
                var on = On("wk" + i, Sel == i);
                var (w, x) = (316 - i * 10 + on * 12, -30 - (1 - Come(i + 1)) * 340);
                Pen.Blade(x, y, w, 28, new ParkBlade(On: on));
                var value = _ready ? ValueOf(Pages[i]) : "";
                Pen.Text(x + 46, y + 14, Names[i], Pen.On(on));
                Pen.Text(x + w - 5, y + 14, value, on > 0.5f ? T.Low : T.Soft, align: SKTextAlign.Right);
                if (_setup is null && _ask is null && !Searching)
                    Pen.Hit(x, y, w, 28, () => { if (Sel == index) P.PressNow(PadButton.A); else { (Sel, _line, _lcd) = (index, "", ""); } });
                y += 31;
            }
            DrawRoad(Come(8));
            DrawDevice();
            if (_setup is { } setup) { DrawSetup(setup); return; }
            if (_ask is { } ask)
            {
                Plate(ask.At, [], ask.Head, ask.Text);
                P.Keys(true, Key(KeyA, ask.Yes, PadButton.A), Key(KeyB, "Not now", PadButton.B));
                return;
            }
            var keys = new List<ParkKey>();
            if (Searching) { if (_rustle < 0) keys.Add(Key(KeyA, "This one", PadButton.A)); keys.Add(Key(KeyB, "Stop", PadButton.B)); }
            else
            {
                var act = Page switch
                {
                    WalkerPage.Walk => _state.Walk is null ? "Start a walk" : _source == WalkerStepSource.NeedsPermission ? "Count my steps" : null,
                    WalkerPage.Radar or WalkerPage.Dowsing => "Search",
                    WalkerPage.Bag => "Come home",
                    WalkerPage.Sync => "Sync",
                    _ => "Change",
                };
                if (act is not null) keys.Add(Key(KeyA, act, PadButton.A));
                keys.Add(Key(KeyY, "How it works", PadButton.Y));
                keys.Add(Key(KeyB, "Back", PadButton.B));
            }
            P.Keys(true, [.. keys]);
        }

        /// <summary>The road to the next course, with the one walking on it.</summary>
        private void DrawRoad(float k)
        {
            var next = WalkerRules.NextLocked(_state);
            var from = next is { Index: > 0 } ? WalkerCourses.Find(next.Index - 1)!.Watts : 0;
            var f = next is null ? 1 : Math.Clamp((_state.LifetimeWatts - from) / (float)Math.Max(1, next.Watts - from), 0, 1);
            const float wide = 350;
            var x = -30 - (1 - k) * 380;
            var at = Pen.Go("road", f, 60, 16);
            Pen.Blade(x, 274, wide, 14, new ParkBlade(Fill: (at * (wide - 40) + 40) / wide));
            if (_state.Walk is { } walk)
                P.Icon(new SpriteLook(walk.Species, walk.Form, walk.Shiny), x + 34 + at * (wide - 40), 264 - MathF.Abs(Pen.Wave(180)) * 3);
            var text = next is null ? "Every course is open" : _state.LifetimeWatts >= next.Watts ? $"{next.Name} needs a synced HeartGold or SoulSilver save"
                : $"{next.Name} opens in {Number(next.Watts - _state.LifetimeWatts)} W";
            if (P._words is not null) return;
            var hint = Hint();
            Pen.Air(16 - (1 - k) * 380, 301, text);
            if (hint.Length > 0) Pen.Air(14 - (1 - k) * 380, 317, ParkPen.Cut(hint, 400), c: ParkTone.AirSoft);
        }

        private void DrawDevice()
        {
            var (x, y) = (MathF.Round(398 + (1 - ParkPen.Out(Age / 300f)) * 260), MathF.Round(46 + Pen.Wave(700) * 1.5f));
            if (_device is { } art)
            {
                Pen.Picture(art.Shell, SKRect.Create(WalkerDevice.Width, WalkerDevice.Height), x + WalkerDevice.Width / 2f, y + WalkerDevice.Height / 2f);
                for (var i = 0; i < 3; i++)
                {
                    var r = WalkerDevice.Buttons[i];
                    var image = _down == i && Clock - _pressedAt < 160 ? art.Pressed[i] : art.Buttons[i];
                    Pen.Picture(image, SKRect.Create(image.Width, image.Height), x + r.Left + r.Width / 2f, y + r.Top + r.Height / 2f);
                    var button = i switch { 0 => PadButton.L, 1 => PadButton.A, _ => PadButton.R };
                    Pen.Hit(x + r.Left - 6, y + r.Top - 6, r.Width + 12, r.Height + 12, () => P.PressNow(button));
                }
            }
            var picture = Lcd();
            var s = WalkerDevice.Screen;
            Pen.Picture(picture, SKRect.Create(picture.Width, picture.Height), x + s.Left + s.Width / 2f, y + s.Top + s.Height / 2f);
            if (!Searching || _rustle >= 0) return;
            for (var i = 0; i < _targets.Count; i++)
            {
                var (index, t) = (i, _targets[i]);
                Pen.Hit(x + s.Left + t.Left - 3, y + s.Top + t.Top - 3, t.Width + 6, t.Height + 6, () => { _target = index; P.PressNow(PadButton.A); });
            }
        }

        /// <summary>The device's own screen, in its four tones; made again only when something on it changed.</summary>
        private SKImage Lcd()
        {
            var walk = _state.Walk;
            var frame = (int)(Clock / 500 % 2);
            var art = walk is null ? null : Art(walk);
            var key = HashCode.Combine(HashCode.Combine(Sel, frame, _state, _target, _rustle), HashCode.Combine(_lcd, _radar, _dowsing, art, _source, _setup is null, _background));
            if (_picture is not null && key == _pictureKey) return _picture;
            var course = walk is null ? null : WalkerCourses.Find(walk.Course);
            var next = WalkerRules.NextLocked(_state);
            var bottom = _lcd.Length > 0 ? _lcd : Page switch
            {
                WalkerPage.Walk => walk is null ? "START A WALK" : _source == WalkerStepSource.NeedsPermission ? "ALLOW STEPS" : "",
                WalkerPage.Radar => _rustle >= 0 ? "WATCH THE GRASS" : _radar is not null ? "WHICH BUSH?" : $"SEARCH {WalkerRules.RadarCost}W",
                WalkerPage.Dowsing => _dowsing is { } d ? $"TRIES: {d.TriesLeft}" : $"SEARCH {WalkerRules.DowsingCost}W",
                WalkerPage.Bag => walk is null ? "" : "COME HOME",
                WalkerPage.Sync => PokewalkerStrolls.CanSync(_saves?.CurrentSession) ? "SYNC" : "NO HG/SS SAVE",
                _ => _background.CountsClosed(_state) ? "COUNTING: ON" : "COUNTING: OFF",
            };
            var scene = new WalkerScene(Pages, Math.Clamp(Sel, 0, Pages.Length - 1), art, frame, WalkerPaint.SceneryFor(walk?.Course ?? 0), walk?.Steps ?? _state.LifetimeSteps, _state.Watts,
                walk?.Catches.Select(slot => WalkerService.SlotName(walk.Course, slot)).ToArray() ?? [], walk?.Items ?? [],
                Searching ? _radar is not null ? WalkerRules.Bushes : WalkerRules.Patches : 0, _target, _rustle, _radar?.Marks ?? 0, bottom, course?.Name ?? "Pokéwalker", [], "",
                Notes: [course?.Name ?? "NO WALK", $"WATTS {_state.Watts}", next is null ? "ALL COURSES OPEN" : $"NEXT {next.Name}",
                    _source switch { WalkerStepSource.NoSensor => "NO STEP COUNTER", WalkerStepSource.NeedsPermission => "STEPS NOT ALLOWED", _ => "PEDOMETER" }]);
            var lcd = new WalkerLcd();
            _targets = WalkerPaint.ComposeLcd(lcd, scene);
            _picture?.Dispose();
            _picture = lcd.ToImage(WalkerPaint.LcdTones);
            _pictureKey = key;
            return _picture;
        }

        private WalkerSprite? Art(WalkerWalk walk)
        {
            var key = (walk.Species, walk.Form, walk.Shiny);
            if (_artKey == key) return _art;
            if (P._sprites.GetSprite(walk.Species, walk.Form, walk.Shiny) is not { } bitmap)
            {
                P._sprites.Warm(walk.Species, walk.Form, walk.Shiny, P._canvas.InvalidateSurface);
                return null;
            }
            // The cache may drop its bitmap after this frame: the conversion works on a copy taken here.
            if (bitmap.Copy() is not { } copy) return null;
            (_artKey, _art) = (key, null);
            _ = Task.Run(() =>
            {
                using var owned = copy;
                var bounds = StoragePaint.OpaqueBounds(owned, new SKRectI(0, 0, owned.Width, owned.Height));
                using var crop = new SKBitmap();
                var source = bounds.Width > 0 && bounds.Height > 0 && owned.ExtractSubset(crop, bounds) ? crop : owned;
                var art = WalkerLcd.Convert(source);
                Set(() => { if (_artKey == key) _art = art; });
            });
            return null;
        }

        /// <summary>A white band across the park: who goes, then where to.</summary>
        private void DrawSetup(Setup s)
        {
            var open = Open;
            Pen.Rect(0, 262, Pen.W, 72, T.Deep, 0.5f);
            Pen.Rect(0, 258, Pen.W, 70, Paper);
            var mon = Folk[Math.Min(s.Mon, Folk.Count - 1)];
            var count = s.Where ? open.Count : Folk.Count;
            Pen.Text(18, 273, s.Where ? $"Where to, {mon.Name}?" : "Who goes for a walk?", PaperSoft);
            var slide = Pen.Go(s.Where ? "swhere" : "swho", s.Where ? s.Course : s.Mon, 500, 40, s.Where ? s.Course : s.Mon);
            for (var i = 0; i < count; i++)
            {
                var j = i - slide;
                if (MathF.Abs(j) > (s.Where ? 3 : 5.4f)) continue;
                var (index, chosen) = (i, i == (s.Where ? s.Course : s.Mon));
                var x = Pen.MidX + j * (s.Where ? 150 : 62);
                if (s.Where)
                {
                    Pen.Text(x, 294, open[i].Name, chosen ? PaperInk : T.Hi, align: SKTextAlign.Center);
                    if (chosen) Pen.Plate(x - ParkPen.Wide(open[i].Name) / 2, 304, ParkPen.Wide(open[i].Name), 3, T.Mid);
                }
                else P.LowerIcon(Pen, Folk[i], x + (chosen ? 0 : j < 0 ? -14 : 14), chosen ? 297 - MathF.Abs(Pen.Wave(260)) * 2 : 303, chosen ? 2 : 1, chosen ? 1 : 0.5f);
                Pen.Hit(x - (s.Where ? 70 : 30), 282, s.Where ? 140 : 60, 46, () =>
                {
                    if (chosen) P.PressNow(PadButton.A);
                    else if (s.Where) s.Course = index;
                    else s.Mon = index;
                });
            }
            if (s.Where)
            {
                var course = open[Math.Min(s.Course, open.Count - 1)];
                Pen.Text(Pen.MidX, 317, ParkPen.Cut(string.Join(", ", Enumerable.Range(0, 6).Select(slot => WalkerService.SlotName(course.Index, slot)).Distinct()), 600), PaperSoft, align: SKTextAlign.Center);
                if (WalkerRules.HasAdvantage(course, HabitatCatalog.TypesFor(mon.Species, mon.Form))) Pen.Text(Pen.W - 18, 273, "Suits its type", PaperInk, align: SKTextAlign.Right);
            }
            else
            {
                var from = mon.Origin.Length > 0 ? mon.Origin : mon.Source;
                Pen.Text(Pen.W - 18, 273, string.IsNullOrWhiteSpace(from) ? mon.Name : $"{mon.Name} · {from}", PaperInk, align: SKTextAlign.Right);
            }
            P.Keys(true, K(Sideways, s.Where ? "Course" : "Pokémon"), Key(KeyA, s.Where ? "Off you go" : "This one", PadButton.A), Key(KeyB, "Back", PadButton.B));
        }

        // ── The lower screen: every course, and how far the next one is ────

        public override bool DrawLower(ParkPen pen)
        {
            LowerGround(pen);
            var half = MathF.Round(pen.W / 2);
            var next = WalkerRules.NextLocked(_state);
            foreach (var course in WalkerCourses.All)
            {
                var i = course.Index;
                if (i >= 20) break;
                var (x, y) = (i % 2 == 0 ? -8f : half + 1, 6 + i / 2 * 32f);
                var open = WalkerRules.IsUnlocked(_state, course);
                var from = i > 0 ? WalkerCourses.Find(i - 1)!.Watts : 0;
                var fill = open ? 1 : course == next ? Math.Clamp((_state.LifetimeWatts - from) / (float)Math.Max(1, course.Watts - from), 0, 1) : 0;
                var here = _state.Walk?.Course == i;
                pen.Blade(x, y, half, 27, new ParkBlade(On: here ? 1 : 0, Fill: here ? null : fill));
                pen.Text(x + 20, y + 13, course.Name, here ? T.Ink : open || course == next ? T.Text : T.Soft, shade: here ? null : T.Halo, outline: !here);
                if (here && _state.Walk is { } walk) P.LowerIcon(pen, new ParkPokemon("", walk.Species, walk.Form, walk.Shiny, "", ""), x + half - 20, y + 11, 1);
                else if (!open) pen.Text(x + half - 8, y + 13, course.Watts >= 1000 ? (course.Watts / 1000f).ToString("0.#", CultureInfo.InvariantCulture) + "k" : course.Watts.ToString(), T.Soft, align: SKTextAlign.Right, shade: T.Halo);
            }
            return true;
        }

        /// <summary>The device's pictures; null when any is missing or has another size: the LCD then shows alone.</summary>
        private static WalkerDeviceArt? LoadDevice()
        {
            var loaded = new List<SKImage>();
            try
            {
                SKImage Load(string name)
                {
                    using var stream = FileSystem.OpenAppPackageFileAsync($"{WalkerDevice.Folder}/{name}").GetAwaiter().GetResult();
                    using var bitmap = SKBitmap.Decode(stream) ?? throw new InvalidDataException(name);
                    loaded.Add(SKImage.FromBitmap(bitmap));
                    return loaded[^1];
                }
                var shell = Load(WalkerDevice.ShellFile);
                var buttons = WalkerDevice.ButtonFiles.Select(Load).ToArray();
                var pressed = WalkerDevice.PressedFiles.Select(Load).ToArray();
                if (WalkerDevice.Fits(shell, buttons, pressed)) return new WalkerDeviceArt(shell, buttons, pressed);
                AppLog.Warn("walker", "The Pokéwalker PNGs do not match the sizes in WalkerDevice; showing the LCD alone.");
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { }
            foreach (var image in loaded) image.Dispose();
            return null;
        }
    }
}
