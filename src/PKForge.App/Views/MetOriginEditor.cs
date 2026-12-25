using System.Globalization;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>
/// The met / origin block - where, when and how a Pokémon was obtained. This is the
/// identity behind legality: origin game, met location, level, date, egg data,
/// language, fateful-encounter flag, and trainer ID. Edits apply to the session in
/// memory; the caller persists. Reusable by any editing session (bank or in-save).
/// </summary>
public static class MetOriginEditor
{
    internal static async Task<int?> PickChoiceAsync(Grid host, string title, IReadOnlyList<NamedChoice> choices, int current)
    {
        var items = choices.Select(c => new PickItem(c.Id, c.Name)).ToList();
        var picked = await PickerMenu.ShowAsync(host, title, items, current);
        return picked?.Id;
    }

    /// <summary>Date entry as yyyy-MM-dd, from the date it has: empty (or "clear") unsets it, and one that
    /// can't be read is asked again. Null leaves it as it was.</summary>
    internal static async Task<string?> EditDateAsync(Grid host, string title, string current)
    {
        var typed = current;
        while (true)
        {
            var text = await TextPopup.ShowLineAsync(host, title, "YYYY-MM-DD, or leave it empty for no date.", typed);
            if (text is null) return null;
            text = text.Trim();
            if (text.Equals("clear", StringComparison.OrdinalIgnoreCase)) text = "";
            if (text == current) return null;
            if (text.Length == 0) return "";
            if (DateOnly.TryParseExact(text, "yyyy-M-d", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) || DateOnly.TryParse(text, out d))
                return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            await EditorMenu.ShowAsync(host, title, $"\"{text}\" isn't a date. Write it like 2026-02-27.", "OK");
            typed = text;
        }
    }
}

/// <summary>
/// The editors' menus: the app's pop-up (<see cref="PadMenu"/>) with its rows in one column,
/// since editor labels are long (a tree's route and what is in it, a gift's whole title).
/// </summary>
internal static class EditorMenu
{
    /// <summary>Shows the menu inside <paramref name="host"/> and returns the chosen option or null.</summary>
    public static Task<string?> ShowAsync(Grid host, string title, string? message, params string[] options) =>
        PadMenu.ShowListAsync(host, title, message, [.. options.Select(o => new PadOption(o))]);

    /// <summary>Rich overload: options with accent colors or image icons.</summary>
    public static Task<string?> ShowAsync(Grid host, string title, string? message, params PadOption[] options) =>
        PadMenu.ShowListAsync(host, title, message, options);

    /// <summary>Two-option confirm box; true when the user picks <paramref name="confirmLabel"/>.</summary>
    public static Task<bool> ConfirmAsync(Grid host, string title, string? message, string confirmLabel = "OK") =>
        PadMenu.ConfirmAsync(host, title, message, confirmLabel);
}
