using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The card for two thumbs: the game's picture keeps the left side, what can be set hangs from its rim, and what can be
/// done with the save is a wheel under the right thumb. The sides that hold several of a thing are lists, the one
/// chosen beside them.
/// </summary>
internal sealed partial class GameCard
{
    // The buttons were used last: the plate they are on is lit.
    private bool _padded;

    protected override bool PaintTouch(TouchArt a)
    {
        a.Ground();
        switch (Face)
        {
            case GameCardFace.Points: TouchPoints(a); break;
            case GameCardFace.Saves: TouchSaves(a); break;
            case GameCardFace.WhichGame: TouchWhich(a); break;
            case GameCardFace.Look: TouchLooks(a); break;
            case GameCardFace.Name: TouchName(a); break;
            default: TouchCard(a); break;
        }
        a.Back(Did(Back));
        if (Face != GameCardFace.Ask) return true;
        a.Question("Allow changes?",
            [("PKForge doesn't know this ROM hack. Names may be wrong, and saving could break the game.", -1), ("A restore point is kept before each change.", 1)],
            "Stay read-only", Did(() => { _answer = 1; Answer(); }), "Allow them", Did(() => { _answer = 0; Answer(); }), "art_edit");
        return true;
    }

    private Action Did(Action act) => () =>
    {
        _padded = false;
        act();
        Redraw();
    };

    // ── The picture and its rim ────────────────────────────────────────────

    /// <summary>Where the picture's rim is, on the wheels' middle line; a wider screen shows more of it.</summary>
    private static float DiscOf(TouchPage p) => 262 + MathF.Round((p.Width - TouchPage.Wide) * 0.3f);

    private static DialPoint[] Held(TouchPage p, float top, float bottom, float left = 14, float right = 10) => p.Between(DiscOf(p) + left, right, top, bottom);

    private void Disc(TouchArt a, Action<TouchArt>? picture = null, object? key = null) => a.Layer("disc", (_news, picture is null, key), b =>
    {
        var p = b.P;
        var edge = DiscOf(p) - 6;
        var shape = TouchPage.Band(_ => -20, y => edge + p.E(y), -4, p.Height + 4, 0);
        b.A.Inside(shape, () =>
        {
            if (picture is not null) { picture(b); return; }
            var (w, h) = (edge + 2, p.Height + 2);
            b.A.Rect(-1, -1, w, h, T.Panel);
            var banner = CardPictures.Banner(Game, w, h, Arrived, out var none);
            _plainWindow = none;
            if (banner is not null) banner.Draw(b.A, Math.Clamp(118 - banner.Width * banner.Focus, MathF.Min(0, w - banner.Width), 0), -(banner.Height - p.Height) / 2);
            else if (none)
            {
                b.A.Beams(y => p.E(y) - 10, -4, p.Height + 4, Spread(w + 10), ColoursOf(_save), .6f, 0, 1);
                if (LeadOf(_save) is null)
                {
                    if (CardPictures.Logo(Game, 200, 150, Arrived, out var plain) is { } logo) logo.Middle(b.A, (w - 34) / 2, p.Cy);
                    else if (plain) CoverOf(b.A, _save, 132, (w - 34) / 2, p.Cy);
                }
            }
        });
        // Its ribs, then the lead before them: a tail may pass over the rim.
        for (var i = 0; i < 9; i++)
        {
            var ink = i == 4 ? T.Shade : Mix(T.Edge, i % 2 == 0 ? T.Panel : T.ColdTop, i % 2 == 0 ? .45f : .35f);
            b.A.Plate(TouchPage.Band(y => edge + 2 + i + p.E(y), y => edge + 3.2f + i + p.E(y), -4, p.Height + 4, 0), DialPlate.Flat(ink));
        }
        b.A.Plate(TouchPage.Band(y => edge + p.E(y), y => edge + 2 + p.E(y), -4, p.Height + 4, 0), DialPlate.Flat(T.Rim));
        if (picture is not null || LeadOf(_save) is not { } lead || Front(lead) is not { } body) return;
        var step = body.Step(edge - 26, _plainWindow ? p.Height - 70 : MathF.Min(262, p.Height * .72f), _plainWindow ? 10 : 7);
        b.A.Body(body, new SKPoint(_plainWindow ? (edge - 34) / 2 : 6 + body.Drawn.Width * step / 6, p.Height - 8), step);
    }, new(0, 0, DiscOf(a.P) + 60, a.P.Height + 1));

    // ── What it opens on, and More ─────────────────────────────────────────

    private void TouchCard(TouchArt a)
    {
        Disc(a);
        a.Layer("side", (Face, _news, _padded, _row, _action, Doors() is null), b =>
        {
            Heading(b);
            if (Face == GameCardFace.Changed) return;
            if (Face == GameCardFace.Details) { TouchDetails(b); return; }
            if (Face == GameCardFace.Actions) { TouchMore(b); return; }
            Who(b);
            TouchRowsOf(b);
        });
        if (Face == GameCardFace.Changed) TouchChanged(a);
        Acts(a);
    }

    /// <summary>The save's name, and the games next door at its sides.</summary>
    private void Heading(TouchArt b)
    {
        const float top = 1, bottom = 43;
        var p = b.P;
        var disc = DiscOf(p);
        var doors = Doors() is not null;
        if (doors)
            foreach (var way in (int[])[-1, 1])
            {
                var shape = way < 0 ? p.Bent(disc + 10, disc + 58, top, bottom) : TouchPage.Band(y => p.Before(y, 64), y => p.Before(y, 16), top, bottom);
                b.A.Plate(shape, DialPlate.Cold);
                TouchArt.Chevron(b.A, ToolPieces.MiddleAt(shape, 22), 22, way, T.Light ? T.ColdInk : SKColors.White);
                b.Hit(shape, Did(() => Door(way)));
            }
        var (left, right) = (disc + (doors ? 62 : 10), doors ? 68f : 16f);
        b.A.Plate(p.Between(left, right, top, bottom), DialPlate.Gloss, shadow: true);
        var x = left + p.E(22) + 18;
        Worn(b.A, _save, 30, x + 16, 22, 1);
        x += 38;
        var end = p.Before(22, right) - 14;
        string[] small = [SavedAt(), _save.IsCopy ? "Backup copy" : ViewModels.SaveDescriptions.EmulatorName(_save.Emulator)];
        var title = TitleOf(_save);
        var aside = small.Max(word => ChipArt.Measure(word));
        // A long name takes the place of what follows it.
        if (ChipArt.Measure(title) > end - x - aside - 10) aside = -10;
        var (word, size) = TouchArt.Sized(title, end - x - aside - 10);
        b.A.Text(word, x, 21, T.Ink, size, shade: SaveDial.Under);
        if (aside < 0) return;
        b.A.Text(small[0], end, small[1].Length > 0 ? 14 : 22, T.Ink, align: SKTextAlign.Right, shade: SaveDial.Under);
        b.A.Text(small[1], end, small[0].Length > 0 ? 29 : 22, T.Light ? T.Ink : T.ColdInk, align: SKTextAlign.Right, shade: SaveDial.Under);
    }

    private (string Name, string Time, IReadOnlyList<TrainerBadge> Badges) Played() =>
        (_reading?.Insight.Trainer is { Length: > 0 } read ? read : _save.TrainerName is { Length: > 0 } scanned ? scanned : _save.FileName,
         _reading is { Now.PlayMinutes: { } minutes } ? $"{minutes / 60}:{minutes % 60:00}" : _reading is null && _save.PlayTime is { } told ? Short(told) : "",
         _reading?.Badges.Where(badge => BadgeArt.Has(BadgeArt.KeyOf(badge.Region, badge.Name))).ToList() ?? []);

    /// <summary>Why less is known of this save than of others.</summary>
    private string? Unread => !_unread || _reading is not null ? null
        : _model.Picker.IsBusy is false && _model.Find(_save.DocumentId) is null ? "PKForge can't find this file." : "The rest of this file can't be read.";

    private static float WhoFoot(TouchPage p) => 104 + MathF.Min(20, (p.Height - TouchPage.Tall) * .1f);

    /// <summary>Who plays it and how far.</summary>
    private void Who(TouchArt b)
    {
        var p = b.P;
        var foot = WhoFoot(p);
        b.A.Plate(Held(p, 46, foot), new DialPlate(T.Panel, T.Panel, T.Line, 1));
        var line = 59 + (foot - 104) * .3f;
        var x = DiscOf(p) + 26 + p.E(line);
        var right = p.Before(line, 20);
        var (who, time, badges) = Played();
        if (time.Length > 0) b.A.Text(time, right, line - 1, T.Rim, 24, SKTextAlign.Right, T.Shade);
        var until = right - (time.Length > 0 ? ChipArt.Measure(time, 24) + 14 : 0);
        var small = badges.Count > 8;
        var pace = small ? 12 : 18f;
        var need = badges.Count == 0 ? 0 : badges.Count * pace + 14;
        var (word, size) = TouchArt.Sized(who, until - x - need);
        b.A.Text(word, x, line - 1, T.Rim, size, shade: T.Shade);
        var at = x + ChipArt.Measure(word, size) + 20;
        for (var i = 0; i < badges.Count; i++) Badge(b.A, badges[i], at + i * pace, line, small ? 2 : 3);
        var low = foot - 25;
        if (Unread is { } why) { b.A.Text(why, DiscOf(p) + 28 + p.E(low + 8), low + 8, TouchArt.DangerInk, shade: T.Shade); return; }
        var facts = FactsOf();
        var (from, to) = (DiscOf(p) + 20 + p.E(low), p.Before(low, 16));
        float[] wide = [.. facts.Select(f => MathF.Max(ChipArt.Measure(f.Label), ChipArt.Measure(f.Value)))];
        var gap = (to - from - wide.Sum()) / facts.Count;
        var cx = from + gap / 2;
        for (var i = 0; i < facts.Count; i++)
        {
            b.A.Text(facts[i].Label, cx + wide[i] / 2, low, Label, align: SKTextAlign.Center);
            b.A.Text(facts[i].Value, cx + wide[i] / 2, low + 15, T.Rim, align: SKTextAlign.Center, shade: T.Shade);
            cx += wide[i] + gap;
        }
    }

    private void TouchRowsOf(TouchArt b)
    {
        var p = b.P;
        var top = WhoFoot(p) + 3;
        // Five rows and a lower one a little taller.
        var pitch = (p.Height - 7 - top) / 6.15f;
        (int Row, string Word, string Value, string Icon)[] rows =
        [
            (PointsRow, "Restore points", _shelf is null ? "" : _shelf.Points.Count == 0 ? "None yet" : _shelf.Points.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), "art_reset"),
            (SavesRow, "Saves of this game", _ofGame.Count > 1 ? Numeral(_ofGame.Count) : Files.Count > 1 ? Numeral(Files.Count) : "Only this one", "art_export"),
            (GameRow, "Which game", GameValue(), "art_search"),
            (NameRow, "Name", _save.Identity?.IsRenamed == true ? "Set by you" : "The game's own", "px_rename"),
            (LookRow, "Look", "", "px_palette"),
        ];
        for (var i = 0; i < rows.Length; i++)
        {
            var (row, word, value, icon) = rows[i];
            var (y0, y1) = (top + i * pitch, top + (i + 1) * pitch - 3);
            Line(b, y0, y1, word, value, icon, Did(() => Choose(row)), _padded && _row == row);
            if (row != LookRow) continue;
            var (y, right) = ((y0 + y1) / 2, p.Before((y0 + y1) / 2, 24));
            Worn(b.A, _save, 28, right - 15, y, 1);
            CardPictures.Logo(Game, 64, 28, Arrived, out _)?.Middle(b.A, right - 72, y);
        }
        var (t0, t1) = (top + 5 * pitch, p.Height - 10);
        var cut = MathF.Round((DiscOf(p) + 14 + p.E((t0 + t1) / 2) + p.Before((t0 + t1) / 2, 10)) / 2);
        float Slant(float y) => cut + (y - (t0 + t1) / 2) * .2f;
        Half(HomeRow, TouchPage.Band(y => DiscOf(p) + 14 + p.E(y), y => Slant(y) - 1.5f, t0, t1), "On Home", "px_show", _save.Identity?.IsHidden != true);
        Half(LockRow, TouchPage.Band(y => Slant(y) + 1.5f, y => p.Before(y, 10), t0, t1), "Read-only", "art_lock", Access.Kind != SaveAccessKind.Open);

        void Half(int row, DialPoint[] shape, string word, string icon, bool on)
        {
            var y = (t0 + t1) / 2;
            var (l, r) = TouchArt.Across(shape, y);
            var look = _padded && _row == row ? TouchLook.Lit : TouchLook.Cold;
            b.A.Plate(shape, TouchArt.PlateOf(look), shadow: look == TouchLook.Lit);
            SaveDial.Icon(b.A, icon, l + 19, y, look == TouchLook.Lit ? T.Ink : Idle, 1);
            var (text, size) = TouchArt.Sized(word, r - l - 34 - 58);
            b.A.Text(text, l + 34, y - 1, TouchArt.InkOf(look), size, shade: T.Shade);
            b.Chip(r - 9, y, on);
            b.Hit(shape, Did(() => Choose(row)));
        }
    }

    /// <summary>A row between the picture and the wheel: its icon, its name, and what it is set to.</summary>
    private static void Line(TouchArt b, float top, float bottom, string word, string value, string icon, Action act, bool lit)
    {
        var shape = Held(b.P, top, bottom);
        var y = (top + bottom) / 2;
        var (left, right) = TouchArt.Across(shape, y);
        var look = lit ? TouchLook.Lit : TouchLook.Cold;
        b.A.Plate(shape, TouchArt.PlateOf(look), shadow: lit);
        SaveDial.Icon(b.A, icon, left + 18, y, lit ? T.Ink : Idle, 1);
        right -= 14;
        var number = value.Length > 0 && value.All(char.IsAsciiDigit);
        var wide = value.Length == 0 ? 0 : ChipArt.Measure(value, number ? 24 : 12) + 12;
        var (text, size) = TouchArt.Sized(word, right - left - 34 - wide);
        b.A.Text(text, left + 34, y - 1, TouchArt.InkOf(look), size, shade: lit ? SaveDial.Under : T.Shade);
        if (value.Length > 0) b.A.Text(value, right, number ? y - 1 : y + 1, lit ? T.Ink : T.Best, number ? 24 : 12, SKTextAlign.Right, T.Shade);
        b.Hit(shape, act);
    }

    // What the wheel holds is not said again beside it.
    private static readonly string[] OnWheel = ["Take a snapshot", "What changed", "Compare", "Reset to detected"];

    /// <summary>What else can be done with the file; what the player said of it is taken back alone on the dark ground.</summary>
    private void TouchMore(TouchArt b)
    {
        var p = b.P;
        var foot = 123 + (WhoFoot(p) - 104);
        b.A.Plate(Held(p, 46, foot), new DialPlate(T.Panel, T.Panel, T.Line, 1));
        var line = 70f;
        var x = DiscOf(p) + 26 + p.E(line);
        var (who, time, badges) = Played();
        var reset = _actions.FirstOrDefault(action => action.Word == "Reset to detected");
        var until = p.Before(line, reset is null ? 20 : 196);
        var (word, size) = TouchArt.Sized(who, until - x - ChipArt.Measure(time, 24) - 14);
        b.A.Text(word, x, line, T.Rim, size, shade: T.Shade);
        b.A.Text(time, MathF.Min(until, x + MathF.Max(168, ChipArt.Measure(word, size) + 14 + ChipArt.Measure(time, 24))), line, T.Rim, 24, SKTextAlign.Right, T.Shade);
        if (Unread is { } why) b.A.Text(ChipArt.Fit(why, until - x), x, 98, TouchArt.DangerInk, shade: T.Shade);
        else
        {
            var pace = badges.Count > 8 ? 12 : 21.4f;
            for (var i = 0; i < badges.Count; i++) Badge(b.A, badges[i], x + 9 + i * pace, 98, badges.Count > 8 ? 2 : 3);
        }
        if (reset is not null)
            b.Button(TouchPage.Band(y => p.Before(y, 186), y => p.Before(y, 32), 64, 106), reset.Word, "art_undo", Did(reset.Do), _padded && _actions[Math.Min(_action, _actions.Count - 1)] == reset ? TouchLook.Lit : TouchLook.Red);

        var rows = _actions.Where(action => !OnWheel.Contains(action.Word)).ToList();
        var top = foot + 3;
        var pitch = MathF.Min(90, (p.Height - 7 - top) / Math.Max(1, rows.Count));
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var icon = row.Icon switch { "game" => "px_game", "folder" => "art_folder", "send" => "px_send", "copy" => "px_copy", _ => "art_info" };
            Line(b, top + i * pitch, top + (i + 1) * pitch - 3, row.Word, row.Value, icon, Did(() => { _action = Math.Max(0, _actions.ToList().IndexOf(row)); row.Do(); }),
                _padded && _action < _actions.Count && _actions[_action] == row);
        }
    }

    // ── What can be done ───────────────────────────────────────────────────

    /// <summary>The wheel under the right thumb: opening the save has the room of two.</summary>
    private void Acts(TouchArt a)
    {
        var others = !_unread && _model.Library.RowOf(_save.DocumentId) is { } mine && _model.Library.SameGame(mine).Count > 0;
        var row = _padded && Face == GameCardFace.Actions && _action < _actions.Count ? _actions[_action].Word : _padded && Face == GameCardFace.Main && _row == OpenRow ? "Open" : "";
        (string Word, string Icon, int Room, Action? Act, bool Lit)[] acts =
        [
            ("Open", "px_game", 2, () => OpenSave(_save), Face == GameCardFace.Main && !_padded || row == "Open"),
            ("Snapshot", "px_preset", 1, () => Run(SnapshotAsync), row == "Take a snapshot"),
            ("Changes", "art_records", 1, _unread ? null : () => Aside(GameCardFace.Changed), Face == GameCardFace.Changed || row == "What changed"),
            ("Compare", "px_range", 1, others ? () => Run(CompareAsync) : null, row == "Compare"),
            ("More", "px_all", 1, () => Aside(GameCardFace.Actions), Face is GameCardFace.Actions or GameCardFace.Details && row is ""),
        ];
        a.Layer("acts", (_news, string.Join('|', acts.Select(act => (act.Lit, act.Act is null)))), b =>
        {
            var p = b.P;
            b.A.Plate(p.Slice(true, 1, p.Radius + 3, -90, 90, 0, 0), DialPlate.Flat(T.Shade));
            b.A.Plate(p.Slice(true, 1, p.Hub, -90, 90, 0, 0), DialPlate.Flat(T.Dark));
            // The lit one last: it stands before its neighbours.
            foreach (var lit in (bool[])[false, true])
            {
                var from = -3 * p.Step;
                foreach (var act in acts)
                {
                    var to = from + act.Room * p.Step;
                    if (act.Lit == lit) Slice(b, act.Word, act.Icon, act.Room, act.Act is { } it ? Did(it) : null, lit, from, to);
                    from = to;
                }
            }
        }, new(a.P.Width - a.P.Rim - 10, 0, a.P.Width + 1, a.P.Height + 1));

        static void Slice(TouchArt b, string word, string icon, int room, Action? act, bool lit, float from, float to)
        {
            var p = b.P;
            var up = lit ? 7 : 0;
            var look = lit ? TouchLook.Lit : act is null ? TouchLook.Off : TouchLook.Cold;
            var shape = p.Slice(true, p.Hub, p.Radius + up, from, to);
            b.A.Plate(shape, TouchArt.PlateOf(look), shadow: lit);
            var (c, ink, shade) = ((from + to) / 2, TouchArt.InkOf(look), lit ? SaveDial.Under : T.Shade);
            var at = p.At(true, p.Radius - 42 + up, c);
            b.A.Canvas.Save();
            b.A.Canvas.Translate(at.X, at.Y);
            b.A.Canvas.RotateDegrees(-c);
            if (SaveDial.Picture(icon) is { } image)
            {
                var (side, y) = room > 1 ? (32, -14f) : (16, -7f);
                b.A.Trace(image, 1, y + 1, side, shade);
                b.A.Trace(image, 0, y, side, ink);
            }
            b.A.Text(word, 0, room > 1 ? 17 : 11, ink, room > 1 ? 24 : 12, SKTextAlign.Center, shade);
            b.A.Canvas.Restore();
            if (act is not null) b.Hit(p.Slice(true, p.Hub, p.Radius + up, from, to, 0, 0), act);
        }
    }

    /// <summary>From the wheel to one of its sides and, touched again, back: the sides don't pile up.</summary>
    private void Aside(GameCardFace face)
    {
        if (Face == face) { Back(); return; }
        if (_path.Count > 1 && Face is GameCardFace.Actions or GameCardFace.Changed or GameCardFace.Details)
        {
            _path.RemoveAt(_path.Count - 1);
            if (Face == face) { Moved(); return; }
        }
        if (face == GameCardFace.Actions) { OpenActions(); return; }
        OpenChanged();
        ReadJournal();
    }

    // ── What changed, and the details ──────────────────────────────────────

    private TouchList? _factList;

    private void TouchChanged(TouchArt a)
    {
        var p = a.P;
        var disc = DiscOf(p);
        var facts = _journal?.Facts ?? [];
        var word = _journal switch
        {
            null => "Reading the save…",
            { Read: false } => "The save or its restore point couldn't be read.",
            { Since: null } => "No restore point of this save yet.",
            { Facts.Count: 0 } => "Nothing changed.",
            _ => "",
        };
        a.Layer("since", (_news, word), b =>
        {
            b.A.Plate(Held(p, 46, 84), new DialPlate(T.Panel, T.Panel, T.Line, 1));
            var x = disc + 26 + p.E(64);
            b.A.Text("What changed", x, 64, T.Rim, 24, shade: T.Shade);
            if (_journal?.Since is { } since)
            {
                var from = x + ChipArt.Measure("What changed", 24) + 12;
                b.A.Text(ChipArt.Fit($"since {SinceWhen(since)}", p.Before(64, 24) - from), from, 67, TouchArt.Soft, shade: T.Shade);
            }
            if (word.Length > 0) b.A.Text(word, disc + 28 + p.E(108), 108, _journal is { Read: false } ? TouchArt.DangerInk : T.Rim, shade: T.Shade);
        });
        if (facts.Count == 0) return;
        var right = p.Width - p.Rim - 14;
        var rows = new TouchRows(disc + 14, right, 87, p.Height, facts.Count, 41, i => (facts[i], i), (b, i, y) =>
        {
            // Its right side leaves the wheel its curve and the list its thumb.
            b.A.Plate(p.Bent(disc + 14, right - TouchList.ThumbRoom, y, y + 38), DialPlate.Flat(T.Dark));
            var fact = facts[i];
            var m = y + 19;
            var x = disc + 14 + p.E(m) + 22;
            if (fact.Species > 0) { if (Small(new SpriteLook(fact.Species, 0, false)) is { } body) b.A.Body(body, new SKPoint(x, y + 37), body.Step(36, 36, 3)); }
            else Icon(b.A, IconOf(fact.Kind), x, m, Idle);
            var lines = TouchArt.Words(fact.Text, right - TouchList.ThumbRoom + p.E(m) - x - 32, 2);
            for (var n = 0; n < lines.Count; n++) b.A.Text(lines[n], x + 24, m + 1 + (n - (lines.Count - 1) / 2f) * 14, T.Rim, shade: T.Shade);
        });
        (_factList ??= new(Host.Dispatcher)).Paint(a, rows);
        if (_padded) _factList.Set(_fact * 41);
    }

    private void TouchDetails(TouchArt b)
    {
        var p = b.P;
        var disc = DiscOf(p);
        var team = _reading?.Now.Team ?? [];
        var foot = 118f;
        b.A.Plate(Held(p, 46, foot), new DialPlate(T.Panel, T.Panel, T.Line, 1));
        var (left, right) = (disc + 26 + p.E(92), p.Before(92, 20));
        for (var i = 0; i < team.Count; i++)
        {
            var x = left + (right - left) / 6 * (i + .5f);
            Member(b.A, team[i].Look, team[i].IsEgg, x, 95, 3);
            b.A.Text(team[i].IsEgg ? "Egg" : $"Lv. {team[i].Level}", x, 107, TouchArt.Soft, align: SKTextAlign.Center);
        }
        if (team.Count == 0 && _reading is not null) b.A.Text("Nobody in the party.", left, 82, TouchArt.Soft);
        if (Unread is { } why) b.A.Text(why, left, 82, TouchArt.DangerInk);
        List<(string Name, string Value)> facts = [.. FirstRing(_save, _reading), ("Emulator", ViewModels.SaveDescriptions.EmulatorName(_save.Emulator)), ("File", _save.FileName), ("Folder", _save.FolderHint ?? "None")];
        var pitch = MathF.Min(48, (p.Height - 8 - foot - 3) / facts.Count);
        for (var i = 0; i < facts.Count; i++)
        {
            var (y0, y1) = (foot + 3 + i * pitch, foot + (i + 1) * pitch);
            var y = (y0 + y1) / 2;
            b.A.Plate(Held(p, y0, y1), DialPlate.Flat(T.Dark));
            var (x, end) = (disc + 28 + p.E(y), p.Before(y, 24));
            b.A.Text(facts[i].Name, x, y, TouchArt.Soft);
            var lines = Whole(facts[i].Value, end - x - 70);
            for (var n = 0; n < lines.Count; n++) b.A.Text(lines[n], end, y + (n - (lines.Count - 1) / 2f) * 13, T.Rim, align: SKTextAlign.Right);
        }
    }

    /// <summary>A file's name whole, on two lines when it needs them.</summary>
    private static IReadOnlyList<string> Whole(string text, float room) => ChipArt.Measure(text) <= room ? [text] : [.. Broken(text, room)];

    // ── The name ───────────────────────────────────────────────────────────

    private void TouchName(TouchArt a)
    {
        Disc(a);
        a.Layer("naming", (_news, _padded, _nameRow, _typing?.Text), b =>
        {
            var p = b.P;
            var disc = DiscOf(p);
            b.NamePlate("Name", disc + 10, 200);
            float Right(float y) => p.Width - 8;
            var top = 48f;
            Offer(0, "Write a name", "", "px_rename", Did(() => Run(WriteNameAsync)), !_padded || _nameRow == 0);
            for (var i = 0; i < _ready.Count; i++)
            {
                var row = i + 1;
                Offer(row, _ready[i].Name, _ready[i].From, _ready[i].Icon == "game" ? "px_game" : "px_file", Did(() => { _nameRow = row; KeepName(); }), _padded && _nameRow == row);
            }

            // The shelf as it reads now, this cartridge between its neighbours.
            b.A.Plate(TouchPage.Band(y => disc + 14 + p.E(y), Right, top, p.Height - 8), new DialPlate(T.Panel, T.Panel, T.Line, 1));
            var cy = MathF.Round((top + p.Height - 8) / 2 - 18);
            var room = p.Height - 8 - top;
            var side = room > 220 ? 112 : room > 150 ? 88 : 64;
            var middle = MathF.Round((disc + 14 + p.E(cy) + p.Width - 8) / 2);
            void Name(string text, float x, float wide, float size, SKColor ink)
            {
                var (word, k) = TouchArt.Sized(text, wide, size);
                b.A.Text(word, x, cy + side / 2f + 18, ink, k, SKTextAlign.Center, T.Shade);
            }
            if (Doors() is { } next)
                foreach (var (save, x) in new[] { (next.Before, middle - side - 44), (next.After, middle + side + 44) })
                {
                    Worn(b.A, save, side - 24, x, cy);
                    Name(TitleOf(save), x, side + 10, 12, Idle);
                }
            Worn(b.A, _save, side, middle, cy, 4);
            Name(_padded && _nameRow > 0 ? _ready[_nameRow - 1].Name : TitleOf(_save), middle, side + 60, 24, T.Rim);

            void Offer(int row, string word, string from, string icon, Action act, bool lit)
            {
                var shape = TouchPage.Band(y => disc + 14 + p.E(y), Right, top, top + 42);
                var m = top + 21;
                var x = disc + 14 + p.E(m);
                b.A.Plate(shape, lit ? DialPlate.Gloss : DialPlate.Cold, shadow: lit);
                SaveDial.Icon(b.A, icon, x + 18, m, lit ? T.Ink : Idle, 1);
                var (text, size) = TouchArt.Sized(word, p.Width - 22 - x - 34 - (from.Length > 0 ? ChipArt.Measure(from) + 12 : 0));
                b.A.Text(text, x + 34, m - 1, lit ? T.Ink : T.ColdInk, size, shade: lit ? SaveDial.Under : T.Shade);
                if (from.Length > 0) b.A.Text(from, p.Width - 22, m + 1, lit ? T.Ink : T.Best, align: SKTextAlign.Right, shade: T.Shade);
                b.Hit(shape, act);
                top += 45;
            }
        });
    }

    /// <summary>The name written on the app's own page for words: an empty one gives the game's back.</summary>
    private async Task WriteNameAsync()
    {
        var save = _save;
        var unnamed = IsHack(save) && save.ArtLabel is null && save.Identity?.IsRenamed != true;
        var name = await TextPopup.ShowLineAsync(Host, "Name", OwnName, save.Identity?.IsRenamed == true ? TitleOf(save) : unnamed ? _model.GuessOf(save)?.SuggestedName ?? "" : OwnName, maxLength: LongestName);
        if (name is null || Closed || Face != GameCardFace.Name || save.DocumentId != _save.DocumentId) return;
        TakeName(name);
    }

    // ── The look ───────────────────────────────────────────────────────────

    private void TouchLooks(TouchArt a)
    {
        Disc(a, b =>
        {
            var p = b.P;
            var c = ColorAt(_color);
            var dark = Mix(c, new SKColor(6, 20, 50), .5f);
            b.A.Rect(-1, -1, DiscOf(p) + 1, p.Height + 1, dark);
            b.A.Beams(y => p.E(y) - 6, -4, p.Height + 4, [(4, 60, 1.6f, 1), (78, 12, 1.2f, 1), (102, 74, 1.5f, 1), (190, 13, 1.1f, 1), (214, 50, 1.4f, 1)], [c], .92f, 0, 1);
            // The blade is the plastic itself: the cover sits in it.
            var (x, y) = (118f, MathF.Round(p.Cy - 14));
            b.A.Plate([new(x - 69, y - 69, 1.5f), new(x + 69, y - 69, 1.5f), new(x + 69, y + 69, 1.5f), new(x - 69, y + 69, 1.5f)], new DialPlate(dark, dark, null, 0));
            CoverOf(b.A, _save, 132, x, y);
            Words(b.A, TitleOf(_save), x, y + 92, 190, 24, SKColors.White);
        }, _color);
        a.Layer("looks", (_news, _padded, _lookRow, _color), b =>
        {
            var p = b.P;
            var disc = DiscOf(p);
            float Left(float y) => disc + 14 + p.E(y);
            float Right(float y) => p.Width - 8;
            var end = b.NamePlate("Look", disc + 10, 200);
            var undo = !_padded && _color == 0 && !_own.Contains(true);
            b.Button(DialArt.Lean(p.Width - 172, p.Width - 6, 1, 43, 8, 2), "Back to how it came", "art_undo", undo ? null : Did(() => ChooseLook(UndoRow)),
                _padded && _lookRow == UndoRow ? TouchLook.Lit : undo ? TouchLook.Off : TouchLook.Red);
            if (OnlyThis is { } only) b.A.Text(ChipArt.Fit($"{only.Who}: {only.More}", p.Width - 184 - end - 8), end + 8, 22, TouchArt.Soft);

            var tall = MathF.Min(56, 42 + (p.Height - TouchPage.Tall) * .1f);
            for (var i = 0; i < ShelfColors.Count; i++)
            {
                // The console's own has the room of two.
                var (index, place) = (i, i == 0 ? 0 : i + 1);
                var y0 = 49 + place / 6 * (tall + 3);
                var shape = ToolPieces.Column(Left, Right, place % 6, 6, y0, y0 + tall, i == 0 ? 2 : 1);
                var (c, on) = (ColorAt(i), i == _color);
                b.A.Plate(shape, new DialPlate(Mix(c, SKColors.White, .12f), Mix(c, new SKColor(6, 20, 50), .22f), on ? T.Rim : Mix(c, new SKColor(6, 20, 50), .55f), on ? 2.5f : 1), shadow: on);
                b.A.Text(ShelfColors[i].Name, ToolPieces.MiddleAt(shape, y0 + tall / 2), y0 + tall / 2, SKColors.White, align: SKTextAlign.Center, shade: new(6, 20, 50));
                b.Hit(shape, Did(() => TakeColor(index)));
            }
            var top = 49 + 2 * (tall + 3) + 4;
            var pitch = MathF.Min(96, (p.Height - 7 - top) / 3);
            for (var i = 0; i < 3; i++) TouchPicture(b, Left, CoverRow + i, top + i * pitch, top + (i + 1) * pitch - 3);
        });
    }

    /// <summary>One of the save's three pictures: a touch picks another, the plate at its end gives the game's own back.</summary>
    private void TouchPicture(TouchArt b, Func<float, float> left, int row, float top, float bottom)
    {
        var p = b.P;
        var (y, own) = ((top + bottom) / 2, _own[row - CoverRow]);
        var end = p.Width - 8 - (own ? 91 : 0);
        var shape = TouchPage.Band(left, _ => end, top, bottom);
        var lit = _padded && _lookRow == row;
        b.A.Plate(shape, lit ? DialPlate.Gloss : DialPlate.Cold, shadow: lit);
        var (word, where, icon) = row switch
        {
            CoverRow => ("Cover", "on Home", "px_game"),
            LogoRow => ("Logo", SendFlow.OneScreen ? "" : "on the lower screen", "px_alpha"),
            _ => ("Banner", SendFlow.OneScreen ? "on this card" : "on the lower screen", "px_scan"),
        };
        var x = left(y);
        SaveDial.Icon(b.A, icon, x + 20, y, lit ? T.Ink : Idle, 1);
        b.A.Text(word, x + 38, where.Length > 0 ? y - 9 : y - 1, lit ? T.Ink : T.ColdInk, 24, shade: lit ? SaveDial.Under : T.Shade);
        b.A.Text(where, x + 39, y + 13, lit ? T.Ink : TouchArt.Soft);
        var none = false;
        var high = (int)(bottom - top);
        float edge;
        if (row == CoverRow)
        {
            var side = Math.Min(48, high - 10);
            edge = end - side - 22;
            CardPictures.Cover(Game, side, Arrived, out none)?.Middle(b.A, end - 12 - side / 2f, y);
        }
        else if (row == LogoRow)
        {
            edge = end - 118;
            CardPictures.Logo(Game, 96, high - 12, Arrived, out none)?.Middle(b.A, end - 60, y);
        }
        else
        {
            edge = end - 150;
            if (CardPictures.Banner(Game, 140, high - 2, Arrived, out none) is { } banner)
                b.A.Inside([new(end - 140, top + 1), new(end - 1, top + 1), new(end - 1, bottom - 1), new(end - 128, bottom - 1)], () =>
                    banner.Draw(b.A, Math.Clamp(end - 70 - banner.Width * banner.Focus, end - banner.Width, end - 140), top + 1));
        }
        if (none) edge = end - 14;
        b.A.Text(own ? "Your picture" : none ? "None" : "The game's own", edge, y + 1, lit ? T.Ink : T.Best, align: SKTextAlign.Right);
        b.Hit(shape, Did(() => ChooseLook(row)));
        if (own) b.Button([new(end + 3, top, 2), new(p.Width - 6, top, 2), new(p.Width - 6, bottom, 2), new(end + 3, bottom, 2)], "The game's own", "art_undo", Did(() => Run(() => OwnAgainAsync(Pictures[row - CoverRow]))), stacked: true);
    }
}
