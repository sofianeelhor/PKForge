using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The move list's card, as the games' move info: the move's name on the card's edge, its type and
/// category, Power, Accuracy and PP in banded cells, what it does, and how this Pokémon learns it.
/// </summary>
internal static class MoveCard
{
    private static ColorTheme T => ColorTheme.Current;

    /// <param name="move">Null for "None" or a move the game has no facts for: the name alone.</param>
    public static void Paint(SKCanvas c, SKRect r, string name, MoveChoice? move, bool showLearn)
    {
        using (var edge = new SKPaint { Color = MenuPaint.Outline }) c.DrawRectPx(SKRect.Inflate(r, 3, 3), edge);
        using (var fill = new SKPaint { Color = PksmPaint.Mix(T.CardFill, T.CardRow, 0.3f) }) c.DrawRectPx(r, fill);

        var shown = name == "(none)" ? "None" : name;
        var plate = new SKRect(r.Left - 16, r.Top - 30, r.Left - 16 + MathF.Min(SummaryInk.Width(shown, 40) + 84, r.Width), r.Top + 30);
        MenuPaint.NamePlate(c, plate);
        MenuPaint.Shadowed(c, SummaryInk.Fit(shown, 40, plate.Width - 70), plate.Left + 32, SummaryInk.Center(plate.MidY, 40), 40, Pksm.Ink);
        if (move is null) return;

        // The type and category plates, as on the summary's moves.
        var y = r.Top + 54;
        TypePlates.Paint(c, SKRect.Create(r.Left + 24, y, 150, 48), move.Type);
        PickerCard.CategoryPlate(c, SKRect.Create(r.Left + 184, y, 110, 48), move.Category);

        // Power, Accuracy and PP, each in its band.
        y += 70;
        (string Label, string Value)[] facts = [("Power", InfoKit.Power(move.Power)), ("Accuracy", InfoKit.Accuracy(move.Accuracy)), ("PP", move.PP.ToString())];
        for (var i = 0; i < facts.Length; i++)
        {
            var cell = new SKRect(r.Left + 14, y, r.Right - 14, y + 48);
            MenuPaint.Cell(c, cell, i);
            MenuPaint.Shadowed(c, facts[i].Label, cell.Left + 16, SummaryInk.Center(cell.MidY, 30), 30, Pksm.InkSoft);
            MenuPaint.Shadowed(c, facts[i].Value, cell.Right - 18, SummaryInk.Center(cell.MidY, 32), 32, Pksm.Ink, SKTextAlign.Right);
            y += 48;
        }

        // How this Pokémon learns it, at the foot: green when it can, red when it can't.
        var bottom = r.Bottom - 14;
        if (showLearn && move.Learn.Sentence is { Length: > 0 } learn)
        {
            var color = move.Learn.IsLegal ? Pksm.Signal(new(0x7C, 0xE0, 0x8A), new(0x1E, 0x8A, 0x3A)) : PickerCard.StatUp;
            var lines = SummaryInk.Wrap(learn, 28, r.Width - 48);
            if (lines.Count > 2) lines = [lines[0], SummaryInk.Fit(string.Join(' ', lines.Skip(1)), 28, r.Width - 48)];
            for (var i = lines.Count - 1; i >= 0; i--)
            {
                MenuPaint.Shadowed(c, lines[i], r.Left + 24, SummaryInk.Center(bottom - 16, 28), 28, color);
                bottom -= 34;
            }
            using var line = new SKPaint { Color = MenuPaint.CardEdge };
            c.DrawRectPx(new SKRect(r.Left + 20, bottom - 4, r.Right - 20, bottom - 1), line);
            bottom -= 12;
        }

        // What it does, as many lines as fit.
        y += 18;
        var effect = move.Effect.Length > 0 ? move.Effect : "No description available.";
        var text = SummaryInk.Wrap(effect, 30, r.Width - 48);
        var fit = Math.Max(1, (int)((bottom - y) / 38));
        if (text.Count > fit) text = [.. text.Take(fit - 1), SummaryInk.Fit(string.Join(' ', text.Skip(fit - 1)), 30, r.Width - 48)];
        foreach (var line in text)
        {
            MenuPaint.Shadowed(c, line, r.Left + 24, SummaryInk.Center(y + 18, 30), 30, Pksm.Ink);
            y += 38;
        }
    }
}
