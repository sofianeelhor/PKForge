using PKForge.Domain;
using PKHeX.Core;

namespace PKForge.App.Views;

/// <summary>
/// The potential block - Tera type, Hyper Training, and ability slot (capsule / patch
/// semantics). Every surface is gen-gated by what the mon's format can carry, so older
/// generations only see the options that apply. Edits apply to the session in memory;
/// the caller persists. Reusable by any editing session (bank or in-save).
/// </summary>
public static class PotentialEditor
{
    private static readonly string[] StatNames = ["HP", "Atk", "Def", "SpA", "SpD", "Spe"];

    internal static async Task<bool> EditTrainingAsync(Grid host, ISaveEngineSession session, int box, int slot, bool awakening)
    {
        var p = session.GetPotential(box, slot);
        var values = (awakening ? p.Awakening : p.Ganbaru).ToArray();
        var maximums = awakening ? Enumerable.Repeat((int)AwakeningUtil.AwakeningMax, 6).ToArray() : p.GanbaruMaximums.ToArray();
        var title = awakening ? "Awakening values" : "Grit effort levels";
        var options = StatNames.Select((name, i) => new PadOption($"{name} · {values[i]}/{maximums[i]}"))
            .Append(new PadOption("Max all", IconPath: "fill"))
            .Append(new PadOption("Clear all", IconPath: "clear"))
            .ToArray();
        var choice = await EditorMenu.ShowAsync(host, title, null, options);
        if (choice is null) return false;
        if (choice == "Max all") values = maximums;
        else if (choice == "Clear all") values = new int[6];
        else
        {
            var index = Array.FindIndex(StatNames, name => choice.StartsWith(name, StringComparison.Ordinal));
            if (index < 0) return false;
            var picked = await StatsPopup.ShowSingleAsync(host, StatNames[index], values[index], maximums[index]);
            if (picked is not { } value || value == values[index]) return false;
            values[index] = value;
        }
        if (values.SequenceEqual(awakening ? p.Awakening : p.Ganbaru)) return false;
        session.ApplyPotentialEdit(box, slot, awakening ? new PotentialEdit(Awakening: values) : new PotentialEdit(Ganbaru: values));
        return true;
    }

    internal static async Task<int?> PickChoiceAsync(Grid host, string title, IReadOnlyList<NamedChoice> choices, int current)
    {
        var items = choices.Select(c => new PickItem(c.Id, c.Name)).ToList();
        var picked = await PickerMenu.ShowAsync(host, title, items, current);
        return picked?.Id;
    }
}
