using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;
using static PKForge.App.Views.GiftInk;

namespace PKForge.App.Views;

/// <summary>A gift opened: the ribbon turned over with the card's facts on its back, what can be done with it, and its reception.</summary>
internal sealed partial class MysteryGiftPage
{
    /// <summary>One thing to do with the gift. A does the lit one, <paramref name="Key"/> this one from anywhere.</summary>
    private sealed record Act(string Does, PadButton? Key, string Glyph, bool On, Action Run);

    private WonderCardEntry? _open;
    private View _openedFrom;
    private bool _exporting;
    private int _act;

    // ── Opening it ─────────────────────────────────────────────────────────

    private void OpenCard(View from)
    {
        if (Current is not { } entry) return;
        // A finger opens a gift of another turn while that one is still coming.
        if (!_touch || _pull != 0) Halt();
        _running = false;
        _told = null;
        _openedFrom = from;
        _open = entry.Variants.FirstOrDefault(v => v.Gift.Id == entry.Gift.Id) ?? entry;
        ShowActs(exporting: false);
        TurnOver(opening: true);
        Seen = View.Card;
    }

    /// <summary>Every turn flips to its other side, from the top down.</summary>
    private void TurnOver(bool opening, Action? then = null)
    {
        var gift = _open!;
        Play(opening ? 520 : 380, (g, u) =>
        {
            if (!opening) u = 1 - u;
            float Of(int j) => Math.Clamp(u * 1.9f - 0.16f * (j + 3), 0, 1);
            var over = u > 0.55f;
            var backs = BackOf(gift);
            Scene(g, _shelf.Spool, TurnOf(_shelf) + (_touch ? Spin : 0), (over ? Opened() : Browsing()) with
            {
                Gift = gift, Live = false, Open = over,
                Flip = j => j == 0 ? 1 : Math.Abs(MathF.Cos(MathF.PI * Of(j))),
                Back = j => Of(j) > 0.5f ? backs(j) : null,
            });
        }, then);
    }

    private void CloseCard()
    {
        if (_openedFrom == View.Menu) { ToMenu(); return; }
        TurnOver(opening: false);
        Seen = View.Database;
    }

    private Look Opened()
    {
        var gift = _open ?? Current!;
        var variants = Current?.Variants ?? [];
        var several = variants.Count > 1;
        var language = gift.LanguageTag is { } tag ? GiftLanguages.DisplayName(tag) : "Wonder Card";
        var head = gift.Gift.Details?.Opens is { Length: > 0 } && !several ? new Heading("Mission card", Icon: "art_card")
            : IsItem(gift) && !several ? new Heading("Item card", Count(gift.Gift.Details?.Items.Count ?? 0, "item"), Icon: "art_card")
            : several ? new Heading(language, $"{1 + Math.Max(0, IndexOfVariant(variants, gift))} of {variants.Count}", gift.Compatible ? "" : "Not your save's", Keys: true, Said: Pink)
            : new Heading(language, gift.Compatible ? "" : "Not your save's", Icon: "art_card");
        var keys = new List<Cap>();
        if (several) keys.Add(new("LR", "Language", PadButton.R));
        keys.Add(new("A", _exporting ? "Export" : "Choose", PadButton.A));
        keys.Add(new("B", "Back", PadButton.B));
        return new Look
        {
            Head = head, Keys = keys, Says = _exporting ? "Export as" : _told ?? (_picking ? "The delivery person will have it" : Landing(gift)),
            Back = BackOf(gift), Front = ActsBack(Acts(), _act), Gift = gift, Open = true, Live = true, Around = AroundCard,
        };
    }

    private static int IndexOfVariant(IReadOnlyList<WonderCardEntry> variants, WonderCardEntry gift)
    {
        for (var i = 0; i < variants.Count; i++)
            if (variants[i].Gift.Id == gift.Gift.Id) return i;
        return -1;
    }

    private static readonly float[] BackColumns = [30, 154, 278];

    /// <summary>The card's facts, written on the turns around the white one.</summary>
    private Func<int, Back?> BackOf(WonderCardEntry e)
    {
        if (_touch) return TouchBackOf(e);
        var d = e.Gift.Details ?? new EventGiftDetails();
        Back Facts(params (string Name, string Value)[] facts)
        {
            var shown = facts.Where(f => f.Value.Length > 0).ToArray();
            return (g, v) =>
            {
                for (var i = 0; i < shown.Length; i++)
                {
                    var x = g.Text(BackColumns[i], v, shown[i].Name, Soft) + 7;
                    // The last one has the rest of the turn to itself.
                    var end = i == shown.Length - 1 ? Cross(g, v) - 8 : BackColumns[i + 1] - 8;
                    var value = GiftCloth.Wide(shown[i].Value) > end - x ? GiftArt.Initials(shown[i].Value) : shown[i].Value;
                    g.Text(x, v, GiftCloth.Cut(value, end - x), White);
                }
            };
        }
        var card = ("Card", NumberOf(e));
        var games = ("Games", GiftArt.GamesName(e.Source?.Games ?? ""));
        if (IsItem(e))
        {
            Back Goods(int from) => (g, v) =>
            {
                for (var i = 0; i < 3 && from + i < d.Items.Count; i++)
                {
                    var (item, x) = (d.Items[from + i], BackColumns[i]);
                    if (ItemOf(item.Name) is { } art) g.Picture(art.Image, art.Drawn, x + 6, v, 1);
                    var many = $"×{item.Quantity}";
                    x = g.Text(x + 19, v, GiftCloth.Cut(item.Name, 98 - GiftCloth.Wide(many)), White);
                    g.Text(x + 5, v, many, Soft);
                }
            };
            return j => j switch { -3 => Facts(card, ("Given", Given(e)), games), -2 => Goods(0), -1 => Goods(3), _ => (_, _) => { } };
        }
        var series = e.Series is WonderCardAlbum.OtherEvents or "Items" ? "" : e.Series;
        return j => j switch
        {
            -3 => Facts(card, ("Event", series), games),
            -2 => Facts(("OT", d.OriginalTrainer.Length > 0 ? d.OriginalTrainer : "You"), ("ID", d.TrainerId.Length > 0 ? d.TrainerId : "Yours"), ("Level", d.IsEgg ? "" : $"{e.Gift.Level}")),
            -1 => Facts(("Given", Given(e)), ("Met", d.MetLocation)),
            1 => (g, v) =>
            {
                for (var i = 0; i < Math.Min(4, d.Moves.Count); i++) MoveLine(g, 28 + i * 94, v, d.Moves[i], TypeOfMove(d, i), Dark, i == 3 ? Cross(g, v) - 324 : 78);
            },
            _ => (_, _) => { },
        };
    }

    // ── What can be done ───────────────────────────────────────────────────

    private List<Act> Acts()
    {
        var gift = _open ?? Current!;
        var (ours, item) = (Ours(gift), IsItem(gift));
        var inject = !HardcoreMode.Blocks(SaveAction.InjectEvent, out _);
        var export = !HardcoreMode.Blocks(SaveAction.ExportFile, out _);
        if (_picking) return [new("Add to save", null, "", inject, () => _ = KeepAsync(gift))];
        if (_exporting) return [new("Wonder Card", null, "", export, () => _ = ExportAsync(entity: false)), new("Pokémon", PadButton.X, "X", inject, () => _ = ExportAsync(entity: true))];
        var acts = new List<Act>();
        if (FromHome) acts.Add(new("To a game", null, "", inject && TakersOf(gift).Count > 0, () => _ = ToGameAsync()));
        if (ours) acts.Add(new(item && gift.Gift.Details?.Opens is not { Length: > 0 } ? "Add to Bag" : "Receive", null, "", inject && (item || _place is not null), () => _ = ReceiveAsync()));
        if (!item) acts.Add(new("To Bank", PadButton.X, "X", inject, () => _ = ToBankAsync()));
        // An item card is one file; a Pokémon's asks which, in the same place.
        acts.Add(new("Export", PadButton.Y, "Y", export || (inject && !item), item ? () => _ = ExportAsync(entity: false) : () => { ShowActs(exporting: true); MenuSounds.Play(MenuSound.Open); }));
        return acts;
    }

    private void ShowActs(bool exporting)
    {
        (_exporting, _changedAt) = (exporting, Environment.TickCount64);
        _act = Math.Max(0, Acts().FindIndex(a => a.On));
    }

    /// <summary>The white turn cut into what can be done; the lit part is dark, its slits lean like the gift's ribbon.</summary>
    private Back ActsBack(List<Act> acts, int lit) => (g, v) =>
    {
        if (_touch) { TouchActs(g, v, acts, lit); return; }
        float[] widths = acts.Count switch { 1 => [220], 2 => [214, 156], _ => [164, 112, 94] };
        var x = 30f;
        for (var i = 0; i < acts.Count; i++)
        {
            var (act, wide) = (acts[i], widths[i]);
            var on = i == lit && act.On;
            if (on) g.Poly(GiftInk.Ink, P(x - 2.6f, v - 19), P(x + wide - 12.6f, v - 19), P(x + wide - 7.4f, v + 18), P(x + 2.6f, v + 18));
            // A does the lit one, so A is drawn there and nowhere else.
            var glyph = on ? "A" : act.Glyph;
            if (glyph.Length > 0) g.Key(glyph, x + 19, v - 0.5f, act.On ? Pink : new SKColor(196, 176, 200));
            var ink = on ? White : act.On ? GiftInk.Ink : new SKColor(178, 158, 184);
            g.Text(x + (glyph.Length > 0 ? 35 : 12), v, act.Does, ink, i == 0 && GiftCloth.Wide(act.Does, 6) < wide - 50 ? 6 : 3);
            var y = g.Y(x + wide / 2, v);
            g.Hit(new SKRect(x - 2, y - 26, x + wide - 8, y + 26), act.On ? act.Run : () => { });
            x += wide;
        }
    };

    private void OnCard(PadButton button)
    {
        var acts = Acts();
        void Light(int by)
        {
            for (var i = _act + by; i >= 0 && i < acts.Count; i += by)
                if (acts[i].On) { _act = i; return; }
        }
        switch (button)
        {
            case PadButton.Left or PadButton.Up: Light(-1); break;
            case PadButton.Right or PadButton.Down: Light(1); break;
            case PadButton.L: OtherLanguage(-1); break;
            case PadButton.R: OtherLanguage(1); break;
            case PadButton.A: if (acts[_act].On) acts[_act].Run(); break;
            case PadButton.B: if (_exporting) { ShowActs(exporting: false); MenuSounds.Closed(this); } else CloseCard(); break;
            default: if (acts.FirstOrDefault(a => a.Key == button) is { On: true } act) act.Run(); break;
        }
    }

    private void OtherLanguage(int direction)
    {
        var variants = Current?.Variants ?? [];
        if (variants.Count < 2) return;
        _told = null;
        _open = variants[(Math.Max(0, IndexOfVariant(variants, _open!)) + direction + variants.Count) % variants.Count];
    }

    // ── Doing it ───────────────────────────────────────────────────────────

    private WonderCardEntry? _got;
    private string _gotText = "", _gotWhere = "";
    // The save is written: the reception can go on past its last beat.
    private bool _written;

    private const int ReceptionMs = 3900;

    private void StartReception(WonderCardEntry gift, string where)
    {
        var items = gift.Gift.Details?.Items ?? [];
        (_got, _gotWhere, _written) = (gift, where, false);
        _gotText = $"You received {(!IsItem(gift) ? NameOf(gift) : gift.Gift.Details?.Opens is { Length: > 0 } ? gift.Title : items.Count == 1 ? items[0].Name : Count(items.Count, "item"))}!";
        if (MotionSetting.Any)
        {
            Seen = View.Reception;
            Play(ReceptionMs, PaintReception);
        }
    }

    private void Received()
    {
        _written = true;
        Seen = View.Reception;
        Remark();
        _canvas.InvalidateSurface();
    }

    /// <summary>It did not happen: back to the card, with the reason in the key bar.</summary>
    private void NotReceived(string why)
    {
        _motion = null;
        _told = why;
        Seen = View.Card;
        MenuSounds.Play(MenuSound.Error);
        _canvas.InvalidateSurface();
    }

    private async Task ReceiveAsync()
    {
        if (_busy || _open is not { } entry) return;
        _busy = true;
        try
        {
            var (gift, item, place) = (entry.Gift, IsItem(entry), _place ?? new SlotRef(_vm.BoxIndex, 0));
            var id = GiftIdOf(entry);
            StartReception(entry, entry.Gift.Details?.Opens is { Length: > 0 } opens ? $"Opens {opens}" : item ? "Your Bag" : _vm.BoxIndex < 0 ? "Your party" : BoxName);
            var received = item
                ? await _vm.RunMutationAsync(s => _service.ReceiveItems(s, id), 0, refreshSlot: false, changeDescription: $"Mystery Gift: {entry.Title}", action: SaveAction.InjectEvent)
                : await _vm.RunMutationAsync(s => _service.Receive(s, id, place.Box, place.Slot), place.Slot, action: SaveAction.InjectEvent, lands: place);
            _repaintBox();
            if (!received)
            {
                // A refused write reopens the save: this page's session is gone, and the box says why.
                Close();
                return;
            }
            if (_profile is { } profile) _history.Record(InjectedGiftHistory.KeyFor(gift, profile));
            if (!item)
            {
                _missing.Remove(gift.Species);
                // The next free one after it, or the first again.
                _place = (_vm.OneList ? null : _vm.VisibleSlots.Where(s => s.Species is null && s.Box >= 0 && s.Slot > place.Slot).Select(s => (SlotRef?)new SlotRef(s.Box, s.Slot)).FirstOrDefault())
                    ?? _vm.FreeSlot();
            }
            Received();
        }
        finally { _busy = false; }
    }

    private async Task ToBankAsync()
    {
        if (_busy || _open is not { } entry) return;
        var services = IPlatformApplication.Current?.Services;
        if (services?.GetService<IBankService>() is not { } bank || services.GetService<ISaveEngine>() is not { } engine) return;
        _busy = true;
        try
        {
            StartReception(entry, "In the Bank");
            var (source, id) = (SourceOf(entry), GiftIdOf(entry));
            var added = await Task.Run(() =>
            {
                if (_service.ExportEntity(source, id) is not { } export) return null;
                var info = engine.TryDescribeEntity(export.Data, $"Mystery Gift · {entry.Title}", export.Format);
                return info is null ? null : bank.Add(export.Data, info);
            });
            if (added is null) { NotReceived("The Bank can't take this one"); return; }
            _gotWhere = $"Bank · box {added.Box + 1}";
            _history.Record(InjectedGiftHistory.KeyFor(entry.Gift, new EventGiftSaveProfile(entry.Gift.Generation, 0, InjectedGiftHistory.Bank)));
            Received();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            NotReceived($"Not sent. {ErrorText.Plain(error)}");
        }
        finally { _busy = false; }
    }

    private async Task ExportAsync(bool entity)
    {
        if (_busy || _open is not { } entry) return;
        _busy = true;
        try
        {
            var (source, id) = (SourceOf(entry), GiftIdOf(entry));
            if (await Task.Run(() => entity ? _service.ExportEntity(source, id) : _service.ExportCard(source, id)) is not { } export)
            {
                _told = "This one can't be exported";
                ShowActs(exporting: false);
                return;
            }
            var path = System.IO.Path.Combine(FileSystem.CacheDirectory, export.FileName);
            await File.WriteAllBytesAsync(path, export.Data);
            await Share.Default.RequestAsync(new ShareFileRequest { Title = entry.Title, File = new ShareFile(path) });
            ShowActs(exporting: false); // the share sheet was the answer
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _told = $"Not exported. {ErrorText.Plain(error)}";
            ShowActs(exporting: false);
        }
        finally
        {
            _busy = false;
            _canvas.InvalidateSurface();
        }
    }

    private void LeaveReception()
    {
        Seen = View.Database;
        Aim(_shelf, _shelf.Index);
        Play(520, (g, u) => Scene(g, _shelf.Spool, TurnOf(_shelf), Browsing() with { Dx = Winding(u), Facts = false, Mon = Math.Clamp(u * 2, 0, 1), Live = false }));
    }

    // ── The reception ──────────────────────────────────────────────────────

    /// <summary>
    /// The other turns run off, the gift goes dark in the middle and its ribbon closes on it. The bow drops,
    /// the knot beats three times, each time brighter, then gives: the ribbons fly apart and the gift stands in
    /// its own colours. A white ribbon says where it went, and a gold thread sews itself along it.
    /// </summary>
    private void PaintReception(GiftCloth g, float t)
    {
        var e = _got!;
        var item = IsItem(e);
        var colours = Colours(e);
        if (item) colours = [Mix(colours[0], White, 0.08f), Mix(colours[^1], Dark, 0.1f)];
        var close = Span(t, 0, 0.16f);
        Ground(g, _groundNow, 0.22f * close);
        var reveal = Span(t, 0.56f, 0.64f);
        var lit = new[] { 0.26f, 0.34f, 0.42f }.Sum(a => 0.13f * Span(t, a, a + 0.05f));
        Beams(g, colours, Math.Min(1, lit + 0.75f * reveal), 0.4f + 0.6f * reveal + lit);

        var middle = g.W / 2;
        const float centre = 232;
        if (reveal > 0)
        {
            var wide = 60 + (g.W + 360) * reveal;
            g.On(GiftPlane.Lean);
            Tall(g, v => middle - wide / 2 + (v - centre) * GiftCloth.Slope, Above(g), Below(g), [.. colours.Select(c => Mix(c, White, 0.1f))], wide);
            Beams(g, colours, 0.3f, 1);
        }
        if (t < 0.16f)
        {
            var backs = BackOf(e);
            var (s, here) = (_shelf.Spool, TurnOf(_shelf));
            foreach (var j in _touch ? TurnsAround(g) : [-3, -2, -1, 1])
                if (s.Turns.Count > 0)
                    Turn(g, s.Endless || (here + j >= 0 && here + j < s.Turns.Count) ? s : null, here + j, TurnAt(j), TurnTall, 0, DyeOf(s, here + j), new Look(), false, false, (g.W + 120) * Span(t, 0.02f * Math.Abs(j) - 0.02f, 0.02f * Math.Abs(j) + 0.1f), 1, backs(j));
        }

        var fromX = Cross(g, Sel) + CrossWide / 2;
        var (cx, cv) = (fromX + (middle - fromX) * close, Sel + (centre - Sel) * close);
        var width = CrossWide + (58 - CrossWide) * close;
        var pull = Span(t, 0.5f, 0.6f);
        var beat = new[] { 0.30f, 0.38f, 0.46f }.Sum(at => Math.Max(0, 1 - Math.Abs(t - at) / 0.02f));
        var shake = 1.5f * beat * ((int)(t * 400) % 2 == 0 ? -1 : 1);
        float X(float v) => cx - width / 2 + (v - cv) * GiftCloth.Slope;

        // The tallest stay a size smaller: larger, they would leave the screen by the top.
        float Grown(float feet) => item || e.Gift.Details?.IsEgg != true && BigOf(LookOf(e.Gift)) is { } art && art.Drawn.Height * 3 > feet - 2 ? 2 : 3;

        void Own()
        {
            g.On(GiftPlane.Lean);
            if (pull <= 0) { Tall(g, X, Above(g), Below(g), [.. colours.Select(c => Mix(c, Mix(Cloth, Seam, 0.45f), close))], width); return; }
            // The knot gave: the two halves fly up and down, their ends cut.
            var (away, cloth) = (pull * 480, Mix(Cloth, Seam, 0.45f));
            foreach (var (from, to, up) in new[] { (Above(g), cv - away, true), (cv + away, Below(g), false) })
                if (to > from)
                    g.Poly(cloth, P(X(from), from), P(X(from) + width / 2, from + (up ? 0 : 14)), P(X(from) + width, from), P(X(to) + width, to), P(X(to) + width / 2, to - (up ? 14 : 0)), P(X(to), to));
        }
        if (pull < 1 && close <= 0.5f) Own();
        if (t < 0.58f)
        {
            var feet = PortraitFeet(g, e) + (g.Y(middle, centre) - ChosenTall / 2 + 88 - PortraitFeet(g, e)) * close;
            Portrait(g, e, cx + shake, feet, t < 0.1f ? 2 : Grown(g.Y(middle, centre) - ChosenTall / 2 + 88), dark: close * (1 - reveal));
        }
        if (pull < 1 && close > 0.5f) Own();
        if (pull < 1)
        {
            g.On(GiftPlane.Lean);
            var away = pull * (g.W * 0.75f);
            if (pull <= 0) Band(g, Edge - (Edge + 12) * close, g.W + 6, cv, ChosenTall, Cloth, Seam);
            else
            {
                Band(g, -10, cx - away, cv, ChosenTall, Cloth, Seam, cutEnd: true);
                Band(g, cx + away, g.W + 6, cv, ChosenTall, Cloth, Seam, cutStart: true);
            }
            if (t < 0.04f) NameOn(g, e, 1 - t / 0.04f);
        }
        var drop = Span(t, 0.13f, 0.2f);
        if (drop > 0 && t < 0.66f && GiftArt.Bow is { } bow)
        {
            var fall = Span(t, 0.5f, 0.62f);
            g.On(GiftPlane.Flat);
            g.Picture(bow, SKRect.Create(bow.Width, bow.Height), cx + shake, g.Y(cx, cv) + 13 - 260 * (1 - drop) + (g.H - 30) * fall * fall, beat > 0.5f ? 4 : 3);
        }
        if (t >= 0.58f)
        {
            var feet = g.Y(middle, centre) - ChosenTall / 2 + 88;
            Portrait(g, e, middle, feet - (item ? 30 : 0), Grown(feet));
            var flash = 1 - Span(t, 0.56f, 0.68f);
            g.On(GiftPlane.Flat);
            if (flash > 0) g.Rect(0, 0, g.W, g.H, Cloth.WithAlpha((byte)(200 * flash * flash)));
        }
        var says = Span(t, 0.72f, 0.82f);
        if (says > 0)
        {
            const float v = 304, tall = 54;
            g.On(GiftPlane.Lean);
            Band(g, -10, (g.W + 20) * says, v, tall, Cloth, Seam, cutEnd: says < 1);
            var sewn = Span(t, 0.84f, 0.97f);
            if (sewn > 0) GoldThread(g, 0, (g.W + 8) * sewn, v, tall);
            if (says > 0.7f)
            {
                g.On(GiftPlane.Lean, alpha: Math.Clamp((says - 0.7f) / 0.3f, 0, 1));
                var room = g.W - 48 - GiftCloth.Wide(_gotWhere) - 16;
                var size = GiftCloth.Wide(_gotText, 6) <= room ? 6 : 3;
                g.Text(26, v - 1, GiftCloth.Cut(_gotText, room, size), GiftInk.Ink, size);
                g.Text(g.W - 22, v - 1, _gotWhere, Level, align: SKTextAlign.Right);
            }
        }
        if (t < 1) return;
        if (_touch) TouchDone(g);
        else Foot(g, [new("A", "OK", PadButton.A)], null);
    }

    /// <summary>The leaning lights of the ground, in the gift's colours, brighter as it comes.</summary>
    private static void Beams(GiftCloth g, IReadOnlyList<SKColor> colours, float alpha, float spread)
    {
        if (alpha <= 0) return;
        g.On(GiftPlane.Flat);
        foreach (var (x0, wide, share) in new[] { (40f, 30f, .5f), (110, 70, .8f), (220, 26, .5f), (262, 130, 1), (420, 40, .7f), (488, 84, .8f), (600, 18, .5f) })
        {
            var (m, half) = ((x0 + wide / 2) * g.W / 640, wide * spread / 2);
            g.Poly(Mix(colours[(x0 > 300 ? 1 : 0) % colours.Count], White, 0.2f).WithAlpha((byte)(255 * Math.Clamp(alpha * share, 0, 1))),
                P(m - half + 45, 0), P(m + half + 45, 0), P(m + half, g.H), P(m - half, g.H));
        }
    }
}
