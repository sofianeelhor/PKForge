using PKForge.App.Services;
using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// How the Bank draws all its boxes: leaning like the open one, five to a row, the one under the
/// cursor open beside them with what can be done to it.
/// </summary>
public sealed partial class BankBoxOverview
{
    private const float CardWidth = 68, CardHeight = 46, PitchX = 71, PitchY = 55, FirstRow = 62, Heading = 18, PaneTop = 202;

    private IReadOnlyList<ChipHit> _own = [];
    private ChipPage? _chipPage;
    /// <summary>The chosen action while the pad is in the open box's actions.</summary>
    private int? _acting;
    private ChipMinis? _minis;

    private int Across => 5 + (int)MathF.Max(0, (_chipPage?.Extra ?? 0) * 0.6f / PitchX);

    protected override (float Pitch, int Columns) Rows => (PitchY, Across);

    protected override BankOverviewLayout LayoutOf(IReadOnlyList<BankOverviewRun> runs, SKSizeI size)
    {
        _chipPage = new ChipPage(new SKImageInfo(size.Width, size.Height));
        var (cards, headings) = (new List<(int, int, int, SKRect)>(), new List<(int, SKRect)>());
        var (y, row) = (0f, 0);
        for (var run = 0; run < runs.Count; run++)
        {
            if (runs[run] is { Heading: true, Title: not null })
            {
                headings.Add((run, SKRect.Create(0, y, 200, Heading - 4)));
                y += Heading;
            }
            for (var i = 0; i < runs[run].Boxes.Count; i++)
            {
                var column = i % Across;
                if (i > 0 && column == 0) { y += PitchY; row++; }
                cards.Add((runs[run].Boxes[i], row, column, SKRect.Create(column * PitchX, y, CardWidth, CardHeight)));
            }
            if (runs[run].Boxes.Count > 0) { y += PitchY; row++; }
        }
        return new BankOverviewLayout(cards, headings, y, new SKRect(0, 0, 360, 4 * PitchY), row);
    }

    private sealed record Act(string Icon, string Label, Func<Task> Run);

    /// <summary>What can be done to the box under the cursor.</summary>
    private List<Act> Acts()
    {
        var box = Cursor;
        var locked = _bank.LockedBoxes.Contains(box);
        var group = GroupOf(box);
        var acts = new List<Act>
        {
            new("move", "Move", () => { PickUp(box); return Task.CompletedTask; }),
            new("rename", "Rename", () => RunAsync(() => _page.RenameBoxAsync(box))),
            new("create", "Before", () => AddBoxAsync(box, group)),
            new("create", "After", () => AddBoxAsync(box + 1, group)),
            new("fashion", "Wallpaper", () => RunAsync(() => _page.PickWallpaperAsync(box))),
            new("padlock", locked ? "Unlock" : "Lock", () =>
            {
                Status = _page.ToggleBoxLock(box) ? $"{BankBoxDecor.Label(box)} {(locked ? "unlocked" : "locked")}." : _page.StatusText;
                Reload();
                Repaint();
                return Task.CompletedTask;
            }),
            new("blocks", "Group", () => GroupMenuAsync(box)),
        };
        if (_boxes.Length > 1 && !locked) acts.Add(new("delete", "Delete", () => RunAsync(() => _page.DeleteBoxAsync(box))));
        return acts;
    }

    private void RunAct(int index)
    {
        var acts = Acts();
        _acting = null;
        Repaint();
        if (index < acts.Count) _ = acts[index].Run();
    }

    protected override int? OwnCursor => _acting;

    protected override bool CanPickUp()
    {
        // The keys belong to the box in hand from here on, not to its actions.
        _acting = null;
        return true;
    }

    protected override bool OwnButton(PadButton button)
    {
        if (_acting is not { } at) return false;
        var count = Acts().Count;
        switch (button)
        {
            case PadButton.Left: _acting = at % 2 == 1 ? at - 1 : at; break;
            case PadButton.Right: _acting = at % 2 == 0 && at + 1 < count ? at + 1 : at; break;
            case PadButton.Up: _acting = at >= 2 ? at - 2 : at; break;
            case PadButton.Down: _acting = at + 2 < count ? at + 2 : at; break;
            case PadButton.A: RunAct(at); return true;
            default: _acting = null; break;
        }
        Repaint();
        return true;
    }

    protected override bool Scrolls(SKPoint at) =>
        _chipPage is { } page && page.ToArt(at) is var art && art.X < Pane(page, art.Y) && art.Y is >= FirstRow - 5 and < 283;

    /// <summary>The place under the finger, lit until it lifts.</summary>
    private void Press(ChipArt a, IReadOnlyList<(int Box, SKRect Rect)> cards, SKPoint at)
    {
        var art = a.Page.ToArt(at);
        var lit = a.T.OnLight.WithAlpha(64);
        foreach (var hit in Enumerable.Reverse(a.Hits))
        {
            if (!hit.Contains(art.X, art.Y, 2)) continue;
            // A box just opens as it is: lighting the whole of it would flash.
            if (hit.Kind == "act" && Held is null || hit.Kind.StartsWith("key:", StringComparison.Ordinal)) a.Slab(hit.Left, hit.Right, hit.Top, hit.Bottom, lit);
            return;
        }
        if (cards.FirstOrDefault(c => c.Rect.Contains(at)) is not { Rect.Width: > 0 } card) return;
        var (x, y) = (card.Rect.Left / a.Page.Unit, card.Rect.Top / a.Page.Unit - a.Page.Spare);
        var foot = card.Rect.Bottom / a.Page.Unit - a.Page.Spare;
        a.Slab(x + (foot - y) / 6, x + CardWidth + (foot - y) / 6, y, foot, lit);
    }

    protected override bool OwnTap(SKPoint at)
    {
        if (_chipPage is not { } page) return false;
        var art = page.ToArt(at);
        foreach (var hit in _own.Reverse())
        {
            if (!hit.Contains(art.X, art.Y, 2)) continue;
            if (hit.Kind == "act") { if (Held is null) RunAct(hit.Index); }
            else if (hit.Kind == "open") Close(Cursor);
            else if (hit.Kind == "key:LR") OnPadButton(PadButton.L);
            else if (hit.Kind == "key:+") OnPadButton(PadButton.Start);
            else if (hit.Kind == "key:−") OnPadButton(PadButton.Select);
            else return false;
            return true;
        }
        if (_acting is null) return false;
        _acting = null;
        Repaint();
        return true;
    }

    protected override BankOverviewHits PaintScene(SKCanvas canvas, SKImageInfo info, BankOverviewScene scene, BankOverviewLayout layout)
    {
        var page = _chipPage!;
        _minis ??= new ChipMinis(Repaint);
        canvas.Save();
        page.Enter(canvas);
        var a = new ChipArt(canvas, page);
        var t = a.T;
        a.Ground();
        BankChip.SectionTabs(a, 0, _bank.Count, _page.ItemKinds);
        a.Text(ChipArt.Fit(scene.Title, 200, 24), 148, 36, size: 24);
        a.Text($"{layout.Cards.Count}", 148 + ChipArt.Measure(ChipArt.Fit(scene.Title, 200, 24), 24) + 14, 36, t.Soft, 24);

        SKPoint Place(SKRect card)
        {
            var y = FirstRow + card.Top - scene.Scroll;
            return new(ChipArt.Round(104 + card.Left - (y - FirstRow) / 3), ChipArt.Round(y));
        }
        var hits = new List<(int, SKRect)>();
        canvas.Save();
        canvas.ClipRect(new SKRect(-1, FirstRow - 5, page.Width, 283));
        foreach (var (run, rect) in layout.Headings)
        {
            var y = ChipArt.Round(FirstRow + rect.Top - scene.Scroll);
            if (y is < 30 or > 290) continue;
            var x = 112 - (y - FirstRow) / 3;
            var title = scene.Runs[run].Title!;
            a.Slab(x, x + ChipArt.Measure(title) + 16, y, y + 14, t.Plate);
            a.Slab(x, x + ChipArt.Measure(title) + 16, y, y + 1, t.Lit);
            a.Text(title, x + 6, y + 7);
        }
        SKPoint? cursor = null;
        foreach (var (box, _, _, rect) in layout.Cards)
        {
            var at = Place(rect);
            if (at.Y < FirstRow - PitchY || at.Y > 284) continue;
            // Only the part of it that shows takes the finger.
            var (head, foot) = (MathF.Max(at.Y, FirstRow - 5), MathF.Min(at.Y + CardHeight, 283));
            if (foot > head) hits.Add((box, new SKRect(at.X * page.Unit, (head + page.Spare) * page.Unit, (at.X + CardWidth) * page.Unit, (foot + page.Spare) * page.Unit)));
            _minis.Draw(a, scene.Cards[box], at, box == scene.Held);
            if (box == scene.Cursor) cursor = at;
        }
        if (scene.Held is { } held && cursor is { } over)
            _minis.Draw(a, scene.Cards[held], new(over.X + 3, over.Y - 9), false);
        if (cursor is { } here) a.Corners(here.X, here.X + CardWidth, here.Y, here.Y + CardHeight, 12);
        // Every number over its neighbours and the corners.
        foreach (var (box, _, _, rect) in layout.Cards)
        {
            var at = Place(rect);
            if (at.Y >= FirstRow - PitchY && at.Y <= 284) ChipMinis.Number(a, box, at, box == scene.Cursor);
        }
        canvas.Restore();
        if (layout.Cards.Count == 0 && scene.EmptyNote.Length > 0) a.Text(scene.EmptyNote, 112, 80, t.Soft);

        // How far down the list this is.
        if (layout.ContentHeight > layout.Viewport.Height)
        {
            var (from, tall) = (scene.Scroll / layout.ContentHeight * 214, layout.Viewport.Height / layout.ContentHeight * 214);
            float B(float y) => Pane(page, y) - 13;
            a.Slab(B(62), B(62) + 4, 62, 277, t.Panel);
            a.Slab(B(62 + from), B(62 + from) + 4, ChipArt.Round(62 + from), ChipArt.Round(62 + from + tall), t.Lit);
        }
        BankChip.Legs(a, [new("key:+", "New box"), new("key:−", "Groups")]);
        OpenBox(a, scene);
        var (battery, low) = BankChip.BatteryNow();
        IReadOnlyList<(string Key, string Label)> keys = _acting is not null ? [("A", "Choose"), ("B", "Close")] : [.. scene.Prompts];
        var from2 = a.Hits.Count;
        a.Legend(keys, Status.Length > 0 || scene.Held is not null ? scene.Status : null, battery, low);
        // The bar's keys, in the order they were asked for.
        var prompts = keys.Select(k => a.Hits.Skip(from2).First(h => h.Kind == "key:" + k.Key))
            .Select(h => new SKRect(h.Left * page.Unit, (h.Top + page.Spare) * page.Unit, h.Right * page.Unit, (h.Bottom + page.Spare) * page.Unit)).ToArray();
        _own = [.. a.Hits.Take(from2), .. a.Hits.Skip(from2).Where(h => h.Index < 0)];
        if (Pressed is { } pressed) Press(a, hits, pressed);
        canvas.Restore();
        return new BankOverviewHits(hits, SKRect.Empty, SKRect.Empty, SKRect.Empty, _acting is null ? prompts : [], new SKRect(0, 0, info.Width, info.Height), page.Unit);
    }

    /// <summary>The open box's left edge.</summary>
    private float Pane(ChipPage page, float y) => 452 + (Across - 5) * PitchX + (180 - y) / 3;

    /// <summary>The box under the cursor, large, and what can be done to it.</summary>
    private void OpenBox(ChipArt a, BankOverviewScene scene)
    {
        var (page, t) = (a.Page, a.T);
        float E(float y) => Pane(page, y);
        var right = page.Width + 1;
        var top = -page.Spare;
        a.Poly(t.Panel, new(E(top) + 3, top), new(right, top), new(right, 332), new(E(332) + 3, 332));
        if ((uint)scene.Cursor < (uint)scene.Cards.Count && scene.Cards[scene.Cursor] is { } card)
        {
            a.Canvas.Save();
            a.Canvas.ClipRect(new SKRect(0, 58, right, PaneTop));
            BankChip.Wallpaper(a, BankBoxArt.Art(card.Box, Repaint), BankBoxArt.Tone(card.Box), y => E(y) + 3, page.Width - E(PaneTop), 58, PaneTop);
            a.Canvas.Restore();
            for (var i = 0; i < card.Icons.Count; i++)
            {
                if (card.Icons[i] is not { } icon) continue;
                var y = 60 + i / 6 * 28;
                ChipMinis.Icon(a, icon, card.Places?[i], E(y + 15) + 1 + i % 6 * 24, y, 1);
            }
            var number = $"{card.Box + 1:00}";
            a.Text(number, E(26) + 14, 28, size: 24);
            var x = E(20) + 14 + ChipArt.Measure(number, 24) + 6;
            a.Text(ChipArt.Fit(BankBoxDecor.Names.Get(card.Box) ?? "Box", page.Width - x - (card.Locked ? 26 : 8)), x, 21);
            a.Text($"{card.Count} / {Slots}{(card.LivingDex ? " · Living dex" : "")}", x - 4, 35, t.Soft);
            if (card.Locked) a.Icon("padlock", page.Width - 22, 13, t.Soft);
            a.Hits.Add(new ChipHit("open", 0, E(0), right + 60, 0, PaneTop));
        }
        a.Rect(E(PaneTop) + 3, PaneTop, right, PaneTop + 2, t.On);
        a.Poly(t.Soft, new(E(top), top), new(E(top) + 3, top), new(E(332) + 3, 332), new(E(332), 332));
        if (scene.Cards.Count == 0 || !Shown().Contains(scene.Cursor)) return;
        var acts = Acts();
        var w = MathF.Floor((page.Width - E(PaneTop + 10) - 16) / 2);
        for (var i = 0; i < acts.Count; i++)
        {
            var y = PaneTop + 10 + i / 2 * 29;
            var x = E(y) + 12 + i % 2 * (w + 3);
            var on = _acting == i;
            a.Plate(x, x + w, y, y + 27, on);
            a.Icon(acts[i].Icon, x + 3, y + 5, on ? t.OnInk : t.Soft);
            a.Text(ChipArt.Fit(acts[i].Label, w - 27), x + 23, y + 13, on ? t.OnInk : t.Ink);
            a.Hits.Add(new ChipHit("act", i, x, x + w, y, y + 28));
        }
    }
}
