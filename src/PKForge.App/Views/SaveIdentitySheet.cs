using PKForge.App.Services;
using PKForge.App.Theme;
using PKForge.App.ViewModels;
using PKForge.Chrome;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>
/// The player's say over a save: its name, its cartridge color, which game it really is,
/// and whether it shows at all. The engine only reports what the bytes say; everything
/// here persists per document id and wins.
/// </summary>
public static class SaveIdentitySheet
{
    public const string OpenOption = "Open save";
    private const string RenameOption = "Rename";
    private const string ColorOption = "Cartridge color";
    private const string GameOption = "Set game…";
    private const string ArtOption = "Game art…";
    private const string HideOption = "Hide save";
    private const string ResetOption = "Reset to detected";
    private const string ReadOnlyOption = "Make read-only";

    /// <summary>
    /// Shows the save menu. Returns true when the player picked "Open save" (the caller
    /// opens it); every other action edits the identity in place and returns false.
    /// </summary>
    public static async Task<bool> ShowAsync(Grid host, SavePickerViewModel picker, DetectedSave save, bool offerOpen = true)
    {
        var store = picker.Identities;
        var guess = (picker.DetectedFor(save.DocumentId) ?? save).Guess;
        var resolved = save.Identity;

        var options = new List<PadOption>();
        if (offerOpen) options.Add(new PadOption(OpenOption, IconPath: "play"));
        options.Add(new PadOption(RenameOption, IconPath: "rename"));
        options.Add(new PadOption(ColorOption, Glyph: "●", Accent: SaveColors.For(resolved?.ColorKey, save.Generation)));
        if (guess is not null) options.Add(new PadOption(GameOption, IconPath: "game", Detail: "Which game it is, or which one the ROM hack is built on."));
        options.Add(new PadOption(ArtOption, Glyph: "▣", Detail: ArtStore?.HasAny(save.CustomArtKey ?? "") == true
            ? "Your images are set."
            : "Cartridge, logo and banner."));
        // Only saves the box already warned about as a suspected ROM hack carry the choice.
        var flaggedHack = RomHackNotice.IsFlagged(save.DocumentId);
        var acceptedHack = store.Get(save.DocumentId)?.AcceptedHackRisk == true;
        if (flaggedHack && acceptedHack)
            options.Add(new PadOption(ReadOnlyOption, IconPath: "box", Detail: $"{RomHackNotice.Marker} · editing allowed at your own risk"));
        else if (flaggedHack)
            options.Add(new PadOption(RomHackNotice.EditOption, Glyph: "!", Accent: UiTokens.Bad, Detail: $"{RomHackNotice.Marker} · read-only now"));
        options.Add(new PadOption(HideOption, IconPath: "hide", Detail: "Settings can show it again."));
        if (resolved is { IsCustomized: true }) options.Add(new PadOption(ResetOption, IconPath: "restore"));

        var choice = await PadMenu.ShowAsync(host, save.GameLabel, Describe(save), [.. options]);
        var current = store.Get(save.DocumentId) ?? new SaveIdentity(save.DocumentId);
        switch (choice)
        {
            case OpenOption:
                return true;
            case RenameOption:
                await RenameAsync(host, store, current, current.DisplayName ?? guess?.SuggestedName ?? save.GameLabel);
                return false;
            case ColorOption:
                await PickColorAsync(host, store, current, save.Generation);
                return false;
            case GameOption when guess is not null:
                await PickGameAsync(host, store, current, guess);
                return false;
            case ArtOption:
                await GameArtAsync(host, store, current, save);
                return false;
            case RomHackNotice.EditOption when flaggedHack:
                if (await PadMenu.ConfirmAsync(host, RomHackNotice.Title, RomHackNotice.Warning, RomHackNotice.EditOption))
                    Writer?.ConfirmLayoutRisk(save.DocumentId);
                return false;
            case ReadOnlyOption:
                Writer?.RevokeLayoutRisk(save.DocumentId);
                return false;
            case HideOption:
                store.Set(current with { Hidden = true });
                return false;
            case ResetOption:
                if (await PadMenu.ConfirmAsync(host, "Reset to detected",
                        "Forgets its name, color, game, art and ROM hack choice. The save file stays as it is.", "Reset"))
                {
                    if (current.ArtKey is { } key && ArtStore is { } art)
                        foreach (var kind in CustomGameArt.Kinds) art.Remove(key, kind);
                    store.Reset(save.DocumentId);
                    // "Show it again" holds for a backup copy too: it stays on the shelf.
                    if (save.IsCopy) store.Set(new SaveIdentity(save.DocumentId, KeepShown: true));
                }
                return false;
            default:
                return false;
        }
    }

    private static ICustomGameArtStore? ArtStore => IPlatformApplication.Current?.Services.GetService<ICustomGameArtStore>();

    /// <summary>
    /// The game's own images: cartridge art (the shelf tile), title logo and hero banner (the
    /// second screen). Each is picked from the device, shown in place before it is used, kept in
    /// PKForge's data (it travels with the PKForge folder and the data archive) and can go back
    /// to the default at any time.
    /// </summary>
    private static async Task GameArtAsync(Grid host, ISaveIdentityStore store, SaveIdentity current, DetectedSave save)
    {
        if (ArtStore is not { } art) return;
        var name = save.Identity?.DisplayName ?? save.GameLabel;
        var start = 0;
        while (true)
        {
            current = store.Get(current.DocumentId) ?? current;
            var key = current.ArtKey;
            var options = CustomGameArt.Kinds.Select(kind => new PadOption(GameArtPaint.KindTitle(kind), Glyph: "▣",
                Detail: (art.PathOf(key, kind) is not null ? "Your image" : "Default") + " · " + Where(kind))).ToArray();
            var choice = await PadMenu.ShowAtAsync(host, "Game art", $"{name}", start, options);
            if (choice is null) return;
            var kindChosen = CustomGameArt.Kinds.First(k => GameArtPaint.KindTitle(k) == choice);
            start = CustomGameArt.Kinds.ToList().IndexOf(kindChosen);

            const string pick = "Choose an image…";
            const string reset = "Reset to default";
            var actions = new List<PadOption> { new(pick, Glyph: "+", Detail: "PNG, JPEG, WebP, GIF or BMP.") };
            if (art.PathOf(key, kindChosen) is not null) actions.Add(new(reset, IconPath: "restore"));
            var action = await PadMenu.ShowAsync(host, GameArtPaint.KindTitle(kindChosen), Where(kindChosen), [.. actions]);
            if (action == pick) await PickArtAsync(host, store, current, save, art, kindChosen, name);
            else if (action == reset && key is not null)
            {
                art.Remove(key, kindChosen);
                // A game with no image left gives its key back; the shelf refreshes either way.
                store.Set(art.HasAny(key) ? current : current with { ArtKey = null });
            }
        }
    }

    private static string Where(GameArtKind kind) => kind switch
    {
        GameArtKind.Logo => "the title on the second screen",
        GameArtKind.Hero => "the wide banner on the second screen",
        _ => "the cartridge on the Home shelf",
    };

    private static async Task PickArtAsync(Grid host, ISaveIdentityStore store, SaveIdentity current, DetectedSave save,
        ICustomGameArtStore art, GameArtKind kind, string name)
    {
        var services = IPlatformApplication.Current?.Services;
        if (services?.GetService<IDocumentPicker>() is not { } picker || services.GetService<ISaveFileAccess>() is not { } access) return;
        PickedDocument? document;
        try { document = await picker.PickSaveAsync(); }
        catch (Exception error) when (error is InvalidOperationException or OperationCanceledException) { return; }
        if (document is null) return;

        byte[]? png = null;
        try
        {
            var bytes = await access.ReadAsync(document.DocumentId);
            png = bytes.Length is > 0 and <= GameArtPaint.MaxInputBytes ? await Task.Run(() => GameArtPaint.Normalize(bytes.ToArray(), kind)) : null;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Warn("gameart", $"Could not read {document.DisplayName}: {error.Message}");
        }
        if (png is null)
        {
            await PadMenu.ShowAsync(host, "Not a usable image", $"{document.DisplayName} is not an image PKForge can read, or is larger than 24 MB.", "OK");
            return;
        }

        if (!await GameArtPreview.ShowAsync(host, png, kind, name, document.DisplayName, SaveColors.For(save.Identity?.ColorKey, save.Generation)))
            return;
        var key = current.ArtKey ?? CustomGameArt.NewKey(name, art.HasAny);
        try
        {
            art.Put(key, kind, png);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            AppLog.Warn("gameart", $"Could not keep the image: {error.Message}");
            await PadMenu.ShowAsync(host, "Not saved", "The image could not be saved.", "OK");
            return;
        }
        store.Set(current with { ArtKey = key }); // also refreshes the shelf when only the image changed
    }

    private static ISafeSaveWriter? Writer => IPlatformApplication.Current?.Services.GetService<ISafeSaveWriter>();

    private static string Describe(DetectedSave save)
    {
        var lines = new List<string>();
        var game = save.Identity?.GameLabel ?? save.GameLabel;
        lines.Add(save.Identity?.GameChoiceId is not null ? $"{game} · set by you" : $"{game} · read from the save");
        lines.Add($"{save.FileName} · {SaveDescriptions.Detail(save)}");
        if (!string.IsNullOrEmpty(save.TrainerName))
            lines.Add(string.IsNullOrEmpty(save.PlayTime) ? save.TrainerName! : $"{save.TrainerName} · {save.PlayTime}");
        return string.Join("\n", lines);
    }

    private static async Task RenameAsync(Grid host, ISaveIdentityStore store, SaveIdentity current, string shown)
    {
        var text = await TextPopup.ShowLineAsync(host, "Name this save", "Leave empty to use the game's name", shown);
        if (text is null) return;
        store.Set(current with { DisplayName = text.Length == 0 ? null : text[..Math.Min(text.Length, 32)] });
    }

    private static async Task PickColorAsync(Grid host, ISaveIdentityStore store, SaveIdentity current, int generation)
    {
        const string eraOption = "Console color";
        var options = new List<PadOption> { new(eraOption, Glyph: "●", Accent: Kit.EraColor(generation)) };
        options.AddRange(SaveIdentityPalette.Swatches.Select(s =>
            new PadOption(s.Key == current.ColorKey ? $"{s.Name} ✓" : s.Name, Glyph: "●", Accent: SaveColors.For(s.Key, generation))));
        var choice = await PadMenu.ShowAsync(host, "Cartridge color", null, [.. options]);
        if (choice is null) return;
        var picked = SaveIdentityPalette.Swatches.FirstOrDefault(s => choice.StartsWith(s.Name, StringComparison.Ordinal));
        store.Set(current with { ColorKey = choice == eraOption ? null : picked.Key });
    }

    private static async Task PickGameAsync(Grid host, ISaveIdentityStore store, SaveIdentity current, SaveIdentityGuess guess)
    {
        var choices = SaveIdentityRules.ChoicesFor(guess.Family, guess.Label);
        var options = choices.Select(c => new PadOption(
            c.Id == current.GameChoiceId ? $"{c.Label} ✓" : c.Label,
            IconPath: c.IsHack ? "patch" : "game")).ToArray();
        var message = guess.Family switch
        {
            SaveLayoutFamily.Cfru or SaveLayoutFamily.UnboundCfru or SaveLayoutFamily.GsChroniclesCfru =>
                "Only games that write this kind of save are listed.",
            SaveLayoutFamily.RechargedYellow =>
                "PKForge recognized Recharged Yellow.",
            SaveLayoutFamily.Quetzal =>
                "PKForge recognized Quetzal.",
            SaveLayoutFamily.Expansion =>
                "PKForge recognized a pokeemerald-expansion hack.",
            SaveLayoutFamily.SoulGold =>
                "PKForge recognized Soul Gold.",
            SaveLayoutFamily.OriginHeartGold =>
                "PKForge recognized Origin HeartGold.",
            SaveLayoutFamily.EliteRedux =>
                "PKForge recognized Elite Redux.",
            SaveLayoutFamily.BoundlessBlack2 =>
                "PKForge recognized Boundless Black 2.",
            SaveLayoutFamily.Other => "Pick the game, or the one the ROM hack is built on.",
            _ => "Pick the game, or the one the ROM hack is built on.",
        };
        var choice = await PadMenu.ShowAsync(host, "This game is…", message, options);
        if (choice is null) return;
        var picked = choices.First(c => choice.StartsWith(c.Label, StringComparison.Ordinal));
        var updated = current with { GameChoiceId = picked.Id };
        store.Set(updated);
        // A hack deserves its own name on the shelf: ask for it right away (file name as the prefill).
        if (picked.IsHack && picked.ArtLabel is null)
            await RenameAsync(host, store, store.Get(current.DocumentId) ?? updated, updated.DisplayName ?? guess.SuggestedName ?? "");
    }
}

/// <summary>The curated cartridge palette: saturated enough to read on the grey housing, never neon.</summary>
public static class SaveColors
{
    private static readonly Dictionary<string, Color> Palette = new(StringComparer.Ordinal)
    {
        ["navy"] = Color.FromArgb("#34509A"),
        ["sky"] = Color.FromArgb("#4FB6DB"),
        ["teal"] = Color.FromArgb("#2FA39A"),
        ["leaf"] = Color.FromArgb("#5DAE4A"),
        ["gold"] = Color.FromArgb("#E2B53A"),
        ["amber"] = Color.FromArgb("#EE9A4A"),
        ["coral"] = Color.FromArgb("#E4675A"),
        ["berry"] = Color.FromArgb("#C0457A"),
        ["violet"] = Color.FromArgb("#8B6AD8"),
        ["slate"] = Color.FromArgb("#5E6B7A"),
    };

    /// <summary>The save's chosen color, or its console era color.</summary>
    public static Color For(string? key, int generation) =>
        key is not null && Palette.TryGetValue(key, out var color) ? color : Kit.EraColor(generation);
}
