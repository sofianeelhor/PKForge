using PKForge.App.Services;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>The moments and places behind the park's interface. The park never leaves: each one plays in it.</summary>
public sealed partial class PokeparkPage
{
    private ParkWindow? _window;

    private abstract class ParkWindow(PokeparkPage page)
    {
        protected PokeparkPage P => page;
        protected ParkPen Pen => page._pen;
        protected ParkTone T => page._pen.T;
        protected ParkLife Life => page._scene.Life;
        /// <summary>Milliseconds since it opened.</summary>
        protected long Age => page.Age;
        protected long Clock => page.Clock;
        protected ref int Sel => ref page._sel;

        public virtual float Dim => 0;
        public virtual SKPoint? Shift => null;
        public virtual IReadOnlySet<string> Lit => NoOne;
        /// <summary>Whether it needs every frame.</summary>
        public virtual bool Moving => Age < 900;
        public virtual void Step(long now) { }
        public abstract void Press(PadButton button, int way);
        public abstract void Draw();
        /// <summary>The same thing for the fingers.</summary>
        public virtual void DrawTouch() => Draw();
        /// <summary>Nothing on it moves by itself: its sheet is kept.</summary>
        public virtual bool Still => false;
        /// <summary>A finger swept across it, to the next (1) or the one before (−1).</summary>
        public virtual void Swiped(int way) { }
        /// <summary>A tap on the park round it, or on one of its Pokémon.</summary>
        public virtual void Tapped(string? actor) { }
        /// <summary>A picture under the interface, instead of the park (a photo being looked at).</summary>
        public virtual void Backdrop(SKCanvas canvas, float width, float height) { }
        public virtual void Closed() { }
        /// <summary>What a direction moves in it, compared to know whether the cursor is heard.</summary>
        public virtual object? Cursor => Sel;
        /// <summary>How many lists or questions are open over it, heard as they open and close.</summary>
        public virtual int Inside => 0;
        /// <summary>What the lower screen shows with it; false for the park's own map or Pokémon.</summary>
        public virtual bool DrawLower(ParkPen pen) => false;
        /// <summary>The line it opens on.</summary>
        public virtual int Opens => 0;
        /// <summary>It hides the whole park, which goes on without being drawn.</summary>
        public virtual bool Covers => false;
        /// <summary>Whether it has a lower screen of its own.</summary>
        public virtual bool OwnLower => false;

        /// <summary>1 once the piece at this place in the order has come in.</summary>
        protected float Come(int order, int gap = 24, float time = 190) => ParkPen.Out((Age - order * gap) / time);
        protected float On(string key, bool on) => Math.Clamp(Pen.Go(key, on ? 1 : 0, 900, 52), 0, 1);

        /// <summary>Who, what, when: the same plate tells the news, the time away and what someone says of itself.</summary>
        protected void Plate(long at, IReadOnlyList<SKImage?> faces, string? head, string text, string? when = null, float w = 404, float h = 48, float y = 276)
        {
            var e = ParkPen.Out((Pen.Now - at) / 190f);
            var dx = -(1 - e) * w;
            Pen.Plate(-25 + dx, y + 3, w, h, T.Deep, 0.5f);
            Pen.Plate(-26 + dx, y, w, h, Paper);
            var x = 16 + dx;
            foreach (var face in faces)
            {
                Pen.Rect(x, y + h - 45, 42, 42, PaperInk);
                if (face is not null) Pen.Picture(face, SKRect.Create(face.Width, face.Height), x + 21, y + h - 24);
                x += 46;
            }
            x += 6;
            var lines = ParkPen.Wrap(text, w - (x - dx) - 34 - (when is null ? 0 : ParkPen.Wide(when) + 6));
            var top = y + h / 2 - (lines.Count - 1) * 7 + (head is null ? 0 : 7);
            if (head is not null) Pen.Text(x + 4, top - 14, head, PaperSoft);
            for (var i = 0; i < lines.Count; i++) Pen.Text(x + (lines.Count - i) * 2, top + i * 14, lines[i], PaperInk);
            if (when is not null) Pen.Text(w - 36 + dx, y + h - 11, when, PaperSoft, align: SKTextAlign.Right);
        }

        protected IReadOnlyList<SKImage?> Faces(ParkNewsItem item, int most = 2) =>
            [.. item.Faces.Take(most).Select(f => page.Portrait(f.Species, f.Form, f.Shiny, f.Emotion))];

        protected void Back(string where, int sel) => page.OpenPark(where, sel);
        protected void Look(float x, float y, float scale) => page._scene.Viewport.Frame(x, y, page.ScaleFor(scale));
        protected ParkKey Key(string glyph, string text, PadButton button) => new([glyph], text, () => page.PressNow(button));

        /// <summary>Something that takes time, away from the drawing; what it gives comes back under the park's lock.</summary>
        /// <param name="failed">Gives the window back its buttons when it held them for this.</param>
        protected void Later<TGiven>(Func<Task<TGiven>> work, Action<TGiven> done, Action? failed = null) => MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                var given = await work();
                lock (page._renderGate) done(given);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                AppLog.Error("pokepark", $"{GetType().Name} could not finish", error);
                lock (page._renderGate) failed?.Invoke();
                page.Failed(error);
            }
            page._canvas.InvalidateSurface();
        });
    }

    // ── A question about one ───────────────────────────────────────────────

    private sealed partial class AskWindow(PokeparkPage page, string head, string text, string yes, string no, Action go) : ParkWindow(page)
    {
        private readonly PokeparkPage _p = page;
        public override float Dim => 0.6f;
        public override IReadOnlySet<string> Lit => _p._aim is { } id ? new HashSet<string> { id } : NoOne;

        public override void Press(PadButton button, int way)
        {
            // The A that opened the question never answers it too.
            if (button == PadButton.A && Clock - P._modeAt > 400) { P.Shut(); go(); }
            else if (button == PadButton.B) P.OpenAbout();
        }

        public override void Draw()
        {
            Plate(P._modeAt, [P.Portrait(P._aim, "Normal")], head, text);
            P.Keys(true, Key(KeyA, yes, PadButton.A), Key(KeyB, no, PadButton.B));
        }
    }

    // ── Snorlax across the way: the player plays, it hears ─────────────────

    private sealed class FluteWindow(PokeparkPage page, string id) : ParkWindow(page)
    {
        private const int Notes = 5;
        private readonly List<long> _song = [];
        private long _woke;

        public override float Dim => 0.35f;
        public override IReadOnlySet<string> Lit { get; } = new HashSet<string> { id };
        public override bool Moving => true;

        public override void Press(PadButton button, int way)
        {
            if (_woke > 0 || button == PadButton.B) { P.Shut(); P._scene.Viewport.Resume(); return; }
            if (button != PadButton.A || _song.Count >= Notes) return;
            _song.Add(Clock);
            try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); } catch (FeatureNotSupportedException) { }
        }

        public override void Step(long now)
        {
            if (_woke == 0 && Life[id] is not { Blocking: true }) { P.Shut(); return; }
            if (_song.Count < Notes || _woke > 0 || now - _song[^1] < 900) return;
            _woke = now;
            var reply = Life.Command(id, ParkCommand.Talk);
            if (reply.Accepted && P.AimedResident is not null) P.Deed(ParkDeed.Talked, id);
            P.Speak(id, reply.Line ?? "", reply.Emotion, () => { P.Shut(); P._scene.Viewport.Resume(); });
            P.SaveCare();
        }

        public override void Draw()
        {
            if (Life[id] is not { } a) return;
            var box = P.BoxU(a);
            var sleep = Math.Clamp(Pen.Go("sleep", 1 - _song.Count / (float)Notes, 200, 22, 1), 0, 1);
            for (var i = 0; i < _song.Count; i++)
            {
                var q = (Pen.Now - _song[i]) / 900f;
                if (q >= 1) continue;
                var (x, y) = (ParkPen.Mix(Pen.MidX - 20, box.MidX, ParkPen.Ease(q)), ParkPen.Mix(Pen.H - 30, box.Top + 20, q) - MathF.Sin(q * MathF.PI) * 46);
                Pen.Glyph(ParkGlyph.Note, x + 1, y + 1, 3, 1, ParkTone.AirShade);
                Pen.Glyph(ParkGlyph.Note, x, y, 3, 1, ParkTone.Air);
            }
            if (_woke == 0)
            {
                Pen.Blade(box.MidX - 62, Math.Min(box.Bottom + 8, Pen.H - 46), 120, 12, new ParkBlade(Fill: sleep, Cuts: Notes));
                Pen.Headline(a.Resident.Name, "Fast asleep across the way", Come(0));
                P.Keys(true, Key(KeyA, "Play a note", PadButton.A), Key(KeyB, "Leave it", PadButton.B));
                Pen.Hit(0, 60, Pen.W, Pen.H - 90, () => P.PressNow(PadButton.A));
            }
            else P.Keys(true, Key(KeyB, "Close", PadButton.B));
        }
    }

    // ── Psyduck in the water: the distance to the sand is the gauge ────────

    private sealed class PullWindow(PokeparkPage page, string id) : ParkWindow(page)
    {
        private float _far = 1;
        private long _tug = -10_000, _saved, _last;

        public override float Dim => 0.25f;
        public override IReadOnlySet<string> Lit { get; } = new HashSet<string> { id };
        public override bool Moving => true;

        public override void Press(PadButton button, int way)
        {
            if (_saved > 0 || button == PadButton.B) { P.Shut(); P._scene.Viewport.Resume(); return; }
            if (button != PadButton.A && way != 0) return;
            _far = Math.Max(0, _far - 0.15f);
            _tug = Clock;
            try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); } catch (FeatureNotSupportedException) { }
        }

        public override void Step(long now)
        {
            var passed = _last == 0 ? 0 : now - _last;
            _last = now;
            if (_saved > 0) return;
            // Rescued by someone else, or drifted off on its own.
            if (Life[id] is not { RescueShore: not null } a) { P.Shut(); return; }
            _far = Math.Min(1, _far + passed / 16_000f);
            if (_far > 0 || Pen.Go("far", 0, 260, 20) > 0.06f) return;
            _saved = now;
            var reply = Life.Command(a.Resident.Id, ParkCommand.Talk);
            if (reply.Accepted && P.AimedResident is not null) P.Deed(ParkDeed.Talked, id);
            P.Speak(id, reply.Line ?? "", reply.Emotion, () => { P.Shut(); P._scene.Viewport.Resume(); });
            P.SaveCare();
        }

        public override void Draw()
        {
            if (Life[id] is not { } a) return;
            var box = P.BoxU(a);
            if (_saved == 0)
            {
                // Planks laid from where it floats to the shore: one more behind it at each pull.
                var f = Math.Clamp(Pen.Go("far", _far, 260, 20, 1), 0, 1);
                const float reach = 96;
                for (var i = 0; i <= 7; i++)
                {
                    var q = i / 7f;
                    var y = box.MidY - 60 + q * reach;
                    Pen.Plate(box.MidX - 61, y + 2, 20, 5, ParkTone.AirShade, 0.5f);
                    Pen.Plate(box.MidX - 62, y, 20, 5, q > f - 0.02f ? T.Hi : ParkTone.Air);
                }
                var at = box.MidY - 60 + f * reach;
                Pen.Poly(ParkTone.Air, 1, new(box.MidX - 74, at - 3), new(box.MidX - 66, at + 2), new(box.MidX - 74, at + 7));
                var u = (Pen.Now - _tug) / 300f;
                var lift = u < 1 ? (1 - u) * 6 : 0;
                for (var i = 0; i < 2 && !P._thumbs; i++) Pen.Key("▲", box.MidX + 52, box.MidY - 12 - i * 12 - lift, ParkTone.Air);
                Pen.Headline(a.Resident.Name, "Drifting away", Come(0));
                P.Keys(true, Key("▲", "Pull", PadButton.Up), Key(KeyB, "Leave it", PadButton.B));
                Pen.Hit(0, 40, Pen.W, Pen.H - 70, () => P.PressNow(PadButton.Up));
            }
            else P.Keys(true, Key(KeyB, "Close", PadButton.B));
        }
    }

    // ── A wild one that comes along: which game is it from ─────────────────

    private static readonly string[] Numerals = ["I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX"];

    private sealed partial class OriginWindow : ParkWindow
    {
        private readonly ParkCatchTarget _caught;
        private readonly string? _open;
        private readonly bool _blocked;
        private string? _done;
        private bool _bagged;
        /// <summary>It is in the Bank: no longer standing there.</summary>
        public bool Gone => _bagged;

        public OriginWindow(PokeparkPage page, ParkCatchTarget caught) : base(page)
        {
            _caught = caught;
            _open = IPlatformApplication.Current?.Services.GetService<ISaveSessionService>()?.CurrentSession is { } save ? save.GameNames.FirstOrDefault() ?? "The open save" : null;
            _blocked = HardcoreMode.Blocks(SaveAction.CreateMon, out _);
        }

        // The save first when one is open, then the generations that have it.
        private int First => _open is null ? Oldest : 0;
        public override object? Cursor => Math.Max(Sel, First);
        private int Oldest => VersionSprites.FirstGeneration(_caught.Species);
        public override float Dim => 0.7f;
        public override IReadOnlySet<string> Lit => NoOne;

        public override void Press(PadButton button, int way)
        {
            if (_done is not null) { if (button is PadButton.A or PadButton.B) { P.Shut(); P._scene.Viewport.Resume(); } return; }
            if (_blocked) { if (button is PadButton.A or PadButton.B) Keepsake($"Hardcore mode makes no new Pokémon. The {_caught.Name} leaves you a keepsake."); return; }
            if (way is 1 or 3)
            {
                int[] all = [.. _open is null ? Array.Empty<int>() : [0], .. Enumerable.Range(Oldest, 10 - Oldest)];
                Sel = all[(Array.IndexOf(all, Math.Max(Sel, First)) + (way == 1 ? 1 : all.Length - 1)) % all.Length];
            }
            else if (button == PadButton.B) Keepsake($"The {_caught.Name} waves goodbye and leaves you a keepsake.");
            else if (button == PadButton.A) Bring(Math.Max(Sel, First));
        }

        private void Keepsake(string line)
        {
            P._treasures.Add(new ParkTreasure($"a feather from a wild {_caught.Name} that came along", 2));
            _done = line;
            P._modeAt = Clock;
        }

        private void Bring(int game)
        {
            _done = "";
            P._menuOpen = true;
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                string line;
                try { line = await P.SendCaughtAsync(_caught, game == 0 ? null : game); }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    AppLog.Error("pokepark", $"The wild {_caught.Name} could not go to the Bank", error);
                    // The choice of a game is there again.
                    lock (P._renderGate) _done = null;
                    P.Failed(error);
                    return;
                }
                finally { P._menuOpen = false; }
                lock (P._renderGate) { _bagged = line.Contains("in your Bank", StringComparison.Ordinal); _done = line; P._modeAt = Clock; }
            });
        }

        public override void Draw()
        {
            var face = P.Portrait(_caught.Species, 0, _caught.Shiny, "Joyous");
            if (_done is { } done)
            {
                if (done.Length > 0) Plate(P._modeAt, [face], _caught.Name, done);
                P.Keys(true, Key(KeyB, "Close", PadButton.B));
                return;
            }
            Pen.Headline(_caught.Name, "It wants to come with you", Come(0));
            if (_blocked) { P.Keys(true, Key(KeyA, "Say goodbye", PadButton.A)); return; }
            var sel = Math.Max(Sel, First);
            const float y = 226;
            var x = 26f;
            for (var i = _open is null ? 1 : 0; i < 10; i++)
            {
                var w = i == 0 ? 142f : 40;
                var on = On("era" + i, sel == i);
                var top = y + (1 - Come(i, 20)) * 160 - on * 6;
                Pen.Blade(x, top, w, 40, new ParkBlade(On: on));
                if (i > 0) Pen.Text(x + w / 2 + 6, top + 20, Numerals[i - 1], i < Oldest ? T.Low : Pen.On(on), align: SKTextAlign.Center);
                else
                {
                    Pen.Text(x + 20, top + 13, ParkPen.Cut(_open!, w - 24), Pen.On(on));
                    Pen.Text(x + 16, top + 28, "Your open save", on > 0.5f ? T.Low : T.Soft);
                }
                var index = i;
                if (i == 0 || i >= Oldest) Pen.Hit(x, top, w, 40, () => { if (Math.Max(Sel, First) == index) P.PressNow(PadButton.A); else Sel = index; });
                x += w + (i == 0 ? 12 : 4);
            }
            Pen.Air(_open is null ? 36 : 180, y - 12, "Generation", a: Come(2));
            Pen.Air(26, y + 60, sel == 0 ? $"A {_caught.Name} from {_open}, with your own trainer's name." : $"A {_caught.Name} from Generation {Numerals[sel - 1]}. Trainer PKForge, yours to edit.", a: Come(4));
            P.Keys(true, Key(KeyA, "To the Bank", PadButton.A), Key(KeyB, "Keepsake only", PadButton.B));
        }
    }

    // ── The daycare: the yard itself, four places side by side ─────────────

    private sealed partial class YardWindow : ParkWindow
    {
        private static readonly ParkPoint[] Places = [new(770, 884), new(814, 888), new(906, 876), new(944, 870)];
        private static readonly int[] Order = [0, 1, 4, 2, 3];
        private const int Egg = 4;
        private readonly Dictionary<string, (TimeSpan Time, ParkDaycareGrowth? Growth)> _grown = [];
        private int _at;
        private long _atSince, _readAt = -100_000;
        private bool _hand, _busy;
        private int _pick;

        /// <param name="page">The park.</param>
        /// <param name="place">Which of the places the cursor starts on; 2 is the egg's, −1 opens the hand to leave one.</param>
        public YardWindow(PokeparkPage page, int place) : base(page)
        {
            _atSince = Clock;
            _at = place == 2 ? Egg : 0;
            if (page._thumbs) Look(808, 872, 6); else Look(864, 880, 6);
            if (place >= 0) return;
            _at = Math.Min(P.Guests.Count, 3);
            _hand = Free.Count > 0 && P.Guests.Count < PokeparkDaycareService.Capacity;
        }

        private IReadOnlyList<ParkPokemon> Free => [.. P._scene.Residents.Where(r => !P._daycare.IsGuest(r.Id))];
        private (ParkPokemon First, ParkPokemon Second)? Laid =>
            P._daycare.Egg is { } e && P._scene.Residents.FirstOrDefault(r => r.Id == e.First) is { } a && P._scene.Residents.FirstOrDefault(r => r.Id == e.Second) is { } b ? (a, b) : null;
        private static string? Keeper(ParkLife life) => life.Actors.FirstOrDefault(a => ParkLife.IsKeeper(a.Resident.Id) && a.Resident.Species == 242)?.Resident.Id;
        private bool Writes => P._park.Settings.DaycareWritesBack;

        public override float Dim => 0.25f;
        public override bool Moving => _hand || Age < 900;
        public override object? Cursor => _hand ? _pick : _at;
        public override int Inside => _hand ? 1 : 0;
        public override IReadOnlySet<string> Lit => _at == Egg ? Keeper(Life) is { } id ? new HashSet<string> { id } : NoOne
            : P.Guests is var g && _at < g.Count ? new HashSet<string> { g[_at].Id } : NoOne;

        public override void Step(long now)
        {
            // What each has grown is read from its save: now and then, never at every frame.
            if (now - _readAt < 20_000) return;
            _readAt = now;
            foreach (var guest in P.Guests) _grown[guest.Id] = P._daycare.Progress(guest);
        }

        public override void Press(PadButton button, int way)
        {
            if (_busy) return;
            if (_hand)
            {
                var free = Free;
                if (button == PadButton.B || free.Count == 0) { _hand = false; return; }
                if (way is 1 or 3) _pick = (_pick + (way == 1 ? 1 : free.Count - 1)) % free.Count;
                else if (button == PadButton.A)
                {
                    var line = P._daycare.CheckIn(free[Math.Min(_pick, free.Count - 1)]);
                    (_hand, _pick, _readAt) = (false, 0, -100_000);
                    P.SetGuests();
                    P.Speak(Keeper(Life), line, "Happy");
                }
                return;
            }
            var guests = P.Guests;
            if (button == PadButton.B) { P.OpenPark(PageResidents, 3); return; }
            if (way is 1 or 3) { _at = Order[Math.Clamp(Array.IndexOf(Order, _at) + (way == 1 ? 1 : -1), 0, 4)]; _atSince = Clock; return; }
            if (button == PadButton.X) { P._park.SaveSettings(P._park.Settings with { DaycareWritesBack = !Writes }); return; }
            if (button == PadButton.Y) { P.PressKeeper(Keeper(Life) ?? "", 0); return; }
            if (button != PadButton.A) return;
            if (_at == Egg)
            {
                if (Laid is not { } egg) return;
                var line = P._daycare.TakeEgg(egg.First, egg.Second, P._treasures.Add);
                var taken = P._daycare.Egg is null;
                if (taken) Life.TakeEgg();
                P.Speak(Keeper(Life), line, taken ? "Joyous" : "Normal");
                return;
            }
            if (_at >= guests.Count)
            {
                if (Free.Count == 0) { P.Refuse("Everyone is already here."); return; }
                (_hand, _pick) = (true, 0);
                return;
            }
            var leaving = guests[_at];
            _busy = true;
            Later(() => P._daycare.PickUpAsync(leaving), line =>
            {
                _busy = false;
                P.SetGuests();
                if (P._daycare.Egg is null && Life.Egg is not null) Life.TakeEgg();
                _readAt = -100_000;
                P.Speak(Keeper(Life), line, "Happy");
            }, () => _busy = false);
        }

        public override void Draw()
        {
            Pen.Headline("Blissey's Daycare", Writes ? "Levels and eggs go to your saves" : "Everything stays in the park", Come(0));
            var guests = P.Guests;
            for (var k = 0; k < Places.Length; k++)
            {
                var at = P.U(Places[k].X, Places[k].Y);
                var (index, on) = (k, k == _at);
                if (k < guests.Count)
                {
                    // The guests go about the yard: the gauge is under each, wherever it stands.
                    var place = at;
                    if (Life[guests[k].Id] is { } there && Outside(there)) { var box = P.BoxU(there); at = new(box.MidX, box.Bottom - 6); }
                    // Still walking over from elsewhere in the park: its place waits for it.
                    var coming = at.X < 10 || at.X > Pen.W - 10 || at.Y < 30 || at.Y > Pen.H - 40;
                    if (coming) { at = place; P.Icon(guests[k], at.X, at.Y - 8); }
                    var grown = _grown.GetValueOrDefault(guests[k].Id).Growth;
                    const float w = 62;
                    Pen.Blade(at.X - w / 2 - 2, at.Y + 10, w, on ? 12 : 8, new ParkBlade(Fill: grown is { } g ? ToNext(g) : null));
                    if (on && coming) Pen.Air(at.X, at.Y + 34, "On its way", align: SKTextAlign.Center);
                    else if (on && grown is { } level) Pen.Air(at.X, at.Y + 34, $"Lv. {level.LevelAfter}", align: SKTextAlign.Center);
                }
                else
                {
                    P.GroundMark(new(Places[k].X, Places[k].Y - 4), true, on ? ParkTone.Air : T.Soft);
                    if (on && !_hand) Pen.Air(at.X, at.Y + 24, "Free place", align: SKTextAlign.Center);
                }
                Pen.Hit(at.X - 36, at.Y - 60, 72, 90, () => { if (_at == index || _hand) P.PressNow(PadButton.A); else (_at, _atSince) = (index, Clock); });
            }
            if (Keeper(Life) is { } id && Life[id] is { } blissey)
            {
                var box = P.BoxU(blissey);
                if (Laid is not null) Pen.Icon("art_egg", box.MidX, box.Top - 16 - (_at == Egg ? MathF.Abs(Pen.Wave(240)) * 3 : 0), ParkTone.Air);
                Pen.Hit(box.MidX - 30, box.Top - 40, 60, 100, () => { if (_at == Egg || _hand) P.PressNow(PadButton.A); else (_at, _atSince) = (Egg, Clock); });
            }
            if (P._words is not null) return;
            if (_hand) DrawHand();
            else if (_at == Egg)
                Plate(Math.Max(P._modeAt, _atSince), [P.Portrait(Keeper(Life), Laid is null ? "Normal" : "Joyous")], Laid is null ? "Blissey" : "An egg",
                    Laid is { } egg ? $"From {egg.First.Name} and {egg.Second.Name}. {(Writes ? "It goes to your Bank." : "It becomes a keepsake.")}" : "No egg yet.", w: 340);
            else if (_at < guests.Count)
            {
                var (time, growth) = _grown.GetValueOrDefault(guests[_at].Id);
                Plate(Math.Max(P._modeAt, _atSince), [P.Portrait(guests[_at].Id, "Normal")], guests[_at].Name,
                    $"Here {Stayed(time)}" + (growth is { } g ? g.LevelAfter > g.LevelBefore ? $" · Level {g.LevelBefore}, now {g.LevelAfter}" : $" · Level {g.LevelBefore}" : ""), w: 340);
            }
            if (_hand) P.Keys(true, K(Sideways, "Pokémon"), Key(KeyA, "Leave it here", PadButton.A), Key(KeyB, "Back", PadButton.B));
            else
            {
                List<ParkKey> keys = [];
                if (_at != Egg) keys.Add(Key(KeyA, _at < guests.Count ? "Pick up" : "Leave one", PadButton.A));
                else if (Laid is not null) keys.Add(Key(KeyA, "Take the egg", PadButton.A));
                keys.AddRange([Key(KeyX, Writes ? "Keep in the park" : "Send to saves", PadButton.X), Key(KeyY, "Ask", PadButton.Y), Key(KeyB, "Back", PadButton.B)]);
                P.Keys(true, [.. keys]);
            }
        }

        // How far the stay has brought it: a level gained is a whole gauge.
        private static float ToNext(ParkDaycareGrowth g) => g.LevelAfter > g.LevelBefore ? 1 : g.ExpGained > 0 ? 0.5f : 0.08f;

        private void DrawHand()
        {
            var free = Free;
            if (free.Count == 0) return;
            _pick = Math.Min(_pick, free.Count - 1);
            const float w = 420;
            var x0 = Pen.W - w * ParkPen.Out((Pen.Now - _atSince) / 200f);
            Pen.Poly(Paper, 1, new(x0 + 20, 282), new(Pen.W, 282), new(Pen.W, 330), new(x0 + 4, 330));
            Pen.Text(x0 + 32, 294, "Who stays with Blissey", PaperSoft);
            Pen.Text(Pen.W - 20, 294, ParkPen.Cut(P.Named(free[_pick]), 200), PaperInk, align: SKTextAlign.Right);
            var reach = Math.Min(4, (free.Count - 1) / 2);
            for (var j = -reach; j <= Math.Min(4, free.Count - 1 - reach); j++)
            {
                var index = (_pick + j + free.Count * 5) % free.Count;
                var x = x0 + 220 + j * 40;
                P.Icon(free[index], x, 312 - (j == 0 ? 6 + MathF.Abs(Pen.Wave(260)) * 2 : 0), j == 0 ? 1 : 0.55f);
                Pen.Hit(x - 20, 296, 40, 34, () => { if (_pick == index) P.PressNow(PadButton.A); else _pick = index; });
            }
        }

        public override bool OwnLower => true;

        public override bool DrawLower(ParkPen pen)
        {
            var guests = P.Guests;
            LowerGround(pen);
            for (var i = 0; i < PokeparkDaycareService.Capacity; i++)
            {
                var (y, on) = (14 + i * 66f, i == _at);
                var grown = i < guests.Count ? _grown.GetValueOrDefault(guests[i].Id) : default;
                pen.Blade(-20, y, pen.W + 6, 58, new ParkBlade(On: on ? 1 : 0, Fill: grown.Growth is { } g ? ToNext(g) : null));
                var ink = pen.On(on ? 1 : 0);
                SKColor? shade = on ? null : pen.T.Halo;
                if (i >= guests.Count) { pen.Text(80, y + 29, "Free place", on ? pen.T.Low : pen.T.Soft); continue; }
                P.LowerIcon(pen, guests[i], 44, y + 27, 2);
                pen.Text(90, y + 18, ParkPen.Cut(guests[i].Name, 180, 2), ink, 2, shade: shade);
                pen.Text(88, y + 41, $"Here {Stayed(grown.Time)}", ink, shade: shade, outline: true);
                if (grown.Growth is not { } level) continue;
                pen.Text(pen.W - 40, y + 20, $"Lv. {level.LevelAfter}", ink, 2, SKTextAlign.Right, shade);
                if (level.LevelAfter > level.LevelBefore) pen.Text(pen.W - 46, y + 41, $"+{level.LevelAfter - level.LevelBefore}", ink, align: SKTextAlign.Right, shade: shade, outline: true);
            }
            pen.Text(20, 298, Laid is { } egg ? $"{egg.First.Name} and {egg.Second.Name} left an egg" : "No egg yet", pen.T.Text);
            pen.Text(20, 342, Writes ? "Levels and eggs go to your saves and Bank" : "Everything stays in the park", pen.T.Soft);
            return true;
        }
    }

    // ── Emptying the park: they all look up first ──────────────────────────

    private sealed partial class EmptyWindow : ParkWindow
    {
        private long _bye;
        private readonly HashSet<string> _all;
        private readonly int _count;

        public EmptyWindow(PokeparkPage page) : base(page)
        {
            _all = [.. page._scene.Residents.Select(r => r.Id)];
            _count = _all.Count;
            Look(505, 862, 4);
        }

        public override IReadOnlySet<string> Lit => _bye > 0 ? NoOne : _all;

        public override void Press(PadButton button, int way)
        {
            if (_bye > 0) return;
            if (button == PadButton.B) P.OpenPark(PageResidents, 4);
            if (button == PadButton.A && Clock - P._modeAt > 400) _bye = Clock;
        }

        public override void Step(long now)
        {
            if (_bye == 0 || now - _bye < 1200) return;
            P._park.RemoveAllVisitors();
            P.Reload();
            P.OpenPark(PageResidents, 0);
        }

        public override void Draw()
        {
            foreach (var a in Life.Actors)
            {
                if (!_all.Contains(a.Resident.Id) || !Outside(a) || !P.OnScreen(a)) continue;
                var box = P.BoxU(a);
                if (_bye == 0) { Pen.Rect(box.MidX - 10, box.Top - 18, 20, 18, T.Deep); Pen.Rect(box.MidX - 9, box.Top - 18, 18, 17, Paper); }
                Pen.Glyph(_bye > 0 ? ParkGlyph.Heart : ParkGlyph.Huh, box.MidX, box.Top - 10 - (_bye > 0 ? Math.Min(20, (Pen.Now - _bye) / 40f) : 0));
            }
            if (_bye > 0) return;
            Plate(P._modeAt, [], _count == 1 ? "Send it home" : $"Send all {_count} home", "They go back to their boxes. Nothing happens to the originals.", y: 268);
            P.Keys(true, Key(KeyA, "Empty the park", PadButton.A), Key(KeyB, "Let them stay", PadButton.B));
        }
    }

    // ── Evolution: the park goes dark, everyone turns round ────────────────

    private sealed partial class EvolveWindow : ParkWindow
    {
        private const long Shapes = 1500, Shown = 4700, Over = 5200;
        private readonly ParkHighlight _what;
        private readonly string _id, _from, _into;
        private readonly (int Species, int Form) _before;
        private readonly bool _wild;

        public EvolveWindow(PokeparkPage page, ParkHighlight what) : base(page)
        {
            _what = what;
            _id = what.ActorId;
            var look = page.LookOf(_id);
            _before = look is null ? (0, 0) : (look.Species, look.Form);
            _from = look?.Name ?? "";
            _into = what.EvolvesIntoName ?? "";
            _wild = ParkLife.IsVisitor(_id);
            page._scene.Guise = Guise;
            page.Aim(_id, true);
            page.ZoomTo(page.ScaleFor(9));
            page._walking.Warm(what.EvolvesInto, 0, look?.Shiny == true, static () => { });
        }

        public override float Dim => Age < Over ? 1.2f : 0.4f;
        public override bool Moving => true;
        public override IReadOnlySet<string> Lit => new HashSet<string> { _id };

        // Two shapes in turn, faster and faster, then the one it settles on.
        private (int, int, float)? Guise(ParkActor a)
        {
            if (a.Resident.Id != _id || _before.Species == 0) return null;
            var t = Age;
            var white = t < 900 ? 0 : t < Shapes ? (t - 900) / 600f : t < Shown ? 1 : Math.Max(0, 1 - (t - Shown) / 500f);
            var other = false;
            if (t is >= Shapes and < Shown)
            {
                // The time spent on each shape shrinks from half a second to a tenth.
                var q = (t - Shapes) / (float)(Shown - Shapes);
                other = (int)(q * 5 + q * q * 13) % 2 == 1;
            }
            else if (t >= Shown) other = !_what.StopsEvolving;
            return other ? (_what.EvolvesInto, 0, white) : (_before.Species, _before.Form, white);
        }

        public override void Press(PadButton button, int way)
        {
            if (button == PadButton.X && Age >= Over) { P._scene.Guise = null; P.Go(ParkMode.Photo); return; }
            if (button is not (PadButton.A or PadButton.B)) return;
            if (Age < Shown) P._modeAt = Clock - Shown;
            else Close();
        }

        private void Close()
        {
            P._scene.Guise = null;
            P.Shut();
            P._scene.Viewport.Resume();
        }

        public override void Step(long now)
        {
            if (Age > 9000 || Life[_id] is null) Close();
        }

        public override void Draw()
        {
            if (Age < Shown)
            {
                var say = _wild ? $"What? The wild {_from} is evolving!" : $"What? {_from} is evolving!";
                Pen.Air(Pen.MidX - ParkPen.Wide(say, 2) / 2, Pen.H - 60, say[..Math.Clamp((int)(Age / 26), 0, say.Length)], 2);
                P.Keys(true, Key(KeyB, "Skip", PadButton.B));
                return;
            }
            var q = ParkPen.Out((Age - Shown) / 260f);
            var x = -20 - (1 - q) * (Pen.W + 60);
            Pen.Plate(x, 274, Pen.W + 80, 46, T.Deep, 0.5f);
            Pen.Plate(x, 270, Pen.W + 80, 46, Paper);
            Pen.Plate(x, 311, Pen.W + 80, 3, T.Mid);
            Pen.Text(Pen.MidX - (1 - q) * Pen.W, 291, _what.StopsEvolving ? $"Huh? {_from} stopped evolving!" : $"{_from} evolved into {_into}!", PaperInk, 2, SKTextAlign.Center);
            if (Age >= Over) P.Keys(true, Key(KeyX, "Photo", PadButton.X), Key(KeyB, "Close", PadButton.B));
            else P.Keys(true, Key(KeyB, "Close", PadButton.B));
        }
    }
}
