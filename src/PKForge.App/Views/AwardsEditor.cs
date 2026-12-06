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
    public static async Task<bool> ShowAsync(Grid host, ISaveEngineSession session, int box, int slot)
    {
        var dirty = false;
        while (true)
        {
            var pokerus = session.GetPokerus(box, slot);
            var ribbons = session.GetRibbons(box, slot);
            var affixed = session.GetAffixedRibbon(box, slot);
            var training = SuperTrainingService.GetMedals(session, box, slot);
            // Gen 3's memory totals are counted from the contest and battle ribbons, not on their own.
            var editable = ribbons.Where(r => !r.IsReadOnly).ToList();
            var selected = editable.Count(r => r.Value != 0);
            var options = new List<PadOption>();
            if (pokerus.Supported || pokerus.Status != PokerusStatus.Susceptible)
                options.Add(new PadOption($"Pokérus · {PokerusLabel(pokerus)}", IconPath: PokerusIcon(pokerus.Status),
                    Detail: "Doubles the EVs it earns in battle."));
            if (ribbons.Count != 0)
                options.Add(new PadOption($"Ribbons · {selected}/{editable.Count}", IconPath: "ribbons"));
            if (affixed.Supported)
                options.Add(new PadOption($"Title · {affixed.SelectedName}", IconPath: "ribbons", Detail: "Shown after its name in battle."));

            if (training is not null)
                options.Add(new PadOption($"Super Training · {training.Medals}/{MonSuperTraining.RegularCount + MonSuperTraining.SecretCount}",
                    IconPath: "ribbons"));

            if (options.Count == 0)
            {
                await EditorMenu.ShowAsync(host, "Awards", "This Pokémon format has no Pokérus or ribbon data.", "OK");
                return dirty;
            }

            var choice = await EditorMenu.ShowAsync(host, "Awards", null, options.ToArray());
            if (choice is null) return dirty;
            if (choice.StartsWith("Pokérus", StringComparison.Ordinal))
            {
                if (await EditPokerusAsync(host, session, box, slot)) dirty = true;
            }
            else if (choice.StartsWith("Ribbons", StringComparison.Ordinal))
            {
                if (await EditRibbonsAsync(host, session, box, slot)) dirty = true;
            }
            else if (choice.StartsWith("Title", StringComparison.Ordinal))
            {
                if (await EditAffixedRibbonAsync(host, session, box, slot)) dirty = true;
            }
            else if (choice.StartsWith("Super Training", StringComparison.Ordinal))
            {
                if (await EditSuperTrainingAsync(host, session, box, slot)) dirty = true;
            }
        }
    }

    private static async Task<bool> EditPokerusAsync(Grid host, ISaveEngineSession session, int box, int slot)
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

    private const int RemoveAllId = -1;

    private static async Task<bool> EditRibbonsAsync(Grid host, ISaveEngineSession session, int box, int slot)
    {
        var dirty = false;
        while (true)
        {
            var ribbons = session.GetRibbons(box, slot);
            var items = new List<PickItem>();
            if (ribbons.Any(r => !r.IsReadOnly && r.Value != 0))
                items.Add(new PickItem(RemoveAllId, "Remove all ribbons", null,
                    session.SupportsLegalityAnalysis ? "An event Pokémon keeps its own ribbon." : null));
            // A read-only entry is a total the game works out from other ribbons (Gen 3's
            // memory counts): shown for information, never offered as editable.
            items.AddRange(ribbons.Select((r, i) => new PickItem(i,
                r.IsReadOnly
                    ? $"{r.Name} · {r.Value}/{r.MaxValue}"
                    : r.MaxValue == 1
                        ? $"{(r.Value != 0 ? "✓" : "□")} {r.Name}{(r.IsMark ? " · mark" : "")}"
                        : $"{r.Name} · {r.Value}/{r.MaxValue}",
                RibbonIconPath(r.Id, r.MaxValue, r.Value),
                r.IsReadOnly ? "Total of other ribbons, for information." : null)
            {
                Tag = r.IsReadOnly ? "INFO" : null,
                Muted = r.IsReadOnly,
            }));
            var picked = await PickerMenu.ShowAsync(host, "Ribbons & marks", items);
            if (picked is null) return dirty;

            if (picked.Id == RemoveAllId)
            {
                if (!await PadMenu.ConfirmAsync(host, "Remove all ribbons?",
                        session.SupportsLegalityAnalysis ? "An event Pokémon keeps its own ribbon." : null, "Remove all"))
                    continue;
                if (TryEdit(() => session.RemoveAllRibbons(box, slot), out var removed, out var refusal))
                {
                    if (removed > 0) dirty = true;
                    var kept = session.GetRibbons(box, slot).Count(r => !r.IsReadOnly && r.Value != 0);
                    await EditorMenu.ShowAsync(host, "Ribbons",
                        (removed == 0 ? "Nothing could be removed." : $"{removed} ribbon{(removed == 1 ? "" : "s")} removed.")
                        + (kept > 0 ? $" {kept} stay{(kept == 1 ? "s" : "")}: its legality needs {(kept == 1 ? "it" : "them")}." : ""), "OK");
                }
                else
                {
                    await EditorMenu.ShowAsync(host, "Ribbons", refusal, "OK");
                }
                continue;
            }

            var ribbon = ribbons[picked.Id];
            if (ribbon.IsReadOnly)
            {
                await EditorMenu.ShowAsync(host, ribbon.Name,
                    "The game counts this from the other ribbons. Change those instead.", "OK");
                continue;
            }

            int value;
            if (ribbon.MaxValue == 1)
            {
                value = ribbon.Value == 0 ? 1 : 0;
            }
            else
            {
                var count = await StatsPopup.ShowSingleAsync(host, ribbon.Name, ribbon.Value, ribbon.MaxValue);
                if (count is not { } chosen || chosen == ribbon.Value) continue;
                value = chosen;
            }
            if (TryEdit(() => { session.SetRibbon(box, slot, ribbon.Id, value); return 1; }, out _, out var error))
                dirty = true;
            else
                await EditorMenu.ShowAsync(host, ribbon.Name, error, "OK");
        }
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

    private static async Task<bool> EditAffixedRibbonAsync(Grid host, ISaveEngineSession session, int box, int slot)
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
    /// asset path is not a file on Android). Named as PKHeX names its sprites: Gen 3's contest
    /// counts by rank (G3Cool, G3CoolSuper…), a full memory count by its "2" art. Copied to
    /// the cache once per sprite; null when the bundle has no art for it.
    /// </summary>
    internal static string? RibbonIconPath(string id, int maxValue = 1, int value = 0)
    {
        var name = id.Replace("CountG3", "G3", StringComparison.Ordinal).ToLowerInvariant();
        if (maxValue == 4)
            name += value switch { 2 => "super", 3 => "hyper", 4 => "master", _ => "" };
        else if (maxValue > 1 && value >= maxValue)
            name += "2";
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
    private static async Task<bool> EditSuperTrainingAsync(Grid host, ISaveEngineSession session, int box, int slot)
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

    private static string PokerusLabel(PokerusInfo info) => info.Status switch
    {
        PokerusStatus.Infectious => $"infectious · {info.Days} day{(info.Days == 1 ? "" : "s")}",
        PokerusStatus.Cured => "cured",
        _ => "susceptible",
    };

    private static string PokerusIcon(PokerusStatus status) =>
        status == PokerusStatus.Cured ? "pokerus-cured" : "pokerus-infected";
}
