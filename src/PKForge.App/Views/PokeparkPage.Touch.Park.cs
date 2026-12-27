using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>The park itself under the thumbs: at rest, with one Pokémon, a berry in the hand, a photo, the whole map.</summary>
public sealed partial class PokeparkPage
{
    // ── At rest ────────────────────────────────────────────────────────────

    private void ThumbExplore()
    {
        var told = _notes.Count > 0 && _notes[0].Seen > 0 ? _notes[0].What.Cast : null;
        var hand = _padHand && told is null && HandShown && Aimed is { } a && Outside(a) ? a : null;
        DrawDoings(told ?? (hand is null ? [] : [hand.Resident.Id]));
        if (hand is not null) Tag(hand, true, Math.Clamp((HandStays - (Clock - _handAt)) / 300f, 0, 1));
        if (_called is { } call && _pen.Now - call.At < 1100) GroundMark(call.At0, true);
        Thumb map = new("Map", OpenMap, "art_origin"), park = new("Park", () => OpenPark(PageResidents), "art_tree");
        if (_scene.Residents.Count > 0)
        {
            Corner(0.8f, new("Berries", TakeBerry, Glyph: ParkGlyph.Food), new("Photo", () => Go(ParkMode.Photo), "px_show"), map, park);
            return;
        }
        Corner(0.8f, map, park);
        if (_words is not null) return;
        const float w = 236, h = 56;
        var (x, y) = (MathF.Round(_pen.MidX - w / 2), MathF.Round(_pen.MidY - h / 2));
        _pen.Card(x, y, w, h, _pen.T.Lit, 1, Slant);
        _pen.Text(_pen.MidX + 5, _pen.MidY - 1, "Invite a Pokémon", _pen.T.Ink, 2, SKTextAlign.Center);
        _pen.Hit(x, y, w, h, () => Go(ParkMode.Window, new InviteWindow(this)));
    }

    /// <summary>It waits on the edge of the screen it happened past; a tap goes there.</summary>
    private void ThumbMarker(ParkNote n, SKImage? face, char side, float at, float come)
    {
        const float h = 46;
        var t = _pen.T;
        var text = ParkPen.Cut(n.Title, 300);
        var under = ParkPen.Cut(n.Under, 330);
        var wide = Math.Max(ParkPen.Wide(text), ParkPen.Wide(under));
        var ends = side is 'l' or 'r';
        var w = wide + (ends ? 92 : 84);
        var y = side switch { 'u' => 50f, 'd' => _pen.H - 112, _ => Math.Clamp(at - h / 2, 50, _pen.H - 98) };
        var x = side switch { 'l' => -10, 'r' => _pen.W - w + 6, _ => Math.Clamp(at - w / 2, 60, Math.Max(60, _pen.W - 260 - w)) };
        x += side == 'r' ? (1 - come) * w : side == 'l' ? (come - 1) * w : 0;
        _pen.A = ends ? 1 : Math.Clamp(come, 0, 1);
        x = MathF.Round(x);
        y = MathF.Round(y);
        _pen.Blade(x, y, w, h, new ParkBlade(Slope: ParkPen.Half));
        var (px, tx) = side == 'r' ? (x + w - 66, x + 16) : (x + (ends ? 32 : 14), x + (ends ? 82 : 64));
        var white = t.Text;
        switch (side)
        {
            case 'l': _pen.Poly(white, 1, new(x + 24, y + 14), new(x + 24, y + 32), new(x + 13, y + 23)); break;
            case 'r': _pen.Poly(white, 1, new(x + w - 20, y + 14), new(x + w - 20, y + 32), new(x + w - 9, y + 23)); break;
            case 'u': _pen.Poly(white, 1, new(x + w / 2 - 9, y - 1), new(x + w / 2 + 9, y - 1), new(x + w / 2, y - 11)); break;
            default: _pen.Poly(white, 1, new(x + w / 2 - 9, y + h + 1), new(x + w / 2 + 9, y + h + 1), new(x + w / 2, y + h + 11)); break;
        }
        if (face is not null) _pen.Picture(face, SKRect.Create(face.Width, face.Height), px + 20, y + 23);
        _pen.Text(tx, y + 15, text, white);
        _pen.Text(tx - 2, y + 31, under, t.Soft);
        _pen.A = 1;
        _pen.Hit(x, y - 2, w, h + 4, () => { _lastInput = Clock; GoSee(); });
    }

    // ── With one of them ───────────────────────────────────────────────────

    /// <summary>The room round the one spoken with, moved in from the edges so that no blade leaves the screen.</summary>
    private RoseBox ThumbBox(ParkActor a)
    {
        var b = BoxU(a);
        var (wide, high) = (Math.Clamp(b.Width / 2 + 17, 42, 62), Math.Clamp(b.Height / 2 + 7, 34, 52));
        return new(Math.Clamp(b.MidX, 172 + wide, _pen.W - 160 - wide), Math.Clamp(b.MidY, 70 + high, Math.Max(71 + high, _pen.H - 84 - high)), wide, high);
    }

    private void ThumbRoseMode()
    {
        if (Aimed is not { } a || _aim is not { } id) return;
        var r = ThumbBox(a);
        var (wild, keeper) = (Wild(id) || WildLesson, ParkLife.IsKeeper(id));
        if (_mode == ParkMode.Games) { ThumbGames(a, r); return; }
        var target = wild ? _scene.Life.CatchTarget(id) : null;
        RoseItem?[] items = wild ? [new("Say hello", Icon: "art_cry"), new("Roll a ball", Icon: "px_ball"), new("Wait", Icon: "px_generation"), new("Offer a berry", ParkGlyph.Food)]
            : keeper ? [new("How it works", Icon: "art_info"), new("Pick up", Icon: "px_download", Fill: Guests.Count / (float)PokeparkDaycareCapacity, Cuts: PokeparkDaycareCapacity, Off: Guests.Count == 0),
                new("The egg", Icon: "art_egg", Off: _daycare.Egg is null), new("Leave one", Icon: "art_daycare", Off: Guests.Count >= PokeparkDaycareCapacity)]
            : [.. Enumerable.Range(0, 4).Select(i => new RoseItem(Gestures[i], ParkGlyph.Of(Needs[i]), Fill: a.Care.Get(Needs[i]) / 100, Pattern: Needs[i]))];
        var words = _words is { } said && said.Id == id;
        ThumbRose(r, items, !wild && !keeper && a.Care.Get(Needs[Lowest(a)]) < 60 && _pressed < 0 ? Lowest(a) : -1, words);
        if (words) return;
        var k = Math.Min(1, Age / 160f);
        var name = ParkPen.Cut(a.Resident.Name, 190, 2);
        var top = r.Y - r.High - 33;
        var (x, align) = (r.X - r.Wide, SKTextAlign.Right);
        _pen.Air(x, top, name, 2, align, k);
        _pen.Air(x - 5, top + 20, target is not null ? $"Wild · Lv. {target.Level}" : keeper ? "Daycare" : a.Mood, 1, align, k, ParkTone.AirSoft);
        if (a.Resident.Shiny) _pen.Glyph(ParkGlyph.Spark, x - ParkPen.Wide(name, 2) - 10, top, 1, k);
        var (hx, hy) = (r.X + r.Wide + 14, r.Y + r.High + 23);
        if (!wild && !keeper) _pen.Hearts(hx, hy, a.Care.Hearts());
        if (wild && target is not null)
        {
            for (var i = 0; i < ParkCatch.Tries; i++) _pen.Glyph(ParkGlyph.Paw, hx + 8 + i * 20, hy, 2, i < target.TriesLeft ? 1 : 0.35f);
            _pen.Air(_pen.MidX, _pen.H - 26, target.Hint, align: SKTextAlign.Center);
        }
        if (!wild && !keeper) Corner(0.92f, new("Pat", () => PressNow(PadButton.A), "art_park"), new("About", OpenAbout, "art_info"));
    }

    private const int PokeparkDaycareCapacity = Services.PokeparkDaycareService.Capacity;

    /// <summary>The four blades, each wide enough for a thumb.</summary>
    private void ThumbRose(RoseBox r, IReadOnlyList<RoseItem?> items, int call, bool shut)
    {
        const float h = 46, lean = ParkPen.Lean;
        for (var i = 0; i < 4; i++)
        {
            if (items[i] is not { } q) continue;
            var (side, left) = (i, i > 1);
            var k = _pen.Go("rose" + i, Age > i * 22 && !shut ? 1 : 0, 520, 30);
            if (k < 0.03f) continue;
            var lit = Math.Clamp(_pen.Go("roseon" + i, _pressed == i && _pen.Now - _pressedAt < 170 ? 1 : 0, 900, 50), 0, 1);
            var push = _pen.Go("roseo" + i, call == i ? 7 + _pen.Wave(240) * 1.5f : 0, 200, 18) + lit * 6;
            var full = Math.Max(150, ParkPen.Wide(q.Text, 2) + 66);
            var (x, y) = i switch
            {
                0 => (r.X - r.Wide + 4, r.Y - r.High - h),
                1 => (r.X + r.Wide + 2, r.Y - r.High + 4),
                2 => (r.X + r.Wide - 4 - full - h * lean, r.Y + r.High),
                _ => (r.X - r.Wide - 2 - full - h * lean, r.Y + r.High - h - 4),
            };
            var w = full * Math.Min(k, 1.06f);
            if (left) x += full - w;
            x += (left ? -1 : 1) * push;
            if (q.Off && _pressed == i && _pen.Now - _pressedAt < 260) x += MathF.Sin(_pen.Now / 16f) * 4;
            // Never past the edges of the screen: a blade there is shorter, not cut.
            if (x < 4) { w += x - 4; x = 4; }
            if (x + w + h * lean > _pen.W - 4) w = _pen.W - 4 - x - h * lean;
            _pen.Blade(x, y, w, h, new ParkBlade(On: lit, Fill: q.Fill, Left: left, Pattern: q.Pattern, Cuts: q.Cuts));
            if (k < 0.55f) continue;
            var (ink, m, see) = (_pen.On(lit), y + h / 2, q.Off ? 0.5f : 1);
            SKColor? shade = lit > 0.5f ? null : _pen.T.Halo;
            var ix = left ? x + w - (q.Glyph is null ? 16 : 14) : x + (q.Glyph is null ? 25 : 24);
            if (q.Glyph is { } g) _pen.Glyph(g, ix, m - (call == i ? MathF.Abs(_pen.Wave(240)) * 2 : 0), 3, see);
            else if (q.Icon is { } icon) _pen.Icon(icon, ix, m, ink, 1, see);
            if (w > 100) _pen.Text(left ? x + w - 32 : x + 42, m - 1, q.Text, ink, 2, left ? SKTextAlign.Right : SKTextAlign.Left, shade, a: see);
            _pen.Hit(x, y - 1, w + h * lean, h + 2, () => PressNow(side switch { 0 => PadButton.Up, 1 => PadButton.Right, 2 => PadButton.Down, _ => PadButton.Left }));
        }
    }

    /// <summary>The six games beside the one who plays, one tap each.</summary>
    private void ThumbGames(ParkActor a, RoseBox r)
    {
        const float h = 44, gap = 3;
        var top = Math.Max(_lesson is null ? 0 : 66, MathF.Round(_pen.MidY - 3 * (h + gap)));
        for (var i = 0; i < Games.Length; i++)
        {
            var (index, y) = (i, top + i * (h + gap));
            var off = Games[i].Id == "spar" && !Fighter(a);
            var come = ParkPen.Out((Age - i * 18) / 150f);
            var x = MathF.Round(r.X + r.Wide + 24 + (_pen.MidY - y - h) * Slant + (1 - come) * 60 + (off && _pressed == 9 && _pen.Now - _pressedAt < 260 ? MathF.Sin(_pen.Now / 16f) * 4 : 0));
            if (come <= 0) continue;
            _pen.A = come;
            _pen.Blade(x, y, _pen.W, h, new ParkBlade(Slope: Slant));
            _pen.Glyph(Games[i].Glyph, x + 28, y + h / 2, 3, off ? 0.5f : 1);
            _pen.Text(x + 50, y + h / 2, Games[i].Name, _pen.T.Text, a: off ? 0.5f : 1);
            _pen.A = 1;
            if (_sel == i) Rim(x, y, _pen.W - x + 10, h);
            _pen.Hit(x, y - 1, _pen.W, h + 2, () => { _sel = index; PressNow(PadButton.A); });
        }
        var (gx, gy) = (r.X - r.Wide - 118, r.Y - 9);
        _pen.Blade(gx, gy, 104, 18, new ParkBlade(Fill: a.Care.Fun / 100, Left: true, Pattern: ParkNeed.Fun));
        _pen.Glyph(ParkGlyph.Fun, gx + 92, r.Y);
    }

    // ── A berry in the hand ────────────────────────────────────────────────

    /// <summary>Who the hand is on: the one a snack was asked for, the one under the berry, or the last fed.</summary>
    private string? _carryTo;

    private void HandOver(ParkPokemon mon, int flavor, SKPoint from)
    {
        if (_flyers.Count > 0) return;
        if (_scene.Life[mon.Id] is not { } a || !Outside(a)) return;
        (_carryTo, _berry) = (mon.Id, flavor);
        Aim(mon.Id, false);
        Give(mon, flavor, from);
    }

    private void ThumbCarry()
    {
        var come = ParkPen.Out((Age - 60) / 160f);
        SKPoint? held = _heldBerry is not null && _finger is { } f && _touches.TryGetValue(f, out var px) ? px : null;
        if (held is { } over && _dragging && ActorAt(new SKPoint(over.X, over.Y - 10 * _pen.Cloth.Unit), 28) is var under) _carryTo = under is not null && !ParkLife.IsVisitor(under) ? under : null;
        foreach (var a in _scene.Life.Actors)
        {
            var id = a.Resident.Id;
            if (ParkLife.IsVisitor(id) || !Outside(a) || !OnScreen(a) || _words?.Id == id) continue;
            var me = id == _carryTo;
            if (!me && a.Care.Hunger >= 60) continue;
            var box = BoxU(a);
            _pen.A = Math.Clamp(come, 0, 1);
            var liking = LookedAt(a);
            if (me) _pen.Blade(box.MidX - 37, box.Top - 20, 70, 12, new ParkBlade(Fill: a.Care.Hunger / 100, Gain: liking > 0 ? 0.23f : liking < 0 ? 0.06f : 0.14f));
            else _pen.Blade(box.MidX - 17, box.Top - 13, 32, 7, new ParkBlade(Fill: a.Care.Hunger / 100));
            _pen.A = 1;
        }
        if (_carryTo is { } to && _scene.Life[to] is { } aimed && Outside(aimed) && _words is null)
        {
            var (box, liking) = (BoxU(aimed), LookedAt(aimed));
            var say = aimed.Care.Hunger > 92 ? "It isn't hungry" : liking == 1 ? "Its favorite" : liking == -1 ? "It hates this" : liking == 0 ? "It eats it" : "Will it like it?";
            var y = Math.Min(box.Bottom + 13, _pen.H - 84);
            _pen.Air(box.MidX, y, aimed.Resident.Name, align: SKTextAlign.Center);
            _pen.Air(box.MidX, y + 14, say, align: SKTextAlign.Center, c: ParkTone.AirSoft);
        }
        // The hand of berries, under the right thumb.
        const float wide = 382, high = 64;
        var (x, top) = (MathF.Round(_pen.W - wide * ParkPen.Out(Age / 180f)), _pen.H - high);
        _pen.Hit(x, top, wide, high, static () => { });
        _pen.Plate(x + 1, top - 2, 500, high + 2, _pen.T.Deep, 0.35f);
        _pen.Plate(x, top, 500, high, Paper);
        for (var i = 0; i < 5; i++)
        {
            var (cx, cy) = (x + 46 + i * 48, top + 27);
            _berryAts[i] = SKRect.Create(cx - 24, top, 48, high);
            _pen.Glyph(ParkGlyph.Berries[i], cx, cy, 4, 1, _heldBerry == i ? new SKColor(222, 230, 246) : null);
            if (_berry == i && _heldBerry is null) _pen.Plate(cx - 14, top + 46, 28, 3, _pen.T.Mid);
        }
        _pen.Plate(x + 256 + 10 * ParkPen.Lean, top + 8, 1, high - 18, _pen.T.Hi);
        _pen.Text(x + 291, top + 20, ParkTaste.Berries[_berry] + " Berry", PaperInk);
        _pen.Text(x + 285, top + 38, NatureFacts.FlavorNames[_berry], PaperSoft);
        var px0 = _pen.W - 140;
        _pen.Blade(px0, top - 50, 200, 47);
        _pen.Glyph(ParkGlyph.Food, px0 + 36, top - 28);
        _pen.Text(px0 + 54, top - 26, "Picnic", _pen.T.Text);
        _pen.Hit(px0 + 2, top - 50, 200, 47, Picnic);
        if (held is { } at && _heldBerry is { } mine) { var u = InUnits(at); _pen.Glyph(ParkGlyph.Berries[mine], u.X, u.Y - 21, 5); }
    }

    // ── Everything about one ───────────────────────────────────────────────

    private readonly ParkRoll _factsRoll = new();

    private void NextAbout(int way)
    {
        StepAim(way, true);
        (_stripsAt, _sel, _factsRoll.At) = (Clock, 0, 0);
    }

    private void SendItHome(ParkPokemon mon) =>
        Go(ParkMode.Window, new AskWindow(this, $"Send {mon.Name} home?", "The original never left its box.", "Send it home", "Let it stay", () => SendHome(mon)));

    private void ThumbAbout()
    {
        if (AimedResident is not { } mon || Aimed is not { } a) return;
        var t = _pen.T;
        var w = _pen.W;
        float Edge(float y) => w - 470 + (_pen.MidY - y) * Slant;
        _pen.Hit(Edge(_pen.H), 0, w, _pen.H, static () => { });
        // Who it is, and the way home in red, far from the thumbs.
        var x = MathF.Round(Edge(56));
        _pen.Blade(x, 8, w - 138 - x, 48, new ParkBlade(Slope: Slant));
        var name = ParkPen.Cut(mon.Name, w - 240 - x, 2);
        _pen.Text(x + 26, 25, name, t.Text, 2);
        if (mon.Shiny) _pen.Glyph(ParkGlyph.Spark, x + 37 + ParkPen.Wide(name, 2), 25, 1);
        _pen.Text(x + 22, 44, ParkPen.Cut(Personality(mon).Trait, w - 170 - x), t.Soft);
        _pen.Hearts(w - 232, mon.Shiny || ParkPen.Wide(name, 2) < 180 ? 32 : 26, a.Care.Hearts());
        _pen.Blade(w - 134, 8, 200, 48, new ParkBlade(Slope: Slant, Tone: Wine));
        _pen.Icon("art_quit", w - 104, 32, WineInk);
        _pen.Text(w - 86, 32, "Send it home", ParkTone.Air);
        _pen.Hit(w - 130, 4, 200, 54, () => SendItHome(mon));
        x = Edge(102);
        for (var i = 0; i < 2; i++)
        {
            var (index, left) = (i, MathF.Round(x + 4 + i * 88));
            _pen.Blade(left, 60, 84, 42, new ParkBlade(On: _tab == i ? 1 : 0, Alpha: _tab == i ? 1 : 0.94f, Slope: Slant));
            _pen.Text(left + 46, 81, i == 0 ? "About" : "Friends", _pen.On(_tab == i ? 1 : 0), align: SKTextAlign.Center);
            _pen.Hit(left + 2, 58, 88, 45, () => { if (_tab != index) { _factsRoll.At = 0; PressNow(PadButton.R); } });
        }
        var foot = _pen.H - 56;
        var area = new SKRect(Edge(foot), 105, w, foot - 3);
        if (_tab == 0) ThumbFacts(mon, area, Edge); else ThumbFriends(mon, area, Edge);
        x = MathF.Round(Edge(foot + 44));
        _pen.Blade(x, foot, w - 140 - x, 44, new ParkBlade(Slope: Slant));
        _pen.Icon("art_boxes", x + 42, foot + 22, t.Soft);
        _pen.Text(x + 60, foot + 22, "Find in its box", t.Text);
        _pen.Hit(x + 4, foot, w - 140 - x, 44, () => { Shut(); MainThread.BeginInvokeOnMainThread(() => _ = FindInBoxAsync(mon)); });
        Chevrons(foot, 44, () => NextAbout(-1), () => NextAbout(1));
    }

    private void ThumbFacts(ParkPokemon mon, SKRect area, Func<float, float> edge)
    {
        var t = _pen.T;
        var facts = FactsOf(mon);
        var lines = facts.Select(f => ParkPen.Wrap(f.Text, _pen.W - edge(area.MidY) - 146)).ToArray();
        float High(int i) => 19 + 13 * (Math.Max(1, lines[i].Count) - 1);
        var all = Enumerable.Range(0, facts.Length).Sum(i => High(i) + 2);
        // On a tall sheet the lines stand further apart instead of leaving a hole.
        var air = facts.Length == 0 ? 0 : Math.Clamp(MathF.Floor((area.Height - all) / facts.Length), 0, 16);
        if (_padHand && _sel < facts.Length) { var from = Enumerable.Range(0, _sel).Sum(i => High(i) + 2 + air); _factsRoll.Show(from, from + High(_sel) + 2 + air, area.Height); }
        Rolling(area, _factsRoll, all + air * facts.Length, _ =>
        {
            var y = area.Top - _factsRoll.At;
            for (var i = 0; i < facts.Length; i++)
            {
                var h = High(i) + air;
                if (y + h > area.Top && y < area.Bottom)
                {
                    var x = MathF.Round(edge(y + h)) + h * Slant;
                    _pen.Blade(x - h * Slant, y, _pen.W + 40 - x, h, new ParkBlade(Alpha: 0.92f, Slope: Slant, Bare: true, Plain: true));
                    _pen.Text(x + 14, y + 10 + air / 2, ParkPen.Cut(facts[i].Title, 90), t.Soft);
                    for (var n = 0; n < lines[i].Count; n++) _pen.Text(x + 108 - n * 2, y + 10 + air / 2 + n * 13, lines[i][n], t.Text);
                }
                y += h + 2;
            }
        });
    }

    private void ThumbFriends(ParkPokemon mon, SKRect area, Func<float, float> edge)
    {
        const float h = 42;
        var t = _pen.T;
        var friends = FriendsOf(mon);
        if (friends.Length == 0)
        {
            var x = MathF.Round(edge(area.Top + h));
            _pen.Blade(x, area.Top, _pen.W, h, new ParkBlade(Slope: Slant));
            _pen.Text(x + 26, area.Top + h / 2, "No one else lives here yet.", t.Soft);
            return;
        }
        if (_padHand) _factsRoll.Show(_sel * (h + 3), (_sel + 1) * (h + 3), area.Height);
        Rolling(area, _factsRoll, friends.Length * (h + 3) - 3, hit =>
        {
            for (var i = 0; i < friends.Length; i++)
            {
                var (f, y) = (friends[i], area.Top + i * (h + 3) - _factsRoll.At);
                if (y + h < area.Top || y > area.Bottom) continue;
                var against = f.Bond.Rivalry > Math.Max(0, f.Bond.Friendship) || f.Bond.Kind is ParkPairKind.Rivals or ParkPairKind.Fears or ParkPairKind.Hunts;
                var much = Math.Clamp(Math.Max(against ? f.Bond.Rivalry : f.Bond.Friendship, f.Bond.Kind == ParkPairKind.None ? 0 : 60) / 100f, 0, 1);
                var x = MathF.Round(edge(y + h));
                _pen.Blade(x, y, _pen.W - 40 - x, h, new ParkBlade(Slope: Slant));
                Icon(f.Mon, x + 32, y + 19);
                _pen.Text(x + 56, y + 15, ParkPen.Cut(f.Mon.Name, 170), t.Text);
                _pen.Text(_pen.W - 56, y + 15, Sentence(ParkCardPaint.BondWord(f.Bond)), t.Soft, align: SKTextAlign.Right);
                Gauge(x + 54, y + 29, _pen.W - 116 - x, much, h: 6);
                if (_sel == i) Rim(x, y, _pen.W - 40 - x, h);
                hit(x, y, _pen.W, h, () => { Aim(f.Mon.Id, true); (_stripsAt, _sel, _factsRoll.At) = (Clock, 0, 0); });
            }
        });
        Grip(_pen.W - 48, area.Top, area.Height, area.Height / (friends.Length * (h + 3)), _factsRoll);
    }

    // ── The photo ──────────────────────────────────────────────────────────

    private void ThumbPhoto()
    {
        var t = _pen.T;
        var (w, h) = (_pen.W, _pen.H);
        var frame = new SKRect(66, 14, w - 138, h - 14);
        var s = _pen.Now - _shotAt;
        _pen.Rect(0, 0, w, frame.Top, new SKColor(7, 11, 32), 0.59f);
        _pen.Rect(0, frame.Bottom, w, h, new SKColor(7, 11, 32), 0.59f);
        _pen.Rect(0, frame.Top, frame.Left, frame.Height, new SKColor(7, 11, 32), 0.59f);
        _pen.Rect(frame.Right, frame.Top, w, frame.Height, new SKColor(7, 11, 32), 0.59f);
        _pen.Corners(frame, 26, ParkTone.Air, 1, 3);
        var shut = s < 0 ? 0 : s < 90 ? s / 90f : s < 190 ? 1 - (s - 90) / 100f : 0;
        if (shut > 0)
        {
            var half = _pen.MidY * 0.9f * shut;
            _pen.Poly(t.Deep, 1, new(0, -60), new(w, -60), new(w, half), new(0, half * 1.24f));
            _pen.Poly(t.Deep, 1, new(0, h - half), new(w, h - half * 1.24f), new(w, h + 60), new(0, h + 60));
        }
        if (_print is { } print && s is > 190 and < 2600)
        {
            var q = ParkPen.Ease((s - 190) / 380f);
            var g = Math.Clamp((2600 - s) / 200f, 0, 1);
            var wide = ParkPen.Mix(frame.Width, 116, q);
            var high = wide * print.Height / print.Width;
            var (x, y) = (ParkPen.Mix(frame.Left, frame.Right - 130, q), ParkPen.Mix(frame.Top, frame.Top + 14, q));
            _pen.A = g;
            _pen.Rect(x - 4, y - 4, wide + 8, high + 8, Paper);
            _pen.A = 1;
            _pen.Cloth.Detailed(print, x + wide / 2, y + high / 2, wide, g, true);
        }
        else if (BestShot() is { } shot) DrawJudged(shot);
        else _pen.Air(frame.Left + 12, frame.Bottom - 16, _scene.Region.Name);
        for (var i = 0; i < 2; i++)
        {
            var (up, y) = (i == 0, h - 304 + i * 49f);
            _pen.Blade(w - 112, y, 200, 46, new ParkBlade(Slope: ParkPen.Half));
            _pen.Rect(w - 58, y + 21, 16, 4, t.Text);
            if (up) _pen.Rect(w - 52, y + 15, 4, 16, t.Text);
            _pen.Hit(w - 110, y - 1, 120, 48, () => PressNow(up ? PadButton.Up : PadButton.Down));
        }
        // The shutter, under the thumb.
        var (sx, sy) = (w - 128, h - 172);
        _pen.Blade(sx, sy, 200, 108, new ParkBlade(Slope: ParkPen.Half));
        _pen.Plate(sx + 8, sy + 7, 100, 94, t.Lit, 1, ParkPen.Half);
        var mid = sx + 66;
        _pen.Icon("px_show", mid, sy + 46, t.Ink, 2);
        _pen.Text(mid - 2, sy + 76, "Take it", t.Ink, align: SKTextAlign.Center);
        _pen.Hit(sx, sy, 140, 108, () => PressNow(PadButton.A));
    }

    // ── The whole park, from higher up ─────────────────────────────────────

    // From the top of the map to its bottom, as the column lists them.
    private static readonly ParkRegion[] MapPlaces = [.. new[] { "crater", "shrine", "summit", "volcano", "frost", "meadow", "amber", "daycare", "home", "pool", "coast", "lighthouse", "sea" }
        .Select(id => ParkMap.Park.Regions.FirstOrDefault(r => r.Id == id)).OfType<ParkRegion>()];
    private const float MapLeft = 128, MapRow = 48;
    private readonly ParkRoll _mapRoll = new();
    private float _mapX, _mapPadAt;
    private ParkCamera _mapCamera = new(1, 0, 0);

    private void OpenMap()
    {
        var (x, y) = (_scene.Viewport.CenterX, _scene.Viewport.CenterY);
        Go(ParkMode.Map);
        var (unit, width, height) = (_pen.Cloth.Unit, _pen.W * _pen.Cloth.Unit, _pen.H * _pen.Cloth.Unit);
        FitMap(width, height, unit);
        _mapX = x - (width - MapLeft * unit) / _mapCamera.Scale / 2;
        _mapRoll.At = (y * _mapCamera.Scale - height / 2) / unit;
        FitMap(width, height, unit);
    }

    // Whole pixels of the screen for one of the map's, and at least the width beside the column.
    private void FitMap(float width, float height, float unit)
    {
        var map = ParkMap.Park;
        var room = width - MapLeft * unit;
        var scale = MathF.Max(1, MathF.Ceiling(room / map.Width - 0.05f));
        _mapRoll.Fit((map.Height * scale - height) / unit);
        _mapX = Math.Clamp(_mapX, 0, Math.Max(0, map.Width - room / scale));
        _mapCamera = new ParkCamera(scale, MathF.Round(_mapX) - MapLeft * unit / scale, MathF.Round(_mapRoll.At * unit / scale));
    }

    private void SlideMap(float dx, float dy)
    {
        _mapX -= dx / _mapCamera.Scale;
        _mapRoll.At = Math.Clamp(_mapRoll.At - dy / _pen.Cloth.Unit, 0, _mapRoll.Max);
        // The rest is kept in bounds as it is drawn.
        _mapX = Math.Max(0, _mapX);
    }

    private void PaintMap(SKCanvas canvas, int width, int height, int edge, long now)
    {
        var unit = MathF.Min(width / ThumbSheet, height / 360f);
        FitMap(width, height, unit);
        canvas.Clear(_pen.T.Deep);
        canvas.Save();
        canvas.ClipRect(new SKRect(MathF.Round(MapLeft * unit), 0, width + edge, height));
        _scene.DrawMap(canvas, width + edge, height, _mapCamera, now);
        canvas.Restore();
    }

    private void GoTo(float x, float y, string? name)
    {
        Shut();
        _scene.Viewport.FlyTo(x, y);
        ShowPlace(name ?? ParkMap.Park.RegionAt(x, y).Name);
    }

    private void TapMap(SKPoint at)
    {
        if (at.X < MapLeft * _pen.Cloth.Unit) return;
        var p = _mapCamera.ToMap(at.X, at.Y);
        var who = _scene.Life.Actors.Where(Outside).Select(a => (a.Resident.Id, Far: MathF.Pow(a.X - p.X, 2) + MathF.Pow(a.Y - a.Altitude - 11 - p.Y, 2)))
            .Where(a => a.Far < 24 * 24).OrderBy(a => a.Far).Select(a => a.Id).FirstOrDefault();
        if (who is null) { GoTo(p.X, p.Y, null); return; }
        Shut();
        Aim(who, true);
    }

    private void PressMap(PadButton button, int way)
    {
        if (button == PadButton.B) { Shut(); return; }
        if (way is 0 or 2)
        {
            _sel = Math.Clamp(_sel + (way == 2 ? 1 : -1), 0, MapPlaces.Length - 1);
            _mapPadAt = _sel * MapRow;
            var room = _pen.H - 46;
            var list = Math.Max(1, MapPlaces.Length * MapRow - room);
            _mapRoll.At = Math.Clamp((_mapPadAt - room / 2 + MapRow / 2) / list, 0, 1) * _mapRoll.Max;
        }
        else if (button == PadButton.A) GoTo(MapPlaces[_sel].Center.X, MapPlaces[_sel].Center.Y, MapPlaces[_sel].Name);
    }

    private void ThumbMap()
    {
        var t = _pen.T;
        SKPoint At(float x, float y) => new((x - _mapCamera.Left) * _mapCamera.Scale / _pen.Cloth.Unit, (y - _mapCamera.Top) * _mapCamera.Scale / _pen.Cloth.Unit);
        var c = _scene.Camera;
        var (a, b) = (At(c.Left + _edge / c.Scale, c.Top), At(c.Left + (_edge + _pen.W * _pen.Cloth.Unit) / c.Scale, c.Top + _pen.H * _pen.Cloth.Unit / c.Scale));
        _pen.Corners(new SKRect(a.X, a.Y, b.X, b.Y), 14, ParkTone.Air);
        _pen.Rect(0, 0, MapLeft, _pen.H, t.Deep);
        for (var x = 0f; x < MapLeft; x += 16) _pen.Rect(x, 0, 1, _pen.H, t.Line, 0.16f);
        for (var y = 0f; y < _pen.H; y += 16) _pen.Rect(0, y, MapLeft, 1, t.Line, 0.16f);
        _pen.Text(64, 21, "Map", t.Text, 2);
        // The places slide with the map, from its top to its bottom.
        var room = _pen.H - 46;
        var list = Math.Max(0, MapPlaces.Length * MapRow - 3 + 14 - room);
        var off = _mapRoll.Max < 1 ? 0 : list * _mapRoll.At / _mapRoll.Max;
        var area = new SKRect(0, 46, 142, _pen.H);
        if (list > 0) _rolls.Add((new SKRect(0, 46, 134, _pen.H), _mapRoll, -_mapRoll.Max / list));
        var here = _scene.Region.Id;
        _pen.Cloth.Clip(area, () =>
        {
            for (var i = 0; i < MapPlaces.Length; i++)
            {
                var (place, y) = (MapPlaces[i], MathF.Round(46 + i * MapRow - off));
                if (y > _pen.H || y + 45 < 46) continue;
                var on = place.Id == here ? 1f : 0;
                _pen.Blade(-40, y, 172, 45, new ParkBlade(On: on, Alpha: on > 0 ? 1 : 0.94f, Slope: Slant));
                _pen.Text(12, y + 23, ParkPen.Cut(place.Name, 116), _pen.On(on));
                if (_padHand && _sel == i) Rim(-40, y, 172, 45);
                var seen = SKRect.Intersect(area, SKRect.Create(0, y, 134, 45));
                if (seen.Height > 1) _pen.Hit(seen.Left, seen.Top, seen.Width, seen.Height, () => GoTo(place.Center.X, place.Center.Y, place.Name));
            }
        });
        Grip(_pen.W - 54, 10, _pen.H - 20, _pen.H * _pen.Cloth.Unit / _mapCamera.Scale / ParkMap.Park.Height, _mapRoll);
    }

    // ── How to play, shown on the park ─────────────────────────────────────

    // What each lesson says to someone with no pad; the others read the same in both.
    private static string ThumbTelling(ParkLesson lesson) => lesson.Name switch
    {
        "Meet a Pokémon" => "Tap one: its four needs open around it. Pat it from the corner, or tap it again.",
        "Give it what it needs" => "One blade, one gesture. Food, energy, fun and friends fall with time. Left hungry and tired too long, it falls unwell: a berry cures it.",
        "Feed it" => "Drag a berry onto it. Its nature decides which one it likes, and Picnic feeds everyone at once.",
        "Look around" => "One finger moves the park, two fingers zoom. The map takes you anywhere.",
        "Go where it happens" => "When something happens, it waits on the edge: tap it to go there. Do nothing for a while and the camera goes by itself.",
        "Take a photo" => "Photo lines it up, then take it. The pictures are in Park, Today: special scenes fill the Notebook too.",
        "Know it" => "About says everything about it and its friends. Talk, Snack and Relax raise your bond a little each day, up to five hearts.",
        "They need you" => "A Snorlax asleep in the way: tap it and play the Poké Flute. A Psyduck in trouble in the water: pull it out.",
        "Every day" => "Park, Today gives three things to do. Do all three to find something rare.",
        _ => lesson.Text,
    };

    private void ThumbLesson()
    {
        if (_lesson is not { } l) return;
        var (lesson, t) = (Lessons[l.Index], _pen.T);
        _pen.Cloth.Hits.Clear();
        _rolls.Clear();
        const float got = 150;
        var lines = ParkPen.Wrap(ThumbTelling(lesson), _pen.W - got - 50);
        var high = Math.Max(62, 40 + lines.Count * 14);
        _pen.Rect(0, 0, _pen.W, high, t.Body);
        _pen.Rect(0, high, _pen.W, 1, t.Line);
        _pen.Text(20, 19, lesson.Name, t.Text, 2);
        for (var i = 0; i < lines.Count; i++) _pen.Text(20, 41 + i * 14, lines[i], t.Soft);
        _pen.Plate(_pen.W - got, 0, got + 40, high, t.Lit, 1, Slant);
        _pen.Text(_pen.W - got / 2 + 6, high / 2, "Got it", t.Ink, 2, SKTextAlign.Center);
        _pen.Hit(0, 0, _pen.W, _pen.H, EndLesson);
    }
}
