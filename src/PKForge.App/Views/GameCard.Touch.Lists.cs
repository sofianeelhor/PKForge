using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>The sides that hold several of a thing, for two thumbs: all of them at the left, the chosen one and what is done with it at the right.</summary>
internal sealed partial class GameCard
{
    private const float RowsLeft = 70, RowPitch = 45;

    private TouchList? _pointList, _saveList, _whichList;
    // The row the buttons left the list at.
    private int _shownRow = -1;

    /// <summary>The list, its rows bent as everything on the page is.</summary>
    private void Listed(TouchArt a, ref TouchList? list, int count, int chosen, Func<int, object> key, Action<TouchArt, int, DialPoint[], TouchLook> row, Action<int> pick)
    {
        var p = a.P;
        var right = p.Card - 8;
        var plates = right - TouchList.ThumbRoom;
        var fits = count * RowPitch <= p.Height - 48;
        var rows = new TouchRows(RowsLeft, right, 48, p.Height, count, RowPitch, i => (key(i), i == chosen, _news), (b, i, y) =>
        {
            var look = i == chosen ? TouchLook.Lit : TouchLook.Cold;
            var shape = p.Bent(RowsLeft, fits ? right : plates, y, y + 42);
            row(b, i, shape, look);
            if (i != chosen) b.Hit(shape, Did(() => pick(i)));
        });
        list ??= new(Host.Dispatcher);
        if (_padded && _shownRow != chosen) list.Reveal(rows, chosen);
        _shownRow = chosen;
        list.Paint(a, rows);
    }

    private static float Wide(TouchPage p, float y) => p.Width - 16 - p.Card - p.E(y);

    private static void Feet(TouchArt b, IReadOnlyList<(string Word, string Icon, Action? Act)> less, string main, string icon, Action? act, string small = "") => RestorePieces.Feet(b, less, main, icon, act, small);

    private void Six(TouchArt b, IReadOnlyList<RestoreMember> team, float top, bool levels)
    {
        var p = b.P;
        var (from, wide) = (p.Card + 10 + p.E(top + 20), Wide(p, top + 20));
        for (var i = 0; i < team.Count; i++)
        {
            var x = from + wide / 6 * (i + .5f);
            Member(b.A, team[i].Look, team[i].IsEgg, x, top + 40, wide > 330 ? 4 : 3);
            if (levels) b.A.Text(team[i].IsEgg ? "Egg" : $"Lv. {team[i].Level}", x, top + 50, TouchArt.Soft, align: SKTextAlign.Center);
        }
    }

    // ── The restore points ─────────────────────────────────────────────────

    private void TouchPoints(TouchArt a)
    {
        if (Point is not { } point) return;
        var (p, sifts, shown) = (a.P, Sifts(), Shown());
        a.Layer("points-top", (_news, _sift), b =>
        {
            var end = b.Title("Restore points", 62, sifts.Count > 2 ? 150 : 480, TitleOf(_save));
            if (sifts.Count > 2) b.Tabs(MathF.Max(end + 14, 216), p.Width - 4, [.. sifts.Select(sift => sift.Sift.Name)], Math.Max(0, sifts.ToList().FindIndex(sift => sift.Sift == _sift)),
                i => Did(() => TakeKind(sifts[i].Sift))(), [.. sifts.Select(sift => sift.Count.ToString(System.Globalization.CultureInfo.InvariantCulture))]);
        }, new(0, 0, p.Width + 1, 47));
        Listed(a, ref _pointList, shown.Count, PointPlace(), i => (Points[shown[i]], TaleOf(Points[shown[i]]), shown[i] < _point), (b, i, shape, look) => PointRow(b, shown[i], shape, look), i => OpenPoint(shown[i]));
        a.Layer("point", (_news, _point, _then.GetValueOrDefault(point.BackupId), _nowRead), b => PointSide(b, point), new(p.Card - 64, 44, p.Width + 1, p.Height + 1));
    }

    private void PointRow(TouchArt b, int index, DialPoint[] shape, TouchLook look)
    {
        var tale = TaleOf(Points[index]);
        // What came after the chosen one is undone with it.
        RestorePieces.Row(b, Points[index], tale, shape, look, index < _point, (left, y) =>
        {
            if (tale.IsEgg) Member(b.A, tale.Look ?? default, true, left + 26, y + 16, 3);
            else if (Small(tale.Look!.Value) is { } body) b.A.Body(body, new SKPoint(left + 26, y + 20), body.Step(38, 38, 4));
        });
    }

    /// <summary>The save as it was then beside what it is, and going back there.</summary>
    private void PointSide(TouchArt b, BackupInfo point)
    {
        var known = _then.TryGetValue(point.BackupId, out var state);
        // The point that was on the page when it was painted is the one it acts on.
        RestorePieces.Side(b, point, known, state, _nowRead, _shelf!.UndoneBy(_point), top => Six(b, state!.Team, top, levels: false),
            Did(() => { if (Point?.BackupId == point.BackupId) Run(KeepAsync); }), CanGoBack ? Did(() => { if (Point?.BackupId == point.BackupId) Run(GoBackAsync); }) : null);
    }

    // ── The saves of a game ────────────────────────────────────────────────

    private void TouchSaves(TouchArt a)
    {
        if (Blade is not { } save) return;
        var p = a.P;
        a.Layer("saves-top", (_news, _versions), b => b.Title(_versions ? "Older copies of the file" : "Saves of this game", 62, p.Width - 80, TitleOf(_save)), new(0, 0, p.Width + 1, 47));
        Listed(a, ref _saveList, _blades.Count, _blade, i => _blades[i], (b, i, shape, look) => SaveRow(b, _blades[i], shape, look), OpenBladeAt);
        a.Layer("save", (_news, _blade), b => SaveSide(b, save), new(p.Card - 64, 44, p.Width + 1, p.Height + 1));
    }

    private void SaveRow(TouchArt b, DetectedSave save, DialPoint[] shape, TouchLook look)
    {
        var y = shape.Min(q => q.Y) + 21;
        var on = look == TouchLook.Lit;
        b.A.Plate(shape, TouchArt.PlateOf(look), shadow: on);
        var (left, right) = TouchArt.Across(shape, y);
        if (LeadOf(save) is { } lead) Member(b.A, lead, false, left + 27, y + 20, 3);
        else Worn(b.A, save, 28, left + 27, y, 1);
        var end = right - 14;
        var tag = _versions && save.DocumentId == _mine ? "The one you play" : TagOf(save);
        b.A.Text(tag, end, y - 7, on ? T.Ink : T.Best, align: SKTextAlign.Right, shade: on ? SaveDial.Under : T.Shade);
        var (who, size) = TouchArt.Sized(WhoOf(save), end - ChipArt.Measure(tag) - 12 - left - 50);
        b.A.Text(who, left + 50, y - 9, on ? T.Ink : T.ColdInk, size, shade: on ? SaveDial.Under : T.Shade);
        string[] parts = [_versions ? save.FileName : "", _versions ? "" : TwinOf(save) ?? "", SeenAt(save)];
        b.A.Text(ChipArt.Fit(string.Join(", ", parts.Where(part => part.Length > 0)), end - left - 50), left + 50, y + 11, on ? T.Ink : TouchArt.Soft);
    }

    private void SaveSide(TouchArt b, DetectedSave save)
    {
        var p = b.P;
        b.Panel(48, wheel: false);
        float X(float y, float k = 16) => p.Card + k + p.E(y);
        var reading = _model.Known(save);
        var (word, size) = TouchArt.Sized(WhoOf(save), Wide(p, 66) - 8);
        b.A.Text(word, X(66), 66, T.Rim, size, shade: T.Shade);
        b.A.Text(ChipArt.Fit(save.FileName, Wide(p, 86) - 8), X(86), 86, TouchArt.Soft);
        b.A.Text(ChipArt.Fit(_versions && save.FolderHint is { Length: > 0 } folder ? folder : save.IsCopy ? "Backup copy" : ViewModels.SaveDescriptions.EmulatorName(save.Emulator), Wide(p, 100) - 8), X(101), 101, TouchArt.Soft);
        if (_bladeUnread.Contains(save.DocumentId) && reading is null) b.A.Text("The rest of this file can't be read.", X(130), 130, TouchArt.DangerInk);
        else
        {
            if (reading is not null) Six(b, reading.Now.Team, 110, levels: true);
            var spare = MathF.Max(0, p.Height - TouchPage.Tall);
            b.Facts([.. BladeFacts(save, reading)], 170 + spare * .1f, MathF.Min(32, 24 + spare * .06f), wheel: false);
        }
        List<(string, string, Action?)> less = [("More", "px_all", Did(() => { if (save.DocumentId == Blade?.DocumentId) ActionsOf(save); }))];
        if (_blades.Count > 1) less.Insert(0, ("Compare", "px_range", Did(CompareBlade)));
        Feet(b, less, "Open", "px_game", Did(() => { if (save.DocumentId == Blade?.DocumentId) OpenSave(save); }));
    }

    // ── Which game it is ───────────────────────────────────────────────────

    private void TouchWhich(TouchArt a)
    {
        var (p, choices) = (a.P, Choices());
        if (_choice >= choices.Count) return;
        var now = ChoiceNow();
        a.Layer("which-top", 0, b => b.Title("Which game is it?", 62, p.Width - 80, "Only the games this save fits are here."), new(0, 0, p.Width + 1, 47));
        Listed(a, ref _whichList, choices.Count, _choice, i => (choices[i], i == now), (b, i, shape, look) =>
        {
            var y = shape.Min(q => q.Y) + 21;
            var (choice, on) = (choices[i], look == TouchLook.Lit);
            b.A.Plate(shape, TouchArt.PlateOf(look), shadow: on);
            var (left, right) = TouchArt.Across(shape, y);
            if (choice.ArtLabel is { } label && CardPictures.Cover(CardGame.Of(label), 32, Arrived, out _) is { } cover) cover.Middle(b.A, left + 28, y);
            else if (choice.ArtLabel is null) SaveDial.Icon(b.A, "px_patch", left + 28, y, on ? T.Ink : Idle, 1);
            var end = right - 14;
            var side = i == now ? "Now" : "";
            if (side.Length > 0) b.A.Text(side, end, y, on ? T.Ink : T.Best, align: SKTextAlign.Right, shade: on ? SaveDial.Under : T.Shade);
            var (word, size) = TouchArt.Sized(NameOf(choice), end - left - 50 - (side.Length > 0 ? 34 : 0));
            var small = WitnessOf(choice) is { } witness ? witness.Count == 1 ? "1 Pokémon met here" : $"{witness.Count} Pokémon met here" : Foreword(choice) ?? "";
            b.A.Text(word, left + 50, small.Length > 0 ? y - 8 : y - 1, on ? T.Ink : T.ColdInk, size, shade: on ? SaveDial.Under : T.Shade);
            b.A.Text(small, left + 50, y + 11, on ? T.Ink : TouchArt.Soft);
        }, OpenChoice);
        a.Layer("which", (_news, _choice), b => WhichSide(b, choices[_choice], _choice), new(p.Card - 64, 44, p.Width + 1, p.Height + 1));
    }

    private static string NameOf(SaveGameChoice choice) => choice.IsHack && choice.ArtLabel is null ? IsClosed(choice) ? "Another ROM hack" : "A ROM hack" : Plain(choice.ArtLabel ?? choice.Label);

    private void WhichSide(TouchArt b, SaveGameChoice choice, int index)
    {
        var p = b.P;
        b.Panel(48, wheel: false);
        var witness = WitnessOf(choice);
        var foot = p.Height - 60 - (witness is { Count: > 0 } ? 72 : witness is not null ? 34 : 0);
        float Left(float y) => p.Card + 1 + p.E(y);
        var middle = (p.Card + p.E((48 + foot) / 2) + p.Width) / 2;
        var based = choice.IsHack && choice.ArtLabel is null;
        // A hack is built on the first game of its family: the same picture, in the shade.
        var label = choice.ArtLabel ?? Choices().FirstOrDefault(other => other.ArtLabel is not null)?.ArtLabel;
        b.A.Inside(TouchPage.Band(Left, _ => p.Width + 2, 49, foot, 0), () =>
        {
            var (wide, tall) = (p.Width - p.Card + 64, foot - 48);
            if (CardPictures.Banner(CardGame.Of(label), wide, tall, Arrived, out var none) is { } banner)
                banner.Draw(b.A, Math.Clamp(middle - banner.Width * banner.Focus, p.Width - banner.Width, p.Width - wide), 48 - (banner.Height - tall) / 2);
            else if (none) b.A.Beams(Left, 44, foot, Spread(wide), ColoursOf(_save), .6f, 0, 1);
            if (based) b.A.Rect(p.Card - 70, 44, p.Width + 2, foot, Dim.WithAlpha(150));
        });
        var y0 = 48 + (foot - 48) * .4f;
        if (based) Words(b.A, label is null || IsClosed(choice) ? NameOf(choice) : $"Built on {Plain(label)}", middle, y0, p.Width - p.Card - 40, 24, SKColors.White);
        else if (CardPictures.Logo(CardGame.Of(choice.ArtLabel), 190, (int)MathF.Min(110, foot - 70), Arrived, out var plain) is { } logo) logo.Middle(b.A, middle, y0 + 6);
        else if (plain) Words(b.A, NameOf(choice), middle, y0, p.Width - p.Card - 40, 24, SKColors.White);
        if (witness is not null)
        {
            var y = foot + 17;
            var x = p.Card + 16 + p.E(y);
            var count = witness.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
            b.A.Text(count, x, y - 1, T.Rim, 24, shade: T.Shade);
            b.A.Text(witness.Count == 1 ? "of your Pokémon was met here" : "of your Pokémon were met here", x + ChipArt.Measure(count, 24) + 9, y + 1, T.Rim);
            var from = p.Card + 12 + p.E(foot + 54);
            var pace = (p.Width - 12 - from) / 7;
            var shown = witness.Shown.Take(7).ToList();
            for (var i = 0; i < shown.Count; i++) Member(b.A, shown[i], false, from + (i + .5f) * pace, foot + 68, 3);
        }
        b.Ends(null, null, "It's this one", Did(() => { if (index == _choice) Run(TakeChoiceAsync); }), "art_legal", wheel: false);
    }
}
