using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The Create a Pokémon window, in the pop-ups' language: the title on the card's edge; on the left
/// the Pokémon on its battle base with its name on the panel's edge, its types, its base stats'
/// hexagon (the nature's ▲ and ▼ marked), its ability and gender ratio; then the features and the
/// four moves on plates, the cursor's sliding out with the white frame and ▶; Shiny as a slanted
/// switch on the Features header; the pad's keys at the foot.
/// </summary>
internal static class CreateCard
{
    private static ColorTheme T => ColorTheme.Current;

    // ---------- The Pokémon ----------

    // ---------- The features and moves ----------

    // ---------- Shiny ----------

    // ---------- The lower screen ----------

    /// <summary>The abilities on the lower screen: each with its slot and what it does, the picked one lit.</summary>
    public static void PaintAbilities(SKCanvas c, SKRect r, SpeciesCard card, IReadOnlyList<string> names, int? picked)
    {
        using (var edge = new SKPaint { Color = MenuPaint.Outline }) c.DrawRectPx(SKRect.Inflate(r, 3, 3), edge);
        using (var fill = new SKPaint { Color = PksmPaint.Mix(T.CardFill, T.CardRow, 0.3f) }) c.DrawRectPx(r, fill);
        var plate = new SKRect(r.Left - 16, r.Top - 30, r.Left - 16 + SummaryInk.Width("Abilities", 40) + 84, r.Top + 30);
        MenuPaint.NamePlate(c, plate);
        MenuPaint.Shadowed(c, "Abilities", plate.Left + 32, SummaryInk.Center(plate.MidY, 40), 40, Pksm.Ink);

        var y = r.Top + 50;
        var band = 0;
        foreach (var ability in card.Abilities)
        {
            var name = (uint)ability.Id < (uint)names.Count && names[ability.Id].Length > 0 ? names[ability.Id] : $"#{ability.Id}";
            var lines = ability.Effect.Length > 0 ? SummaryInk.Wrap(ability.Effect, 30, r.Width - 60) : [];
            if (lines.Count > 3) lines = [lines[0], lines[1], SummaryInk.Fit(string.Join(' ', lines.Skip(2)), 30, r.Width - 60)];
            var height = 64 + lines.Count * 38 + 14;
            if (y + height > r.Bottom - 10) break;
            var cell = new SKRect(r.Left + 3, y, r.Right - 3, y + height);
            var lit = picked == ability.Id;
            using (var fill = new SKPaint { Color = lit ? T.TabActiveBottom : band % 2 == 0 ? T.CardRow : PksmPaint.Mix(T.CardFill, T.CardRow, 0.3f) })
                c.DrawRectPx(cell, fill);
            var hidden = ability.Slot == "Hidden";
            MenuPaint.Shadowed(c, SummaryInk.Fit(name, 40, r.Width - 240), cell.Left + 24, SummaryInk.Center(cell.Top + 36, 40), 40, Pksm.Ink);
            MenuPaint.Shadowed(c, hidden ? "Hidden" : $"Slot {ability.Slot}", cell.Right - 24, SummaryInk.Center(cell.Top + 36, 30), 30,
                hidden ? Pksm.ShinyGold : Pksm.InkSoft, SKTextAlign.Right);
            for (var i = 0; i < lines.Count; i++)
                MenuPaint.Shadowed(c, lines[i], cell.Left + 24, SummaryInk.Center(cell.Top + 82 + i * 38, 30), 30, lit ? Pksm.Ink : Pksm.InkSoft);
            y += height + 8;
            band++;
        }
    }
}
