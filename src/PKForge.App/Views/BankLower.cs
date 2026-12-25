using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>
/// The Bank's lower screen. Its first page is the Pokémon under the cursor: its type's beams come
/// down from the screen above and stand as its six stats, its moves under them. The second is
/// every box: a tap turns the Bank to it, or drops what is in hand there. The third is the full
/// summary, which the lower screen's own page hosts under these tabs.
/// </summary>
public sealed class BankLower(ISpriteService sprites, IBankService bank, Action<int> tapped) : ILowerPage
{
    public const int PokemonPage = 0, BoxesPage = 1, SummaryPage = 2;
    /// <summary>How far down the tabs reach, of the screen's 360.</summary>
    public const float TabsBottom = 34;
    private const string PageKey = "bank_lower_page";
    private static readonly string[] Names = ["Pokémon", "Boxes", "Summary"];
    private static readonly string[] StatNames = ["HP", "Atk", "Def", "SpA", "SpD", "Spe"];
    private const float PitchX = 77, PitchY = 53, FirstRow = 41;

    private readonly ChipLayer _ground = new();
    private readonly ChipLayer _mon = new();
    private readonly Dictionary<int, (int Sign, BankOverviewCard Card)> _cards = [];
    private ChipMinis? _minis;
    private ChipPage? _page;
    private IReadOnlyList<ChipHit> _hits = [];

    private MonSummary? _summary;
    private bool _nobody = true;
    private int _box;
    private IReadOnlyList<BankEntry> _hand = [];
    private ILookup<int, BankEntry>? _entries;
    private int? _beforeCarry;
    private float _scroll;
    private int _followed = -1;
    private (float Y, float Scroll, bool Dragged)? _press;

    /// <summary>It shows something else now: paint again.</summary>
    public event Action? Changed;

    public int Page { get; private set; } = Math.Clamp(Preferences.Default.Get(PageKey, 0), 0, Names.Length - 1);

    /// <summary>What the Bank has under its cursor and in hand, and the box it is at.</summary>
    public void Show(MonSummary? summary, bool nobody, int box, IReadOnlyList<BankEntry> hand)
    {
        // While the next Pokémon is read, the last one stays rather than an empty page.
        if (summary is null && !nobody) summary = _summary;
        var same = ReferenceEquals(summary, _summary) && nobody == _nobody && box == _box && hand.Select(e => e.Id).SequenceEqual(_hand.Select(e => e.Id));
        if (same) return;
        // Something in hand wants a box: they come up, and the page from before returns after.
        if (hand.Count > 0 && _hand.Count == 0) (_beforeCarry, Page) = (Page, BoxesPage);
        else if (hand.Count == 0 && _hand.Count > 0 && _beforeCarry is { } before) (_beforeCarry, Page) = (null, before);
        (_summary, _nobody, _box, _hand) = (summary, nobody, box, [.. hand]);
        Changed?.Invoke();
    }

    /// <summary>The Bank's Pokémon moved, or a box changed its look.</summary>
    public void Refresh()
    {
        _entries = null;
        Changed?.Invoke();
    }

    /// <summary>The Bank is left: its pictures go too.</summary>
    internal void Free()
    {
        _ground.Free();
        _mon.Free();
        _minis?.Dispose();
    }

    private void Redraw()
    {
        _mon.Drop();
        MainThread.BeginInvokeOnMainThread(() => Changed?.Invoke());
    }

    // ── Touch ──────────────────────────────────────────────────────────────

    public void Touch(SKTouchEventArgs args)
    {
        args.Handled = true;
        if (_page is not { } page) return;
        var at = page.ToArt(args.Location);
        switch (args.ActionType)
        {
            case SKTouchAction.Pressed:
                _press = (at.Y, _scroll, false);
                break;
            case SKTouchAction.Moved when _press is { } press && Page == BoxesPage:
                if (!press.Dragged && MathF.Abs(at.Y - press.Y) < 8) break;
                _press = press with { Dragged = true };
                Scroll(press.Scroll - (at.Y - press.Y));
                break;
            case SKTouchAction.Released:
                var dragged = _press?.Dragged != false;
                _press = null;
                if (dragged) break;
                var slack = Page == BoxesPage ? 2 : 0;
                foreach (var hit in _hits)
                {
                    if (!hit.Contains(at.X, at.Y, slack)) continue;
                    if (hit.Kind == "box") tapped(hit.Index);
                    else Turn(hit.Index);
                    break;
                }
                break;
            case SKTouchAction.Cancelled:
                _press = null;
                break;
        }
    }

    private void Turn(int page)
    {
        if (page == Page) return;
        Page = page;
        _beforeCarry = null; // the player chose: it stays
        Preferences.Default.Set(PageKey, page);
        Changed?.Invoke();
    }

    private float MostScroll(ChipPage page) => MathF.Max(0, FirstRow + (bank.BoxCount + 4) / 5 * PitchY - 360 - page.Spare);

    private void Scroll(float to)
    {
        to = _page is { } page ? Math.Clamp(to, 0, MostScroll(page)) : 0;
        if (MathF.Abs(to - _scroll) < 0.3f) return;
        _scroll = to;
        Changed?.Invoke();
    }

    // ── Paint ──────────────────────────────────────────────────────────────

    public void Paint(SKCanvas canvas, SKImageInfo info)
    {
        var page = _page = ChipPage.Lower(info);
        var whole = new SKRectI(0, 0, info.Width, info.Height);
        _ground.Draw(canvas, info, page, whole, 0, a => a.Ground());
        if (Page == PokemonPage) _mon.Draw(canvas, info, page, whole, (_summary, _nobody), Pokemon);
        canvas.Save();
        page.Enter(canvas);
        var art = new ChipArt(canvas, page);
        Tabs(art);
        if (Page == BoxesPage) Boxes(art);
        _hits = [.. art.Hits];
        canvas.Restore();
    }

    private void Tabs(ChipArt a)
    {
        var t = a.T;
        var top = -a.Page.Spare;
        var x = 0f;
        for (var i = 0; i < Names.Length; i++)
        {
            var on = i == Page;
            var w = ChipArt.Measure(Names[i]) + 30;
            var (y0, y1) = on ? (6f, 32f) : (10f, 30f);
            float K(float y) => (32 - y) / 3;
            var left = i == 0 ? -20 : x;
            SKPoint P(float px, float y) => new(px + K(y), y + top);
            a.Poly(on ? t.On : t.Plate, P(left, y0), P(x + w, y0), P(x + w, y1), P(left, y1));
            a.Poly(on ? t.OnLight : t.Lit, P(left, y0), P(x + w, y0), P(x + w, y0 + 1), P(left, y0 + 1));
            if (on) a.Poly(t.OnDark, P(left, y1 - 4), P(x + w, y1 - 4), P(x + w, y1), P(left, y1));
            a.Text(Names[i], x + w / 2 + 4, (on ? 18 : 20) + top, on ? t.OnInk : t.Soft, align: SKTextAlign.Center);
            a.Hits.Add(new ChipHit("tab", i, x + 10, x + w + 10, top, (TouchMode.On ? 42 : 34) + top));
            x += w + 5;
        }
        var right = a.Page.Width - 9;
        if (Page != BoxesPage) return;
        if (_hand.Count == 0)
        {
            a.Text($"{bank.BoxCount * IBankService.SlotsPerBox - bank.Count} free", right, 19 + top, t.Soft, align: SKTextAlign.Right);
            return;
        }
        var text = $"Carrying {_hand.Count}";
        a.Text(text, right, 19 + top, align: SKTextAlign.Right);
        var room = right - ChipArt.Measure(text) - 8 - x - 12;
        var icons = Math.Min(_hand.Count, Math.Max(0, (int)(room / 25)));
        for (var i = 0; i < icons; i++)
            BankChip.Icon(a, _hand[i].Info.Look, null, false, right - ChipArt.Measure(text) - 8 - (icons - i) * 25 + 12, 27 + top, 2, sprites, Redraw);
    }

    // ── The Pokémon ────────────────────────────────────────────────────────

    private void Pokemon(ChipArt a)
    {
        var (page, t) = (a.Page, a.T);
        if (_nobody || _summary is not { } s)
        {
            if (_nobody) a.Text("An empty space.", 16, 52, t.Soft);
            return;
        }
        var wide = (page.Width - 413) / 2;
        const float floor = 189, top = 66, width = 40, pitch = 62;
        if (s.Stats.Count >= 6)
        {
            var best = MathF.Max(1, s.Stats.Take(6).Max());
            var known = s.EVs.Count >= 6 && s.IVs.Count >= 6;
            var type = InfoKit.TypeColor(s.Types.Count > 0 ? s.Types[0] : 0).ToSKColor();
            var dark = PksmPaint.Mix(t.Page, t.Plate, 0.75f);
            SKColor[] levels = [ChipBeams.Tint(type, 0.3f), ChipBeams.Tint(type, 0.55f), ChipBeams.Tint(type, 0.8f), ChipBeams.Tint(type, 1)];
            for (var i = 0; i < 6; i++)
            {
                var x = 11 + wide + i * pitch;
                float K(float y) => (floor - y) / 3;
                a.Poly(dark, new(x + K(top), top), new(x + width + K(top), top), new(x + width, floor), new(x, floor));
                var y0 = floor - MathF.Max(3, ChipArt.Round((floor - top) * s.Stats[i] / best));
                ChipBeams.Column(a, x, width, y0, top, floor, levels);
            }
            for (var i = 0; i < 6; i++)
            {
                var x = 11 + wide + i * pitch;
                var y0 = floor - MathF.Max(3, ChipArt.Round((floor - top) * s.Stats[i] / best));
                float K(float y) => (floor - y) / 3;
                var (up, down) = (s.NatureUp == i && s.NatureUp != s.NatureDown, s.NatureDown == i && s.NatureUp != s.NatureDown);
                var cap = up ? t.On : down ? t.Soft : PksmPaint.Mix(type, t.Light ? SKColors.Black : SKColors.White, 0.35f);
                a.Poly(cap, new(x + K(y0), y0), new(x + width + K(y0), y0), new(x + width + K(y0 + 2), y0 + 2), new(x + K(y0 + 2), y0 + 2));
                var middle = MathF.Min(up || down ? page.Width - 21 : page.Width - 18, x + width / 2 + K(y0) + 3);
                a.Text($"{s.Stats[i]}", middle, y0 - 13, size: 24, align: SKTextAlign.Center);
                if (up || down)
                {
                    var (ax, ay) = (ChipArt.Round(middle + ChipArt.Measure($"{s.Stats[i]}", 24) / 2 + 5), y0 - 15);
                    for (var j = 0; j < 4; j++)
                    {
                        var row = ay + (up ? j : 3 - j);
                        a.Rect(ax - j, row, ax + j + 1, row + 1, up ? t.Keys : t.Soft);
                    }
                }
                a.Text(StatNames[i], x + width / 2 - 3, floor + 10, align: SKTextAlign.Center);
                if (!known) continue;
                a.Text($"{(s.ClassicTraining ? "DV" : "IV")} {s.IVs[i]}", x + width / 2 - 7, floor + 25, s.IVs[i] >= s.Caps.IvMax ? t.Ink : t.Soft, align: SKTextAlign.Center);
                a.Text(s.ClassicTraining ? $"{s.EVs[i]}" : $"EV {s.EVs[i]}", x + width / 2 - 11, floor + 40, s.EVs[i] > 0 ? t.Ink : t.Soft, align: SKTextAlign.Center);
            }
            a.Text($"Total {s.Stats.Take(6).Sum()}", page.Width - 9, 13, align: SKTextAlign.Right);
            if (known && !s.ClassicTraining) a.Text($"EV {s.EVs.Take(6).Sum()} / 510", page.Width - 9, 27, t.Soft, align: SKTextAlign.Right);
        }
        for (var i = 0; i < 4; i++)
        {
            const float w = 180, h = 46;
            var y = 250 + i / 2 * 53f;
            var x = 25 + wide + i % 2 * 197;
            a.Cut(x, x + w, y, y + h, 8, t.Plate);
            if (i >= s.Moves.Count || s.Moves[i] is not { Id: > 0 } move) { a.Slab(x, x + w, y, y + 1, t.Mid); continue; }
            BankChip.MoveHead(a, x, w, y, move.Type, move.Power > 1 ? $"Power {move.Power}" : null, $"PP {move.PP}/{move.MaxPP}");
            var large = ChipArt.Measure(move.Name, 24) <= w - 16;
            a.Text(ChipArt.Fit(move.Name, w - 16, large ? 24 : 12), x - 3, y + 32, size: large ? 24 : 12);
        }
    }

    // ── The boxes ──────────────────────────────────────────────────────────

    private void Boxes(ChipArt a)
    {
        var page = a.Page;
        _minis ??= new ChipMinis(Redraw);
        _entries ??= bank.GetAll().ToLookup(e => e.Box);
        var hand = _hand.Select(e => e.Id).ToHashSet();
        var wide = (page.Width - 413) / 2;
        var top = TabsBottom - page.Spare;
        if (_followed != _box)
        {
            // The Bank turned to another box: it comes into view.
            _followed = _box;
            var row = _box / 5 * PitchY;
            var room = 360 + page.Spare - FirstRow - PitchY;
            _scroll = Math.Clamp(Math.Clamp(_scroll, row - room, row), 0, MostScroll(page));
        }
        SKPoint At(int box) => new(22 + wide + box % 5 * PitchX, ChipArt.Round(FirstRow + box / 5 * PitchY - _scroll));
        a.Canvas.Save();
        a.Canvas.ClipRect(new SKRect(-1, top, page.Width + 1, 361 + page.Spare));
        var from = a.Hits.Count;
        for (var pass = 0; pass < 2; pass++)
        {
            for (var box = 0; box < bank.BoxCount; box++)
            {
                var at = At(box);
                if (at.Y < top - PitchY || at.Y > 362 + page.Spare) continue;
                // Numbers and corners go over the neighbours.
                if (pass == 1) { ChipMinis.Number(a, box, at, box == _box); continue; }
                var here = _entries[box].Where(e => !hand.Contains(e.Id) && (uint)e.Slot < IBankService.SlotsPerBox).ToList();
                _minis.Draw(a, Card(box, here), at, _hand.Count > 0 && !Takes(box, here.Count));
                a.Hits.Add(new ChipHit("box", box, at.X + ChipMinis.Height / 6, at.X + ChipMinis.Width + ChipMinis.Height / 6, at.Y, at.Y + ChipMinis.Height));
            }
            if (pass == 0 && At(_box) is var on) a.Corners(on.X, on.X + ChipMinis.Width, on.Y, on.Y + ChipMinis.Height, 12);
        }
        a.Canvas.Restore();
        // Under the tabs nothing of a scrolled box can be tapped.
        for (var i = from; i < a.Hits.Count; i++) a.Hits[i] = a.Hits[i] with { Top = MathF.Max(a.Hits[i].Top, top) };
    }

    private bool Takes(int box, int held) => !bank.LockedBoxes.Contains(box) && held + _hand.Count <= IBankService.SlotsPerBox;

    private BankOverviewCard Card(int box, List<BankEntry> mons)
    {
        var hash = new HashCode();
        hash.Add(BankBoxArt.Of(box));
        foreach (var e in mons) { hash.Add(e.Slot); hash.Add(e.Info.Look); }
        var sign = hash.ToHashCode();
        if (_cards.TryGetValue(box, out var known) && known.Sign == sign) return known.Card;
        var complete = true;
        var card = ChipMinis.Card(sprites, Redraw, box, mons.Select(e => (e.Slot, e.Info.Look)), bank.LockedBoxes.Contains(box), ref complete);
        if (complete) _cards[box] = (sign, card);
        return card;
    }
}
