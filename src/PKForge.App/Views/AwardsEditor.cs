using PKForge.App.Theme;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Views;

/// <summary>
/// Cross-format Pokérus and ribbon editor. The engine reports exactly what the current
/// Pokémon structure can store; this surface never guesses from the save generation.
/// </summary>
public static class AwardsEditor
{
    internal static async Task<bool> EditPokerusAsync(Grid host, ISaveEngineSession session, int box, int slot)
    {
        var current = session.GetPokerus(box, slot);
        var choice = await EditorMenu.ShowAsync(host, "POKéRUS",
            null,
            new PadOption("Infect", IconPath: "pokerus-infected", Accent: UiTokens.GiftRed, Detail: "Can spread it to the party."),
            new PadOption("Cure", IconPath: "pokerus-cured", Accent: UiTokens.Green, Detail: "Keeps the EV boost, no longer spreads."),
            new PadOption("Clear / susceptible", Glyph: "○", Accent: UiTokens.Ink1, Detail: "Can catch it again."));
        if (choice is null) return false;

        var status = choice switch
        {
            "Infect" => PokerusStatus.Infectious,
            "Cure" => PokerusStatus.Cured,
            _ => PokerusStatus.Susceptible,
        };
        if (status == current.Status) return false;
        session.SetPokerus(box, slot, status);
        return true;
    }

    /// <summary>A ribbon edit the engine may refuse: the refusal becomes a message, never a crash.</summary>
    internal static bool TryEdit(Func<int> edit, out int result, out string refusal)
    {
        try
        {
            result = edit();
            refusal = "";
            return true;
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or NotSupportedException)
        {
            result = 0;
            refusal = $"This change can't be made. {ErrorText.Plain(error)}";
            return false;
        }
    }

    internal static async Task<bool> EditAffixedRibbonAsync(Grid host, ISaveEngineSession session, int box, int slot)
    {
        var info = session.GetAffixedRibbon(box, slot);
        var items = new List<PickItem> { new(-1, "□ No title") };
        items.AddRange(info.Choices.Select(r => new PickItem(r.Id, $"{(r.Id == info.SelectedIndex ? "✓" : "□")} {r.Name}",
            RibbonIconPath($"Ribbon{(PKHeX.Core.RibbonIndex)r.Id}"))));
        var picked = await PickerMenu.ShowAsync(host, "Select title", items);
        if (picked is null || picked.Id == info.SelectedIndex) return false;

        session.SetAffixedRibbon(box, slot, picked.Id);
        return true;
    }

    /// <summary>
    /// A ribbon's bundled art as a file path, the form the pickers and Image load (a package
    /// asset path is not a file on Android), under <see cref="RibbonEntry.ArtName"/>. Copied to
    /// the cache once per sprite; null when the bundle has no art for it.
    /// </summary>
    internal static string? RibbonIconPath(string id, int maxValue = 1, int value = 0)
    {
        var name = RibbonEntry.ArtName(id, maxValue, value);
        var cache = System.IO.Path.Combine(FileSystem.CacheDirectory, $"ribbon-{name}.png");
        if (File.Exists(cache)) return cache;
        try
        {
            using var asset = FileSystem.OpenAppPackageFileAsync($"ribbons/{name}.png").GetAwaiter().GetResult();
            using var output = File.Create(cache);
            asset.CopyTo(output);
            return cache;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Medals after PKHeX's SuperTrainingEditor, kept legal: none on an egg or a Pokémon
    /// that never visited a Gen 6 game, never the distribution ones.</summary>
    internal static async Task<bool> EditSuperTrainingAsync(Grid host, ISaveEngineSession session, int box, int slot)
    {
        if (SuperTrainingService.GetMedals(session, box, slot) is not { } medals) return false;
        var detail = $"Regular {medals.Regular}/{MonSuperTraining.RegularCount} · secret {medals.Secret}/{MonSuperTraining.SecretCount}" +
            (medals.HasSecretFlags
                ? $"{Environment.NewLine}Secret Super Training {(medals.SecretUnlocked ? "unlocked" : "locked")}{(medals.SupremelyTrained ? " · supremely trained" : "")}"
                : "");
        if (!medals.CanTrain)
        {
            await EditorMenu.ShowAsync(host, "Super Training",
                detail + Environment.NewLine + "Only a Pokémon that visited X, Y, Omega Ruby or Alpha Sapphire can earn medals.", "OK");
            return false;
        }

        const string regular = "Earn the regular medals";
        const string all = "Earn every medal";
        const string clear = "Clear every medal";
        var choice = await EditorMenu.ShowAsync(host, "Super Training", detail,
            new PadOption(regular, Detail: medals.HasSecretFlags ? "The 18 regular medals; Secret Super Training opens." : "The 18 regular medals."),
            new PadOption(all, Detail: "All 30 medals, secret ones too."),
            new PadOption(clear, Glyph: "○", Accent: UiTokens.Ink1));
        switch (choice)
        {
            case regular: SuperTrainingService.CompleteRegular(session, box, slot); return true;
            case all: SuperTrainingService.CompleteAll(session, box, slot); return true;
            case clear: SuperTrainingService.ClearAll(session, box, slot); return true;
            default: return false;
        }
    }
}
