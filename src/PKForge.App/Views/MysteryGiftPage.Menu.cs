using PKForge.App.Services;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;
using static PKForge.App.Views.GiftInk;

namespace PKForge.App.Views;

/// <summary>The way in, a wrapped gift whose four corners each lead somewhere, and the cards the save keeps.</summary>
internal sealed partial class MysteryGiftPage
{
    private const float KnotV = 238, KnotWide = 46, KnotTall = 42;
    private static readonly SKColor[] Corner = [new(92, 34, 96), new(30, 66, 104), new(70, 44, 120), new(112, 34, 66)];
    // 0 the database, 1 the gift of the day, 2 the save's cards, 3 the received ones: right column then left.
    private int _corner;

    private static float Knot(GiftCloth g, float v) => 214 + g.Extra / 3 + (v - KnotV) * GiftCloth.Slope;

    private void ToMenu()
    {
        (Seen, _told) = (View.Menu, null);
        Play(420, (g, u) => PaintMenu(g, 0, 0.35f + 0.65f * u));
    }

    /// <param name="away">How far the bow has fallen, undone.</param>
    /// <param name="tied">How far the gift is wrapped: its ribbons drawn, then its bow.</param>
    /// <param name="left">What is left of the gift of the day once the paper is open.</param>
    private void PaintMenu(GiftCloth g, float away, float tied = 1, bool wrapped = true, float left = 1)
    {
        Ground(g, _groundNow);
        g.On(GiftPlane.Lean);
        var (over, under) = (KnotV - KnotTall / 2, KnotV + KnotTall / 2);
        var (top, foot, right) = (Above(g), Below(g), g.W + 6);
        // A finger has no cursor: the four corners are all there.
        bool Lit(int k) => k == _corner || _touch && !_byPad;
        SKColor Paper(int k) => (Lit(k) ? Corner[k] : Mix(Corner[k], Dark, 0.52f)).WithAlpha((byte)(Lit(k) ? 235 : 215));
        g.Poly(Paper(0), P(Knot(g, top) + KnotWide, top), P(right, top), P(right, over), P(Knot(g, over) + KnotWide, over));
        g.Poly(Paper(1), P(Knot(g, under) + KnotWide, under), P(right, under), P(right, foot), P(Knot(g, foot) + KnotWide, foot));
        g.Poly(Paper(2), P(-10, top), P(Knot(g, top), top), P(Knot(g, over), over), P(-10, over));
        g.Poly(Paper(3), P(-10, under), P(Knot(g, under), under), P(Knot(g, foot), foot), P(-10, foot));

        SKColor Said(int k) => Lit(k) ? White : Soft;
        SKColor Low(int k) => Lit(k) ? Soft : Dim;
        var side = g.Extra / 3;

        // The database, two lengths of it passing by.
        var x = 278 + side;
        for (var r = 0; r < 2; r++)
        {
            var (v, from) = (172 + 34 * r, 276 + 4 * r + side);
            g.On(GiftPlane.Lean);
            Band(g, from, right, v, 28, Mix(Dyes[r], Dark, Lit(0) ? 0 : 0.45f), cutStart: true);
            g.On(GiftPlane.Flat);
            for (var i = 0; i * 39 + from + 32 < g.W + (ScreenEdge.OnRight ? -18 : 20) && _parade.Count > 0; i++)
                Mini(g, _parade[(r * _parade.Count / 2 + i) % _parade.Count], from + 32 + i * 39, g.Y(from + 32 + i * 39, v) - 1, Lit(0) ? 1 : 0.6f);
        }
        g.On(GiftPlane.Lean);
        g.Text(x, 106, "Gift database", Said(0), 6);
        g.Text(x, 134, _restReady ? $"{Count(_events.Values.Sum(), "event")}, Gen 4 to Gen 9" : FromHome ? "Gen 4 to Gen 9" : Count(_own.Spool.Page.Total, "event"), Low(0));

        // The gift of the day.
        x = 306 + side;
        if (_today is { } today)
        {
            var e = today.Entry;
            var room = PaintToday(g, e, left, dark: Lit(1) ? 0 : 0.45f) - 8 - x;
            g.On(GiftPlane.Lean);
            var years = today.Years == 1 ? "1 year ago" : $"{today.Years} years ago";
            g.Text(x, 280, years + (today.DaysAgo switch { 0 => " today", 1 => " yesterday", < 7 => " this week", _ => "" }), Lit(1) ? Pink : new SKColor(170, 80, 130));
            var name = NameOf(e);
            var wide = room - (e.Gift.Shiny ? 16 : 0);
            var size = GiftCloth.Wide(name, 6) <= wide ? 6 : 3;
            var end = g.Text(x, 302, GiftCloth.Cut(name, wide, size), Said(1), size);
            if (e.Gift.Shiny) Star(g, end + 5, 288, Gold);
            if (!IsItem(e)) g.Text(x, 325, GiftCloth.Cut(e.Title, room), Low(1));
            g.Text(x + 2, 342, Given(e), Low(1));
        }
        else g.Text(x, 302, _rest.IsCompleted ? "No gift today" : "Today's gift…", Low(1), 6);

        // What the save keeps, what was received.
        g.On(GiftPlane.Lean);
        g.Text(16, 140, FromHome ? "Community" : "In this save", Said(2), 6);
        if (FromHome && GiftCloth.IconOf("px_community") is { } crowd)
            g.Picture(crowd, SKRect.Create(crowd.Width, crowd.Height), 32, 190, 1, alpha: Lit(2) ? 1 : 0.5f, tint: Pale);
        var kept = _cards.Count(c => !c.Empty);
        g.Text(16, 163, FromHome ? "Event boxes for your Bank" : !_keeps ? "This game keeps no cards." : _cards.Count == 0 ? "No card yet." : _writes ? $"{Count(kept, "card")} of {_cards.Count}" : Count(kept, "card"), Low(2));
        g.Text(16, 292, "Received", Said(3), 6);
        g.Text(16, 316, Count(_receivedCount, "gift"), _touch ? Low(3) : _corner == 3 ? Gold : new SKColor(170, 130, 80));
        g.On(GiftPlane.Flat);
        var shown = _cards.Where(c => c.Species > 0).Take(4).ToArray();
        for (var i = 0; i < shown.Length; i++) Mini(g, new SpriteLook(shown[i].Species, 0, false), 32 + i * 40, g.Y(32 + i * 40, 190), Lit(2) ? 1 : 0.5f);
        if (!wrapped) return;

        // The two ribbons and the artist's bow where they cross.
        g.On(GiftPlane.Lean);
        KnotUp(g, v => Knot(g, v), KnotWide, top + (foot - top) * Ease(tied * 2), [Mix(Cloth, Seam, 0.5f)]);
        Band(g, -10, -10 + (g.W + 16) * Ease(tied * 2), KnotV, KnotTall, Cloth, Seam);
        Title(g);
        var bow = Ease(tied * 2 - 1);
        if (bow > 0 && GiftArt.Bow is { } art)
        {
            var at = Knot(g, KnotV) + KnotWide / 2;
            g.Picture(art, SKRect.Create(art.Width, art.Height), at, g.Y(at, KnotV) + 14 + away - (g.H - 60) * (1 - bow), 3);
        }
        var keys = new List<Cap> { new("A", "Open", PadButton.A), new("−", "Search", PadButton.Select) };
        if (_writes) keys.Add(new("+", "Card file", PadButton.Start));
        keys.Add(new("B", "Close", PadButton.B));
        Foot(g, keys, _told ?? (_profile is null ? "" : $"{_profile.GameLabel} · {(_place is null ? NoRoom : BoxName)}"));
        if (_touch) { AroundMenu(g); return; }
        if (tied < 1) return;
        var (kx, ky) = (Knot(g, KnotV) + KnotWide / 2, g.Y(Knot(g, KnotV), KnotV));
        foreach (var (k, area) in new[] { (0, new SKRect(kx, 0, g.W, ky - 40)), (1, new SKRect(kx, ky, g.W, g.H - 28)), (2, new SKRect(0, 44, kx, ky)), (3, new SKRect(0, ky + 40, kx, g.H - 28)) })
            g.Hit(area, () => { if (_corner == k) OnMenu(PadButton.A); else _corner = k; });
    }

    /// <summary>The gift of the day, whole between the ribbon and the keys. Returns where it starts, for the words beside it.</summary>
    private float PaintToday(GiftCloth g, WonderCardEntry e, float alpha, float dark)
    {
        g.On(GiftPlane.Flat);
        var (x, feet) = (g.W - 90, g.H - (_touch ? 20 : 30));
        var hidden = new SKColor(30, 10, 40);
        float Stand(GiftPicture art, float most)
        {
            var k = Largest(g, art.Drawn.Width, art.Drawn.Height, x, feet, most);
            g.Stand(art.Image, art.Drawn, x, feet, k, alpha, dark, hidden);
            return x - art.Drawn.Width * k / 2;
        }
        if (!IsItem(e))
        {
            if (e.Gift.Details?.IsEgg == true && EggArt() is { } egg) return Stand(egg, 9);
            return BigOf(LookOf(e.Gift)) is { } mon ? Stand(mon, 3) : g.W - 165;
        }

        var names = e.Gift.Details?.Items.Take(5).Select(i => i.Name).ToArray() ?? [];
        if (names.Length <= 1)
        {
            if (names.Length == 1 && ItemOf(names[0]) is { } one) return Stand(one, 6);
            if (GiftCloth.IconOf("art_gift") is { } gift) g.Picture(gift, SKRect.Create(gift.Width, gift.Height), x, feet - 48, 4, alpha: alpha, tint: Pale, dark: dark);
            return x - 60;
        }
        // Two side by side; more of them smaller, in two rows.
        var (size, step) = names.Length == 2 ? (3, 70) : (2, 48);
        var first = names.Length == 2 ? 2 : (names.Length + 1) / 2;
        for (var i = 0; i < names.Length; i++)
        {
            var (row, at, count) = i < first ? (0, i, first) : (1, i - first, names.Length - first);
            var bottom = row == 0 && names.Length > first ? feet - step - 4 : feet;
            if (ItemOf(names[i]) is { } item)
                g.Stand(item.Image, item.Drawn, x + (at - (count - 1) / 2f) * step, bottom, size, alpha, dark, hidden);
        }
        return x - first * step / 2f;
    }

    /// <summary>
    /// The largest size at which a picture stands whole under the ribbon, which leans: its top left corner is the
    /// first to touch. Whole pixels of the sheet, then whole pixels of the screen.
    /// </summary>
    private static float Largest(GiftCloth g, float wide, float tall, float x, float feet, float most)
    {
        bool Fits(float k) => wide * k <= 150 && feet - tall * k >= g.Y(x - wide * k / 2, KnotV + KnotTall / 2) + 3;
        for (var k = most; k >= 2; k--) if (Fits(k)) return k;
        var pixel = Math.Max(1, (int)MathF.Ceiling(2 * g.Unit) - 1);
        while (pixel > 1 && !Fits(pixel / g.Unit)) pixel--;
        return pixel / g.Unit;
    }

    /// <summary>The upright ribbon of the wrapping, down to <paramref name="end"/>; it takes the gift's colours as it is undone.</summary>
    private static void KnotUp(GiftCloth g, Func<float, float> x, float wide, float end, IReadOnlyList<SKColor> colours) => Tall(g, x, Above(g), end, colours, wide);

    private void OnMenu(PadButton button)
    {
        _told = null;
        switch (button)
        {
            case PadButton.Left: if (_corner < 2) _corner += 2; break;
            case PadButton.Right: if (_corner >= 2) _corner -= 2; break;
            case PadButton.Up: _corner &= 2; break;
            case PadButton.Down: _corner |= 1; break;
            case PadButton.A: OpenCorner(); break;
            case PadButton.Select: _ = SearchMenuAsync(); break;
            case PadButton.Start when _writes: _ = FromFileAsync(); break;
            case PadButton.B: Close(); break;
        }
    }

    /// <summary>From Home there is no ribbon of the save's own: the search goes through every generation.</summary>
    private async Task SearchMenuAsync()
    {
        if (!FromHome) { await SearchAsync(() => _own); return; }
        if (await RestAsync()) await SearchAsync(Everything);
    }

    private void OpenCorner()
    {
        switch (_corner)
        {
            case 0 when FromHome: _ = OpenGenerationsAsync(); break;
            case 0: Unwrap(); break;
            case 1 when _today is { } today:
                // Its own ribbon is behind it, so that closing the card is already browsing.
                var shelf = Ours(today.Entry) ? _own : ShelfOf(today.Entry.Gift.Generation);
                var at = IndexOf(shelf.Spool.Page, today.Entry);
                if (at < 0)
                {
                    shelf = Prepare(new Shelf(ShelfKind.Generation, _library[today.Entry.Gift.Generation], today.Entry.Gift.Generation));
                    at = IndexOf(shelf.Spool.Page, today.Entry);
                }
                if (at < 0) break;
                _shelf = shelf;
                Aim(shelf, at);
                _wanted = _column;
                OpenCard(View.Menu);
                break;
            case 2 when FromHome: _ = CollectionCenter.ShowAsync(_host); break;
            case 2 when _keeps: OpenInSave(); break;
            case 2: _told = "This game keeps no Mystery Gift cards."; break;
            case 3: _ = OpenReceivedAsync(); break;
        }
    }

    /// <summary>The bow falls, the ribbons that wrapped the gift become the database's, and the rest winds on.</summary>
    private void Unwrap()
    {
        _shelf = _own;
        Halt();
        Aim(_own, _own.Index);
        _wanted = _column;
        Play(760, (g, u) =>
        {
            if (u < 0.28f) { PaintMenu(g, (g.H - 30) * MathF.Pow(u / 0.28f, 2)); return; }
            var e = Ease((u - 0.28f) / 0.72f);
            var s = _own.Spool;
            if (s.Turns.Count == 0) { Scene(g, s, 0, Browsing() with { Live = false }); return; }
            var here = TurnOf(_own);
            // What was on the paper goes first.
            if (e < 0.3f) PaintMenu(g, 0, wrapped: false, left: Math.Clamp(1 - e / 0.2f, 0, 1));
            else Ground(g, _groundNow);
            foreach (var j in _touch ? TurnsAround(g) : [-3, -2, -1, 2, 1])
                if (s.Endless || (here + j >= 0 && here + j < s.Turns.Count))
                    Turn(g, s, here + j, TurnAt(j), TurnTall, 0, DyeOf(s, here + j), new Look(), s.Turns[s.Around(here + j)].Last, false, (g.W + 80) * (1 - Ease(Math.Clamp(e * 1.5f - 0.1f * Math.Abs(j), 0, 1))), 1, null);
            var gift = Current!;
            var (v0, tall) = (KnotV + (Sel - KnotV) * e, KnotTall + (ChosenTall - KnotTall) * e);
            var (x0, wide) = (Knot(g, KnotV) + (Cross(g, Sel) - Knot(g, KnotV)) * e, KnotWide + (CrossWide - KnotWide) * e);
            g.On(GiftPlane.Lean);
            KnotUp(g, v => x0 + (v - v0) * GiftCloth.Slope, wide, Below(g), [.. Colours(gift).Select(c => Mix(Mix(Cloth, Seam, 0.5f), c, e))]);
            if (e > 0.5f) Portrait(g, gift, PortraitX(g), PortraitFeet(g, gift), alpha: (e - 0.5f) * 2);
            g.On(GiftPlane.Lean);
            Band(g, -10 + (Edge + 10) * e, g.W + 6, v0, tall, Cloth, Seam);
            Title(g);
            Foot(g, [], null);
        });
        Seen = View.Database;
    }

    // ── In this save ───────────────────────────────────────────────────────

    /// <summary>A place for a card in the save, whichever way the game's were read.</summary>
    private sealed record Kept(int Slot, string Title, int Id, string Format, int Species, int Level, bool Empty, bool Used, bool Record);

    private int KeptPerTurn => _touch ? 8 : 6;
    private bool _keeps, _writes;
    private IReadOnlyList<Kept> _cards = [];
    private IReadOnlyList<int> _flagged = [];
    private int _flags, _kept, _number;
    // The database is open to choose a card for the save.
    private bool _picking;

    private bool CanKeep => _writes && !HardcoreMode.Blocks(SaveAction.InjectEvent, out _);
    private bool CanFlag(Kept card) => card.Id > 0 && card.Id < _flags;
    private Kept? Chosen => _kept < _cards.Count ? _cards[_kept] : null;
    private int _receivedCount => _restReady ? _receivedShown ??= ReceivedGifts().Count : _own.All.Where(Got).DistinctBy(e => e.VariantKey).Count();
    private int? _receivedShown;

    private void ReadInbox()
    {
        try
        {
            _writes = MysteryGiftSlotService.IsSupported(_session);
            if (_writes && MysteryGiftSlotService.Load(_session) is { } album)
            {
                _cards = [.. album.Slots.Select(s => new Kept(s.Index, s.Title, s.CardId, s.Format, s.IsEntity ? s.Species : 0, s.Level, s.IsEmpty, s.Used, false))];
                (_flagged, _flags) = (album.ReceivedFlags, album.FlagMax);
            }
            else
            {
                var inbox = _session.GetMysteryGiftInbox();
                _keeps = inbox.Supported;
                _cards = [.. inbox.Cards.Select(c => new Kept(c.Slot, c.Title, c.CardId, c.Type, c.IsEntity ? c.Species : 0, c.Level, false, c.GiftUsed, c.IsReceivedRecord))];
            }
            _keeps |= _writes;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // The database is there all the same.
            AppLog.Error("events", "The save's gift cards could not be read", error);
            (_writes, _keeps, _cards) = (false, false, []);
        }
        _kept = Math.Clamp(_kept, 0, Math.Max(0, _cards.Count - 1));
    }

    private void OpenInSave()
    {
        (Seen, _told) = (View.InSave, null);
        Play(420, (g, u) => PaintInSave(g, 1 - u));
    }

    /// <summary>The database's own entry for a card the save keeps, or one made from what the save says.</summary>
    private WonderCardEntry EntryOf(Kept card) =>
        _own.All.FirstOrDefault(e => e.Gift.CardId == card.Id && e.Gift.Species == card.Species && (card.Species > 0 || IsItem(e)) && (e.LanguageTag == SaveLanguage || e.OriginalTitle == card.Title))
        ?? _own.All.FirstOrDefault(e => e.Gift.CardId == card.Id && e.Gift.Species == card.Species && card.Species > 0)
        ?? new WonderCardEntry(new EventGift(-1, card.Title, "", card.Species, card.Level, false, card.Id, _session.Generation, 0, null, card.Species > 0 ? EventGiftKind.Pokemon : EventGiftKind.Item, new EventGiftDetails { Format = card.Format }),
            card.Title.Length > 0 ? card.Title : "A gift", card.Title, null, null, card.Species > 0 ? SpeciesName(card.Species) : "", "", null, true, false, "");

    private string StateOf(Kept card) => card.Record ? "It was received." : card.Used ? "It was collected." : "The delivery person still has it.";

    private void PaintInSave(GiftCloth g, float away)
    {
        if (_touch) { TouchInSave(g, away); return; }
        Ground(g, _groundNow);
        var card = Chosen;
        var entry = card is { Empty: false } ? EntryOf(card) : null;
        var here = _kept / KeptPerTurn;
        var turns = Math.Max(1, (_cards.Count + KeptPerTurn - 1) / KeptPerTurn);
        var dye = Dyes[1];
        var none = new Look();
        float Off(int j) => (g.W + 40) * Ease(Math.Clamp(away * 1.5f - 0.1f * (3 - Math.Abs(j)), 0, 1));
        if (entry is not null)
        {
            var facts = BackOf(entry);
            Back[] backs = [facts(-3)!, facts(-2)!, (c, v) => c.Text(30, v, StateOf(card!), White)];
            for (var j = -3; j < 0; j++) Turn(g, null, 0, TurnAt(j), TurnTall, 0, dye, none, false, false, Off(j), 1, backs[j + 3]);
        }
        else if (here > 0) Turn(g, null, 0, TurnAt(-1), TurnTall, 0, dye, none, false, false, Off(-1), 1, SlotsBack(here - 1, dye));
        if (here + 1 < turns) Turn(g, null, 0, TurnAt(1), TurnTall, 0, Mix(dye, new SKColor(60, 90, 170), 0.3f), none, false, false, Off(1), 1, SlotsBack(here + 1, dye));
        OwnRibbon(g, entry is null ? [Mix(dye, Dark, 0.35f)] : Colours(entry));
        if (entry is not null) Portrait(g, entry, PortraitX(g), PortraitFeet(g, entry), alpha: 1 - away);
        Turn(g, null, 0, Sel, ChosenTall, 1, dye, none, false, false, 0, 1, SlotsBack(here, null));
        if (entry is not null)
        {
            NameOn(g, entry, 1 - away);
            Under(g, entry, false);
        }
        else
        {
            g.On(GiftPlane.Lean);
            g.Text(Cross(g, Sel) + 12, Sel + 1, _cards.Count == 0 ? "No card" : "Empty", GiftInk.Ink, 6);
            if (card is not null) g.Text(Cross(g, Sel + 36) + 12, Sel + 36, $"Takes a {card.Format} card.", White);
        }
        var kept = _cards.Count(c => !c.Empty);
        Head(g, new Heading("In this save", _writes ? $"{kept} of {_cards.Count}" : Count(kept, "card"), Icon: "art_storedgifts"));
        var keys = new List<Cap>();
        if (CanKeep)
        {
            if (card is { Empty: true }) keys.Add(new("A", "Add", PadButton.A));
            keys.Add(new("+", "Add from…", PadButton.Start));
            if (card is { Empty: false })
            {
                if (CanFlag(card)) keys.Add(new("Y", _flagged.Contains(card.Id) ? "Allow again" : "Mark received", PadButton.Y));
                keys.Add(new("X", "Delete", PadButton.X));
            }
        }
        if (_flags > 0) keys.Add(new("LR", "Numbers", PadButton.R));
        keys.Add(new("B", "Back", PadButton.B));
        var why = _writes && HardcoreMode.Blocks(SaveAction.InjectEvent, out var refused) ? refused : null;
        Foot(g, _asking?.Keys ?? keys, _asking?.Says ?? _told ?? why ?? (_profile?.GameLabel ?? ""));
    }

    /// <summary>Six of the save's places on a turn, after the numbers they have in the game.</summary>
    private Back SlotsBack(int turn, SKColor? dye) => (g, v) =>
    {
        var white = dye is null;
        if (white && _asking is { } ask) { AskBack(ask)(g, v); return; }
        var from = turn * KeptPerTurn;
        var n = Math.Min(KeptPerTurn, _cards.Count - from);
        if (n <= 0) return;
        var tall = white ? ChosenTall : TurnTall;
        g.Rect(Edge, v - tall / 2, Edge + 45, v + tall / 2, white ? GiftInk.Ink : Mix(dye!.Value, Dark, 0.45f));
        g.Text(Edge + 22, v, n == 1 ? $"{from + 1}" : $"{from + 1}-{from + n}", White, align: SKTextAlign.Center);
        var line = white ? Seam : Mix(dye!.Value, White, 0.32f);
        for (var i = 0; i < n; i++)
        {
            var x = Edge + 45 + 56 * (i + 0.5f);
            if (_cards[from + i].Empty)
                g.Stitches(line, path =>
                {
                    for (var k = -11; k < 12; k += 6)
                    {
                        path.AddRect(SKRect.Create(x + k, v - 11, 4, 1));
                        path.AddRect(SKRect.Create(x + k, v + 10, 4, 1));
                        path.AddRect(SKRect.Create(x - 12, v + k, 1, 4));
                        path.AddRect(SKRect.Create(x + 11, v + k, 1, 4));
                    }
                });
            else if (_flagged.Contains(_cards[from + i].Id)) GoldThread(g, x - 18, x + 18, v, tall);
            if (white && from + i == _kept) Corners(g, x, v, 46, ChosenTall - 5, Hot);
        }
        g.On(GiftPlane.Flat);
        for (var i = 0; i < n; i++)
        {
            var (x, index) = (Edge + 45 + 56 * (i + 0.5f), from + i);
            var y = g.Y(x, v);
            if (_cards[index] is { Empty: false } card)
            {
                if (card.Species > 0) Mini(g, new SpriteLook(card.Species, 0, false), x, y - 1);
                else Mini(g, EntryOf(card), x, y - 1);
            }
            g.Hit(new SKRect(x - 28, y - tall / 2, x + 28, y + tall / 2), () => { if (_asking is null) (_kept, _told) = (index, null); });
        }
    };

    private void OnInSave(PadButton button)
    {
        if (_asking is { } ask)
        {
            if (button == PadButton.A) { _asking = null; ask.Yes(); }
            else if (button == PadButton.B) { _asking = null; MenuSounds.Play(MenuSound.Cancel); }
            return;
        }
        var card = Chosen;
        switch (button)
        {
            case PadButton.Left or PadButton.Right or PadButton.Up or PadButton.Down:
                var to = _kept + button switch { PadButton.Left => -1, PadButton.Right => 1, PadButton.Up => -KeptPerTurn, _ => KeptPerTurn };
                // A short last turn still answers to down.
                if (to >= _cards.Count && button == PadButton.Down && _kept / KeptPerTurn < (_cards.Count - 1) / KeptPerTurn) to = _cards.Count - 1;
                if (to >= 0 && to < _cards.Count) _kept = to;
                _told = null;
                break;
            case PadButton.A when CanKeep && card is { Empty: true }: PickForSave(); break;
            case PadButton.Start when CanKeep: _ = AddFromAsync(); break;
            case PadButton.Y when CanKeep && card is { Empty: false } && CanFlag(card):
                var got = _flagged.Contains(card.Id);
                _ = GiveAsync(s => MysteryGiftSlotService.SetReceivedFlag(s, card.Id, !got), got ? "Can be received again" : "Counts as received");
                break;
            case PadButton.X when CanKeep && card is { Empty: false }:
                MenuSounds.Play(MenuSound.Warning);
                _asking = new Question("Delete card", "Delete", "Keep", "Restore points can undo it.", () => _ = GiveAsync(s => MysteryGiftSlotService.Delete(s, card.Slot), "Deleted"));
                break;
            case PadButton.L or PadButton.R when _flags > 0: (Seen, _told, _number) = (View.Numbers, null, 0); break;
            case PadButton.B:
                if (_door == GiftDoor.InSave) Close();
                else ToMenu();
                break;
        }
    }

    /// <summary>The database, to choose what goes in the save.</summary>
    private async Task AddFromAsync()
    {
        if (_busy) return;
        _busy = true;
        string? from;
        try
        {
            from = await PadMenu.ShowAsync(_host, "Add a card", null,
                new PadOption("From the gift database", IconPath: "events"), new PadOption("From a card file", IconPath: "file"));
        }
        finally { _busy = false; }
        if (from is null || _closed) return;
        if (from == "From a card file") await FromFileAsync();
        else { PickForSave(); _canvas.InvalidateSurface(); }
    }

    private void PickForSave()
    {
        if (_own.All.Count == 0) { _told = "The database has no card for this game."; return; }
        _picking = true;
        if (_own.Query.Search.Length > 0)
        {
            _own.Query = _own.Query with { Search = "" };
            Wind(_own);
        }
        Show(_own, _own.Index);
    }

    private async Task KeepAsync(WonderCardEntry gift)
    {
        if (_busy) return;
        _busy = true;
        SlotExport? card;
        var (source, id) = (SourceOf(gift), GiftIdOf(gift));
        try { card = await Task.Run(() => _service.ExportCard(source, id)); }
        finally { _busy = false; }
        if (card is null) { _told = "This card couldn't be read"; _canvas.InvalidateSurface(); return; }
        await PutAsync(card.Data, card.FileName, sure: true);
    }

    private async Task FromFileAsync()
    {
        if (_busy) return;
        _busy = true;
        byte[]? bytes = null;
        var name = "";
        try
        {
            // Gift files have no type Android knows: any file can be picked, it's checked once read.
            if (await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "Pick a Mystery Gift card" }) is not { } file) return;
            name = file.FileName;
            bytes = await File.ReadAllBytesAsync(file.FullPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _told = "That file couldn't be read."; }
        finally { _busy = false; _canvas.InvalidateSurface(); }
        if (bytes is not null) await PutAsync(bytes, name, sure: false);
    }

    /// <summary>Puts a card in the save's first free place, or in the one it is asked to replace.</summary>
    private async Task PutAsync(byte[] bytes, string fileName, bool sure)
    {
        if (_busy) return;
        _busy = true;
        int? place;
        int? replace = null;
        try
        {
            var check = await Task.Run(() => MysteryGiftSlotService.Check(_session, bytes, fileName));
            if (check.Refusal is { } refusal) { await PadMenu.ShowAsync(_host, check.Title, refusal, "OK"); return; }
            if (check.FreeSlot is null)
            {
                if (check.Replaceable.Count == 0) { await PadMenu.ShowAsync(_host, check.Title, $"No {check.Format} slot can take this card.", "OK"); return; }
                if (await PickerMenu.ShowAsync(_host, "Every slot is taken. Replace which?", [.. check.Replaceable.Select(i => new PickItem(i, _cards.FirstOrDefault(c => c.Slot == i)?.Title ?? $"Slot {i + 1}", Detail: $"Slot {i + 1}"))]) is not { } picked) return;
                replace = picked.Id;
            }
            // A card chosen in the database was seen; a file's name says little.
            else if (!sure && !await PadMenu.ConfirmAsync(_host, "Add this card?", $"{check.Title}. The delivery person will have it.", "Add")) return;
            place = replace ?? check.FreeSlot;
        }
        finally { _busy = false; _canvas.InvalidateSurface(); }
        if (!await GiveAsync(s => MysteryGiftSlotService.Write(s, bytes, fileName, replace), "Added")) return;
        _picking = false;
        _kept = Math.Max(0, _cards.ToList().FindIndex(c => c.Slot == place));
        var told = _told;
        OpenInSave();
        _told = told;
    }

    /// <summary>One backed-up write to the save's cards; <paramref name="said"/> goes in the key bar once it is done. False when it was refused.</summary>
    private async Task<bool> GiveAsync(Func<ISaveEngineSession, GenerationOutcome> edit, string said)
    {
        if (_busy) return false;
        _busy = true;
        try
        {
            var done = await WorldEventsMenu.WriteAsync(_vm, s => edit(s) is var outcome && outcome.Success ? outcome.Message : throw new InvalidOperationException(outcome.Message), SaveAction.InjectEvent);
            if (!done)
            {
                // A refused write reopens the save: this page's session is gone, and the box says why.
                Close();
                return false;
            }
            ReadInbox();
            _number = Math.Clamp(_number, 0, Math.Max(0, _flagged.Count - 1));
            (_told, _changedAt) = (said, Environment.TickCount64);
            return true;
        }
        finally { _busy = false; _canvas.InvalidateSurface(); }
    }

    // ── The card numbers the game counts as received ───────────────────────

    private int NumbersPerTurn => _touch ? 10 : 8;

    private void PaintNumbers(GiftCloth g)
    {
        if (_touch) { TouchNumbers(g); return; }
        Ground(g, _groundNow);
        var here = _number / NumbersPerTurn;
        var turns = (_flagged.Count + NumbersPerTurn - 1) / NumbersPerTurn;
        Back Row(int turn) => (c, v) =>
        {
            for (var i = turn * NumbersPerTurn; i < Math.Min(_flagged.Count, (turn + 1) * NumbersPerTurn); i++)
            {
                var (x, index) = (Edge + 26 + 46 * (i % NumbersPerTurn), i);
                c.Text(x, v, $"{_flagged[i]:0000}", turn == here ? GiftInk.Ink : White, align: SKTextAlign.Center);
                if (i == _number) Corners(c, x, v, 42, ChosenTall - 5, Hot);
                c.Hit(new SKRect(x - 23, c.Y(x, v) - 18, x + 23, c.Y(x, v) + 18), () => _number = index);
            }
        };
        for (var j = -3; j <= 1; j++)
            if (j != 0 && here + j >= 0 && here + j < turns) Turn(g, null, 0, TurnAt(j), TurnTall, 0, Dyes[1], new Look(), false, false, 0, 1, Row(here + j));
        Turn(g, null, 0, Sel, ChosenTall, 1, Dyes[1], new Look(), false, false, 0, 1, _flagged.Count == 0 ? (c, v) => c.Text(30, v, "No card counts as received.", GiftInk.Ink) : Row(here));
        Head(g, new Heading("Received", Count(_flagged.Count, "number"), Icon: "art_card"));
        var keys = new List<Cap>();
        if (CanKeep && _flagged.Count > 0) keys.Add(new("A", "Allow again", PadButton.A));
        keys.Add(new("LR", "Cards", PadButton.R));
        keys.Add(new("B", "Back", PadButton.B));
        Foot(g, keys, _told ?? (_flagged.Count == 0 ? "" : "The game won't give these cards twice."));
    }

    private void OnNumbers(PadButton button)
    {
        switch (button)
        {
            case PadButton.Left or PadButton.Right or PadButton.Up or PadButton.Down:
                var to = _number + button switch { PadButton.Left => -1, PadButton.Right => 1, PadButton.Up => -NumbersPerTurn, _ => NumbersPerTurn };
                if (to >= _flagged.Count && button == PadButton.Down && _number / NumbersPerTurn < (_flagged.Count - 1) / NumbersPerTurn) to = _flagged.Count - 1;
                if (to >= 0 && to < _flagged.Count) _number = to;
                _told = null;
                break;
            case PadButton.A when CanKeep && _number < _flagged.Count:
                var card = _flagged[_number];
                _ = GiveAsync(s => MysteryGiftSlotService.SetReceivedFlag(s, card, false), $"{card:0000} can be received again");
                break;
            case PadButton.L or PadButton.R or PadButton.B: (Seen, _told) = (View.InSave, null); break;
        }
    }
}
