namespace PKForge.Domain;

/// <summary>Every tool Storage tools leads to.</summary>
public enum StorageTool
{
    MultiSelect, BoxManager, SortBoxes,
    ImportFiles, ImportShowdown, RandomTeam, EggFactory, LivingDex, DayCare,
    BatchEditor, Presets, Rename, TrainerProfiles,
    TeamCheck, SpeedTiers, BattleSets, BattlePrep,
    HowToGet, FindItem, IvRanking, CollectionDex,
    LegalityCheck, AuditReport, NuzlockeReport, ExportShowdown,
}

public sealed record StorageToolRow(StorageTool Entry, string Title, string Detail, string Icon, string Short);

public sealed record StorageToolGroup(string Title, IReadOnlyList<StorageToolRow> Rows);

/// <summary>What the open save and the current mode allow; a tool it rules out is not shown.</summary>
/// <param name="BoxTools">The stock engine's bulk box tools (romhack sessions refuse them).</param>
/// <param name="CreateMon">New Pokémon may be made (not in Hardcore mode).</param>
/// <param name="BatchEdit">Many Pokémon may be changed at once (not in Hardcore mode).</param>
/// <param name="LivingDex">A living dex made for this exact game ships with the app.</param>
/// <param name="Battle">The battle helper knows this game (not a ROM hack, not a Legends game).</param>
/// <param name="Legality">PKHeX can judge this save's Pokémon (not a ROM hack): the legality check and the audit.</param>
/// <param name="Encounters">PKForge knows where this game's Pokémon are found (not a ROM hack).</param>
public sealed record StorageToolsCapabilities(bool BoxTools = false, bool CreateMon = false, bool BatchEdit = false, bool LivingDex = true, bool Battle = false,
    bool Legality = true, bool Encounters = true);

/// <summary>
/// Storage tools, grouped by what the player wants to do with the boxes: organise them, add
/// Pokémon, change many at once, get ready to battle, find one, and check or share. Each tool appears once; a
/// group with nothing in it for this save is left out. The icon names a bundled item sprite
/// (ui/items/{Icon}.png), as the games draw their key items.
/// </summary>
public static class StorageToolsMenu
{
    public static IReadOnlyList<StorageToolGroup> Build(StorageToolsCapabilities can)
    {
        ArgumentNullException.ThrowIfNull(can);
        var groups = new List<StorageToolGroup>
        {
            Group("Organise",
                Row(true, StorageTool.MultiSelect, "Multi-select", "The minus button does it too.", "vs-seeker", "Select"),
                Row(true, StorageTool.BoxManager, "Box manager", "Reorder, copy, lock or empty boxes.", "storage-key", "Boxes"),
                Row(can.BoxTools, StorageTool.SortBoxes, "Sort boxes", "By dex number, level, type and more.", "tm-case", "Sort")),
            Group("Add",
                Row(can.CreateMon, StorageTool.ImportFiles, "Import .pk files", "They fill this box's empty slots.", "poke-ball", "Files"),
                Row(can.CreateMon, StorageTool.ImportShowdown, "Import Showdown team", "They fill this box's empty slots.", "great-ball", "Showdown"),
                Row(can.CreateMon && can.BoxTools, StorageTool.RandomTeam, "Random team", "In the party or in empty slots.", "quick-ball", "Random"),
                Row(can.CreateMon, StorageTool.EggFactory, "Egg factory", "One egg of each species, or many of one.", "mystery-egg", "Eggs"),
                Row(can.CreateMon && can.LivingDex, StorageTool.LivingDex, "Generate Living Dex", "Replace every box with one legal Pokémon of each species.", "master-ball", "Living Dex"),
                Row(true, StorageTool.DayCare, "Day Care", "See the Pokémon there and bring them to the PC.", "oval-charm", "Day Care")),
            Group("Edit many",
                Row(can.BatchEdit && can.BoxTools, StorageTool.BatchEditor, "Batch editor", "Change level, IVs, EVs and more on many Pokémon.", "rare-candy", "Batch"),
                Row(can.BatchEdit, StorageTool.Presets, "Presets", "One change, like Level 100 or perfect IVs, on a box or all boxes.", "hp-up", "Presets"),
                Row(can.BatchEdit && can.BoxTools, StorageTool.Rename, "Rename and original trainer", "Reset nicknames, or make you the original trainer.", "pass", "Rename / OT"),
                Row(true, StorageTool.TrainerProfiles, "Trainer profiles", "Original trainers to give to Pokémon.", "ss-ticket", "Profiles")),
            // Battle prep moved here from Edit many: same tool, next to the other battle helpers.
            Group("Battle",
                Row(can.Battle, StorageTool.TeamCheck, "Team check", "Weak spots, coverage, speed and common threats.", "vs-recorder", "Team check"),
                Row(can.Battle, StorageTool.SpeedTiers, "Speed tiers", "Who the selected Pokémon outspeeds, and the EVs to outspeed one more.", "power-anklet", "Speed"),
                Row(can.Battle, StorageTool.BattleSets, "Common sets", "The sets most played with the selected Pokémon.", "choice-scarf", "Sets"),
                Row(can.BatchEdit && can.BoxTools, StorageTool.BattlePrep, "Battle prep", "Heal, max PP or set levels for the party or every box.", "full-restore", "Battle prep")),
            Group("Find",
                Row(can.Encounters, StorageTool.HowToGet, "How to get a Pokémon", "Where each species is found in this game.", "town-map", "How to get"),
                Row(true, StorageTool.FindItem, "Find held item", "See which Pokémon hold an item.", "dowsing-machine", "Held items"),
                Row(true, StorageTool.IvRanking, "IV ranking", "Every Pokémon, sorted by its IVs.", "silph-scope", "IVs"),
                Row(true, StorageTool.CollectionDex, "Collection dex", "What the Bank and this save have, normal and shiny.", "shiny-charm", "Collection")),
            Group("Check & share",
                Row(can.Legality, StorageTool.LegalityCheck, "Legality check", "Find the illegal Pokémon and repair them.", "full-heal", "Legality"),
                Row(can.Legality, StorageTool.AuditReport, "Audit report", "Find cloned Pokémon and impossible values.", "scope-lens", "Audit"),
                Row(true, StorageTool.NuzlockeReport, "Nuzlocke report", "The first catch on each route.", "spell-tag", "Nuzlocke"),
                Row(true, StorageTool.ExportShowdown, "Export box to Showdown", "Text to copy or share.", "air-mail", "Export")),
        };
        return [.. groups.Where(group => group.Rows.Count > 0)];
    }

    private static StorageToolGroup Group(string title, params StorageToolRow?[] rows) =>
        new(title, [.. rows.OfType<StorageToolRow>()]);

    private static StorageToolRow? Row(bool shown, StorageTool entry, string title, string detail, string icon, string shortName) =>
        shown ? new StorageToolRow(entry, title, detail, icon, shortName) : null;
}
