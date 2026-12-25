using System.Globalization;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>A restore point for two thumbs, the same from the game's card and from the open save: a line of the list, and the save as it was then beside what it is.</summary>
internal static class RestorePieces
{
    private static DialTone T => DialTone.Current;

    public static string Moment(BackupInfo point) => $"{RestorePoints.Day(point.CreatedUtc, DateTimeOffset.Now)}, {point.CreatedUtc.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture)}";

    /// <param name="gone">It came after the chosen one: it is undone with it.</param>
    /// <param name="face">Paints who the change was about, from the line's left side and its middle.</param>
    public static void Row(TouchArt b, BackupInfo point, RestoreTale tale, DialPoint[] shape, TouchLook look, bool gone, Action<float, float> face)
    {
        var y = shape.Min(q => q.Y) + 21;
        var on = look == TouchLook.Lit;
        b.A.Plate(shape, gone ? DialPlate.Rest : TouchArt.PlateOf(look), shadow: on);
        var ink = on ? T.Ink : gone ? T.Faint : T.ColdInk;
        var soft = on ? T.Ink : gone ? T.Faint : TouchArt.Soft;
        var (left, right) = TouchArt.Across(shape, y);
        if (tale.IsEgg || tale.Look is not null)
        {
            using var drained = new SKPaint { Color = SKColors.White.WithAlpha((byte)(gone ? 110 : 255)) };
            if (gone) b.A.Canvas.SaveLayer(drained);
            face(left, y);
            if (gone) b.A.Canvas.Restore();
        }
        else b.A.Icon(BackupHistoryPage.IconOf(RestorePoints.KindOf(point.ChangeDescription)), left + 18, y - 8, ink);
        var end = right - 14;
        if (point.Pinned)
        {
            SaveDial.Icon(b.A, "px_preset", end - 6, y, on ? T.Ink : gone ? T.Faint : T.Best, 1);
            end -= 22;
        }
        var text = ChipArt.Fit(tale.Text, end - left - 48);
        b.A.Text(text, left + 48, y - 7, ink, shade: on ? SaveDial.Under : gone ? null : T.Shade);
        if (gone) b.A.Rect(left + 46, y - 7, left + 50 + ChipArt.Measure(text), y - 6, T.Faint);
        b.A.Text(Moment(point), left + 48, y + 8, soft);
    }

    /// <param name="known">It was read: without a state, it can't be.</param>
    /// <param name="team">Paints the team of that time under a height.</param>
    /// <param name="said">What was just done, over the plates.</param>
    public static void Side(TouchArt b, BackupInfo point, bool known, RestoreState? state, RestoreState? now, int undone, Action<float> team, Action keep, Action? back, string said = "")
    {
        var p = b.P;
        b.Panel(48, wheel: false);
        float X(float y, float k = 16) => p.Card + k + p.E(y);
        float Wide(float y) => p.Width - 16 - p.Card - p.E(y);
        b.A.Text("Back to", X(62), 62, TouchArt.Soft);
        var (word, size) = TouchArt.Sized(Moment(point), Wide(82) - 8);
        b.A.Text(word, X(82), 82, T.Rim, size, shade: T.Shade);
        if (known && state is null) b.A.Text("This one can't be read.", X(118), 118, TouchArt.DangerInk);
        else
        {
            var spare = MathF.Max(0, p.Height - TouchPage.Tall);
            b.A.Text("Your team then", X(108), 108, TouchArt.Soft);
            if (state is not null) team(112);
            var top = 160 + spare * .1f;
            var pitch = MathF.Min(30, 20 + spare * .06f);
            b.A.Text("Then", X(top), top, TouchArt.Soft);
            b.A.Text("Now", p.Width - 18, top, TouchArt.Soft, align: SKTextAlign.Right);
            top += 10;
            var (then, today) = (Facts(state), now is null ? [] : Facts(now));
            for (var i = 0; i < then.Count; i++)
            {
                var y = top + (i + .5f) * pitch;
                if (i % 2 == 0) b.A.Plate(TouchPage.Band(v => p.Card + 2 + p.E(v), _ => p.Width + 2, y - pitch / 2, y + pitch / 2, 0), DialPlate.Flat(T.Dark));
                b.A.Text(then[i].Item2, X(y), y, T.Rim);
                b.A.Text(then[i].Item1, (X(y) + p.Width - 18) / 2, y, TouchArt.Soft, align: SKTextAlign.Center);
                b.A.Text(today.FirstOrDefault(fact => fact.Item1 == then[i].Item1).Item2 ?? "", p.Width - 18, y, TouchArt.Soft, align: SKTextAlign.Right);
            }
        }
        if (said.Length > 0)
        {
            var y = p.Height - 68;
            b.A.Text(ChipArt.Fit(said, Wide(y) - 8), X(y), y, T.Best, shade: T.Shade);
        }
        Feet(b, [(point.Pinned ? "Don't keep" : "Keep", "px_preset", keep)], "Restore", "art_reset", back, undone switch { 0 => "", 1 => "Undoes 1 change", _ => $"Undoes {undone} changes" });
    }

    public static List<(string, string)> Facts(RestoreState? state)
    {
        if (state is null) return [("Played", ""), ("Badges", ""), ("Pokémon", ""), ("Money", "")];
        var facts = new List<(string, string)>();
        if (state.PlayMinutes is { } minutes) facts.Add(("Played", $"{minutes / 60}:{minutes % 60:00}"));
        if (state.Badges is { } badges) facts.Add(("Badges", badges.Earned.ToString(CultureInfo.InvariantCulture)));
        facts.Add(("Pokémon", state.Pokemon.ToString("N0", CultureInfo.InvariantCulture)));
        if (state.Money > 0) facts.Add(("Money", state.Money.ToString("N0", CultureInfo.InvariantCulture)));
        return facts;
    }

    /// <summary>Two or three plates along the foot of the right side, the one that matters the widest.</summary>
    public static void Feet(TouchArt b, IReadOnlyList<(string Word, string Icon, Action? Act)> less, string main, string icon, Action? act, string small = "")
    {
        var p = b.P;
        var (top, bottom) = (p.Height - 54, p.Height - 6);
        float Left(float y) => p.Card + 8 + p.E(y);
        var columns = less.Count + 2;
        for (var i = 0; i < less.Count; i++)
            b.Button(ToolPieces.Column(Left, _ => p.Width - 8, i, columns, top, bottom), less[i].Word, less[i].Icon, less[i].Act, less[i].Act is null ? TouchLook.Off : TouchLook.Cold, stacked: true);
        var (shape, look) = (ToolPieces.Column(Left, _ => p.Width - 8, less.Count, columns, top, bottom, 2), act is null ? TouchLook.Off : TouchLook.Lit);
        if (small.Length == 0) { b.Button(shape, main, icon, act, look, 24, scale: 1.5f); return; }
        // Under the word, what it costs.
        b.A.Plate(shape, TouchArt.PlateOf(look), shadow: act is not null);
        var x = ToolPieces.MiddleAt(shape, top + 20) - ChipArt.Measure(main, 24) / 2 + 14;
        SaveDial.Icon(b.A, icon, x - 24, top + 24, TouchArt.InkOf(look), 1.5f);
        b.A.Text(main, x, top + 17, TouchArt.InkOf(look), 24, shade: act is null ? null : SaveDial.Under);
        b.A.Text(small, x + 1, top + 37, TouchArt.InkOf(look), shade: act is null ? null : SaveDial.Under);
        if (act is not null) b.Hit(shape, act);
    }
}
