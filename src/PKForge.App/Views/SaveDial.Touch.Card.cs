using System.Globalization;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>What the card's own places do; null: nothing answers there.</summary>
internal sealed record CardActs(Action? Name = null, Action? Level = null, Action? Cry = null, Action? Check = null, Action? Legalize = null, Action? All = null, Action? Explain = null, Action? Ivs = null);

/// <summary>Those marked, wherever they are.</summary>
/// <param name="Who">The first of them.</param>
/// <param name="Illegal">Null while the save isn't checked.</param>
internal sealed record CardMarks(int Count, IReadOnlyList<SlotSummary> Who, int Shiny, int? Illegal);

/// <summary>
/// What a card says when it is longer than the card: the finger draws it up, and a thumb at its right shows where it is.
/// </summary>
internal sealed class TouchSheet(IDispatcher dispatcher) : ITouchGrip
{
    public const float Room = TouchList.ThumbRoom;
    private TouchBoard? _board;
    private TouchScroller? _scroller;
    private object? _who, _measured;
    private float _offset, _tall, _top, _bottom, _thumb;
    private bool _held, _slim;

    /// <summary>Where it should stand once it is known how long it is.</summary>
    public float? Wanted { get; set; }

    public float Offset => _offset;
    private float View => _bottom - _top;
    private float Most => MathF.Max(0, _tall - View);

    /// <summary>Goes straight to a place.</summary>
    public void Set(float offset)
    {
        _scroller?.Stop();
        _offset = Math.Clamp(offset, 0, Most);
    }

    public void Stop() => _scroller?.Stop();

    /// <param name="who">What it is about: another one is read from its top.</param>
    /// <param name="key">All its words and pictures depend on.</param>
    /// <param name="paint">Paints it from a height, with so much kept free at its right; returns where it ends.</param>
    /// <param name="slim">Only a mark at its right: what it holds takes the room of the thumb.</param>
    public void Paint(TouchArt a, string name, object who, object key, float top, float bottom, Func<TouchArt, float, float, float> paint, bool slim = false)
    {
        var p = a.P;
        (_board, _top, _bottom, _slim) = (a.Board, top, bottom, slim);
        if (!who.Equals(_who)) { _scroller?.Stop(); (_who, _offset) = (who, 0); }
        var measured = (who, key, p.Unit, p.Height, p.Width, top, bottom);
        if (!measured.Equals(_measured))
        {
            _measured = measured;
            _tall = Tall(0);
            if (_tall <= View + 0.5f) _tall = View; else if (!slim) _tall = Tall(Room);
        }
        if (Wanted is { } wanted) (_offset, Wanted) = (wanted, null);
        _offset = Math.Clamp(_offset, 0, Most);
        var (at, spare) = (MathF.Round(_offset), Most > 0 && !slim ? Room : 0);
        a.Layer(name, (who, key, at, top, bottom), b =>
        {
            var hits = new List<TouchHit>();
            var sight = new SKRect(0, top, p.Width, bottom);
            b.A.Canvas.Save();
            b.A.Canvas.ClipRect(sight);
            paint(new TouchArt(b.Board, b.A, p, hits, null), top - at, spare);
            b.A.Canvas.Restore();
            foreach (var hit in hits) { b.Add(hit.Moved(0, 0, sight)); hit.Shape.Dispose(); }
        }, new(p.Card - 90, top - 1, p.Width - 60, bottom + 1));
        if (Most <= 0) return;
        Rail(a);
        a.Grip(TouchPage.Band(y => p.Card + p.E(y), y => p.Before(y, 4), top, bottom, 0), this);

        float Tall(float room)
        {
            using var none = new SKNoDrawCanvas(16, 16);
            var hits = new List<TouchHit>();
            var end = paint(new TouchArt(a.Board, new ChipArt(none, p.Chip), p, hits, null), top, room);
            foreach (var hit in hits) hit.Shape.Dispose();
            return end - top;
        }
    }

    private (float Top, float Tall) Thumb()
    {
        var tall = MathF.Max(MathF.Min(54, View * 0.7f), (View - 8) * View / MathF.Max(1, _tall));
        return (_top + 4 + (View - 8 - tall) * (Most > 0 ? Math.Clamp(_offset / Most, 0, 1) : 0), tall);
    }

    private void Rail(TouchArt a)
    {
        var (p, t) = (a.P, DialTone.Current);
        var (top, tall) = Thumb();
        if (_slim)
        {
            a.A.Plate(TouchPage.Band(y => p.Before(y, 12), y => p.Before(y, 9), top, MathF.Min(top + tall, p.Height - 6), 0), DialPlate.Flat(t.Rim));
            return;
        }
        a.A.Plate(TouchPage.Band(y => p.Before(y, 23), y => p.Before(y, 15), _top + 4, _bottom - 4, 0), DialPlate.Flat(t.Light ? t.Line : t.Shade));
        a.A.Plate(TouchPage.Band(y => p.Before(y, 30), y => p.Before(y, 8), top, top + tall), DialPlate.Gloss, shadow: true);
        for (var i = -1; i <= 1; i++)
        {
            var y = top + tall / 2 + i * 5;
            a.A.Rect(p.Before(y, 25), y, p.Before(y, 12), y + 1, t.Ink);
        }
    }

    private void To(float offset)
    {
        _offset = offset;
        _board?.Redraw();
    }

    bool ITouchGrip.Down(SKPoint at)
    {
        if (_board?.Page is not { } p || Most <= 0) return false;
        _scroller ??= new TouchScroller(dispatcher, () => _offset, To, () => Most, () => View, static () => new SKRect(1e6f, 0, 1e6f, 1), Math.Max(4, FingerTracker.Slop() / p.Unit), 0);
        var gliding = _scroller.Gliding;
        _held = !_slim && at.X > p.Before(at.Y, 38);
        if (_held)
        {
            _scroller.Stop();
            var (top, tall) = Thumb();
            _thumb = at.Y >= top && at.Y <= top + tall ? at.Y - top : tall / 2;
            Slide(at.Y);
            return true;
        }
        _scroller.Handle(SKTouchAction.Pressed, at);
        return gliding;
    }

    private void Slide(float y)
    {
        var room = View - 8 - Thumb().Tall;
        if (room > 0) To(Math.Clamp((y - _thumb - _top - 4) / room, 0, 1) * Most);
    }

    bool ITouchGrip.Take(SKPoint from, SKPoint to) => _held || MathF.Abs(to.Y - from.Y) >= MathF.Abs(to.X - from.X);

    void ITouchGrip.Move(SKPoint to)
    {
        if (_held) Slide(to.Y);
        else _scroller?.Handle(SKTouchAction.Moved, to);
    }

    void ITouchGrip.Let(SKPoint at, SKPoint speed, bool cut)
    {
        if (!_held) _scroller?.Handle(cut ? SKTouchAction.Cancelled : SKTouchAction.Released, at);
        _held = false;
        _board?.Redraw();
    }
}

internal sealed partial class SaveDial
{
    /// <summary>Where the card's head ends and what it says begins.</summary>
    internal const float HeadFoot = 112;

    internal static readonly (string Icon, string Word)[] CardTabs =
        [("art_info", "Info"), ("art_stats", "Stats"), ("art_moves", "Moves"), ("art_origin", "Origin"), ("art_legality", "Check")];

    // ── Its head ───────────────────────────────────────────────────────────

    /// <summary>The name, the types, the level, the verdict and the Pokémon itself.</summary>
    /// <param name="title">Stands in place of its name: what letting go does.</param>
    /// <param name="cry">Seconds since its cry began, or null.</param>
    internal void TouchHead(TouchArt a, SaveScene s, string? title, float? cry, CardActs acts, bool picture = true)
    {
        if (s.Shown is not { } mon) return;
        var p = a.P;
        var area = new SKRect(p.Card - 60, 0, p.Width - 40, HeadFoot + 1);
        void Paint(TouchArt b, Roar roar) => On(b, () => Head(b, s, mon, title, roar, acts, picture));
        if (cry is null) a.Layer("head", (mon, s.HasCry, s.Pending, title, acts.Name is null, acts.Level is null, picture), b => Paint(b, default), area);
        else Paint(a, new Roar(cry));
    }

    private void Head(TouchArt a, SaveScene s, MonSummary mon, string? title, Roar roar, CardActs acts, bool picture)
    {
        var t = DialTone.Current;
        var (p, d) = (a.P, a.A);
        float L(float y, float k = 0) => p.Card + p.E(y) + k;
        var types = mon.IsEgg ? NoTypes : [.. mon.Types.Where(TypeFacts.IsValid).Select(x => InfoKit.TypeColor(x).ToSKColor())];
        d.Canvas.Save();
        using (var sight = DialArt.Path(TouchPage.Band(y => L(y), y => p.Before(y), -2, HeadFoot, 0))) d.Canvas.ClipPath(sight);
        d.HeadBeamsOf(y => L(y), -14, HeadFoot, types, MathF.Max(DialArt.AtRest, roar.Volume));
        d.Canvas.Restore();

        var gendered = mon is { IsEgg: false, Gender: 0 or 1 };
        var level = L(76, 18);
        var beside = level + (gendered ? 72 : 58) + 4;
        var from = mon.IsEgg ? level + 40 : beside + 66;
        var to = p.Before(70, 2);
        var (cx, near) = ((from + to) / 2, 1 + 0.28f * roar.Near);
        d.Canvas.Save();
        d.Canvas.Translate(roar.Shake * 1.3f, 0);
        if (roar.Near > 0) d.Canvas.Scale(near, near, cx, HeadFoot);
        if (picture) Stand(a, mon.Look, cx, HeadFoot - 2, to - from + 8, 96, mon.IsEgg);
        d.Canvas.Restore();

        if (s.HasCry && ChipArt.IconImage("cry") is { } cry)
        {
            // The artist's sound mark; while it cries its strokes come out one after the other.
            var grid = cry.Width / 16;
            var strokes = roar.Quiet ? 3 : roar.Frame / 2 % 4;
            var shown = strokes switch { 0 => 0, 1 => 4, 2 => 8, _ => 13 };
            var x = ChipArt.Round(p.Before(26, 35));
            if (shown > 0)
                foreach (var (o, color) in new[] { (1f, t.Shade), (0f, t.Light ? t.ColdInk : SKColors.White) })
                {
                    using var tint = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(color, SKBlendMode.SrcIn) };
                    d.Canvas.DrawImage(cry, SKRect.Create(2 * grid, 0, shown * grid, 16 * grid), SKRect.Create(x + o, 18 + o, shown, 16), ChipArt.Nearest, tint);
                }
            if (acts.Cry is not null) a.Hit(new SKRect(x - 17, 4, x + 30, 48), acts.Cry);
        }
        a.NamePlate(title ?? (mon.IsEgg ? "Egg" : mon.DisplayName), p.Card + 14, p.Before(20, 44) - L(20, 14), act: title is null ? acts.Name : null);
        if (mon.IsEgg) return;
        var tx = L(50, 22);
        foreach (var type in mon.Types.Where(TypeFacts.IsValid).Take(2)) tx = d.TypeTag(type, tx, 42) + 4;
        if (mon.IsShiny) d.Glyph(DialArt.Star, tx + 6, 47, Pksm.ShinyGold);
        var wide = gendered ? 72f : 58f;
        DialPoint[] plate = [new(level, 64, 2), new(level + wide, 64, 2), new(level + wide + 6, 96, 2), new(level + 6, 96, 2)];
        d.Plate(plate, acts.Level is null ? DialPlate.Flat(t.Dark) : DialPlate.Cold);
        var word = $"Lv. {mon.Level}";
        var ink = acts.Level is null ? t.Value : t.ColdInk;
        d.Text(word, level + 3 + (gendered ? 29 : wide / 2), 81, ink, align: SKTextAlign.Center, shade: t.Shade);
        if (gendered) SymbolArt.Draw(d.Canvas, mon.Gender == 1 ? '♀' : '♂', level + wide - 7, 80, 11, mon.Gender == 1 ? Pksm.Female : Pksm.SignalBlue);
        if (acts.Level is not null) a.Hit((DialPoint[])[new(level - 1, 59), new(level + wide + 1, 59), new(level + wide + 8, 101), new(level + 6, 101)], acts.Level);
        if (mon.Legal is null && !s.Pending) return;
        a.Verdict(beside, 64, mon.Legal, null, 32);
        if (acts.Check is not null) a.Hit((DialPoint[])[new(beside, 59), new(beside + 63, 59), new(beside + 71, 101), new(beside + 7, 101)], acts.Check);
    }

    // ── Its five pages ─────────────────────────────────────────────────────

    /// <summary>What is said on a page of the card, from its top down.</summary>
    private sealed class CardLines(TouchArt a, float top, float spare)
    {
        private static DialTone T => DialTone.Current;
        public float Y = top;
        public float L(float y, float k = 0) => a.P.Card + a.P.E(y) + k;
        public float R(float y, float k = 0) => a.P.Before(y, 8 + spare) - k;
        /// <summary>The same for a text wherever it stands, or its lines would break anew as it is drawn up.</summary>
        public float Narrow => a.P.Before(a.P.Cy, 8 + spare) - a.P.Card;

        public void Strip(float y, float height, SKColor color) =>
            a.A.Plate(TouchPage.Band(v => L(v, 2), v => R(v), y, y + height, 0), DialPlate.Flat(color));

        public void Band(string title, string value = "")
        {
            Strip(Y, 17, T.Page);
            a.A.Text(title, L(Y + 8, 14), Y + 8, T.Rim);
            if (value.Length > 0) a.A.Text(value, R(Y + 8, 14), Y + 8, T.Rim, align: SKTextAlign.Right);
            Y += 19;
            Odd = false;
        }

        public bool Odd;

        /// <summary>A name and its value; what is too long for its line goes on under it.</summary>
        public void Fact(string name, string value, SKColor? ink = null, float room = 0, float at = 68)
        {
            at = MathF.Max(at, 22 + ChipArt.Measure(name));
            // A level stays with its number.
            var rows = Wrap(value.Replace("Lv. ", "Lv.\u00a0"), Narrow - at - 8 - room).Select(r => r.Replace('\u00a0', ' ')).ToList();
            if (rows.Count == 0) rows.Add("");
            if (Odd = !Odd) Strip(Y, 4 + rows.Count * 14, T.Dark);
            a.A.Text(name, L(Y + 9, 14), Y + 9, T.Label);
            foreach (var row in rows)
            {
                a.A.Text(ChipArt.Fit(row, Narrow - at - 8 - room), L(Y + 9, at), Y + 9, ink ?? (value is "None" or "-" ? T.Faint : T.Value));
                Y += 14;
            }
            Y += 4;
        }

        public void Say(string text, SKColor? ink = null, float at = 14)
        {
            foreach (var row in Wrap(text, Narrow - at - 10))
            {
                a.A.Text(row, L(Y + 8, at), Y + 8, ink ?? T.Value);
                Y += 15;
            }
            Y += 3;
        }

        public void Types(string name, IReadOnlyList<(string Tag, IReadOnlyList<int> Types)> groups)
        {
            a.A.Text(name, L(Y + 9, 14), Y + 9, T.Label);
            const float at = 68, tag = 26;
            var across = Math.Max(1, (int)((Narrow - at - tag - 6) / 54));
            foreach (var (word, types) in groups)
            {
                a.A.Text(word, L(Y + 9, at), Y + 9, T.Rim);
                for (var i = 0; i < types.Count; i++) a.A.TypeTag(types[i], L(Y + 9 + i / across * 18, at + tag) + i % across * 54, Y + 1 + i / across * 18);
                Y += (types.Count + across - 1) / across * 18 + 1;
            }
            Y += 3;
            Odd = false;
        }

        public void Plate(string word, string icon, Action act)
        {
            a.Button(TouchPage.Band(y => L(y, 12), y => R(y, 8), Y, Y + TouchPage.Finger), word, icon, act);
            Y += TouchPage.Finger + 6;
            Odd = false;
        }
    }

    /// <summary>What the chosen tab says of the Pokémon, and the tabs under it.</summary>
    /// <param name="move">Which of its moves is told of.</param>
    internal void TouchFile(TouchArt a, SaveScene s, TouchSheet sheet, int move, CardActs acts, Action<int> pick, Action<int> turn, PokemonHistoryRecord? history)
    {
        if (s.Shown is not { } mon) return;
        var p = a.P;
        a.Layer("panel", HeadFoot, b => b.Panel(HeadFoot), new(p.Card - 90, HeadFoot - 2, p.Width - 60, p.Height + 1));
        var foot = p.Height - 50;
        var who = (s.Box, s.OnTeam, s.Cursor, s.Tab, mon.Species);
        void Page(object key, Func<TouchArt, float, float, float> paint, float until = 0, bool slim = false) => On(a, () => sheet.Paint(a, "file", who, key, HeadFoot + 1, foot - until, paint, slim));
        switch (s.Tab)
        {
            case 0: On(a, () => a.Layer("info", (mon, foot), b => On(b, () => Info(b, mon, foot)), new(p.Card - 90, HeadFoot, p.Width - 60, foot))); break;
            case 1: Page((mon, s.Exp, acts.Ivs is null), (b, y, spare) => Stats(b, mon, s.Exp, acts.Ivs, y, spare)); break;
            case 2: Page((mon, move), (b, y, spare) => Moves(b, mon, move, pick, y, spare)); break;
            case 3: Page((mon, history), (b, y, spare) => { Origin(b, mon, history, y, spare, out var end); return end; }); break;
            default:
                var fixable = mon.Legal == false && acts.Legalize is not null;
                Page((mon, s.Pending, acts.Explain is null), (b, y, spare) => Checks(b, mon, s.Pending, acts.Explain, y, spare), fixable ? 82 : 0, slim: true);
                if (!fixable) break;
                var top = foot - 80;
                float Left(float y) => p.Card + 12 + p.E(y);
                float Right(float y) => p.Before(y, 14);
                float Middle(float y) => (Left(y) + Right(y)) / 2;
                a.Button(TouchPage.Band(Left, y => Middle(y) - 2, top, top + 66), "Legalize", "art_legality", acts.Legalize, TouchLook.Lit, stacked: true);
                a.Button(TouchPage.Band(y => Middle(y) + 2, Right, top, top + 66), "All illegal", "art_audit", acts.All, acts.All is null ? TouchLook.Off : TouchLook.Cold, stacked: true);
                break;
        }
        a.FootTabs(CardTabs, s.Tab, turn);
    }

    // How far its lines stand apart, and at which of them its stats begin.
    private static float InfoGrain(float foot)
    {
        var room = foot - HeadFoot;
        return room > 350 ? Math.Clamp((room - 122) / 198, 1, 1.3f) : Math.Clamp(room / 198, 1, 1.45f);
    }

    private const float InfoStats = 122;

    private void Info(TouchArt a, MonSummary mon, float foot)
    {
        var t = DialTone.Current;
        var d = a.A;
        var lines = new CardLines(a, 0, 0);
        // A taller screen spreads the lines, then has room for where it comes from.
        var more = foot - HeadFoot > 350;
        var k = InfoGrain(foot);
        float Y(float y) => MathF.Round(HeadFoot + 4 + y * k);

        var follows = mon.Fields?.StatNature ?? mon.Nature;
        var (up, down) = (follows is { } n1 ? NatureFacts.Raised(n1) : null, follows is { } n2 ? NatureFacts.Lowered(n2) : null);
        var rows = new List<(string Name, string Value)>();
        if (mon.NatureName is { } nature) rows.Add(("Nature", nature));
        if (mon.AbilityName is { } ability) rows.Add(("Ability", ability));
        // Gen 1 has no held item and no friendship.
        if (mon.Generation >= 2) rows.Add(("Item", mon.HeldItemName is { Length: > 0 } item ? item : "None"));
        if (rows.Count < 3) rows.Add(("Trainer", mon.OriginalTrainer.Length > 0 ? mon.OriginalTrainer : "-"));
        if (rows.Count < 3 && mon.Generation >= 2) rows.Add(("Friendship", $"{mon.Friendship}/255"));
        for (var i = 0; i < Math.Min(3, rows.Count); i++)
        {
            var (name, value) = rows[i];
            var y = Y(10 + 18 * i);
            if (i % 2 == 0) lines.Strip(y - 9 * k, 18 * k, t.Dark);
            d.Text(name, lines.L(y, 14), y, t.Label);
            var x = lines.L(y, MathF.Max(68, 22 + ChipArt.Measure(name)));
            var held = name == "Item" && mon.HeldItem != 0;
            d.Text(ChipArt.Fit(value, lines.R(y, held ? 30 : 8) - x), x, y, value is "None" or "-" ? t.Faint : t.Value);
            if (held && ChipItems.Of(value, Redraw) is { } picture)
            {
                var step = MathF.Max(1, MathF.Floor(54f / picture.Drawn.Height));
                d.Picture(picture.Image, picture.Drawn, lines.R(y, 6) - picture.Drawn.Width * step / 6, y, step, standing: false);
            }
            else if (held) _lacks = true;
            if (name != "Nature" || up is not { } u || down is not { } w) continue;
            x = ChipArt.Round(x + ChipArt.Measure(value) + 10);
            if (x + ChipArt.Measure(Caps[u]) + ChipArt.Measure(Caps[w]) + 26 > lines.R(y, 4)) continue;
            d.Glyph(DialArt.Up, x, y - 1, Raised);
            d.Text(Caps[u], x + 8, y, Raised);
            x = ChipArt.Round(x + ChipArt.Measure(Caps[u]) + 18);
            d.Glyph(DialArt.Down, x, y - 1, Lowered);
            d.Text(Caps[w], x + 8, y, Lowered);
        }

        lines.Y = Y(68) - 8;
        lines.Band("Moves");
        var verdicts = VerdictsOf(mon);
        for (var r = 0; r < 2; r++)
        {
            var y = Y(87 + r * 20);
            var left = lines.L(y, 11);
            var all = lines.R(y, 9) - left;
            // Two to a row: a long name takes from its neighbour.
            float Need(int i) => i < mon.Moves.Count ? ChipArt.Measure(mon.Moves[i].Name) + 13 : 0;
            var (one, two) = (Need(r * 2), Need(r * 2 + 1));
            var first = one + two <= all ? Math.Clamp(all / 2, one, MathF.Max(one, all - two)) : all * one / (one + two);
            for (var j = 0; j < 2; j++)
                if (r * 2 + j < mon.Moves.Count)
                    MoveChip(d, mon.Moves[r * 2 + j], j == 0 ? left : left + first, y, (j == 0 ? first : all - first) - 1, verdicts[r * 2 + j]);
        }
        if (mon.Moves.Count == 0) d.Text(mon.IsEgg ? "Once it hatches" : "None", lines.L(Y(97), 14), Y(97), t.Faint);

        lines.Y = Y(131) - 8;
        lines.Band("Stats");
        var sy = Y(131);
        var stars = !mon.ClassicTraining && mon.IVs.Count == 6;
        if (stars) d.Stars(lines.R(sy, 44), sy - 5, IvRank.Stars(mon.IVs));
        if (mon.Stats.Count != 6) d.Text(mon.IsEgg ? "Once it hatches" : "Not recorded", lines.L(Y(158), 14), Y(158), t.Faint);
        else
        {
            d.Text(mon.Stats.Sum().ToString(CultureInfo.InvariantCulture), lines.R(sy, stars ? 50 : 12), sy, t.Rim, align: SKTextAlign.Right);
            if (mon.IVs.Count == 6) d.Text(mon.ClassicTraining ? "DVs" : "IVs", lines.L(Y(181), 14), Y(181), t.Label);
            for (var i = 0; i < 6; i++)
            {
                float X(float y) { var x0 = lines.L(y, 40); return x0 + (i + 0.5f) * (lines.R(y, 6) - x0) / 6; }
                d.Text(Caps[i], X(Y(150)), Y(150), up == i ? Raised : down == i ? Lowered : t.Label, align: SKTextAlign.Center);
                d.Text(mon.Stats[i].ToString(CultureInfo.InvariantCulture), X(Y(165)), Y(165), t.Rim, align: SKTextAlign.Center);
                if (i < mon.IVs.Count) d.Text(mon.IVs[i].ToString(CultureInfo.InvariantCulture), X(Y(181)), Y(181), mon.IVs[i] >= mon.Caps.IvMax ? t.Best : TouchArt.Soft, align: SKTextAlign.Center);
            }
        }
        if (!more) return;
        lines.Y = Y(192);
        lines.Band("Origin");
        foreach (var (name, value) in OriginOf(mon))
        {
            if (lines.Y + 18 > foot) break;
            lines.Fact(name, ChipArt.Fit(value, lines.Narrow - 90), at: 78);
        }
    }

    private static List<(string Name, string Value)> OriginOf(MonSummary mon)
    {
        var rows = new List<(string, string)>();
        if (mon.Met is { } met)
        {
            if (met.WasEgg && met.EggLocationName.Length > 0) rows.Add(("Egg", Day(met.EggDate) is { } got ? $"{met.EggLocationName}, {got}" : met.EggLocationName));
            var parts = new[] { met.MetLocationName.Length > 0 ? met.MetLocationName : "-", !met.WasEgg && met.MetLevel > 0 ? $"Lv. {met.MetLevel}" : null, Day(met.MetDate) };
            rows.Add((met.WasEgg ? "Hatched" : "Met", string.Join(", ", parts.Where(x => x is not null))));
            if (met.VersionName.Length > 0) rows.Add(("Game", met.VersionName));
        }
        if (mon.BallName.Length > 0) rows.Add(("Ball", mon.BallName));
        rows.Add(("Trainer", mon.OriginalTrainer.Length > 0 ? mon.OriginalTrainer : "-"));
        if (mon.TrainerId is not null && mon.Met?.Ids is { } ids) rows.Add(("ID", mon.SecretId is null ? ids.TidText : $"{ids.TidText} / {ids.SidText}"));
        if (!mon.IsEgg && mon.Generation >= 2) rows.Add(("Friendship", $"{mon.Friendship}/255"));
        if (mon.Met is { LanguageName.Length: > 0 } spoken) rows.Add(("Language", spoken.LanguageName));
        return rows;
    }

    private static float Stats(TouchArt a, MonSummary mon, string? exp, Action? ivs, float top, float spare)
    {
        var t = DialTone.Current;
        var (d, lines) = (a.A, new CardLines(a, top + 2, spare));
        if (mon.Stats.Count != 6) lines.Say(mon.IsEgg ? "Once it hatches" : "Not recorded", t.Faint);
        else
        {
            static string N(int v) => v.ToString(CultureInfo.InvariantCulture);
            int Of(IReadOnlyList<int> list, int i) => i < list.Count ? list[i] : 0;
            float[] column = [116, 82, 44, 8];
            string[] heads = ["Base", mon.ClassicTraining ? "DV" : "IV", mon.ClassicTraining ? "Exp" : "EV", "Stat"];
            var y = lines.Y + 8;
            for (var i = 0; i < 4; i++) d.Text(heads[i], lines.R(y, column[i]), y, t.Label, align: SKTextAlign.Right);
            var follows = mon.Fields?.StatNature ?? mon.Nature;
            var (up, down) = (follows is { } n1 ? NatureFacts.Raised(n1) : null, follows is { } n2 ? NatureFacts.Lowered(n2) : null);
            for (var i = 0; i < 6; i++)
            {
                y += 17;
                if (i % 2 == 0) lines.Strip(y - 9, 17, t.Dark);
                var tone = up == i ? Raised : down == i ? Lowered : t.Label;
                d.Text(Caps[i], lines.L(y, 14), y, tone);
                if (up == i || down == i) d.Glyph(up == i ? DialArt.Up : DialArt.Down, lines.L(y, 20) + ChipArt.Measure(Caps[i]), y - 1, tone);
                var (iv, ev) = (Of(mon.IVs, i), Of(mon.EVs, i));
                d.Text(N(Of(mon.BaseStats, i)), lines.R(y, column[0]), y, TouchArt.Soft, align: SKTextAlign.Right);
                d.Text(N(iv), lines.R(y, column[1]), y, iv >= mon.Caps.IvMax ? t.Best : t.Value, align: SKTextAlign.Right);
                d.Text(N(ev), lines.R(y, column[2]), y, ev == 0 ? t.Faint : t.Value, align: SKTextAlign.Right);
                d.Text(N(mon.Stats[i]), lines.R(y, column[3]), y, t.Rim, align: SKTextAlign.Right);
            }
            y += 19;
            lines.Strip(y - 9, 18, t.Page);
            d.Text("Total", lines.L(y, 14), y, t.Rim);
            foreach (var (i, v) in new[] { (0, mon.BaseTotal), (1, mon.IvTotal), (2, mon.EvTotal), (3, mon.Stats.Sum()) })
                if (v <= 9999 || i != 2) d.Text(N(v), lines.R(y, column[i]), y, t.Rim, align: SKTextAlign.Right);
            lines.Y = y + 13;
        }
        if (!mon.ClassicTraining && mon.IVs.Count == 6)
        {
            d.Text("Potential", lines.L(lines.Y + 9, 14), lines.Y + 9, t.Label);
            d.Stars(lines.L(lines.Y + 9, 100), lines.Y + 4, IvRank.Stars(mon.IVs));
            lines.Y += 18;
        }
        void Type(string name, int type)
        {
            d.Text(name, lines.L(lines.Y + 9, 14), lines.Y + 9, t.Label);
            d.TypeTag(type, lines.L(lines.Y + 9, 100), lines.Y + 1);
            lines.Y += 19;
        }
        if (mon.HiddenPowerType is { } hidden) Type("Hidden Power", hidden);
        if (mon.TeraType is { } tera && TypeFacts.IsValid(tera)) Type("Tera Type", tera);
        else if (mon.TeraTypeName is { } crystal) lines.Fact("Tera Type", crystal);
        if (mon.Characteristic is { } trait) lines.Fact("Trait", trait);
        if (exp is not null) lines.Say(exp, TouchArt.Soft);
        if (ivs is not null) { lines.Y += 2; lines.Plate("RNG / IVs", "ivs", ivs); }
        if (mon.Battle is { } battle) Battle(lines, battle);
        return lines.Y + 4;
    }

    private static void Battle(CardLines lines, Domain.Strategy.MonBattleInfo battle)
    {
        var soft = TouchArt.Soft;
        lines.Band("In battle");
        if (battle.Tier is { } tier) lines.Fact("Tier", tier);
        List<(string, IReadOnlyList<int>)> Groups(Func<double, bool> pick) =>
            [.. battle.Defense.Groups.Where(g => pick(g.Factor)).Select(g => (Domain.Strategy.Matchup.FactorLabel(g.Factor), (IReadOnlyList<int>)[.. g.Types.Select(x => x.Type)]))];
        void Told(string name, List<(string, IReadOnlyList<int>)> groups) { if (groups.Count > 0) lines.Types(name, groups); }
        if (Groups(f => f > 1) is { Count: > 0 } weak) lines.Types("Weak to", weak); else lines.Fact("Weak to", "None");
        Told("Resists", Groups(f => f is > 0 and < 1));
        Told("Immune to", Groups(f => f == 0));
        foreach (var note in battle.Defense.Notes) lines.Say(note, soft);
        if (battle.Coverage.HasAttacks)
        {
            if (battle.Coverage.SuperEffective.Count > 0) lines.Types("Hits hard", [("x2", battle.Coverage.SuperEffective)]); else lines.Fact("Hits hard", "None");
            var walls = new List<(string, IReadOnlyList<int>)>();
            if (battle.Coverage.Resisted.Count > 0) walls.Add((Domain.Strategy.Matchup.FactorLabel(0.5), battle.Coverage.Resisted));
            if (battle.Coverage.Immune.Count > 0) walls.Add((Domain.Strategy.Matchup.FactorLabel(0), battle.Coverage.Immune));
            Told("Walled by", walls);
        }
        if (battle.Speed is not { } speed) return;
        lines.Fact("Speed", $"{speed.Speed} at Lv. {battle.SpeedLevel}");
        string List(IEnumerable<Domain.Strategy.SpeedBenchmark> list) => string.Join(", ", list.Select(b => $"{battle.Names.GetValueOrDefault(b.Mon, "?")}{(b.Scarf ? " (Scarf)" : "")} {b.Speed}"));
        if (speed.Outspeeds.Count > 0) lines.Say("Outspeeds " + List(speed.Outspeeds), soft);
        if (speed.Ties.Count > 0) lines.Say("Ties " + List(speed.Ties), soft);
        if (speed.OutspedBy.Count > 0) lines.Say("Outsped by " + List(speed.OutspedBy), soft);
        lines.Say($"Faster than {speed.BeatenCount} of {speed.Total} common speeds in {battle.FormatLabel}, with 31 IVs and no boosts.", soft);
    }

    private static float Moves(TouchArt a, MonSummary mon, int chosen, Action<int> pick, float top, float spare)
    {
        var t = DialTone.Current;
        var (d, lines) = (a.A, new CardLines(a, top + 3, spare));
        if (mon.Moves.Count == 0) lines.Say(mon.IsEgg ? "Once it hatches" : "None", t.Faint);
        var verdicts = VerdictsOf(mon);
        chosen = Math.Clamp(chosen, 0, Math.Max(0, mon.Moves.Count - 1));
        // A little closer together when that is all it takes to have them and what is told of one in sight at once.
        var pitch = 37f;
        if (mon.Moves.Count > 0 && mon.RelearnMoves.Count == 0 && mon.Fields?.TechRecordCount is not > 0)
        {
            int Rows(string? text) => string.IsNullOrWhiteSpace(text) ? 0 : Wrap(text, lines.Narrow - 24).Count();
            var (told, wrong) = (mon.Moves[chosen], verdicts[chosen]);
            var below = new[] { Rows(IsWrong(wrong) ? wrong!.Reason : null), Rows(told.Effect), told.PPUps > 0 ? 1 : 0 }.Where(n => n > 0).Sum(n => n * 15 + 3) + 19;
            var fits = MathF.Floor((a.P.Height - 50 - HeadFoot - 4 - below) / mon.Moves.Count);
            if (fits >= 33) pitch = MathF.Min(pitch, fits);
        }
        for (var i = 0; i < mon.Moves.Count; i++)
        {
            var (move, index, y) = (mon.Moves[i], i, lines.Y);
            var c = InfoKit.TypeColor(move.Type).ToSKColor();
            DialPoint[] Plate(float inset, float grow = 0) => TouchPage.Band(v => lines.L(v, 11 + inset), v => lines.R(v, 8 + inset), y - grow, y + pitch - 3 + grow);
            using var shape = DialArt.Path(Plate(0));
            d.Plate(shape, new(PksmPaint.Mix(c, t.Panel, 0.38f), PksmPaint.Mix(c, t.Panel, 0.62f), null, 0), shadow: i == chosen);
            d.Plate(TouchPage.Band(v => lines.L(v, 13), v => lines.L(v, 17), y + 2, y + pitch - 5, 0), DialPlate.Flat(c));
            if (i == chosen) d.Outline(shape, t.Rim, 2);
            else if (IsWrong(verdicts[i])) d.Outline(shape, Wrong, 1.3f);
            var m = y + (pitch - 3) / 2;
            var pp = $"{move.PP}/{move.MaxPP}";
            var shade = t.Light ? SKColors.White.WithAlpha(0x60) : PksmPaint.Mix(c, SKColors.Black, 0.7f);
            d.Text(ChipArt.Fit(move.Name, lines.R(m, 26) - ChipArt.Measure(pp) - lines.L(m, 24)), lines.L(m, 24), m, t.Rim, shade: shade);
            d.Text(pp, lines.R(m, 18), m, t.Light ? t.Ink : PksmPaint.Mix(c, SKColors.White, 0.7f), align: SKTextAlign.Right, shade: shade);
            // Told of already or not, the finger has the whole pitch.
            a.Hit(TouchPage.Band(v => lines.L(v, 8), v => lines.R(v, 5), m - 21, m + 21), i == chosen ? null : () => pick(index));
            lines.Y += pitch;
        }
        if (chosen < mon.Moves.Count)
        {
            var (move, verdict) = (mon.Moves[chosen], verdicts[chosen]);
            var x = lines.L(lines.Y + 10, 14);
            foreach (var word in new[] { move.Category.ToString(), $"Power {InfoKit.Power(move.Power)}", $"Acc. {InfoKit.Accuracy(move.Accuracy)}" })
            {
                d.Text(word, x, lines.Y + 10, t.Rim);
                x += ChipArt.Measure(word) + 12;
            }
            lines.Y += 19;
            if (IsWrong(verdict)) lines.Say(verdict!.Reason, Pksm.Signal(new(255, 170, 170), new(0x96, 0x20, 0x30)));
            if (!string.IsNullOrWhiteSpace(move.Effect)) lines.Say(move.Effect, TouchArt.Soft);
            if (move.PPUps > 0) lines.Say($"{move.PPUps} PP Up{(move.PPUps > 1 ? "s" : "")} used", TouchArt.Soft);
        }
        if (mon.RelearnMoves.Count > 0)
        {
            lines.Band("Can relearn");
            lines.Say(string.Join(", ", mon.RelearnMoves));
            foreach (var bad in mon.MoveVerdicts?.Relearn.Where(v => !v.Valid) ?? []) lines.Say(bad.Reason, Pksm.Signal(new(255, 170, 170), new(0x96, 0x20, 0x30)));
        }
        if (mon.Fields?.TechRecordCount is > 0 and var records)
        {
            lines.Band("Technical Records", records.ToString(CultureInfo.InvariantCulture));
            lines.Say(string.Join(", ", mon.Fields.TechRecordNames));
        }
        return lines.Y;
    }

    private void Origin(TouchArt a, MonSummary mon, PokemonHistoryRecord? history, float top, float spare, out float end)
    {
        var t = DialTone.Current;
        var lines = new CardLines(a, top + 3, spare);
        var f = mon.Fields;
        const float at = 78;
        void Fact(string name, string value) => lines.Fact(name, value, at: at);
        static string Gender(int g) => g == 1 ? "female" : "male";
        foreach (var (name, value) in OriginOf(mon)) Fact(name, name == "Trainer" && f?.OtGender is { } g ? $"{value}, {Gender(g)}" : value);
        if (f?.HandlerName is { Length: > 0 } handler)
        {
            string?[] about = [handler, f.HandlerGender is { } hg ? Gender(hg) : null, f.HandlerLanguage, f.HandlerFriendship is { } hf ? $"friendship {hf}" : null];
            Fact("Handler", string.Join(", ", about.Where(x => !string.IsNullOrEmpty(x))));
            Fact("Now with", f.WithHandler == true ? handler : "Its trainer");
        }
        if (mon.Pokerus is { } rus)
            Fact("Pokérus", rus.Status switch { PokerusStatus.Infectious => $"Infected, strain {rus.Strain}, {rus.Days} day{(rus.Days == 1 ? "" : "s")} left", PokerusStatus.Cured => "Cured", _ => "Never" });
        if (mon.Markings.Count > 0)
        {
            var y = lines.Y + 9;
            if (lines.Odd = !lines.Odd) lines.Strip(lines.Y, 18, t.Dark);
            a.A.Text("Markings", lines.L(y, 14), y, t.Label);
            var x = lines.L(y, at + 5);
            string glyphs = "●▲■♥★◆";
            for (var i = 0; i < Math.Min(mon.Markings.Count, glyphs.Length); i++, x += 17)
                SymbolArt.Draw(a.A.Canvas, glyphs[i], x, y, 11, mon.Markings[i].Value switch { 0 => t.Faint, 2 => Pksm.Illegal, _ => Pksm.SignalBlue });
            lines.Y += 18;
        }

        if (f is { StatNature: not null } || f?.FormArgument is not null || mon.AbilityEffect is { Length: > 0 } || mon.HeldItemEffect is { Length: > 0 } || f?.Shiny is ShinyKind.Square or ShinyKind.Star)
        {
            lines.Band("Character");
            if (f?.StatNature is { } mint) Fact("Mint", f.StatNatureName ?? $"#{mint}");
            if (f?.FormArgument is { } form) Fact("Form", form);
            if (mon.IsShiny && f?.Shiny is ShinyKind.Square or ShinyKind.Star) Fact("Shiny", f!.Shiny == ShinyKind.Square ? "Square" : "Star");
            if (mon is { AbilityName: { } ability, AbilityEffect: { Length: > 0 } does }) { lines.Say(ability); lines.Y -= 3; lines.Say(does, TouchArt.Soft); }
            if (mon is { HeldItemName: { Length: > 0 } item, HeldItemEffect: { Length: > 0 } helps }) { lines.Say(item); lines.Y -= 3; lines.Say(helps, TouchArt.Soft); }
        }
        if (new[] { f?.OtMemory, f?.HandlerMemory }.Where(x => !string.IsNullOrEmpty(x)).ToList() is { Count: > 0 } memories)
        {
            lines.Band("Memories");
            foreach (var memory in memories) lines.Say(memory!);
        }
        if (mon.RibbonCount + mon.MarkCount > 0)
        {
            lines.Band("Ribbons and marks", (mon.RibbonCount + mon.MarkCount).ToString(CultureInfo.InvariantCulture));
            lines.Say(string.Join(", ", mon.RibbonNames));
        }
        if (history is { Trips.Count: > 0 })
        {
            lines.Band("Trips");
            foreach (var trip in history.Trips.OrderByDescending(x => x.At).Take(8))
                lines.Fact(trip.At.LocalDateTime.ToString("MMM d", CultureInfo.InvariantCulture), $"{trip.FromGame} to {trip.ToGame}{(trip.Restored ? ", got its data back" : "")}");
            if (history.Trips.Count > 8) lines.Say($"And {history.Trips.Count - 8} before", TouchArt.Soft);
            var kept = history.Departures.Select(x => x.Game).Distinct(StringComparer.Ordinal).ToList();
            if (kept.Count > 0) lines.Say($"Copies kept for {string.Join(", ", kept)}", TouchArt.Soft);
        }
        lines.Band("In the save");
        Fact("Format", $"{mon.Format.ToUpperInvariant()}, Gen {mon.Generation}");
        if (f?.Pid is { } pid) Fact("PID", pid.ToString("X8", CultureInfo.InvariantCulture));
        if (f?.EncryptionConstant is { } constant) Fact("Encryption", constant.ToString("X8", CultureInfo.InvariantCulture));
        if (mon.Met is { Fateful: true }) lines.Say("A fateful encounter: an event or a gift");
        end = lines.Y + 4;
    }

    private static float Checks(TouchArt a, MonSummary mon, bool pending, Action? explain, float top, float spare)
    {
        var t = DialTone.Current;
        var (d, lines) = (a.A, new CardLines(a, top + 2, spare));
        if (mon.Legal is null)
        {
            lines.Y += 10;
            lines.Say(pending ? "Checking..." : "Can't be checked on a ROM hack", t.Faint);
            return lines.Y;
        }
        var checks = mon.LegalityChecks ?? [];
        var red = Pksm.Signal(new(255, 140, 140), new(0x96, 0x20, 0x30));
        var orange = Pksm.Signal(new(255, 170, 104), new(0xA8, 0x48, 0x0C));
        if (mon.Legal == false)
        {
            lines.Band("What's wrong");
        }
        // What is wrong comes first, with its reason; what is fine only needs its tick.
        foreach (var check in checks.Where(c => c.Judgement != LegalityJudgement.Valid).OrderBy(c => c.Judgement == LegalityJudgement.Invalid ? 0 : 1))
        {
            var ink = check.Judgement == LegalityJudgement.Invalid ? red : orange;
            var indent = MathF.Max(52, 22 + ChipArt.Measure(check.Name));
            d.Text(check.Name, lines.L(lines.Y + 8, 14), lines.Y + 8, ink);
            if (check.Reasons.Count == 0) lines.Y += 18;
            else if (indent > 104) lines.Y += 15;
            for (var i = 0; i < check.Reasons.Count; i++)
            {
                var (reason, at) = (check.Reasons[i], indent > 104 ? 14 : indent);
                // Beside its name while two lines hold it; a longer one goes on under the name, across the card.
                if (at > 14 && Wrap(reason, lines.Narrow - at - 10).ToList() is { Count: > 2 } rows)
                {
                    if (i == 0)
                    {
                        d.Text(rows[0], lines.L(lines.Y + 8, at), lines.Y + 8, t.Value);
                        lines.Y += 15;
                        reason = string.Join(' ', rows.Skip(1));
                    }
                    at = 14;
                }
                lines.Say(reason, t.Value, at);
            }
            lines.Y += 2;
        }
        if (checks.Count == 0)
            foreach (var line in mon.LegalityLines.Where(l => !string.IsNullOrWhiteSpace(l))) lines.Say(line);
        if (mon.Legal == false && explain is not null) lines.Plate("Explain legality", "art_info", explain);
        foreach (var good in checks.Where(c => c.Judgement == LegalityJudgement.Valid))
        {
            var y = lines.Y + 9;
            if (lines.Odd = !lines.Odd) lines.Strip(lines.Y, 18, t.Dark);
            d.Glyph(DialArt.Tick, lines.L(y, 14), y - 3, Pksm.Legal);
            d.Text(good.Name, lines.L(y, 28), y, t.Label);
            var x = MathF.Max(96, 36 + ChipArt.Measure(good.Name));
            if (good.Reasons.Count > 0) d.Text(ChipArt.Fit(good.Reasons[0], lines.Narrow - x - 8), lines.L(y, x), y, t.Value);
            lines.Y += 18;
        }
        return lines.Y + 4;
    }

    // ── An empty slot, several, and who makes room ─────────────────────────

    private static Func<float, float> Lean(TouchPage p, float k) => y => p.Card + k + p.E(y);

    internal static void TouchEmpty(TouchArt a, SaveScene s, bool fills, int shiny, int? illegal, Action? check)
    {
        var (p, t) = (a.P, DialTone.Current);
        a.Panel(58);
        a.NamePlate("Empty slot", p.Card + 14, p.Before(20, 20) - p.Card);
        var y = 78f;
        if (fills)
            foreach (var line in Wrap("Hold a Pokémon and drag it here, or fill it from the wheel.", p.Before(p.Cy, 8) - p.Card - 22))
            {
                a.A.Text(line, p.Card + 14 + p.E(y), y, t.Value);
                y += 17;
            }
        y = Numbers(a, [("In this box", $"{s.Slots.Count(x => x.Species is not null)}/{s.Slots.Count}"), ("Shiny", $"{shiny}"), .. illegal is { } wrong ? new[] { ("Illegal", $"{wrong}") } : []], y + 10, 90);
        if (check is null) return;
        var told = illegal switch { null => "", 0 => "All legal", 1 => "One is illegal", var n => $"{n} are illegal" };
        a.Button(TouchPage.Band(Lean(p, 14), v => p.Before(v, 14), y + 14, y + 68), "Check this box", "art_audit", check, small: told);
    }

    private static float Numbers(TouchArt a, IReadOnlyList<(string Name, string Value)> rows, float top, float at)
    {
        var (p, t) = (a.P, DialTone.Current);
        for (var i = 0; i < rows.Count; i++)
        {
            var y = top + 9 + i * 18;
            if (i % 2 == 0) a.A.Plate(TouchPage.Band(Lean(p, 2), v => p.Before(v, 8), y - 9, y + 9, 0), DialPlate.Flat(t.Dark));
            var bad = rows[i].Name == "Illegal" && rows[i].Value != "0" ? Pksm.Signal(new(255, 140, 140), new(0x96, 0x20, 0x30)) : (SKColor?)null;
            a.A.Text(rows[i].Name, p.Card + 14 + p.E(y), y, bad ?? t.Label);
            a.A.Text(rows[i].Value, p.Card + at + p.E(y), y, bad ?? t.Rim);
        }
        return top + rows.Count * 18;
    }

    /// <param name="title">While they are carried, what letting go does: nothing is to be touched here then.</param>
    internal void TouchMarks(TouchArt a, CardMarks marks, bool bdsp, bool all, Action whole, Action none, string? title = null) => On(a, () =>
    {
        var p = a.P;
        a.Panel(58);
        a.NamePlate(title ?? (marks.Count == 0 ? "None chosen" : $"{marks.Count} chosen"), p.Card + 14, p.Before(20, 20) - p.Card);
        if (title is null) a.A.Text(marks.Count == 0 ? "Slide over the box to choose" : "Slide over the box to add more", p.Card + 14 + p.E(76), 76, TouchArt.Soft);
        var foot = p.Height - 20;
        var many = MathF.Min(1.5f, (foot - 74) / 266);
        for (var i = 0; i < Math.Min(6, marks.Who.Count); i++)
        {
            var y = 76 + (42 + i / 3 * 62) * many;
            var (left, right) = (p.Card + 16 + p.E(y), p.Before(y, 20));
            var x = left + (right - left) * (i % 3 + 0.5f) / 3;
            Mon(a.A, marks.Who[i], x, y, Grain(p), bdsp);
            if (marks.Who[i].IsShiny) a.A.Glyph(DialArt.Star, x + 16, y - 20, Pksm.ShinyGold);
        }
        if (marks.Count > 0)
            Numbers(a, [("Shiny", $"{marks.Shiny}"), .. marks.Illegal is { } wrong ? new[] { ("Legal", $"{marks.Count - wrong}"), ("Illegal", $"{wrong}") } : []], 76 + 131 * many, 88);
        if (title is not null) return;
        float Middle(float y) => (p.Card + 8 + p.E(y) + p.Before(y, 14)) / 2;
        a.Button(TouchPage.Band(Lean(p, 8), y => Middle(y) - 2, foot - 54, foot), "Whole box", "select", whole, all ? TouchLook.Lit : TouchLook.Cold);
        a.Button(TouchPage.Band(y => Middle(y) + 2, y => p.Before(y, 14), foot - 54, foot), "None", "px_deselect", none, marks.Count == 0 ? TouchLook.Off : TouchLook.Cold);
    });

    /// <summary>Who makes room for the group that is held, and where each one goes.</summary>
    /// <param name="swap">Puts the group there; null while a finger holds it.</param>
    internal void TouchTrades(TouchArt a, SaveScene s, string title, Action? swap) => On(a, () =>
    {
        var (p, t) = (a.P, DialTone.Current);
        a.Panel(58);
        a.NamePlate(title, p.Card + 14, p.Before(20, 20) - p.Card);
        var foot = p.Height - 20 - (swap is null ? 0 : 60);
        var most = Math.Max(1, (int)((foot - 66) / 44));
        var rows = s.Trades.Count <= most ? s.Trades.Count : most - 1;
        for (var i = 0; i < rows; i++)
        {
            var y = 86 + i * 44f;
            var trade = s.Trades[i];
            var x = p.Card + 14 + p.E(y);
            Mon(a.A, trade.Who, x + 20, y, Grain(p), s.Bdsp);
            a.A.Text(ChipArt.Fit(trade.Name, p.Before(y, 14) - x - 48), x + 48, y - 8, t.Rim);
            a.A.Text(ChipArt.Fit(trade.To, p.Before(y, 14) - x - 48), x + 48, y + 8, TouchArt.Soft);
        }
        if (rows < s.Trades.Count) a.A.Text($"And {s.Trades.Count - rows} more", p.Card + 62 + p.E(86 + rows * 44), 86 + rows * 44, TouchArt.Soft);
        if (swap is not null) a.Button(TouchPage.Band(Lean(p, 10), y => p.Before(y, 14), p.Height - 74, p.Height - 20), "Swap", null, swap, TouchLook.Lit, 24);
    });

    // ── A page of the menu ─────────────────────────────────────────────────

    /// <param name="aimed">A pad's cursor stands on the menu's row.</param>
    internal static void TouchMenu(TouchArt a, DialMenu menu, string title, bool aimed, Action<int> take)
    {
        var (p, rows) = (a.P, menu.Sheet.Rows);
        var one = rows.Count <= 4;
        var lines = one ? rows.Count : (rows.Count + 1) / 2;
        // Four lines leave their name some air; more need the room.
        var top = lines <= 4 ? 58f : 44f;
        a.Panel(top);
        a.NamePlate(title, p.Card + 14, p.Before(20, 20) - p.Card);
        var y0 = top + (lines <= 4 ? 14 : 10);
        var tall = MathF.Min(one ? 54 : 60 + MathF.Min(16, (p.Height - 360) / 6), (p.Height - 14 - y0 - 4 * (lines - 1)) / lines);
        for (var i = 0; i < rows.Count; i++)
        {
            var (row, index) = (rows[i], i);
            var y = y0 + (one ? i : i / 2) * (tall + 4);
            float Left(float v) => p.Card + 12 + p.E(v);
            float Right(float v) => p.Before(v, 14);
            float Edge(float v, int k) => one ? k == 0 ? Left(v) : Right(v) : k switch { 0 => Left(v), 2 => Right(v), _ => (Left(v) + Right(v)) / 2 };
            var second = !one && i % 2 == 1;
            var shape = TouchPage.Band(v => Edge(v, second ? 1 : 0) + (second ? 2 : 0), v => Edge(v, one || second ? 2 : 1) - (one || second ? 0 : 2), y, y + tall);
            var look = row.Off ? TouchLook.Off : aimed && i == menu.Row ? TouchLook.Lit : row.Bad ? TouchLook.Red : TouchLook.Cold;
            MenuPlate(a, shape, y + tall / 2, row, look, one);
            // Off, it still says why.
            a.Hit(shape, () => take(index), new TouchSpot(TouchOver.Act, i));
        }
    }

    private static void MenuPlate(TouchArt a, DialPoint[] shape, float y, DialRow row, TouchLook look, bool wide)
    {
        a.A.Plate(shape, TouchArt.PlateOf(look), shadow: look == TouchLook.Lit);
        var (left, right) = TouchArt.Across(shape, y);
        var ink = TouchArt.InkOf(look);
        var shade = look == TouchLook.Lit ? Under : DialTone.Current.Shade;
        var x = left + 29;
        Icon(a.A, row.Icon, left + 16, y, ink, 1);
        // What comes of it, where a line has the room to say so.
        var told = row.Why.Length > 0 ? row.Why : row.Told is { Length: > 0 } then ? char.ToUpperInvariant(then[0]) + then[1..] : "";
        var why = wide && told.Length > 0 ? TouchArt.Words(told, right - 7 - x, 2) : [];
        var words = TouchArt.Words(row.Name, right - 4 - x, why.Count > 0 ? 1 : 2);
        var at = y - (words.Count + why.Count - 1) * 7;
        foreach (var word in words) { a.A.Text(word, x, at, ink, shade: shade); at += 14; }
        foreach (var word in why) { a.A.Text(word, x, at, PksmPaint.Mix(ink, DialTone.Current.Panel, 0.25f), shade: shade); at += 14; }
    }
}
