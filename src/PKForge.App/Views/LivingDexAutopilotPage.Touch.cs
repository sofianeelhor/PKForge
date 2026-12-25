using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

// The Autopilot for the fingers: the same three steps, each a leaning leaf. One touch chooses, one iced plate goes on.
public sealed partial class LivingDexAutopilotPage
{
    // The leaves: where they begin under the title, and how tall their heads are.
    private const float LeafTop = 48, HeadTall = 43, Body = LeafTop + HeadTall;

    private TouchBoard? _board;
    private PadFrame? _pad;
    private LeanGrid? _grid;
    private bool _asking;

    private TouchBoard Board => _board ??= new(_canvas, _frame.Request) { Busy = () => _busy || _closed || _asking };

    /// <summary>A game's picture came in.</summary>
    private void Came()
    {
        _chip.Redraw();
        if (TouchMode.On) MainThread.BeginInvokeOnMainThread(Refresh);
    }

    private void RewindTouch() => _grid?.Rewind();

    private void FreeTouch()
    {
        _board?.Free();
        _grid?.Free();
    }

    /// <summary>What a touch started; the page answers no other one until it is done.</summary>
    private Action Do(Func<Task> deed) => () => _ = DoAsync(deed);

    private async Task DoAsync(Func<Task> deed)
    {
        if (_asking || _closed) return;
        _asking = true;
        try { await deed(); }
        finally { _asking = false; }
    }

    private void PressTouch(PadButton button)
    {
        Board.Drop();
        if (_applying)
        {
            if (button == PadButton.B) CancelApply();
            return;
        }
        if (_shelf is null || _busy || _asking) return;
        if (button == PadButton.B)
        {
            if (TourShown) SaveTour(Tour.Length);
            else if (_stage == Stage.Intro) CloseIntro();
            else Back();
        }
        else if (button == PadButton.Select && !TourShown && _stage != Stage.Intro) ShowIntro();
        else if (button == PadButton.Start && TourShown) SaveTour(_tour + 1);
        else if (button == PadButton.Start && _stage == Stage.Review) _ = DoAsync(ContinueAsync);
        else if (button == PadButton.Start && _stage == Stage.Confirm) _ = ApplyAsync();
        else if (!(_pad ??= new(Board)).Press(button)) _router?.Still();
    }

    // ── The page ───────────────────────────────────────────────────────────

    private void PaintTouch(TouchArt a)
    {
        var scene = Compose();
        var e = MathF.Max(0, a.P.Width - 800);
        float[] x = scene.Step switch
        {
            0 => [8, 452 + e * 0.7f, 590 + e * 0.85f, a.P.Width + 30],
            1 => [-20, 88, 570 + e, a.P.Width + 30],
            2 => [-20, 88, 196, a.P.Width + 30],
            _ => [-20, 222 + e / 3, 446 + e * 2 / 3, a.P.Width + 30],
        };
        a.Ground();
        a.Layer("leaves", _version, b =>
        {
            var s = new LeanSheet(b);
            b.Title("Autopilot", 62, 200);
            if (_stage is Stage.Destination or Stage.Review or Stage.Confirm)
            {
                var from = s.Width - 238;
                s.Act(from, s.Out, 1, 44, "art_info", "How it works", ShowIntro);
                if (scene.Left is { } mode) b.A.Text(mode, LeanSheet.Q(from, 22) - 12, s.V(22) + 1, TouchArt.Soft, align: SKTextAlign.Right);
            }
            for (var i = 0; i < 3; i++) LeafTouch(s, scene, i, x[i], x[i + 1] - 4);
            switch (scene.Step)
            {
                case 0: AheadTouch(s, scene, x); break;
                case 1:
                    ClosedTouch(s, scene, x[0], x[1]);
                    WhatTouch(s, scene, x);
                    break;
                case 2:
                    ClosedTouch(s, scene, x[0], x[1]);
                    FewTouch(s, scene, x[1], x[2]);
                    GoTouch(s, scene, x[2]);
                    break;
                default: ExplainTouch(s, x); break;
            }
        });
        if (scene.Step == 0) PlacesTouch(a, scene, x[0], x[1] - 4);
        if (scene.Step == 1) CellsTouch(a, scene, x[1], x[2] - 4);
        if (scene.Step == 2) CrewTouch(a, scene);
        if (_stage != Stage.Running) a.Back(_stage == Stage.Intro ? CloseIntro : Back);
        if (TourShown) TourTouch(a, x);
        _pad?.Paint(a);
    }

    private void LeafTouch(LeanSheet s, AutoScene scene, int i, float x0, float x1)
    {
        var (a, t) = (s.A, s.A.T);
        var (on, open) = (i == scene.Step, scene.Step < 0 || i == scene.Step);
        s.Flat(x0 - 2, x1 + 2, LeafTop - 2, 366, t.Out);
        s.Flat(x0, x1, LeafTop, 366, open ? PksmPaint.Mix(t.Panel, t.Plate, 0.45f) : t.Plate);
        s.Flat(x0, x1, LeafTop, Body, on ? t.On : t.Mid);
        s.Flat(x0, x1, LeafTop, LeafTop + 1, on ? t.OnLight : t.Lit);
        if (on) s.Flat(x0, x1, Body - 4, Body, t.OnDark);
        var m = LeafTop + (on ? 20 : 22);
        var left = MathF.Max(8, LeanSheet.Q(x0, m) + (on ? 12 : 8));
        var right = MathF.Min(LeanSheet.Q(x1, m) - (on ? 14 : 4), s.Width - 10);
        var said = on ? ChipArt.Fit(scene.HeadWord, 130) : "";
        var (word, size) = TouchArt.Sized(scene.Heads[i], right - left - (said.Length > 0 ? ChipArt.Measure(said) + 12 : 0));
        a.Text(word, left, s.V(m), on ? t.OnInk : t.Ink, size, shade: on ? SKColors.Transparent : DialTone.Current.Shade);
        if (said.Length > 0) a.Text(said, right, s.V(m) + 2, t.OnInk, align: SKTextAlign.Right);
        // A leaf already answered opens again; the one ahead is the next step.
        Action? act = (_stage, i) switch
        {
            (Stage.Review or Stage.Confirm, 0) => () => { MenuSounds.Closed(this); SetStage(Stage.Destination); },
            (Stage.Confirm, 1) => () => { MenuSounds.Closed(this); SetStage(Stage.Review); },
            (Stage.Destination, 1) => Do(ActivateAsync),
            (Stage.Review, 2) => Do(ContinueAsync),
            _ => null,
        };
        if (act is not null) s.Art.Hit(s.Para(x0, x1, LeafTop, 360), act);
    }

    /// <summary>The middle of a leaf, of what of it is on the screen.</summary>
    private static float Mid(LeanSheet s, float x0, float x1, float y) => (MathF.Max(0, LeanSheet.Q(x0, y)) + MathF.Min(s.Width, LeanSheet.Q(x1, y))) / 2;

    /// <summary>The way on, under the right thumb.</summary>
    private static void OnTouched(LeanSheet s, float x, string word, Action act, bool chevron = true, string? icon = null)
    {
        const float y0 = 280, y1 = 354, m = 317;
        s.Plate(x, s.Out, y0, y1, TouchLook.Lit, act);
        var t = DialTone.Current;
        var (left, right) = s.Seen(x, s.Out, m);
        var more = (chevron ? 28 : 0) + (icon is null ? 0 : 42);
        var (said, size) = TouchArt.Sized(word, right - left - 24 - more);
        var wide = ChipArt.Measure(said, size) + more;
        var at = (left + right - wide) / 2;
        if (icon is not null) { s.Emblem(icon, at + 16, m, t.Ink); at += 42; }
        s.A.Text(said, at, s.V(m) + 1, t.Ink, size, shade: SaveDial.Under);
        if (chevron) TouchArt.Chevron(s.A, at + ChipArt.Measure(said, size) + 18, s.V(m), 1, t.Ink, 8, true);
    }

    // ── 1 Where ────────────────────────────────────────────────────────────

    private void PlacesTouch(TouchArt a, AutoScene scene, float x0, float x1)
    {
        var s = new LeanSheet(a);
        float Left(float y) => LeanSheet.Q(x0 + 8, y * 360 / a.P.Height);
        var (top, foot) = (s.V(Body + 3), s.V(356));
        var shown = MathF.Max(4, MathF.Floor((foot - top) / 52));
        var tall = (foot - top) / shown;
        var fits = scene.Places.Count <= shown;
        var wide = x1 - x0 - 14 - (fits ? 0 : LeanGrid.Thumb);
        _grid ??= new(_canvas.Dispatcher);
        _grid.Paint(a, new(Left, wide, top, foot, scene.Places.Count, 1, tall),
            i => (scene.Places[i].Name, scene.Places[i].Sub, scene.Places[i].Art, scene.Places[i].Dex, scene.Places[i].Out, i == scene.Place),
            (b, i, left, right, y0, y1) => PlaceTouch(b, scene.Places[i], i == scene.Place, left, right, y0, y1 - 3), i => () => PickPlace(i));
    }

    private void PickPlace(int place)
    {
        var places = Places();
        if (place >= places.Count) return;
        if (places[place].IsExcluded)
        {
            _ = DoAsync(() => PadMenu.ShowAsync(_host, $"{places[place].Label} is left out", places[place].ExclusionReason ?? LivingDexPlanner.Describe(places[place].Exclusion), "OK"));
            return;
        }
        _place = place;
        Refresh();
    }

    private static void PlaceTouch(TouchArt b, AutoPlace p, bool on, float left, float right, float y0, float y1)
    {
        var (a, t, c) = (b.A, DialTone.Current, b.A.T);
        var lean = (y1 - y0) * (120 / b.P.Height);
        a.Plate([new(left, y0, 1), new(right - 3, y0, 1), new(right - 3 - lean, y1, 1), new(left - lean, y1, 1)], on ? DialPlate.Gloss : p.Out is null ? DialPlate.Cold : DialPlate.Rest);
        var m = (y0 + y1) / 2;
        (left, right) = (left - lean / 2, right - 3 - lean / 2);
        var (ink, soft, shade) = (on ? t.Ink : p.Out is null ? t.ColdInk : t.Faint, on ? t.Ink : p.Out is null ? TouchArt.Soft : t.Faint, on ? SaveDial.Under : t.Shade);
        AutopilotChip.Game(a, p, left + 32, m, 32);
        var x = left + 58;
        var gain = p.Out is null ? AutopilotChip.Gain(p.Dex) : "Left out";
        var end = right - 14;
        a.Text(gain, end, m + 1, p.Out is null ? ink : soft, p.Out is null ? 24 : 12, SKTextAlign.Right, shade);
        end -= MathF.Max(66, ChipArt.Measure(gain, p.Out is null ? 24 : 12) + 12);
        if (p.Out is null && p.Dex is var (before, after, target) && target > 0)
        {
            const float bar = 92;
            var from = end - bar;
            void Bit(float x0, float x1, SKColor color) => a.Poly(color, new(from + x0 + 2, m - 5), new(from + x1 + 2, m - 5), new(from + x1 - 1, m + 5), new(from + x0 - 1, m + 5));
            Bit(0, bar, t.Light ? c.Plate : t.Dark);
            float At(int n) => n == 0 ? 0 : MathF.Max(1, MathF.Round(bar * n / target));
            if (before > 0) Bit(0, At(before), t.Light && on ? t.Ink : c.Lit);
            if (after > before) Bit(At(before), MathF.Max(At(after), At(before) + 2), on || !t.Light ? SKColors.White : c.On);
            end = from - 12;
        }
        var (name, size) = TouchArt.Sized(p.Name, end - x);
        a.Text(name, x, m - (size > 12 ? 8 : 7), ink, size, shade: shade);
        a.Text(ChipArt.Fit(p.Sub, end - x), x, m + (size > 12 ? 14 : 9), soft, shade: shade);
    }

    /// <summary>On the leaves still closed: how many would come and who, from where to where, and the way on.</summary>
    private void AheadTouch(LeanSheet s, AutoScene scene, float[] x)
    {
        if (scene.Places.Count == 0 || scene.Places[scene.Place] is not { Out: null } place) return;
        var (a, t) = (s.A, DialTone.Current);
        if (place.Dex is not null)
        {
            a.Text($"{scene.Moving}", Mid(s, x[1], x[2], 118), s.V(118), t.Rim, 36, SKTextAlign.Center, t.Shade);
            a.Text("Pokémon", Mid(s, x[1], x[2], 146), s.V(146), TouchArt.Soft, align: SKTextAlign.Center, shade: t.Shade);
            var rows = Math.Min(6, (int)((s.V(356) - s.V(156)) / 32));
            for (var i = 0; i < Math.Min(place.Crew.Count, rows * 3); i++)
            {
                var y = 156 + (i / 3 + 1) * 32 / (s.V(360) / 360);
                BankChip.Icon(a, place.Crew[i], null, false, LeanSheet.Q(x[1], y) + 24 + i % 3 * 40, s.V(y), 3, _sprites, s.Art.Board.Arrived);
            }
            for (var i = 0; i < scene.Facts.Count; i++)
            {
                var y = 104 + i * 35;
                a.Text(scene.Facts[i].Label, LeanSheet.Q(x[2], y) + 12, s.V(y), TouchArt.Soft, shade: t.Shade);
                a.Text(ChipArt.Fit(scene.Facts[i].Value, s.Width - 8 - LeanSheet.Q(x[2], y) - 12), LeanSheet.Q(x[2], y) + 12, s.V(y) + 15, t.Rim, shade: t.Shade);
            }
        }
        else a.Text("Working it out...", Mid(s, x[2], x[3], 118), s.V(118), TouchArt.Soft, align: SKTextAlign.Center, shade: t.Shade);
        OnTouched(s, x[2] + 8, "Next", Do(ActivateAsync));
    }

    // ── 2 What ─────────────────────────────────────────────────────────────

    /// <summary>The first leaf once answered: the place, and what it gains.</summary>
    private static void ClosedTouch(LeanSheet s, AutoScene scene, float x0, float x1)
    {
        if (scene.Chosen is not { } p) return;
        var (a, t) = (s.A, DialTone.Current);
        AutopilotChip.Game(a, p, Mid(s, x0, x1, 134), s.V(134), 40);
        a.Text(ChipArt.Fit(p.Name, 84), Mid(s, x0, x1, 176), s.V(176), t.Rim, align: SKTextAlign.Center, shade: t.Shade);
        a.Text(AutopilotChip.Gain(p.Dex), Mid(s, x0, x1, 222), s.V(222), t.Rim, 24, SKTextAlign.Center, t.Shade);
    }

    /// <summary>Where the cells stand, in the page's 360: how many rows a taller screen shows too.</summary>
    private const float GridTop = Body + 3, GridFoot = GridTop + 129;

    private void CellsTouch(TouchArt a, AutoScene scene, float x0, float x1)
    {
        var s = new LeanSheet(a);
        float Left(float y) => LeanSheet.Q(x0 + 8, y * 360 / a.P.Height);
        var (top, foot) = (s.V(GridTop), s.V(GridFoot));
        var rows = MathF.Max(3, MathF.Floor((foot - top) / 43));
        var room = x1 - x0 - 8 - 29;
        var columns = (int)(room / 49);
        _grid ??= new(_canvas.Dispatcher);
        var id = Opened.Id;
        _grid.Paint(a, new(Left, room, top, foot, scene.Count, columns, (foot - top) / rows), i => $"{id}{i}{i == _cell}{scene.At!(i)}",
            (b, i, left, right, y0, y1) => CellTouch(b, scene.At!(i), i == _cell, left, right, y0, y1), i => () => { (_cell, _plate, _option) = (i, -1, -1); Refresh(); });
    }

    private void CellTouch(TouchArt b, AutoCell cell, bool on, float left, float right, float y0, float y1)
    {
        var (a, t) = (b.A, b.A.T);
        float K(float y) => (y0 - y) * (120 / b.P.Height);
        void Part(float from, float to, SKColor color) => a.Poly(color, new(left + K(from), from), new(right - 1 + K(from), from), new(right - 1 + K(to), to), new(left + K(to), to));
        Part(y0, y1 - 1, on ? t.On : t.Plate);
        Part(y0, y0 + 1, on ? t.OnLight : t.Mid);
        if (on) Part(y1 - 7, y1 - 1, t.OnDark);
        var m = (y0 + y1) / 2;
        var cx = (left + right) / 2 + K(m);
        if (cell.Look is { } look)
        {
            using var shape = cell.Lack && !on ? new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(t.Light ? PksmPaint.Mix(t.Soft, t.Mid, 0.5f) : PksmPaint.Mix(t.Panel, t.Out, 0.5f), SKBlendMode.SrcIn) } : null;
            BankChip.Icon(a, look, null, false, cx, m + (on ? 13 : 16), 3, _sprites, b.Board.Arrived, shape);
        }
        else AutopilotChip.Game(a, cell.Game, "game", cx, m, 28);
        if (cell.Flag) SaveDial.Icon(a, "px_warning", right - 13 + K(y0 + 9), y0 + 9, on ? new(196, 40, 40) : AutopilotChip.Warning(t), 0.75f);
    }

    private void WhatTouch(LeanSheet s, AutoScene scene, float[] xs)
    {
        var (a, t) = (s.A, DialTone.Current);
        var (l, r) = (xs[1] + 8, xs[2] - 6);
        if (scene.Count == 0)
        {
            var lines = TouchArt.Words(scene.Empty, r - l - 60, 5);
            for (var i = 0; i < lines.Count; i++) a.Text(lines[i], LeanSheet.Q(l, 125) + 14, s.V(125) + i * 16, TouchArt.Soft, shade: t.Shade);
        }

        // The one touched, and where it goes; or what an option allows.
        var y = GridFoot + 3;
        var (name, where, note, warn) = scene.Info;
        var about = scene.Option >= 0;
        if (name.Length > 0)
        {
            s.Plate(l, r, y, y + 37, about ? TouchLook.Read : TouchLook.Cold, about ? null : Do(ActivateAsync));
            var m = y + 18.5f;
            var (left, right) = s.Seen(l, r, m);
            if (!about)
            {
                TouchArt.Chevron(a, right - 14, s.V(m), 1, t.ColdInk, 5, true);
                right -= 14;
                var cell = scene.At!(Math.Clamp(_cell, 0, scene.Count - 1));
                if (cell.Look is { } look) BankChip.Icon(a, look, null, false, left + 26, s.V(m) + 15, 3, _sprites, s.Art.Board.Arrived);
                else AutopilotChip.Game(a, cell.Game, "game", left + 26, s.V(m), 24);
                left += 34;
            }
            (left, right) = (left + 14, right - 12);
            var goes = ChipArt.Fit(where, right - left - 80);
            a.Text(goes, right, s.V(m) + (note.Length > 0 ? -7 : 1), t.ColdInk, align: SKTextAlign.Right, shade: t.Shade);
            a.Text(ChipArt.Fit(name, right - left - ChipArt.Measure(goes) - 10), left, s.V(m) + (note.Length > 0 ? -7 : 1), t.Rim, shade: t.Shade);
            if (note.Length > 0) a.Text(ChipArt.Fit(note, right - left), left, s.V(m) + 9, warn ? AutopilotChip.Warning(a.T) : TouchArt.Soft, shade: t.Shade);
        }

        // The other lists, then what the plan may do.
        y += 40;
        var others = Others;
        var wide = (r - l) / Math.Max(1, others.Count);
        for (var i = 0; i < others.Count; i++)
        {
            var id = others[i].Id;
            var (x0, x1, m) = (l + i * wide, l + (i + 1) * wide - (i < others.Count - 1 ? 3 : 0), y + 21);
            s.Plate(x0, x1, y, y + 42, TouchLook.Cold, () => { MenuSounds.Play(MenuSound.Open); OpenGroup(id); });
            var (left, right) = s.Seen(x0, x1, m);
            var count = $"{others[i].Count}";
            var two = ChipArt.Measure(others[i].Plate) + ChipArt.Measure(count) + 34 > right - left;
            a.Text(ChipArt.Fit(others[i].Plate, right - left - 20), left + 12, s.V(m) + (two ? -7 : 1), t.ColdInk, shade: t.Shade);
            a.Text(count, two ? left + 12 : right - 14, s.V(m) + (two ? 9 : 1), TouchArt.Soft, align: two ? SKTextAlign.Left : SKTextAlign.Right, shade: t.Shade);
        }
        if (others.Count > 0) y += 45;
        var options = Options();
        wide = (r - l) / options.Count;
        for (var i = 0; i < options.Count; i++)
        {
            var (index, plate) = (i, options[i].Plate);
            var (x0, x1, m) = (l + i * wide, l + (i + 1) * wide - (i < options.Count - 1 ? 3 : 0), (y + 353) / 2);
            s.Plate(x0, x1, y, 353, TouchLook.Cold, () => { (_plate, _option) = (-1, index); Refresh(); _ = DoAsync(ActivateAsync); });
            var (left, right) = s.Seen(x0, x1, m);
            var cx = (left + right) / 2;
            a.Text(ChipArt.Fit(plate.Label, right - left - 6), cx + 3, s.V(m) - 10, t.ColdInk, align: SKTextAlign.Center, shade: t.Shade);
            if (plate.Value is "On" or "Off") s.Art.Chip(cx + 19, s.V(m) + 10, plate.Lit);
            else a.Text(plate.Value, cx, s.V(m) + 10, t.Rim, align: SKTextAlign.Center, shade: t.Shade);
        }

        // How full it gets, and the way on.
        if (scene.Chosen is { } place)
        {
            AutopilotChip.Game(a, place, Mid(s, xs[2], xs[3], 140), s.V(140), 40);
            if (place.Dex is var (before, after, target))
            {
                a.Text(before == after ? $"{before}" : $"{before} to {after}", Mid(s, xs[2], xs[3], 192), s.V(196), t.Rim, 24, SKTextAlign.Center, t.Shade);
                a.Text($"of {target}", Mid(s, xs[2], xs[3], 217), s.V(220), TouchArt.Soft, align: SKTextAlign.Center, shade: t.Shade);
            }
        }
        if (_plan is not null) OnTouched(s, xs[2] + 8, "Next", Do(ContinueAsync));
    }

    // ── 3 Go ───────────────────────────────────────────────────────────────

    // The height the Pokémon walk along.
    private const float Ground = 222;

    /// <summary>The second leaf once answered: how many, and the first of them.</summary>
    private void FewTouch(LeanSheet s, AutoScene scene, float x0, float x1)
    {
        var (a, t) = (s.A, DialTone.Current);
        a.Text($"{scene.Moving}", Mid(s, x0, x1, 118), s.V(118), t.Rim, 36, SKTextAlign.Center, t.Shade);
        a.Text("Pokémon", Mid(s, x0, x1, 146), s.V(146), TouchArt.Soft, align: SKTextAlign.Center, shade: t.Shade);
        for (var i = 0; i < Math.Min(10, scene.Count) && scene.At is not null; i++)
        {
            var y = 190 + i / 2 * 34;
            if (scene.At(i).Look is { } look) BankChip.Icon(a, look, null, false, LeanSheet.Q(x0, y) + 31 + i % 2 * 44, s.V(y), 3, _sprites, s.Art.Board.Arrived);
        }
    }

    private void GoTouch(LeanSheet s, AutoScene scene, float x)
    {
        var (a, c, t) = (s.A, s.A.T, DialTone.Current);
        s.Flat(x, s.Out, Body, Ground, c.WindowLow);
        if (scene.Hero is { } hero)
        {
            using var path = DialArt.Path([new(LeanSheet.Q(x, Body), s.V(Body)), new(s.Width + 1, s.V(Body)), new(s.Width + 1, s.V(Ground)), new(LeanSheet.Q(x, Ground), s.V(Ground))]);
            AutopilotChip.Picture(a, hero, path, new(LeanSheet.Q(x, Ground), s.V(Body), s.Width + 1, s.V(Ground)));
        }
        s.Flat(x, s.Out, Ground, Ground + 2, c.On);
        s.Flat(x, s.Out, Ground + 2, 366, c.Panel);
        var right = s.Width - 14;
        float Left(float y) => LeanSheet.Q(x, y) + 14;
        a.Text(scene.From.Head, Left(106), s.V(106), c.Ink, shade: t.Shade);
        a.Text(scene.From.Number, Left(106), s.V(133), c.Ink, 36, shade: t.Shade);
        a.Text(ChipArt.Fit(scene.From.Under, 200), Left(106), s.V(160), c.Ink, shade: t.Shade);
        a.Text(scene.Into.Head, right, s.V(106), c.Ink, align: SKTextAlign.Right, shade: t.Shade);
        a.Text(scene.Into.Number, right, s.V(128), c.Ink, 24, SKTextAlign.Right, t.Shade);
        a.Text(scene.Into.Under, right, s.V(149), c.Ink, align: SKTextAlign.Right, shade: t.Shade);

        if (scene.End == AutoEnd.Running)
        {
            a.Text(ChipArt.Fit(scene.Line, right - Left(236)), Left(236), s.V(236), c.Ink);
            const int ticks = 20;
            var pitch = MathF.Floor((s.End(258) - x - 20) / ticks);
            var done = (int)ChipArt.Round(ticks * scene.Done);
            for (var i = 0; i < ticks; i++) s.Flat(x + 10 + i * pitch, x + 10 + i * pitch + pitch - 4, 248, 268, i < done ? c.On : c.Mid);
        }
        else
        {
            var pitch = MathF.Min(150, (right - Left(250)) / Math.Max(1, scene.Facts.Count));
            for (var i = 0; i < scene.Facts.Count; i++)
            {
                a.Text(ChipArt.Fit(scene.Facts[i].Label, pitch - 8), Left(235) + i * pitch, s.V(235), c.Soft);
                a.Text(ChipArt.Fit(scene.Facts[i].Value, pitch - 8, 24), Left(235) + i * pitch, s.V(254), c.Ink, 24);
            }
        }

        // Stop is never where Move was: a second touch must not undo the first.
        var running = scene.End == AutoEnd.Running;
        var cut = MathF.Max(478, s.Width * 0.6f);
        if (running)
        {
            s.Plate(x + 10, x + 190, 280, 354, TouchLook.Cold, CancelApply);
            var (from, to) = s.Seen(x + 10, x + 190, 317);
            a.Text("Stop", (from + to) / 2, s.V(317) + 1, t.ColdInk, 24, SKTextAlign.Center, t.Shade);
        }
        else if (scene.End == AutoEnd.None) OnTouched(s, cut, scene.Moving > 0 ? $"Move {scene.Moving} Pokémon" : "Sort the Bank", () => { _pad?.Hide(); _ = ApplyAsync(); }, false);
        else OnTouched(s, cut, "What's left", Do(FinishAsync));
        var y = 288f;
        foreach (var (text, warn) in scene.Notes)
        {
            var at = running ? LeanSheet.Q(x + 200, y) : Left(y);
            foreach (var line in TouchArt.Words(text, (running ? right : LeanSheet.Q(cut, 345)) - 12 - at, 3))
            {
                a.Text(line, at, s.V(y), warn ? AutopilotChip.Warning(c) : c.Soft);
                y += 15 / s.V(1);
            }
            y += 4;
        }
    }

    /// <summary>The Pokémon themselves: at the left before, at the right after, and in between while it is done.</summary>
    private void CrewTouch(TouchArt a, AutoScene scene)
    {
        var s = new LeanSheet(a);
        var n = scene.Crew.Count;
        var from = LeanSheet.Q(196, 200) + 34;
        var beat = MotionSetting.Any && _stage == Stage.Confirm ? (int)(Environment.TickCount64 / 450) : 0;
        for (var i = 0; i < n; i++)
        {
            var p = Math.Clamp(Over(i), 0, 1);
            // The one nearest the door goes first, and goes furthest in.
            var (x0, x1) = (from + (n - 1 - i) * 47, s.Width - 44 - i * 38);
            var x = x0 + (x1 - x0) * p;
            var lift = p is > 0 and < 1 ? MathF.Abs(MathF.Sin(p * MathF.PI * MathF.Max(3, ChipArt.Round((x1 - x0) / 40)))) * 8 : (i + beat) % 2 * 3;
            // Box icons look to the left; they are on their way to the right.
            a.A.Canvas.Save();
            a.A.Canvas.Scale(-1, 1, ChipArt.Round(x), 0);
            BankChip.Icon(a.A, scene.Crew[i], null, false, ChipArt.Round(x), s.V(Ground) - 8 - ChipArt.Round(lift), 4, _sprites, a.Board.Arrived);
            a.A.Canvas.Restore();
        }
    }

    // ── How it works, and the tour ─────────────────────────────────────────

    private void ExplainTouch(LeanSheet s, float[] x)
    {
        var (a, t) = (s.A, DialTone.Current);
        for (var i = 0; i < 3; i++)
        {
            var y = 112f;
            var (head, lines) = AutopilotChip.Says[i];
            float At(float v) => MathF.Max(8, LeanSheet.Q(x[i], v) + 12);
            float Room(float v) => MathF.Min(s.Width - 8, LeanSheet.Q(x[i + 1] - 4, v)) - 8;
            var at = At(y);
            foreach (var line in TouchArt.Words(head, Room(y + 24) - at, 2, 24))
            {
                a.Text(line, at, s.V(y), t.Rim, 24, shade: t.Shade);
                y += 24 / s.V(1);
            }
            y += 6;
            foreach (var (icon, text) in lines)
            {
                at = At(y);
                s.Emblem(icon, at + 8, y, t.ColdInk, 16);
                foreach (var line in TouchArt.Words(text, Room(y + 30) - at - 24, 5))
                {
                    a.Text(line, at + 24, s.V(y), t.Rim, shade: t.Shade);
                    y += 15 / s.V(1);
                }
                y += 8;
            }
        }
        OnTouched(s, MathF.Max(x[2] + 8, s.Width - 330), "Show the tour", () => { SaveTour(0); MenuSounds.Closed(this); SetStage(Stage.Destination); });
    }

    /// <summary>The first visit: everything dims but what the sentence is about, and nothing else answers.</summary>
    private void TourTouch(TouchArt a, float[] x)
    {
        var s = new LeanSheet(a);
        var t = DialTone.Current;
        var (x0, x1, y0, y1) = _tour switch
        {
            0 => (x[0], x[1] - 4, LeafTop, Body),
            1 => (x[1], x[2] - 4, 96f, 154f),
            2 => (x[1] + 8, x[2] - 34, GridTop, GridFoot),
            _ => (MathF.Max(478, s.Width * 0.6f), s.Out, 280f, 354f),
        };
        using (var hole = DialArt.Path(s.Para(x0 - 3, x1 + 3, y0 - 3, y1 + 3)))
        {
            a.A.Canvas.Save();
            a.A.Canvas.ClipPath(hole, SKClipOperation.Difference);
            a.Cover();
            a.A.Canvas.Restore();
            a.A.Outline(hole, t.Rim, 2);
        }
        var last = _tour == Tour.Length - 1;
        // Beside what it is about, never over it.
        var (left, top) = _tour switch { 0 => (120f, 112f), 1 => (70f, 112f), 2 => (110f, 238f), _ => (90f, 150f) };
        const float wide = 356;
        var tall = 114 * 360 / a.P.Height;
        a.A.Plate(s.Para(left, left + wide, top, top + tall), new(PksmPaint.Mix(t.Page, t.Panel, 0.35f), PksmPaint.Mix(t.Page, t.Panel, 0.35f), t.Rim, 1.5f), shadow: true);
        var y = s.V(top) + 18;
        float X(float v) => LeanSheet.Q(left, v * 360 / a.P.Height);
        var at = X(y) + 16;
        foreach (var line in TouchArt.Words(TourText(_tour), wide - 54, 4))
        {
            a.A.Text(line, at, y, t.Rim, shade: t.Shade);
            y += 16;
        }
        var m = s.V(top) + 114 - 27;
        var (p0, p1) = ((m - 21) * 360 / a.P.Height, (m + 21) * 360 / a.P.Height);
        a.A.Text($"{_tour + 1} / {Tour.Length}", X(m) + 16, m + 1, TouchArt.Soft, shade: t.Shade);
        if (!last) s.Act(left + 64, left + 200, p0, p1, null, "Skip the tour", () => SaveTour(Tour.Length));
        s.Plate(left + 203, left + wide - 8, p0, p1, TouchLook.Lit, () => SaveTour(_tour + 1));
        a.A.Text(last ? "OK" : "Next", X(m) + 203 + (wide - 211) / 2, m + 1, t.Ink, 24, SKTextAlign.Center, SaveDial.Under);
    }

    private static string TourText(int stop) => stop == Tour.Length - 1
        ? "This saves the changes to every game at once. Each one gets a restore point first." : Tour[stop].Text;
}
