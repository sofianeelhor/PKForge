using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;
using static PKForge.App.Views.GiftInk;

namespace PKForge.App.Views;

// Each page of Mystery Gift for two thumbs: what stands around its ribbon, and the pages that are no ribbon of gifts.
internal sealed partial class MysteryGiftPage
{
    // ── The way in ─────────────────────────────────────────────────────────

    private void AroundMenu(GiftCloth g)
    {
        g.On(GiftPlane.Lean);
        var (over, under) = (KnotV - KnotTall / 2, KnotV + KnotTall / 2);
        var (top, foot) = (Above(g), Below(g));
        void Corner(int k, float x0, float x1, float v0, float v1) => Answer(new SKRect(x0, v0, x1, v1), () => { (_corner, _told) = (k, null); OpenCorner(); });
        float X(float v) => Knot(g, v);
        Corner(0, X((top + over) / 2) + KnotWide, g.W + 60, top, over);
        Corner(1, X((under + foot) / 2) + KnotWide, g.W + 60, under, foot);
        Corner(2, -60, X((top + over) / 2), top, over);
        Corner(3, -60, X((under + foot) / 2), under, foot);
        var (v, right) = (102 - g.Down, g.W - 120);
        if (_writes) Tool(g, right, 108, v, "px_file", "Card file", CanKeep ? () => _ = FromFileAsync() : null);
        Tool(g, _writes ? right - 107 : right, _writes ? 102 : 108, v, "art_search", "Search", () => _ = SearchMenuAsync());
        TouchTitle(g);
        if (_told is null) return;
        var (one, two) = GiftCloth.Two(_told, 176);
        g.Text(62, 50, one, Pink);
        g.Text(62, 64, two, Pink);
    }

    // ── Every generation ───────────────────────────────────────────────────

    private void TouchGenerations(GiftCloth g, float grown)
    {
        const float wide = 98;
        var top = 161 - g.Down * 0.3f;
        Ground(g, _groundNow);
        g.On(GiftPlane.Lean);
        var most = Math.Max(1, _events.Values.DefaultIfEmpty(1).Max());
        var mine = FromHome ? null : _profile?.Generation;
        for (var n = 0; n < 6; n++)
        {
            var generation = AllGenerations[n];
            var count = _events.GetValueOrDefault(generation);
            // The save's own is the white one.
            var lit = generation == mine;
            var x0 = 46 + Wider(g) / 2 + n * 121;
            var full = 70 + g.Down * 0.4f + (109f + g.Down * 0.6f) * count / most;
            var foot = top + full * Ease(Math.Clamp(grown * 1.5f - 0.1f * n, 0, 1));
            float X(float v) => x0 + (v - top) * GiftCloth.Slope;
            g.On(GiftPlane.Lean);
            var cloth = lit ? Cloth : Dyes[n % 5];
            var area = new SKRect(X((top + foot) / 2) - 8, top - 38, X((top + foot) / 2) + wide + 8, foot + 22);
            if (Pressed(g, area)) cloth = Mix(cloth, lit ? Seam : White, 0.25f);
            SKPoint[] shape = [P(X(top), top), P(X(top) + wide, top), P(X(foot) + wide, foot), P(X(foot - 14) + wide / 2, foot - 14), P(X(foot), foot)];
            g.Poly(Dark.WithAlpha(120), [.. shape.Select(p => P(p.X + 4, p.Y + 5))]);
            g.Poly(cloth, shape);
            g.Stitches(lit ? Seam : Mix(cloth, White, 0.3f), path =>
            {
                for (var v = top + 3; v < foot - 6; v += 6)
                    foreach (var o in new[] { 4, wide - 5 }) path.AddRect(SKRect.Create(X(v) + o, v, 1, 3));
            });
            g.Rect(x0 - 3, top - 34, x0 + wide + 3, top, lit ? GiftInk.Ink : Mix(cloth, Dark, 0.55f));
            g.Text(x0 + 6, top - 17, $"Gen {generation}", White);
            g.Text(x0 + wide - 4, top - 17, $"{count}", Soft, align: SKTextAlign.Right);
            g.Text(X(foot) + wide / 2, foot + 12, GamesByGeneration[n], lit ? White : Soft, align: SKTextAlign.Center);
            if (_byPad && generation == _generation) Corners(g, X((top + foot) / 2) + wide / 2, (top + foot) / 2 - 12, wide + 20, foot - top + 58, Pink);
            Answer(area, () => { _generation = generation; Do(PadButton.A); });
            g.On(GiftPlane.Flat);
            var samples = SamplesOf(generation, g.Down > 0 ? 20 : 12);
            var k = 0;
            for (var v = top + 18; v < foot - 17 && k + 1 < samples.Count; v += 32)
                foreach (var o in new[] { 28, 71 })
                    Mini(g, samples[k++], X(v) + o, g.Y(X(v) + o, v));
        }
        g.On(GiftPlane.Lean);
        var x = g.W - 234;
        if (mine is { } own)
        {
            g.Text(x, Low(g, 380), $"Gen {own} lands in your save.", White);
            g.Text(x + 2, Low(g, 398), "The others go to the Bank.", Soft);
        }
        else g.Text(x, Low(g, 380), FromHome ? "To a game, or to the Bank." : "They go to the Bank.", White);
        Tool(g, g.W - 120, 108, 102 - g.Down, "art_search", "Search all", () => _ = SearchAsync(Everything));
        TouchTitle(g);
        About(g, "All gifts", Number(_events.Values.Sum()), "events");
    }

    // ── The database ───────────────────────────────────────────────────────

    private void AroundDatabase(GiftCloth g)
    {
        // A question on the white turn is answered there: the rest waits.
        var asks = _asking is not null;
        Action? If(Action act) => asks ? null : act;
        g.On(GiftPlane.Lean);
        var (nav, page, q) = (Nav(g), _shelf.Spool.Page, _shelf.Query);
        var second = 456 + Wider(g);
        if (q.Search.Length > 0)
        {
            var word = GiftCloth.Cut(q.Search, 130);
            var wide = GiftCloth.Wide(word) + 42;
            Tool(g, 48, wide, nav, "px_clear", word, If(() => Ask(_shelf.Query with { Search = "" })));
            g.Text(48 + wide + 10, nav - 7, Count(page.Items.Count, "gift"), White);
            g.Text(48 + wide + 11, nav + 8, $"of {Number(page.Total)}", Soft);
        }
        else if (page.Groups.Count > 1)
        {
            var name = Dated(page.Groups[_shelf.Spool.Turns[TurnOf(_shelf)].Group].Title);
            Chevrons(g, 48, nav, -1, If(() => NextGroup(-1)) ?? (static () => { }));
            Plate(g, 95, 154, nav, 42, GiftPlate.Lit, null);
            if (GiftCloth.Wide(name, 6) > 144) name = GiftArt.Initials(name);
            if (GiftCloth.Wide(name, 6) <= 144) g.Text(172, nav + 1, name, GiftInk.Ink, 6, SKTextAlign.Center);
            else
            {
                var (one, two) = GiftCloth.Two(name, 144);
                g.Text(172, two.Length > 0 ? nav - 7 : nav, one, GiftInk.Ink, align: SKTextAlign.Center);
                g.Text(173, nav + 8, two, GiftInk.Ink, align: SKTextAlign.Center);
            }
            Chevrons(g, 252, nav, 1, If(() => NextGroup(1)) ?? (static () => { }));
        }
        if (_shelf.Kind == ShelfKind.Received)
        {
            if (_history.Count > 0 && page.Total > 0) Tool(g, second - 27, 116, nav, "px_clear", "Clear marks", If(AskClearMarks));
        }
        else if (_shelf.Kind == ShelfKind.Own && !_picking) Tool(g, second, 89, nav, "art_gift", "All gifts", If(() => _ = OpenGenerationsAsync()));

        // Under the right thumb: what is asked of the ribbon.
        var v = Low(g, 385);
        var x = Cross(g, v) + 12;
        if (_shelf.Kind == ShelfKind.Received) { if (_shelf.All.Count > 0) Tool(g, x, 184, v, "art_search", "Search", If(() => _ = SearchAsync())); }
        else
        {
            Tool(g, x, 90, v, "art_search", "Search", If(() => _ = SearchAsync()));
            var on = q.ActiveFilterCount;
            Tool(g, x + 93, 91, v, "px_filter", on == 0 ? "Filters" : Count(on, "filter"), If(OpenFilters));
        }

        if (_picking) About(g, "Pick a card to keep in the save", room: second - 236);
        else About(g, _shelf.Kind switch
        {
            ShelfKind.Received => "Received", ShelfKind.Generation => $"Gen {_shelf.Generation}", ShelfKind.Everything => "All gifts", _ => "",
        }, room: 200);
    }

    // ── A question on the white turn ───────────────────────────────────────

    /// <summary>What would be lost at the left, what keeps it nearest to the resting thumb.</summary>
    private void TouchAsk(GiftCloth g, float v, Question ask)
    {
        var x = Cross(g, v) - 141;
        var room = x - 121 - 70;
        var size = GiftCloth.Wide(ask.Asked, 6) <= room ? 6 : 3;
        g.Text(62, ask.Says.Length > 0 ? v - 8 : v, GiftCloth.Cut(ask.Asked, room, size), GiftInk.Ink, size);
        g.Text(63, v + 13, GiftCloth.Cut(ask.Says, room), Level);
        Tool(g, x - 121, 118, v, "px_delete", ask.Yes_, () => { _asking = null; ask.Yes(); }, GiftPlate.Red, 44);
        Tool(g, x, 118, v, "px_back", ask.No, () => { _asking = null; MenuSounds.Play(MenuSound.Cancel); }, GiftPlate.Dark, 44);
    }

    // ── A card ─────────────────────────────────────────────────────────────

    private Action? Touching(Act act) => !act.On ? null : Settled(() =>
    {
        _told = null;
        act.Run();
    });

    // The page's main act, under the right thumb; the others lie on the white turn beside it.
    private Act? MainOf(List<Act> acts) => _exporting || acts.Count == 0 || acts[0].Does == "Export" ? null : acts[0];

    private void TouchActs(GiftCloth g, float v, List<Act> acts, int lit)
    {
        var side = acts.Where(a => a != MainOf(acts)).OrderBy(a => !_exporting && a.Does == "To Bank").ToList();
        var x = Cross(g, v) - 141;
        for (var i = side.Count - 1; i >= 0; i--, x -= 121)
        {
            var act = side[i];
            Tool(g, x, 118, v, act.Does switch { "Export" => "art_export", "To Bank" => "pkf_bank", "Wonder Card" => "art_card", _ => "px_ball" }, act.Does, Touching(act), act.On ? GiftPlate.Dark : GiftPlate.Faint, 44);
            if (_byPad && acts[Math.Clamp(lit, 0, acts.Count - 1)] == act) Corners(g, x + 59, v, 122, 48, Hot);
        }
        var gift = _open ?? Current!;
        var room = x + 121 - 70;
        if (_told is null && _exporting) { g.Text(62, v, "Export as", GiftInk.Ink, 6); return; }
        // What just happened takes the place of the card's title; an item's title is its name already.
        var says = _told ?? (IsItem(gift) ? Landing(gift) : gift.Title);
        var (one, two) = GiftCloth.Two(says, room);
        var ink = _told is null ? GiftInk.Ink : Hot;
        var printed = _told is null && !IsItem(gift) ? GiftCloth.Cut(Printed(gift), room) : "";
        if (two.Length > 0 && printed.Length > 0)
        {
            g.Text(61, v - 14, one, ink);
            g.Text(62, v, two, ink);
            g.Text(63, v + 14, printed, Level);
            return;
        }
        g.Text(62, two.Length + printed.Length > 0 ? v - 7 : v, one, ink);
        g.Text(63, v + 9, two.Length > 0 ? two : printed, two.Length > 0 ? ink : Level);
    }

    private void AroundCard(GiftCloth g)
    {
        g.On(GiftPlane.Lean);
        var gift = _open ?? Current!;
        var variants = Current?.Variants ?? [];
        var nav = Nav(g);
        // Said when they don't all lie there.
        var which = "";
        if (variants.Count > 1)
        {
            var order = variants.OrderBy(t => t.LanguageTag is { } tag && Array.IndexOf(LanguageOrder, tag) is var place and >= 0 ? place : 99).ToArray();
            var chosen = Math.Max(0, Array.FindIndex(order, t => t.Gift.Id == gift.Gift.Id));
            var name = order[chosen].LanguageTag is { } said ? GiftLanguages.DisplayName(said) : "Wonder Card";
            var first = FlagOf(order[chosen].LanguageTag ?? "") is null ? 0 : 40;
            var open = Math.Min(118, Math.Max(108, GiftCloth.Wide(name) + first + 18));
            // Nine languages still find room before the crossing, none narrower than a finger.
            var end = Cross(g, nav) - 4;
            var step = Math.Min(55, (end - 48 - open - 3) / (order.Length - 1));
            // Past that, those around the chosen one.
            var many = step < 45 ? (int)((end - 48 - open - 3) / 45) : order.Length - 1;
            if (many < order.Length - 1) which = $"{chosen + 1} of {order.Length}";
            step = Math.Max(45, step);
            var from = Math.Clamp(chosen - many / 2, 0, order.Length - 1 - many);
            var x = 48f;
            for (var i = from; i <= from + many; i++)
            {
                var (one, on) = (order[i], i == chosen);
                var wide = on ? open : step - 3;
                Plate(g, x, wide, nav, 42, on ? GiftPlate.Lit : GiftPlate.Cold, on ? null : () => (_open, _told) = (one, null));
                var flag = FlagOf(one.LanguageTag ?? "");
                if (flag is not null) g.Detailed(flag, on ? x + 24 : x + wide / 2, nav, 26);
                if (on) g.Text(x + 6 + first, nav, GiftCloth.Cut(name, wide - first - 10), GiftInk.Ink);
                else if (flag is null) g.Text(x + wide / 2, nav, one.LanguageTag ?? "Any", White, align: SKTextAlign.Center);
                x += wide + 3;
            }
        }
        var acts = Acts();
        if (MainOf(acts) is { } main)
        {
            var under = !main.On || main.Does is "To a game" ? main.Does == "To Bank" ? "Hardcore mode is on" : Landing(gift)
                : main.Does == "Add to save" ? "With the delivery person"
                : gift.Gift.Details?.Opens is { Length: > 0 } opens && main.Does == "Receive" ? $"Opens {opens}"
                : main.Does != "Receive" ? "" : _place is { Box: >= 0 } place ? $"in {Box}, slot {place.Slot + 1}" : "in your party";
            Main(g, main.Does switch { "To Bank" => "pkf_bank", "To a game" => "px_game", _ => "px_import" }, main.Does, under, Touching(main));
            if (_byPad && _act == 0) Corners(g, Cross(g, Low(g, MainV)) + 104, Low(g, MainV), 192, 56, Pink);
        }
        var word = variants.Count > 1 ? "" : gift.Gift.Details?.Opens is { Length: > 0 } ? "Mission card" : IsItem(gift) ? "Item card" : gift.LanguageTag is { } tag ? GiftLanguages.DisplayName(tag) : "Wonder Card";
        var (told, _) = (_told, _told = null);
        var foreign = gift.Compatible ? "" : "Not your save's";
        About(g, word, which.Length > 0 ? which : foreign, which.Length > 0 ? foreign : "", room: variants.Count > 1 ? 150 : 230);
        _told = told;
    }

    /// <summary>What was received is told: under the right thumb, though a touch anywhere will do.</summary>
    private void TouchDone(GiftCloth g)
    {
        g.On(GiftPlane.Lean);
        var v = Low(g, MainV);
        Plate(g, g.W - 122, 116, v, 46, GiftPlate.Lit, () => Do(PadButton.A));
        g.Text(g.W - 64, v + 1, "OK", GiftInk.Ink, 6, SKTextAlign.Center);
    }

    private static readonly float[] TouchColumns = [66, 226, 390];
    private (int Species, BaseStats? Stats) _stats;

    private BaseStats? StatsOf(WonderCardEntry e)
    {
        if (IsItem(e) || e.Gift.Species <= 0) return null;
        if (_stats.Species == e.Gift.Species) return _stats.Stats;
        BaseStats? stats = null;
        try { stats = SourceOf(e).GetBaseStats(e.Gift.Species); }
        catch (Exception error) when (error is not OutOfMemoryException) { /* the rest of the card still shows */ }
        return (_stats = (e.Gift.Species, stats)).Stats;
    }

    /// <summary>The card's facts on the turns around the white one, two over it on a phone.</summary>
    private Func<int, Back?> TouchBackOf(WonderCardEntry e)
    {
        var d = e.Gift.Details ?? new EventGiftDetails();
        Back Facts(params (string Name, string Value)[] facts)
        {
            var shown = facts.Where(f => f.Value.Length > 0).ToArray();
            return (g, v) =>
            {
                for (var i = 0; i < shown.Length; i++)
                {
                    var x = g.Text(TouchColumns[i], v, shown[i].Name, Soft) + 7;
                    // The last one has the rest of the turn to itself.
                    var end = i == shown.Length - 1 ? Cross(g, v) - 8 : TouchColumns[i + 1] - 8;
                    var value = GiftCloth.Wide(shown[i].Value) > end - x ? GiftArt.Initials(shown[i].Value) : shown[i].Value;
                    g.Text(x, v, GiftCloth.Cut(value, end - x), White);
                }
            };
        }
        var card = ("Card", NumberOf(e));
        var games = ("Games", GiftArt.GamesName(e.Source?.Games ?? ""));
        Back blank = (_, _) => { };
        if (IsItem(e))
        {
            Back Goods(int from) => (g, v) =>
            {
                for (var i = 0; i < 3 && from + i < d.Items.Count; i++)
                {
                    var (item, x) = (d.Items[from + i], TouchColumns[i]);
                    if (ItemOf(item.Name) is { } art) g.Picture(art.Image, art.Drawn, x + 6, v, 1);
                    var many = $"×{item.Quantity}";
                    x = g.Text(x + 24, v, GiftCloth.Cut(item.Name, 122 - GiftCloth.Wide(many)), White);
                    g.Text(x + 6, v, many, Soft);
                }
            };
            return j => j switch { -2 => Facts(card, ("Given", Given(e)), games), -1 => Goods(0), 1 => Goods(3), 2 => Goods(6), _ => blank };
        }
        var series = e.Series is WonderCardAlbum.OtherEvents or "Items" ? "" : e.Series;
        return j => j switch
        {
            // A taller screen has a turn more for them.
            -3 => Facts(("Given", Given(e)), games),
            -2 => Facts(card, ("Event", series), ("Met", d.MetLocation)),
            -1 => Facts(("OT", d.OriginalTrainer.Length > 0 ? d.OriginalTrainer : "You"), ("ID", d.TrainerId.Length > 0 ? d.TrainerId : "Yours"), ("Level", d.IsEgg ? "" : $"{e.Gift.Level}")),
            1 => (g, v) =>
            {
                for (var i = 0; i < Math.Min(4, d.Moves.Count); i++) MoveLine(g, 66 + i * 122, v, d.Moves[i], TypeOfMove(d, i), Dark, i == 3 ? Cross(g, v) - 450 : 104);
            },
            2 => (g, v) =>
            {
                if (StatsOf(e) is not { } stats) return;
                g.Text(66, v, "Base stats", White);
                foreach (var (i, (name, value)) in new[] { ("HP", stats.Hp), ("Atk", stats.Atk), ("Def", stats.Def), ("SpA", stats.SpA), ("SpD", stats.SpD), ("Spe", stats.Spe) }.Index())
                    g.Text(g.Text(150 + i * 68, v, name, Soft) + 6, v, $"{value}", White);
            },
            _ => blank,
        };
    }

    // ── The filters: each turn is one, with all it can be ──────────────────

    /// <summary>The ribbon narrows to its edges and widens again showing what is asked of it.</summary>
    private void TurnTouchFilters(GiftCloth g, float u)
    {
        if (u < 0.5f) Scene(g, _shelf.Spool, TurnOf(_shelf), Browsing() with { Facts = false, Mon = 0, Live = false, Own = 1 - 1.8f * u, Flip = _ => 1 - 2 * u, Around = null });
        else TouchFilters(g, 2 * u - 1);
    }

    private void TouchFilters(GiftCloth g, float open)
    {
        var (q, page) = (_shelf.Query, _shelf.Spool.Page);
        Ground(g, _groundNow);
        g.On(GiftPlane.Lean);
        // Six turns share the height, whatever the screen's.
        var pitch = 48 + g.Down / 3;
        var tall = pitch - 6;
        var (first, end) = (NavV - g.Down * 0.72f, 546 + Wider(g));
        for (var j = -1; j < 8; j++)
        {
            var (a, b) = (first + pitch * j, first + pitch * (j + 1));
            g.Poly(Mix(Dyes[Math.Max(0, j) % 5], Dark, 0.66f), P(g.W + 6, a - 19), P(g.W + 6, a + 19), P(0, b + 15), P(0, b - 15));
        }
        var filters = _byPad ? Filters() : null;
        var aimed = filters?[Math.Clamp(_filter, 0, filters.Count - 1)].Name;
        var row = 0;

        void Row(string name, int count, bool lit, Action<int, float, float, float, GiftPlate> tile)
        {
            var (v, dye) = (MathF.Round(first + pitch * row), Dyes[row % 5]);
            row++;
            g.On(GiftPlane.Lean);
            Band(g, 10, g.W + 6, v, (tall + 2) * Math.Max(0.06f, open), Mix(dye, Dark, 0.3f));
            if (open < 0.9f) return;
            g.Rect(10, v - tall / 2 - 1, 69, v + tall / 2 + 1, Mix(dye, Dark, 0.62f));
            g.Text(20, v, name, White);
            var wide = (end - 74) / count;
            for (var i = 0; i < count; i++) tile(i, 74 + i * wide, wide - 3, v, GiftPlate.Of(dye));
            if (lit) Corners(g, (74 + end) / 2, v, end - 66, tall + 6, White);
        }
        void Choice<T>(string name, string known, T now, IReadOnlyList<(T Value, string Word)> all, Func<T, WonderCardQuery> with) where T : struct, Enum => Row(name, all.Count, aimed == known, (i, x, wide, v, look) =>
        {
            var on = EqualityComparer<T>.Default.Equals(all[i].Value, now);
            Plate(g, x, wide, v, tall, on ? GiftPlate.Lit : look, on ? null : () => Ask(with(all[i].Value)));
            g.Text(x + wide / 2, v, all[i].Word, on ? GiftInk.Ink : White, align: SKTextAlign.Center);
        });
        void Words(float x, float v, float room, string text, SKColor ink)
        {
            var (one, two) = GiftCloth.Two(text, room);
            g.Text(x, two.Length > 0 ? v - 7 : v, one, ink);
            g.Text(x + 1, v + 8, two, ink);
        }

        Choice("Gifts", "Gifts", q.Kind, [(WonderCardKindFilter.All, "All"), (WonderCardKindFilter.Pokemon, "Pokémon"), (WonderCardKindFilter.Items, "Items")], k => _shelf.Query with { Kind = k });
        Choice("Status", "Status", q.Received, [(WonderCardReceivedFilter.Any, "Any"), (WonderCardReceivedFilter.NotReceived, "New"), (WonderCardReceivedFilter.Received, "Received")], r => _shelf.Query with { Received = r });
        var only = new List<(string Word, string Known, bool On, Func<WonderCardQuery> Turned)>();
        if (_shelf.Kind == ShelfKind.Own && _profile is not null) only.Add(("Fits this save", "Fits this save", q.CompatibleOnly, () => _shelf.Query with { CompatibleOnly = !_shelf.Query.CompatibleOnly }));
        only.Add(("Missing", "Missing only", q.MissingOnly, () => _shelf.Query with { MissingOnly = !_shelf.Query.MissingOnly, Missing = _missing }));
        only.Add(("Shiny", "Shiny only", q.ShinyOnly, () => _shelf.Query with { ShinyOnly = !_shelf.Query.ShinyOnly }));
        only.Add(("One per event", "One per event", q.OnePerEvent, () => _shelf.Query with { OnePerEvent = !_shelf.Query.OnePerEvent }));
        Row("Only", only.Count, false, (i, x, wide, v, look) =>
        {
            var one = only[i];
            Plate(g, x, wide, v, tall, look, () => Ask(one.Turned()));
            Words(x + 11, v, wide - 64, one.Word, White);
            Switch(g, x + wide - 7, v, one.On);
            if (aimed == one.Known) Corners(g, x + wide / 2, v, wide + 4, tall + 4, White);
        });
        var pick = new (string Word, string Value, Func<Task> Pick)[]
        {
            ("Pokémon", q.Species is { } species ? SpeciesName(species) : "Any", PickSpeciesAsync), ("Year", q.Year?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "Any", PickYearAsync),
            ("Language", q.Language is { } language ? GiftLanguages.DisplayName(language) : "Any", PickLanguageAsync), ("Event", q.Series ?? "Any", PickSeriesAsync),
        };
        Row("Pick", pick.Length, false, (i, x, wide, v, look) =>
        {
            Plate(g, x, wide, v, tall, look, () => _ = PickAsync(pick[i].Pick));
            g.Text(x + 11, v - 7, pick[i].Word, Soft);
            g.Text(x + 13, v + 8, GiftCloth.Cut(pick[i].Value, wide - 40), White);
            g.Symbol("px_next", x + wide - 14, v, Pale);
            if (aimed == pick[i].Word) Corners(g, x + wide / 2, v, wide + 4, tall + 4, White);
        });
        Choice("Sort", "Sort", q.Sort, [.. Enum.GetValues<WonderCardSort>().Select(s => (s, SortLabel(s)))], s => _shelf.Query with { Sort = s });
        // Generations only divide gifts of several.
        Choice("Group", "Group by", q.Grouping, [.. Enum.GetValues<WonderCardGrouping>().Where(w => _shelf.Kind == ShelfKind.Everything || w != WonderCardGrouping.Generation).Select(w => (w, GroupLabel(w)))], w => _shelf.Query with { Grouping = w });

        g.On(GiftPlane.Lean);
        var inset = (1 - open) * CrossWide / 2;
        Tall(g, v => Cross(g, v) + inset, Above(g), Below(g), [new(58, 22, 70)], CrossWide * open);
        if (open >= 0.9f)
        {
            float X(float v) => Cross(g, v);
            var v = 98 - g.Down;
            var x = X(v) + 12;
            Plate(g, x, 184, v, 42, GiftPlate.Cold, () => _ = SearchAsync());
            g.Symbol("art_search", x + 20, v, Pale);
            var said = g.Text(x + 35, v, "Search", White);
            g.Text(x + 172, v, GiftCloth.Cut(q.Search.Length > 0 ? q.Search : "Any word", x + 172 - said - 12), q.Search.Length > 0 ? White : Soft, align: SKTextAlign.Right);
            if (aimed == "Search") Corners(g, x + 92, v, 190, 48, White);
            var after = g.Text(X(163) + 14, 163, Number(page.Items.Count), White, 12) + 10;
            g.Text(Math.Max(X(155) + 72, after), 155, $"of {Number(page.Total)}", Soft);
            g.Text(Math.Max(X(171) + 72, after), 171, page.Total == 1 ? "gift" : "gifts", Soft);
            v = Low(g, 378);
            x = X(v) + 12;
            var clean = q.ActiveFilterCount == 0 && q.Search.Length == 0;
            Tool(g, x, 90, v, "px_clear", "Clear all", clean ? null : () => Ask(new WonderCardQuery { Sort = q.Sort, Grouping = q.Grouping, OnePerEvent = q.OnePerEvent, Missing = _missing }), tall: 46);
            Plate(g, x + 93, 91, v, 46, GiftPlate.Lit, () => Do(PadButton.B));
            g.Text(x + 139, v + 1, "Done", GiftInk.Ink, 6, SKTextAlign.Center);
            g.On(GiftPlane.Flat);
            for (var i = 0; i < Math.Min(6, page.Items.Count); i++)
            {
                v = 232 + i / 3 * 62 + g.Down * 0.2f;
                x = X(v) + 42 + i % 3 * 62;
                Sample(g, page.Items[i], x, g.Y(x, v));
            }
        }
        TouchTitle(g);
        About(g, "Filters");
    }

    /// <summary>One of the gifts left, no larger than its place.</summary>
    private void Sample(GiftCloth g, WonderCardEntry e, float x, float y)
    {
        const float side = 56;
        if (IsItem(e) || e.Gift.Details?.IsEgg == true || BigOf(LookOf(e.Gift)) is not { } art) { Mini(g, e, x, y); return; }
        var most = Math.Max(art.Drawn.Width, art.Drawn.Height);
        // Whole pixels, or every other one: the largest that fits.
        var k = art.Large || most > side ? 0.5f : 1;
        g.Picture(art.Image, art.Drawn, x, y, most * k > side ? side / most : k);
    }

    // ── In this save ───────────────────────────────────────────────────────

    private void TouchInSave(GiftCloth g, float away)
    {
        Ground(g, _groundNow);
        var card = Chosen;
        var entry = card is { Empty: false } ? EntryOf(card) : null;
        var (turns, here, _) = Ring;
        turns = Math.Max(1, turns);
        var pos = Spin + _pull;
        var near = (int)MathF.Round(pos);
        var shift = pos - near;
        var still = Math.Abs(pos) < 0.06f;
        var (dye, none) = (Dyes[1], new Look());
        float Off(int j) => (g.W + 40) * Ease(Math.Clamp(away * 1.5f - 0.1f * Math.Max(0, 3 - Math.Abs(j)), 0, 1));
        int Round(int turn) => ((here + turn) % turns + turns) % turns;
        if (still)
        {
            var down = 2 + (int)(g.Down / Pitch);
            var others = Math.Min(turns - 1, down - 1);
            var why = _writes && HardcoreMode.Blocks(SaveAction.InjectEvent, out var refused) ? refused : null;
            var state = _told ?? why ?? (card is null ? "" : card.Empty ? "" : StateOf(card));
            // A turn that holds no fact still shows its back.
            for (var j = 2 + Rise(g); j > 0; j--)
            {
                var facts = entry is null ? null : TouchBackOf(entry)(-j);
                if (facts is not null) Turn(g, null, 0, TurnAt(-j), TurnTall, 0, dye, none, false, false, Off(-j), 1, facts);
            }
            if (state.Length > 0) Turn(g, null, 0, TurnAt(others + 1), TurnTall, 0, dye, none, false, false, Off(others + 1), 1, (c, v) => c.Text(66, v, GiftCloth.Cut(state, Cross(c, v) - 74), White));
            for (var j = others; j > 0; j--) KeptTurn(g, Round(j), TurnAt(j), 0, Off(j), j);
        }
        else
        {
            var up = 2 + Rise(g);
            g.On(GiftPlane.Lean);
            g.Clip(new SKRect(-40, TurnAt(-up) - TurnTall / 2, g.W + 40, Below(g) + 60), () =>
            {
                foreach (var j in Enumerable.Range(-up - 1, up + 5).Where(j => j != 0 && (turns > 1 || near + j == 0)).OrderByDescending(j => Math.Abs(j - shift)))
                    KeptTurn(g, Round(near + j), TurnAt(j - shift), Math.Clamp(1 - Math.Abs(j - shift), 0, 1), 0, near + j);
            });
        }
        OwnRibbon(g, entry is null || !still ? [Mix(dye, Dark, 0.35f)] : Colours(entry));
        if (entry is not null && still) Portrait(g, entry, PortraitX(g), PortraitFeet(g, entry), alpha: 1 - away);
        KeptTurn(g, Round(near), TurnAt(-shift), Math.Clamp(1 - Math.Abs(shift), 0, 1), 0, near);
        if (still && entry is not null)
        {
            NameOn(g, entry, 1 - away);
            TouchUnder(g, entry, false);
        }
        else if (still)
        {
            g.On(GiftPlane.Lean);
            g.Text(Cross(g, Sel) + 12, Sel + 1, _cards.Count == 0 ? "No card" : "Empty", GiftInk.Ink, 6);
            if (card is not null) g.Text(Cross(g, Sel + 42) + 12, Sel + 42, $"Takes a {card.Format} card.", White);
        }
        if (turns > 2) Rail(g, turns, Round(near), i => i % 2 == 0 ? dye : Mix(dye, new SKColor(60, 90, 170), 0.3f));
        else _threads = default;

        var asks = _asking is not null;
        SaveTabs(g, cards: true);
        g.On(GiftPlane.Lean);
        if (CanKeep) Tool(g, 440 + Wider(g), 104, Nav(g), "px_create", "Add from…", asks ? null : () => Do(PadButton.Start));
        if (CanKeep && still && card is { Empty: false })
        {
            var v = 98 - g.Down;
            if (!asks) Tool(g, Cross(g, v) + 106, 90, v, "px_delete", "Delete", () => Do(PadButton.X), GiftPlate.Red);
            if (CanFlag(card))
            {
                v = Low(g, MainV);
                var x = Cross(g, v) + 12;
                Plate(g, x, 184, v, 46, GiftPlate.Cold, asks ? null : Settled(() => Do(PadButton.Y)));
                g.Text(x + 16, v, "Received", White);
                Switch(g, x + 171, v, _flagged.Contains(card.Id));
            }
        }
        else if (CanKeep && still && card is { Empty: true }) Main(g, "px_create", "Add", "", asks ? null : () => Do(PadButton.A));
        TouchTitle(g);
        var kept = _cards.Count(c => !c.Empty);
        var (told, _) = (_told, _told = null);
        About(g, "In this save", _flags > 0 ? "" : _writes ? $"{kept} of {_cards.Count}" : Count(kept, "card"), room: 210);
        _told = told;
    }

    /// <summary>The save's two lists: the cards themselves, and the numbers the game remembers.</summary>
    private void SaveTabs(GiftCloth g, bool cards)
    {
        if (_flags <= 0) return;
        g.On(GiftPlane.Lean);
        var nav = Nav(g);
        foreach (var (x, name, under, on) in new[] { (48f, "Cards", $"{_cards.Count(c => !c.Empty)} of {_cards.Count}", cards), (171f, "Numbers", $"{_flagged.Count} received", !cards) })
        {
            Plate(g, x, 120, nav, 42, on ? GiftPlate.Lit : GiftPlate.Cold, on || _asking is not null ? null : () => Do(PadButton.R));
            g.Text(x + 60, nav - 7, name, on ? GiftInk.Ink : White, align: SKTextAlign.Center);
            g.Text(x + 61, nav + 8, under, on ? Level : Soft, align: SKTextAlign.Center);
        }
    }

    /// <summary>Eight of the save's places on a turn, after the numbers they have in the game.</summary>
    /// <param name="by">How many turns away from the chosen one it is.</param>
    private void KeptTurn(GiftCloth g, int turn, float v, float lit, float dx, int by)
    {
        var from = turn * KeptPerTurn;
        var n = Math.Min(KeptPerTurn, _cards.Count - from);
        var dye = turn % 2 == 0 ? Dyes[1] : Mix(Dyes[1], new SKColor(60, 90, 170), 0.3f);
        var white = lit > 0.5f;
        var tall = TurnTall + (ChosenTall - TurnTall) * lit;
        if (g.Pixel) v = MathF.Round(v);
        g.On(GiftPlane.Lean, dx);
        var wide = 56 + Wider(g) / 8;
        var first = Edge + HeadWide;
        var asks = _asking is not null && by == 0;
        Band(g, Edge, lit == 0 && n < KeptPerTurn ? first + wide * n + 14 : g.W + 6, v, tall, Mix(dye, Cloth, MathF.Pow(lit, 1.4f)), Mix(Mix(dye, White, 0.3f), Seam, lit), cutEnd: lit == 0 && n < KeptPerTurn);
        if (asks) { TouchAsk(g, v, _asking!); return; }
        if (n <= 0) return;
        HeadOf(g, v, tall, lit, dye, n == 1 ? $"{from + 1}" : $"{from + 1}-{from + n}", "");
        for (var i = 0; i < n; i++)
        {
            var (x, card) = (first + wide * (i + 0.5f), _cards[from + i]);
            if (card.Empty)
                g.Stitches(white ? Seam : Mix(dye, White, 0.32f), path =>
                {
                    for (var k = -11; k < 12; k += 6)
                    {
                        path.AddRect(SKRect.Create(x + k, v - 11, 4, 1));
                        path.AddRect(SKRect.Create(x + k, v + 10, 4, 1));
                        path.AddRect(SKRect.Create(x - 12, v + k, 1, 4));
                        path.AddRect(SKRect.Create(x + 11, v + k, 1, 4));
                    }
                });
            else if (_flagged.Contains(card.Id)) g.Symbol("art_legal", x + 20, v + 8, white ? Hot : White);
            if (white && lit > 0.94f && from + i == _kept) Corners(g, x, v, wide - 2, ChosenTall - 6, Hot);
            var index = from + i;
            if (_asking is null)
                Answer(new SKRect(x - wide / 2, v - Pitch / 2, x + wide / 2, v + Pitch / 2), () =>
                {
                    (_kept, _told) = (index, null);
                    RollBy(by);
                });
        }
        g.On(GiftPlane.Flat);
        for (var i = 0; i < n; i++)
            if (_cards[from + i] is { Empty: false } card)
            {
                var x = first + wide * (i + 0.5f);
                if (card.Species > 0) Mini(g, new SpriteLook(card.Species, 0, false), x - dx, g.Y(x, v) - 1);
                else Mini(g, EntryOf(card), x - dx, g.Y(x, v) - 1, bare: white ? Level : null);
            }
    }

    // ── The numbers the game counts as received ────────────────────────────

    private void TouchNumbers(GiftCloth g)
    {
        Ground(g, _groundNow);
        var (turns, here, _) = Ring;
        var pos = here + Spin + _pull;
        var near = (int)MathF.Round(pos);
        var shift = pos - near;
        var none = new Look();
        var wide = PlaceWide(g);
        Back Row(int turn, bool white) => (c, v) =>
        {
            for (var i = turn * NumbersPerTurn; i < Math.Min(_flagged.Count, (turn + 1) * NumbersPerTurn); i++)
            {
                var (x, index) = (Edge + 2 + wide * (i % NumbersPerTurn + 0.5f), i);
                c.Text(x, v, $"{_flagged[i]:0000}", white ? GiftInk.Ink : White, align: SKTextAlign.Center);
                if (i == _number && white) Corners(c, x, v, wide - 3, ChosenTall - 6, Hot);
                Answer(new SKRect(x - wide / 2, v - Pitch / 2, x + wide / 2, v + Pitch / 2), () =>
                {
                    (_number, _told) = (index, null);
                    RollBy(turn - here);
                });
            }
        };
        var up = 2 + Rise(g);
        g.On(GiftPlane.Lean);
        g.Clip(new SKRect(-40, TurnAt(-up) - TurnTall / 2, g.W + 40, Below(g) + 60), () =>
        {
            foreach (var j in Enumerable.Range(-up - 1, up + 7 + (int)(g.Down / Pitch)).Where(j => j != 0 && near + j >= 0 && near + j < turns).OrderByDescending(j => Math.Abs(j - shift)))
                Turn(g, null, 0, TurnAt(j - shift), TurnTall, 0, Dyes[1], none, false, false, 0, 1, Row(near + j, false));
        });
        OwnRibbon(g, [Mix(Dyes[1], Dark, 0.35f)]);
        Turn(g, null, 0, TurnAt(-shift), ChosenTall, 1, Dyes[1], none, false, false, 0, 1, _flagged.Count == 0 ? (c, v) => c.Text(62, v, "No card counts as received.", GiftInk.Ink) : Row(near, true));
        Rail(g, turns, near, _ => Dyes[1]);
        g.On(GiftPlane.Lean);
        if (_number < _flagged.Count)
        {
            g.Text(Cross(g, Sel) + 12, Sel + 1, $"{_flagged[_number]:0000}", GiftInk.Ink, 6);
            var (one, two) = GiftCloth.Two(_told ?? "The game won't give these cards twice.", CrossWide - 26);
            g.Text(Cross(g, Sel + 42) + 12, Sel + 42, one, _told is null ? White : Pink);
            g.Text(Cross(g, Sel + 57) + 12, Sel + 57, two, _told is null ? White : Pink);
            if (CanKeep) Main(g, "art_undo", "Allow again", "", Settled(() => Do(PadButton.A)));
        }
        else if (_told is { } told) g.Text(Cross(g, Sel + 42) + 12, Sel + 42, GiftCloth.Cut(told, CrossWide - 26), Pink);
        SaveTabs(g, cards: false);
        TouchTitle(g);
        var (kept, _) = (_told, _told = null);
        About(g, "In this save", room: 210);
        _told = kept;
    }
}
