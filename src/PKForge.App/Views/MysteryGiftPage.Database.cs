using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;
using static PKForge.App.Views.GiftInk;

namespace PKForge.App.Views;

/// <summary>The database: turning the ribbon, searching it, cutting it down, and the ribbons of every generation.</summary>
internal sealed partial class MysteryGiftPage
{
    /// <summary>How the ribbon is shown at a moment: what is written on it, how far its turns are pulled off or turned over.</summary>
    private sealed record Look
    {
        public Heading? Head { get; init; }
        public IReadOnlyList<Cap> Keys { get; init; } = [];
        public string? Says { get; init; }
        /// <summary>What is written on the back of the turn so far from the chosen one, when it shows its back.</summary>
        public Func<int, Back?>? Back { get; init; }
        /// <summary>What the white turn says instead of its gifts.</summary>
        public Back? Front { get; init; }
        public Func<int, float> Dx { get; init; } = _ => 0;
        public Func<int, float> Flip { get; init; } = _ => 1;
        public WonderCardEntry? Gift { get; init; }
        /// <summary>How wide the gift's own ribbon is, 0 when something else crosses.</summary>
        public float Own { get; init; } = 1;
        public float Mon { get; init; } = 1;
        public bool Facts { get; init; } = true;
        public bool Open { get; init; }
        /// <summary>It can be touched.</summary>
        public bool Live { get; init; }
        public Action<GiftCloth>? After { get; init; }
        /// <summary>For the fingers: the plates around the ribbon.</summary>
        public Action<GiftCloth>? Around { get; init; }
    }

    // The cursor's place on its turn, its group's label counted.
    private int _column;
    // The place it goes back to on longer turns.
    private int _wanted = 1;

    private static int TurnOf(Shelf shelf) => GiftSpool.PassOf(shelf.Spool.Turns, shelf.Index);
    private WonderCardEntry? Current => _shelf.Spool.Page.Items.Count == 0 ? null : _shelf.Spool.Page.Items[Math.Clamp(_shelf.Index, 0, _shelf.Spool.Page.Items.Count - 1)];

    private static int ColumnOf(Spool s, int turn, int index) => index - s.Turns[turn].Start + (s.Turns[turn].Head ? 1 : 0);
    private static int IndexAt(Spool s, int turn, int column)
    {
        var pass = s.Turns[s.Around(turn)];
        return pass.Start + Math.Clamp(column - (pass.Head ? 1 : 0), 0, pass.Count - 1);
    }

    // ── The scene ──────────────────────────────────────────────────────────

    private void Scene(GiftCloth g, Spool s, float at, Look o)
    {
        if (_touch) { TouchScene(g, s, at, o); return; }
        Ground(g, _groundNow);
        if (s.Turns.Count == 0)
        {
            Turn(g, null, 0, Sel, ChosenTall, 1, Dyes[0], o, false, false, o.Dx(0), 1, o.Front ?? ((c, v) => c.Text(30, v, _shelf.Kind == ShelfKind.Received && _shelf.Query.Search.Length == 0 ? "Nothing received yet." : "No gift matches.", GiftInk.Ink, 6)));
        }
        else
        {
            var here = (int)MathF.Round(at);
            var shift = at - here;
            var still = Math.Abs(shift) < 0.06f;
            var more = (int)MathF.Ceiling(g.Down / Pitch);
            if (o.Dx(1) < 1) Behind(g, s, here, shift, more);
            foreach (var j in Enumerable.Range(-3 - more - (shift < 0 ? 1 : 0), 7 + 2 * more + (shift < 0 ? 1 : 0)).Where(j => j != 0).OrderByDescending(j => Math.Abs(j - shift)))
                One(j);
            var gift = o.Gift ?? s.Page.Items[still && s == _shelf.Spool ? _shelf.Index : IndexAt(s, here, _wanted)];
            if (o.Own > 0) OwnRibbon(g, Colours(gift), o.Own);
            Portrait(g, gift, PortraitX(g), PortraitFeet(g, gift), alpha: o.Mon * Math.Clamp(1 - Math.Abs(shift) * 1.6f, 0, 1));
            One(0);
            if (still && o.Facts && o.Own >= 1)
            {
                NameOn(g, gift);
                Under(g, gift, o.Open);
            }
            Threads(g, s, s.Around(here));

            void One(int j)
            {
                var turn = here + j;
                var q = j - shift;
                var lit = Math.Clamp(1 - Math.Abs(q), 0, 1);
                var back = j == 0 ? o.Front : o.Back?.Invoke(j);
                if (!s.Endless && (turn < 0 || turn >= s.Turns.Count))
                {
                    // The card's facts need their turns, even where a short ribbon has none.
                    if (back is not null) Turn(g, null, 0, TurnAt(q), TurnTall, 0, DyeOf(s, here), o, false, false, o.Dx(j), o.Flip(j), back);
                    return;
                }
                var pass = s.Turns[s.Around(turn)];
                var dx = o.Dx(j);
                if (dx > g.W) return;
                Turn(g, s, turn, TurnAt(q), TurnTall + (ChosenTall - TurnTall) * lit, lit, DyeOf(s, turn), o,
                    cutEnd: j != 0 && back is null && (pass.Last || (!s.Endless && turn == s.Turns.Count - 1)),
                    chosen: j == 0 && still && o.Front is null && o.Live, dx, o.Flip(j), back);
            }
        }
        if (o.Head is { } head) Head(g, head);
        o.After?.Invoke(g);
        Foot(g, o.Keys, o.Says);
    }

    private Heading HeadingOf(Shelf shelf)
    {
        var page = shelf.Spool.Page;
        if (shelf.Kind == ShelfKind.Received && shelf.Query.Search.Length == 0) return new Heading("Received", Count(page.Items.Count, "gift"), Icon: "art_gift");
        if (shelf.Query.Search.Length > 0) return new Heading(shelf.Query.Search, Count(page.Items.Count, "gift"), FilterWords(shelf), Icon: "art_search", Said: Pink);
        if (page.Items.Count == 0) return new Heading("No gifts", "", FilterWords(shelf), Icon: "art_search", Said: Pink);
        var group = shelf.Spool.Turns[TurnOf(shelf)].Group;
        var (start, count) = page.Groups.Count == 0 ? (0, page.Items.Count) : (page.Groups[group].Start, page.Groups[group].Count);
        var words = FilterWords(shelf);
        var received = page.Items.Skip(start).Take(count).Count(Got);
        return new Heading(page.Groups.Count == 0 ? "All gifts" : page.Groups[group].Title, Count(count, "gift"),
            words.Length > 0 ? words : received > 0 ? $"{Number(received)} received" : "", Keys: page.Groups.Count > 1, Said: words.Length > 0 ? Pink : Gold);
    }

    private Look Browsing()
    {
        var keys = new List<Cap>();
        if (Current is not null) keys.Add(new("A", "Open", PadButton.A));
        var searching = _shelf.Query.Search.Length > 0;
        keys.Add(new("−", _shelf.Kind == ShelfKind.Received ? searching ? "New word" : "Search" : "Search and filters", PadButton.Select));
        if (_shelf.Kind == ShelfKind.Received)
        {
            if (_history.Count > 0) keys.Add(new("X", "Clear marks", PadButton.X));
        }
        else
        {
            if (_shelf.Spool.Page.Groups.Count > 1) keys.Add(new("LR", GroupLabel(_shelf.Query.Grouping), PadButton.R));
            if (_shelf.Kind == ShelfKind.Own && !_picking) keys.Add(new("+", "All", PadButton.Start));
        }
        keys.Add(new("B", searching ? "Clear" : "Back", PadButton.B));
        var page = _shelf.Spool.Page;
        var says = _told ?? (_shelf.Kind == ShelfKind.Received && Current is { } got
            ? _history.ReceivedAnywhereOn(got.Gift) is { } day ? "Received " + Day(day) : ""
            : searching ? $"{Number(page.Items.Count)} of {Count(page.Total, "gift")}"
            : _picking ? "Pick a card to keep in the save" : Current is { } e ? Landing(e) : "");
        var ask = _asking;
        return new Look { Head = HeadingOf(_shelf), Keys = ask?.Keys ?? keys, Says = ask?.Says ?? says, Front = ask is null ? null : AskBack(ask), Live = ask is null, Around = AroundDatabase };
    }

    // ── Turning it ─────────────────────────────────────────────────────────

    private void Aim(Shelf shelf, int index)
    {
        shelf.Index = Math.Clamp(index, 0, Math.Max(0, shelf.Spool.Page.Items.Count - 1));
        if (shelf.Spool.Turns.Count > 0) _column = ColumnOf(shelf.Spool, TurnOf(shelf), shelf.Index);
    }

    private void Select(int index)
    {
        _told = null;
        Aim(_shelf, index);
        _wanted = _column;
    }

    private void TurnBy(int direction)
    {
        var s = _shelf.Spool;
        if (s.Turns.Count == 0) return;
        var to = TurnOf(_shelf) + direction;
        if (!s.Endless && (to < 0 || to >= s.Turns.Count)) return;
        GoTo(s.Around(to), direction);
    }

    /// <summary>Turns the ribbon until that turn is the white one.</summary>
    private void GoTo(int turn, int direction, int? index = null)
    {
        var s = _shelf.Spool;
        var from = TurnOf(_shelf);
        if (s.Turns.Count == 0 || (turn == from && index is null)) return;
        var left = Spin + _pull;
        _told = null;
        Aim(_shelf, index ?? IndexAt(s, turn, _wanted));
        if (turn == from) return;
        var by = direction == 0 ? turn - from : GiftSpool.Turns(from, turn, direction, s.Turns.Count);
        Halt();
        if (!MotionSetting.Any) return;
        _spun = Math.Clamp(left - by, -14, 14);
        _spunMs = Math.Abs(_spun) < 1.6f ? 260 : 560;
        _spunAt = Environment.TickCount64;
        Hurry();
    }

    private void Along(int direction)
    {
        var s = _shelf.Spool;
        var to = _shelf.Index + direction;
        if (to < 0 || to >= s.Page.Items.Count)
        {
            if (!s.Endless) return;
            to = to < 0 ? s.Page.Items.Count - 1 : 0;
        }
        var turn = GiftSpool.PassOf(s.Turns, to);
        if (turn == TurnOf(_shelf)) Select(to);
        else
        {
            GoTo(turn, direction, to);
            _wanted = _column;
        }
    }

    private void NextGroup(int direction)
    {
        var groups = _shelf.Spool.Page.Groups;
        if (groups.Count < 2) return;
        var to = (_shelf.Spool.Turns[TurnOf(_shelf)].Group + direction + groups.Count) % groups.Count;
        _wanted = 1;
        GoTo(GiftSpool.PassOf(_shelf.Spool.Turns, groups[to].Start), direction, groups[to].Start);
    }

    private void TapGift(int index, int turn)
    {
        if (Seen != View.Database) return;
        if (_touch) { TouchGift(index, turn); return; }
        if (index == _shelf.Index) { OpenCard(View.Database); return; }
        var to = _shelf.Spool.Around(turn);
        if (to == TurnOf(_shelf)) Select(index);
        else
        {
            GoTo(to, Math.Sign(turn - TurnOf(_shelf)), index);
            _wanted = _column;
        }
    }

    private void OnDatabase(PadButton button)
    {
        if (_asking is { } ask)
        {
            if (button == PadButton.A) { _asking = null; ask.Yes(); }
            else if (button == PadButton.B) { _asking = null; MenuSounds.Play(MenuSound.Cancel); }
            return;
        }
        switch (button)
        {
            case PadButton.Up: TurnBy(-1); break;
            case PadButton.Down: TurnBy(1); break;
            case PadButton.Left: Along(-1); break;
            case PadButton.Right: Along(1); break;
            case PadButton.L: NextGroup(-1); break;
            case PadButton.R: NextGroup(1); break;
            case PadButton.A: OpenCard(View.Database); break;
            case PadButton.Select when _shelf.Kind == ShelfKind.Received: _ = SearchAsync(); break;
            case PadButton.Select: OpenFilters(); break;
            case PadButton.X when _shelf.Kind == ShelfKind.Received: AskClearMarks(); break;
            case PadButton.Start when _shelf.Kind == ShelfKind.Own && !_picking: _ = OpenGenerationsAsync(); break;
            case PadButton.B: LeaveDatabase(); break;
        }
    }

    private void LeaveDatabase()
    {
        if (_shelf.Query.Search.Length > 0 && _shelf.Kind != ShelfKind.Everything) { Ask(_shelf.Query with { Search = "" }); return; }
        if (_picking)
        {
            _picking = false;
            Seen = View.InSave;
            return;
        }
        if (_shelf.Kind is ShelfKind.Generation or ShelfKind.Everything && _restReady)
        {
            Seen = View.Generations;
            Play(420, (g, u) => PaintGenerations(g, u));
            return;
        }
        if (_door == GiftDoor.Database) { Close(); return; }
        ToMenu();
    }

    /// <summary>Shows a set of gifts, its ribbon winding on.</summary>
    private void Show(Shelf shelf, int index = 0)
    {
        _shelf = shelf;
        Halt();
        _wanted = 1;
        _told = null;
        Seen = View.Database;
        Aim(shelf, index);
        _wanted = _column;
        Play(520, (g, u) => Scene(g, _shelf.Spool, TurnOf(_shelf), Browsing() with { Dx = Winding(u, all: true), Facts = false, Own = Ease(u * 1.6f), Mon = Math.Clamp(u * 2 - 1, 0, 1), Live = false }));
    }

    private async Task SearchAsync(Func<Shelf>? first = null)
    {
        if (_busy) return;
        _busy = true;
        string? text;
        try { text = await TextPopup.ShowAsync(_host, "Search gifts", "Pokémon, title, OT or move", "Search"); }
        finally { _busy = false; }
        if (text is null || _closed) return;
        if (first is not null)
        {
            var shelf = first();
            shelf.Query = shelf.Query with { Search = text.Trim() };
            Wind(shelf);
            Show(shelf);
        }
        else Ask(_shelf.Query with { Search = text.Trim() });
        _canvas.InvalidateSurface();
    }

    // ── What is asked of it ────────────────────────────────────────────────

    private const string QueryPreferenceKey = "events.galleryFilters";

    private static string? StoredQuery()
    {
        try { return Preferences.Default.Get<string?>(QueryPreferenceKey, null); }
        catch (Exception) { return null; }
    }

    private void Wind(Shelf shelf)
    {
        var page = shelf.Kind == ShelfKind.Received ? ReceivedPage(shelf) : WonderCardAlbum.Query(shelf.All, shelf.Query, _profile);
        // The files' "DPPtHGSS" is said the way the shelf says it.
        if (shelf.Query.Grouping == WonderCardGrouping.Games) page = page with { Groups = [.. page.Groups.Select(g => g with { Title = GiftArt.GamesName(g.Title) })] };
        shelf.Spool = new Spool(page) { Loose = shelf.Kind == ShelfKind.Received || shelf.Query.Search.Length > 0 };
        shelf.Index = Math.Clamp(shelf.Index, 0, Math.Max(0, page.Items.Count - 1));
    }

    /// <summary>Asks something else of these gifts: the ribbon is pulled off and what is left winds back on.</summary>
    private void Ask(WonderCardQuery query)
    {
        var shelf = _shelf;
        var (old, was, keep) = (shelf.Spool, shelf.Spool.Turns.Count == 0 ? 0 : TurnOf(shelf), Current);
        shelf.Query = query;
        if (shelf.Kind == ShelfKind.Own)
            // Remembered for the next save too: WonderCardQueryMemory says what is kept.
            try { Preferences.Default.Set(QueryPreferenceKey, WonderCardQueryMemory.Save(query, shelf.Defaults)); }
            catch (Exception) { /* not kept: it still applies now */ }
        Wind(shelf);
        Halt();
        _told = null;
        Aim(shelf, keep is null ? 0 : Math.Max(0, IndexOf(shelf.Spool.Page, keep)));
        _wanted = _column;
        var filtering = Seen == View.Filters;
        // Under the fingers' filters no ribbon shows: how many are left is told at once.
        if (_touch && filtering) { _canvas.InvalidateSurface(); return; }
        if (old.Page.Items.Count == shelf.Spool.Page.Items.Count && old.Page.Items.SequenceEqual(shelf.Spool.Page.Items) && old.Turns.Count == shelf.Spool.Turns.Count) { _canvas.InvalidateSurface(); return; }
        Play(520, (g, u) =>
        {
            var look = (filtering ? Filtering(1) : Browsing()) with { Facts = false, Mon = 0, Own = 0, Live = false };
            if (u < 0.4f) Scene(g, old, was, look with { Dx = j => (40 + g.W) * Ease(Math.Clamp(u * 3.4f - 0.06f * Math.Abs(j), 0, 1)) });
            else Scene(g, shelf.Spool, TurnOf(shelf), look with { Dx = j => (40 + g.W) * (1 - Ease(Math.Clamp((u - 0.4f) * 2.2f - 0.06f * Math.Abs(j), 0, 1))) });
        });
    }

    private static int IndexOf(WonderCardPage page, WonderCardEntry gift)
    {
        for (var i = 0; i < page.Items.Count; i++)
            if (page.Items[i].Gift.Id == gift.Gift.Id || page.Items[i].Variants.Any(v => v.Gift.Id == gift.Gift.Id)) return i;
        return -1;
    }

    private string FilterWords(Shelf shelf)
    {
        var q = shelf.Query;
        var words = new List<string>();
        if (q.Kind == WonderCardKindFilter.Pokemon) words.Add("Pokémon");
        if (q.Kind == WonderCardKindFilter.Items) words.Add("Items");
        if (q.CompatibleOnly) words.Add("Fits save");
        if (q.Received == WonderCardReceivedFilter.NotReceived) words.Add("New");
        if (q.Received == WonderCardReceivedFilter.Received) words.Add("Received");
        if (q.MissingOnly) words.Add("Missing");
        if (q.ShinyOnly) words.Add("Shiny");
        if (q.Species is { } species) words.Add(SpeciesName(species));
        if (q.Year is { } year) words.Add($"{year}");
        if (q.Language is { } language) words.Add(GiftLanguages.DisplayName(language));
        if (q.Series is { } series) words.Add(series);
        return words.Count == 0 ? "" : words.Count > 2 ? $"{words.Count} filters" : string.Join(", ", words) + (words.Count == 1 && words[0] is "Shiny" or "Missing" or "New" ? " only" : "");
    }

    private static string SortLabel(WonderCardSort sort) => sort switch
    {
        WonderCardSort.CardNumber => "Card no.", WonderCardSort.DexNumber => "Dex no.", WonderCardSort.Title => "A to Z", _ => sort.ToString(),
    };

    private static string GroupLabel(WonderCardGrouping grouping) => grouping switch
    {
        WonderCardGrouping.Series => "Event", WonderCardGrouping.Games => "Game", WonderCardGrouping.Species => "Pokémon", WonderCardGrouping.None => "Nothing", _ => grouping.ToString(),
    };

    // ── The filters, on the back of the gift's ribbon ──────────────────────

    /// <param name="On">For a switch, which way it is.</param>
    /// <param name="Idle">It narrows nothing.</param>
    /// <param name="Next">The query one step further, for a choice of a few; null when it is picked from a list.</param>
    private sealed record Filter(string Name, string Value, bool? On, bool Idle, Func<int, WonderCardQuery>? Next, Func<Task>? Pick = null);

    private int _filter;

    private List<Filter> Filters()
    {
        var q = _shelf.Query;
        static T Step<T>(T value, int by, int count) where T : struct, Enum => (T)(object)(((int)(object)value + by + count) % count);
        var list = new List<Filter>
        {
            new("Search", q.Search.Length > 0 ? q.Search : "Any word", null, q.Search.Length == 0, null, () => { _busy = false; return SearchAsync(); }),
            new("Gifts", q.Kind switch { WonderCardKindFilter.Pokemon => "Pokémon", WonderCardKindFilter.Items => "Items", _ => "All" }, null, q.Kind == WonderCardKindFilter.All, by => q with { Kind = Step(q.Kind, by, 3) }),
        };
        if (_shelf.Kind == ShelfKind.Own && _profile is not null) list.Add(new("Fits this save", "", q.CompatibleOnly, !q.CompatibleOnly, _ => q with { CompatibleOnly = !q.CompatibleOnly }));
        list.Add(new("Status", q.Received switch { WonderCardReceivedFilter.NotReceived => "New", WonderCardReceivedFilter.Received => "Received", _ => "Any" }, null, q.Received == WonderCardReceivedFilter.Any, by => q with { Received = Step(q.Received, by, 3) }));
        list.Add(new("Missing only", "", q.MissingOnly, !q.MissingOnly, _ => q with { MissingOnly = !q.MissingOnly, Missing = _missing }));
        list.Add(new("Shiny only", "", q.ShinyOnly, !q.ShinyOnly, _ => q with { ShinyOnly = !q.ShinyOnly }));
        list.Add(new("Pokémon", q.Species is { } species ? SpeciesName(species) : "Any", null, q.Species is null, null, PickSpeciesAsync));
        list.Add(new("Year", q.Year?.ToString() ?? "Any", null, q.Year is null, null, PickYearAsync));
        list.Add(new("Language", q.Language is { } language ? GiftLanguages.DisplayName(language) : "Any", null, q.Language is null, null, PickLanguageAsync));
        list.Add(new("Event", q.Series ?? "Any", null, q.Series is null, null, PickSeriesAsync));
        list.Add(new("One per event", "", q.OnePerEvent, false, _ => q with { OnePerEvent = !q.OnePerEvent }));
        list.Add(new("Sort", SortLabel(q.Sort), null, false, by => q with { Sort = Step(q.Sort, by, 6) }));
        // Generations only divide gifts of several.
        list.Add(new("Group by", GroupLabel(q.Grouping), null, false, by => q with { Grouping = Step(q.Grouping, by, _shelf.Kind == ShelfKind.Everything ? 6 : 5) }));
        return list;
    }

    private Look Filtering(float open)
    {
        var page = _shelf.Spool.Page;
        return new Look
        {
            Head = HeadingOf(_shelf), Own = 0, Mon = 0, Facts = false, After = g => PaintFilters(g, open),
            Keys = [new("A", "Change", PadButton.A), new("X", "Clear all", PadButton.X), new("B", "Done", PadButton.B)],
            Says = $"{Number(page.Items.Count)} of {Count(page.Total, "gift")}",
        };
    }

    private void PaintFilters(GiftCloth g, float open)
    {
        g.On(GiftPlane.Lean);
        var inset = (1 - open) * CrossWide / 2;
        Tall(g, v => Cross(g, v) + inset, Above(g), Below(g), [new(58, 22, 70)], CrossWide * open);
        if (open < 0.9f) return;
        const float step = 23.3f, half = step / 2;
        var filters = Filters();
        var v = 82f;
        for (var i = 0; i < filters.Count; i++, v += step)
        {
            var f = filters[i];
            var lit = i == _filter;
            float X(float at) => Cross(g, at);
            if (i % 2 == 0) g.Poly(new SKColor(84, 40, 98), P(X(v - half) + 8, v - half), P(X(v - half) + CrossWide - 8, v - half), P(X(v + half) + CrossWide - 8, v + half), P(X(v + half) + 8, v + half));
            if (lit)
            {
                g.Poly(Cloth, P(X(v - 10) + 3, v - 10), P(X(v - 10) + CrossWide + 12, v - 10), P(X(v + 10) + CrossWide + 12, v + 10), P(X(v + 10) + 3, v + 10));
                g.Rect(X(v) + 4, v + 8, X(v) + CrossWide + 13, v + 10, Seam);
            }
            var end = X(v) + CrossWide - 10;
            var named = g.Text(X(v) + 13, v, f.Name, lit ? GiftInk.Ink : f.Idle ? new SKColor(190, 150, 204) : White);
            if (f.On is { } on)
            {
                var x = end - 26;
                g.Rect(x, v - 6, x + 24, v + 6, on ? Hot : new SKColor(36, 12, 46));
                g.Rect(x + (on ? 13 : 1), v - 5, x + (on ? 23 : 11), v + 5, on ? White : new SKColor(140, 100, 154));
            }
            else g.Text(end, v, GiftCloth.Cut(f.Value, end - named - 12), lit ? GiftInk.Ink : f.Idle ? Dim : White, align: SKTextAlign.Right);
            var (index, y) = (i, g.Y(X(v) + CrossWide / 2, v));
            g.Hit(new SKRect(X(v), y - step / 2, X(v) + CrossWide, y + step / 2), () => { _filter = index; OnFilters(PadButton.A); });
        }
    }

    private void OpenFilters()
    {
        if (_shelf.Kind == ShelfKind.Received) return;
        Halt();
        _filter = Math.Clamp(_filter, 0, Filters().Count - 1);
        TurnFilters(opening: true);
        Seen = View.Filters;
    }

    /// <summary>The gift's ribbon narrows to its edge and widens again showing its other side.</summary>
    private void TurnFilters(bool opening) => Play(280, (g, u) =>
    {
        if (!opening) u = 1 - u;
        if (_touch) { TurnTouchFilters(g, u); return; }
        var look = Browsing() with { Facts = false, Mon = 0, Live = false };
        if (u < 0.5f) Scene(g, _shelf.Spool, TurnOf(_shelf), look with { Own = 1 - 1.8f * u });
        else Scene(g, _shelf.Spool, TurnOf(_shelf), Filtering(0.1f + 1.8f * (u - 0.5f)));
    });

    private void OnFilters(PadButton button)
    {
        var filters = Filters();
        var filter = filters[Math.Clamp(_filter, 0, filters.Count - 1)];
        switch (button)
        {
            case PadButton.Up: _filter = (_filter + filters.Count - 1) % filters.Count; break;
            case PadButton.Down: _filter = (_filter + 1) % filters.Count; break;
            case PadButton.Left or PadButton.Right or PadButton.A:
                if (filter.Next is { } next) Ask(next(button == PadButton.Left ? -1 : 1));
                else if (filter.Pick is { } pick) _ = PickAsync(pick);
                break;
            case PadButton.X:
                var q = _shelf.Query;
                Ask(new WonderCardQuery { Sort = q.Sort, Grouping = q.Grouping, OnePerEvent = q.OnePerEvent, Missing = _missing });
                break;
            case PadButton.B or PadButton.Select:
                TurnFilters(opening: false);
                Seen = View.Database;
                break;
        }
    }

    private async Task PickAsync(Func<Task> pick)
    {
        _busy = true;
        try { await pick(); }
        finally { _busy = false; }
        _canvas.InvalidateSurface();
    }

    private async Task PickSpeciesAsync()
    {
        var items = _shelf.All.Where(e => !IsItem(e)).GroupBy(e => e.Gift.Species).OrderBy(g => g.Key)
            .Select(g => new PickItem(g.Key, SpeciesName(g.Key), Detail: $"No. {g.Key:000} · {Count(g.Count(), "card")}"))
            .Prepend(new PickItem(0, "Any Pokémon")).ToArray();
        if (await PickerMenu.ShowAsync(_host, "Pokémon", items, currentId: _shelf.Query.Species ?? 0) is { } picked)
            Ask(_shelf.Query with { Species = picked.Id == 0 ? null : picked.Id });
    }

    private async Task PickYearAsync()
    {
        var items = _shelf.All.Where(e => e.Year is not null).GroupBy(e => e.Year!.Value).OrderByDescending(g => g.Key)
            .Select(g => new PickItem(g.Key, $"{g.Key}", Detail: Count(g.Count(), "card"))).Prepend(new PickItem(0, "Any year")).ToArray();
        if (await PickerMenu.ShowAsync(_host, "Year", items, currentId: _shelf.Query.Year ?? 0) is { } picked)
            Ask(_shelf.Query with { Year = picked.Id == 0 ? null : picked.Id });
    }

    private async Task PickLanguageAsync()
    {
        var tags = _shelf.All.Select(e => e.LanguageTag).OfType<string>().Distinct().Order().ToArray();
        var items = tags.Select((t, i) => new PickItem(i + 1, GiftLanguages.DisplayName(t), Detail: Count(_shelf.All.Count(e => e.LanguageTag == t), "card")))
            .Prepend(new PickItem(0, "Any language")).ToArray();
        if (await PickerMenu.ShowAsync(_host, "Language", items, currentId: _shelf.Query.Language is { } now ? Array.IndexOf(tags, now) + 1 : 0) is { } picked)
            Ask(_shelf.Query with { Language = picked.Id == 0 ? null : tags[picked.Id - 1] });
    }

    private async Task PickSeriesAsync()
    {
        var series = _shelf.All.GroupBy(e => e.Series, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Select(g => (Name: g.Key, Count: g.Count())).ToArray();
        var items = series.Select((s, i) => new PickItem(i + 1, s.Name, Detail: Count(s.Count, "card"))).Prepend(new PickItem(0, "Any event")).ToArray();
        var now = _shelf.Query.Series is { } set ? Array.FindIndex(series, s => string.Equals(s.Name, set, StringComparison.OrdinalIgnoreCase)) + 1 : 0;
        if (await PickerMenu.ShowAsync(_host, "Event series", items, currentId: now) is { } picked)
            Ask(_shelf.Query with { Series = picked.Id == 0 ? null : series[picked.Id - 1].Name });
    }

    // ── Every generation ───────────────────────────────────────────────────

    private static readonly string[] GamesByGeneration = ["D P Pt HG SS", "B W B2 W2", "X Y OR AS", "S M US UM", "Sw Sh BD SP LA", "S V ZA"];
    private int _generation = 4;
    private readonly Dictionary<(int Generation, int Most), IReadOnlyList<SpriteLook>> _samples = [];

    /// <summary>Waits for the other generations' gifts, still being read when they are asked for right away.</summary>
    private async Task<bool> RestAsync()
    {
        if (!_restReady)
        {
            _busy = true;
            var loading = LoadingOverlay.Show(_host, "Mystery Gift", "Unrolling the other ribbons…");
            try { await _rest; }
            finally
            {
                loading.Close();
                _busy = false;
            }
        }
        if (!_restReady && !_closed) _told = "The other generations couldn't be read.";
        _canvas.InvalidateSurface();
        return _restReady && !_closed;
    }

    private async Task OpenGenerationsAsync()
    {
        if (!await RestAsync()) return;
        _generation = Math.Clamp(_profile?.Generation ?? 4, 4, 9);
        // Further in, from the menu and from the save's own gifts alike.
        _seen = View.Generations;
        MenuSounds.Play(MenuSound.Open);
        Play(480, (g, u) => PaintGenerations(g, u));
    }

    private IReadOnlyList<SpriteLook> SamplesOf(int generation, int most = 12)
    {
        if (_samples.TryGetValue((generation, most), out var known)) return known;
        var species = _library[generation].Where(e => !IsItem(e) && e.Gift.Details?.IsEgg != true).DistinctBy(e => e.Gift.Species).Select(e => LookOf(e.Gift)).ToArray();
        return _samples[(generation, most)] = [.. Enumerable.Range(0, Math.Min(most, species.Length)).Select(i => species[i * species.Length / Math.Min(most, species.Length)])];
    }

    private void PaintGenerations(GiftCloth g, float grown)
    {
        if (_touch) { TouchGenerations(g, grown); return; }
        const float wide = 82, top = 134;
        Ground(g, _groundNow);
        var total = _events.Values.Sum();
        Head(g, new Heading("All gifts", Number(total), "events", Said: Soft));
        var most = Math.Max(1, _events.Values.DefaultIfEmpty(1).Max());
        for (var n = 0; n < 6; n++)
        {
            var generation = AllGenerations[n];
            var count = _events.GetValueOrDefault(generation);
            var lit = generation == _generation;
            var x0 = 26 + g.Extra / 2 + n * 101;
            var foot = top + (62 + 127f * count / most) * Ease(Math.Clamp(grown * 1.5f - 0.1f * n, 0, 1));
            float X(float v) => x0 + (v - top) * GiftCloth.Slope;
            g.On(GiftPlane.Lean);
            var cloth = lit ? Cloth : Dyes[n % 5];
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
            g.Text(x0 + wide - 4, top - 17, $"{count}", lit ? Pink : Soft, align: SKTextAlign.Right);
            g.Text(X(foot) + wide / 2, foot + 12, GamesByGeneration[n], lit ? White : Soft, align: SKTextAlign.Center);
            g.On(GiftPlane.Flat);
            var samples = SamplesOf(generation);
            var k = 0;
            for (var v = top + 18; v < foot - 20 && k + 1 < samples.Count; v += 31)
                foreach (var o in new[] { 24, 60 })
                    Mini(g, samples[k++], X(v) + o, g.Y(X(v) + o, v));
            g.Hit(new SKRect(x0 - 8, g.Y(x0, top - 34) - 8, x0 + wide + 12, g.H - 28), () =>
            {
                if (_generation == generation) OnGenerations(PadButton.A);
                else _generation = generation;
            });
        }
        var own = _profile?.Generation;
        Foot(g, [new("A", "Unwind", PadButton.A), new("−", "Search all", PadButton.Select), new("B", "Back", PadButton.B)],
            own is null ? FromHome ? "To a game, or to the Bank." : "They go to the Bank." : $"Gen {own} lands in your save. The others go to the Bank.");
    }

    private Shelf ShelfOf(int generation)
    {
        // The save's own ribbon is the one it was browsing, unless its generation has other games' cards too.
        if (generation == _profile?.Generation && _library[generation].Count == _own.All.Count) return _own;
        return Prepare(new Shelf(ShelfKind.Generation, _library[generation], generation));
    }

    private Shelf Everything() => Prepare(new Shelf(ShelfKind.Everything, [.. _library.Values.SelectMany(g => g)]));

    private Shelf Prepare(Shelf shelf)
    {
        shelf.Defaults = shelf.Kind == ShelfKind.Everything ? new WonderCardQuery { Grouping = WonderCardGrouping.Generation } : WonderCardAlbum.DefaultQuery(shelf.All);
        shelf.Query = shelf.Defaults with { Missing = _missing };
        Wind(shelf);
        return shelf;
    }

    private void OnGenerations(PadButton button)
    {
        switch (button)
        {
            case PadButton.Left or PadButton.L: _generation = _generation == 4 ? 9 : _generation - 1; break;
            case PadButton.Right or PadButton.R: _generation = _generation == 9 ? 4 : _generation + 1; break;
            case PadButton.A: Show(ShelfOf(_generation)); break;
            case PadButton.Select: _ = SearchAsync(Everything); break;
            case PadButton.B:
                if (_door == GiftDoor.Database)
                {
                    _seen = View.Database;
                    MenuSounds.Closed(this);
                    Show(_own, _own.Index);
                }
                else ToMenu();
                break;
        }
    }

    // ── What was received ──────────────────────────────────────────────────

    private async Task OpenReceivedAsync()
    {
        if (!await RestAsync()) return;
        var shelf = new Shelf(ShelfKind.Received, ReceivedGifts());
        Wind(shelf);
        Show(shelf);
    }

    /// <summary>Every gift ever received, whichever the game, the last first.</summary>
    private IReadOnlyList<WonderCardEntry> ReceivedGifts() =>
        [.. WonderCardAlbum.CollapseVariants([.. _library.Values.SelectMany(g => g).Where(e => _history.IsInjectedAnywhere(e.Gift)).Select(e => e with { Received = true })], SaveLanguage)
            .Select(e => (Gift: e, Day: _history.ReceivedAnywhereOn(e.Gift))).OrderByDescending(e => e.Day ?? DateOnly.MinValue).Select(e => e.Gift)];

    private static WonderCardPage ReceivedPage(Shelf shelf)
    {
        var words = WonderCardAlbum.Normalize(shelf.Query.Search).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var gifts = shelf.All.Where(e => WonderCardAlbum.Matches(e, new WonderCardQuery(), words)).ToArray();
        return new WonderCardPage(gifts, gifts.Length == 0 ? [] : [new WonderCardGroup("Mine", 0, gifts.Length)], shelf.All.Count, gifts.Length);
    }

    /// <summary>A question written on the white turn, answered with A or B.</summary>
    private sealed record Question(string Asked, string Yes_, string No, string Says, Action Yes)
    {
        public IReadOnlyList<Cap> Keys => [new("A", Yes_, PadButton.A), new("B", No, PadButton.B)];
    }

    private Question? _asking;
    // What just happened, in the key bar until the cursor moves.
    private string? _told;

    private Back AskBack(Question ask) => (g, v) =>
    {
        if (_touch) { TouchAsk(g, v, ask); return; }
        var asked = GiftCloth.Wide(ask.Asked, 6) <= 176 ? 6 : 3;
        g.Text(30, v + 1, GiftCloth.Cut(ask.Asked, 176, asked), GiftInk.Ink, asked);
        const float x = 210, wide = 84;
        g.Poly(GiftInk.Ink, P(x - 2.6f, v - 19), P(x + wide - 2.6f, v - 19), P(x + wide + 2.6f, v + 18), P(x + 2.6f, v + 18));
        g.Key("A", x + 19, v - 0.5f);
        g.Text(x + 35, v, ask.Yes_, White);
        g.Key("B", x + wide + 24, v - 0.5f);
        g.Text(x + wide + 40, v, ask.No, GiftInk.Ink);
        var (y, end) = (g.Y(x + wide, v), x + wide + 44 + GiftCloth.Wide(ask.No));
        g.Hit(new SKRect(x - 2, y - 26, x + wide + 6, y + 26), () => OnPadButton(PadButton.A));
        g.Hit(new SKRect(x + wide + 6, y - 26, end, y + 26), () => OnPadButton(PadButton.B));
    };

    private void AskClearMarks()
    {
        if (_history.Count == 0) return;
        MenuSounds.Play(MenuSound.Warning);
        _asking = new Question($"Clear {Count(_history.Count, "mark")}", "Clear", "Keep", "For all your saves. Your Pokémon stay.", () =>
        {
            _history.Clear();
            Remark();
            _shelf.All = [];
            var (old, was) = (_shelf.Spool, TurnOf(_shelf));
            Wind(_shelf);
            Play(420, (g, u) => Scene(g, old, was, Browsing() with { Facts = false, Mon = 0, Own = 0, Live = false, Dx = j => (40 + g.W) * Ease(Math.Clamp(u * 1.4f - 0.06f * Math.Abs(j), 0, 1)) }));
        });
    }

    /// <summary>Reads the received marks again, in place: nothing moves.</summary>
    private void Remark()
    {
        _receivedShown = null;
        WonderCardEntry Mark(WonderCardEntry e)
        {
            var variants = e.Variants.Select(v => v with { Received = IsReceived(v.Gift, Ours(v)) }).ToArray();
            return e with { Received = IsReceived(e.Gift, Ours(e)) || variants.Any(v => v.Received), Variants = variants };
        }
        foreach (var generation in _library.Keys.ToArray()) _library[generation] = [.. _library[generation].Select(Mark)];
        foreach (var shelf in new[] { _own, _shelf }.Distinct())
        {
            if (shelf.Kind == ShelfKind.Received) continue;
            shelf.All = [.. shelf.All.Select(Mark)];
            var page = shelf.Spool.Page;
            shelf.Spool = new Spool(page with { Items = [.. page.Items.Select(Mark)] }) { Loose = shelf.Spool.Loose };
        }
    }
}
