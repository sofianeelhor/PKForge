using PKForge.App.Services;
using PKForge.Domain;
using PKForge.Engine.Roms;

namespace PKForge.App.Views;

/// <summary>
/// Linking a Gen 3 save to its game's ROM, so the Bank shows its Pokémon by the names that game
/// gives them (see <see cref="RomNames"/>). A picked ROM is checked against the save's own
/// Pokémon before it is linked (<see cref="Gen3RomMatch"/>): the right ROM has a name for every
/// species the save holds, another game's leaves the hack's own unnamed. A ROM that does not fit
/// is only linked when the player insists, and the link can be changed or forgotten from the
/// save's menu at any time.
/// </summary>
public static class RomLinkFlow
{
    public const string MenuOption = "Game ROM…";

    private static RomNames? Service => IPlatformApplication.Current?.Services.GetService<RomNames>();

    /// <summary>True for a save whose Pokémon a GBA ROM can name (Gen 3, not GameCube).</summary>
    public static bool Applies(DetectedSave save) => save.Generation == 3 && save.Emulator != EmulatorKind.Dolphin;

    /// <summary>The save menu's line for <see cref="MenuOption"/>.</summary>
    public static string MenuDetail(DetectedSave save) => Service?.LinkOf(save.DocumentId) switch
    {
        { RomDocumentId: not null } link => $"Linked: {link.RomName ?? "a ROM file"}. Change or forget it.",
        _ => "Link this game's ROM so the Bank shows its Pokémon by their in-game names.",
    };

    /// <summary>The save menu's "Game ROM…": shows the linked ROM, picks another, or forgets it.</summary>
    public static async Task ManageAsync(Grid host, DetectedSave save)
    {
        if (Service is not { } rom) return;
        var link = rom.LinkOf(save.DocumentId);
        var linked = link?.RomDocumentId is not null;
        var message = linked
            ? $"Linked: {link!.RomName ?? "a ROM file"}. Pokémon this save sends to the Bank are named the way that ROM names them."
            : "No ROM is linked. Pick this game's ROM file so the Bank shows its Pokémon by their in-game names, " +
              "a ROM hack's own included. The ROM is only read, never changed.";
        var options = new List<PadOption> { new(linked ? "Pick another ROM" : "Pick the ROM", IconPath: "file") };
        if (linked)
            options.Add(new PadOption("Forget this ROM", IconPath: "close",
                Detail: "Bank entries already named keep their names. You can pick a ROM again here."));
        switch (await PadMenu.ShowAsync(host, "Game ROM", message, [.. options]))
        {
            case "Pick the ROM" or "Pick another ROM":
                await PickAsync(host, save.DocumentId, () => RecordsFromFileAsync(save));
                break;
            case "Forget this ROM":
                rom.Decline(save.DocumentId);
                break;
        }
    }

    /// <summary>
    /// Picks a ROM, checks it against the save's Pokémon (<paramref name="records"/>), and links it
    /// when it fits or the player chooses to use it anyway. True when a ROM was linked.
    /// </summary>
    public static async Task<bool> PickAsync(Grid host, string saveDocumentId,
        Func<Task<IReadOnlyList<(int Species, string Nickname)>>> records)
    {
        if (Service is not { } rom || IPlatformApplication.Current?.Services.GetService<IDocumentPicker>() is not { } picker)
            return false;
        while (true)
        {
            if (await picker.PickSaveAsync() is not { } picked)
                return false;

            RomNames.RomInfo? info;
            var agreement = new RomAgreement(0, 0, 0, 0);
            var overlay = LoadingOverlay.Show(host, "Reading the ROM…", "Finding the game's species names.");
            try
            {
                info = await rom.ReadAsync(picked.DocumentId, refresh: true);
                if (info?.Names is { } names)
                    agreement = Gen3RomMatch.Compare(names, await records());
            }
            finally
            {
                overlay.Close();
            }

            if (info?.Names is null)
            {
                var why = info is null
                    ? $"{picked.DisplayName} could not be read."
                    : $"{picked.DisplayName} does not look like a Generation 3 Pokémon ROM: no species names were found in it.";
                if (await PadMenu.ShowAsync(host, "ROM not used", why, "Pick another file", "Cancel") == "Pick another file")
                    continue;
                return false;
            }

            var label = info.Title is { } title ? $"{picked.DisplayName} ({title})" : picked.DisplayName;
            // Coverage first: the right ROM names every species the save holds. Nicknames only
            // count when they are a species name in this ROM (players rename freely).
            string? warning = agreement switch
            {
                { Unknown: true } =>
                    $"This save holds no Pokémon to check {label} against, so PKForge cannot tell whether it is this game's ROM.",
                { CoverageShort: true } =>
                    $"{agreement.Checked - agreement.Covered} of the {agreement.Checked} Pokémon in this save have no name in {label}. " +
                    "It is most likely another game's ROM.",
                { NicknamesDisagree: true } =>
                    $"{agreement.SpeciesNicknames - agreement.SpeciesNicknamesAgree} of the {agreement.SpeciesNicknames} Pokémon here " +
                    $"named after a species are another species in {label}. It may be a related game's ROM that numbers its species differently.",
                _ => null,
            };
            if (warning is not null)
            {
                var choice = await PadMenu.ShowAsync(host, "Is this the right ROM?", warning, "Pick another ROM", "Use it anyway", "Cancel");
                if (choice == "Pick another ROM") continue;
                if (choice != "Use it anyway") return false;
            }

            rom.Link(saveDocumentId, picked.DocumentId, picked.DisplayName);
            await PadMenu.ShowAsync(host, "ROM linked", agreement.Checked > 0
                ? $"{label}: {agreement.Covered} of the {agreement.Checked} Pokémon in this save have a name in it."
                : $"{label} is now this save's ROM.", "OK");
            return true;
        }
    }

    /// <summary>The save's Pokémon for the check: the open session when it is this save (unsaved
    /// changes included), else the file read afresh. Empty when the save cannot be read.</summary>
    private static async Task<IReadOnlyList<(int Species, string Nickname)>> RecordsFromFileAsync(DetectedSave save)
    {
        var services = IPlatformApplication.Current?.Services;
        if (services?.GetService<ISaveSessionService>() is { } sessions
            && sessions.Current?.Document.DocumentId == save.DocumentId && sessions.CurrentSession is { } live)
            return Gen3RomMatch.Records(live);
        if (services?.GetService<ISaveFileAccess>() is not { } files || services.GetService<ISaveEngine>() is not { } engine)
            return [];
        try
        {
            var bytes = await files.ReadAsync(save.DocumentId);
            return await Task.Run(() =>
            {
                using var session = engine.OpenSession(bytes, save.EngineHint, save.Format);
                return Gen3RomMatch.Records(session);
            });
        }
        catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException
                                          or NotSupportedException or UnauthorizedAccessException or ArgumentException)
        {
            return []; // unreadable now: the check then says it cannot tell
        }
    }
}
