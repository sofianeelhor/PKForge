using PKForge.App.Services;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>
/// The one nature chooser every editor opens: each row says what the nature does
/// ("+Atk −SpA", neutral, liked/disliked flavours) and, when the Pokémon's numbers are
/// known, a card beside the list shows the Pokémon and its stats' hexagon with the highlighted nature.
/// Viewing is read-only; callers apply the pick through their usual (guarded) paths.
/// </summary>
public static class NaturePicker
{
    /// <summary>Picker rows: name plus the stat effect and flavour line.</summary>
    public static List<PickItem> Items(IReadOnlyList<string> names) =>
        Enumerable.Range(0, Math.Min(names.Count, NatureFacts.Count)).Where(i => names[i].Length > 0)
            .Select(i => NatureFacts.Raised(i) is { } up && NatureFacts.Lowered(i) is { } down
                ? new PickItem(i, names[i], null, Flavors(i)) { Marks = [(true, NatureFacts.StatNames[up]), (false, NatureFacts.StatNames[down])], Keywords = NatureFacts.EffectLabel(i) }
                : new PickItem(i, names[i], null, $"Neutral  ·  {Flavors(i)}"))
            .ToList();

    // "Likes Spicy · dislikes Dry", or "No flavor preference".
    private static string Flavors(int nature)
    {
        var text = NatureFacts.FlavorLabel(nature);
        return text.Length > 0 ? char.ToUpperInvariant(text[0]) + text[1..] : text;
    }

    /// <summary>The preview service registered by the app (null outside the MAUI host).</summary>
    public static IStatPreviewService? Service =>
        IPlatformApplication.Current?.Services.GetService<IStatPreviewService>();

    /// <param name="preview">Stats for every nature; null shows the labels only.</param>
    public static Task<PickItem?> ShowAsync(Grid host, IReadOnlyList<string> names, int? current, NatureStatPreview? preview,
        string title = "Nature")
    {
        var items = Items(names);
        return PickerMenu.ShowAsync(host, title, items, current, preview is null ? null : BuildPanel(names, preview, SaveDial.Over(host)));
    }

    // The card beside the list: the Pokémon, then its stats' hexagon with the highlighted nature.
    private static PickerPreview BuildPanel(IReadOnlyList<string> names, NatureStatPreview preview, bool bare)
    {
        var sprites = IPlatformApplication.Current?.Services.GetService<ISpriteService>();
        var nature = preview.CurrentNature;
        var note = preview.StatNatureLock is { } locked && locked < names.Count
            ? $"Minted: its stats follow {names[locked]}, whatever the nature."
            : null;
        return new PickerPreview(null, item => { if (item is not null) nature = item.Id; })
        {
            Paint = (c, r, redraw) => NatureCard.Paint(c, r, preview, nature, note, sprites, redraw, bare),
        };
    }
}
