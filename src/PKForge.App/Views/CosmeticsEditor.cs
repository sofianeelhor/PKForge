using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>
/// PKHeX-style cosmetic data that belongs to an individual Pokémon rather than its
/// battle build. The engine gates every group by the entity format, so a control is
/// never shown merely because the currently-open save is from a newer generation.
/// </summary>
public static class CosmeticsEditor
{
    internal static async Task<int?> PickMarkingValueAsync(Grid host, CosmeticMarking marking)
    {
        if (marking.MaxValue == 1)
        {
            var choice = await EditorMenu.ShowAsync(host, marking.Name, null,
                new PadOption("Off"), new PadOption("On"));
            return choice switch { "Off" => 0, "On" => 1, _ => null };
        }
        var color = await EditorMenu.ShowAsync(host, marking.Name, null,
            new PadOption("Off"), new PadOption("Blue"), new PadOption("Pink"));
        return color switch { "Off" => 0, "Blue" => 1, "Pink" => 2, _ => null };
    }

    internal static async Task<bool> EditSizeAsync(Grid host, ISaveEngineSession session, int box, int slot)
    {
        var c = session.GetCosmetics(box, slot);
        var options = new List<PadOption>();
        if (c.SupportsSize)
        {
            options.Add(new PadOption($"Height · {c.HeightScalar}/255", Detail: "0 is the shortest, 255 the tallest."));
            options.Add(new PadOption($"Weight · {c.WeightScalar}/255", Detail: "0 is the lightest, 255 the heaviest."));
        }
        if (c.SupportsScale) options.Add(new PadOption($"Scale · {c.Scale}/255", Detail: "0 is the smallest, 255 the largest."));
        var choice = await EditorMenu.ShowAsync(host, "Size", null, options.ToArray());
        if (choice is null) return false;

        var current = choice.StartsWith("Height", StringComparison.Ordinal) ? c.HeightScalar
            : choice.StartsWith("Weight", StringComparison.Ordinal) ? c.WeightScalar : c.Scale;
        var value = await StatsPopup.ShowSingleAsync(host, choice.Split('·')[0].Trim(), current, 255);
        if (value is not { } next || next == current) return false;
        var edit = choice.StartsWith("Height", StringComparison.Ordinal) ? new CosmeticEdit(HeightScalar: next)
            : choice.StartsWith("Weight", StringComparison.Ordinal) ? new CosmeticEdit(WeightScalar: next)
            : new CosmeticEdit(Scale: next);
        session.ApplyCosmeticEdit(box, slot, edit);
        return true;
    }

    internal static async Task<bool> EditCareAsync(Grid host, ISaveEngineSession session, int box, int slot)
    {
        var c = session.GetCosmetics(box, slot);
        var options = new List<PadOption>();
        if (c.SupportsAffection)
        {
            options.Add(new PadOption($"OT affection · {c.OriginalTrainerAffection}/255"));
            options.Add(new PadOption($"Handler affection · {c.HandlingTrainerAffection}/255", Detail: "The trainer it was traded to."));
        }
        if (c.SupportsFullnessEnjoyment)
        {
            options.Add(new PadOption($"Fullness · {c.Fullness}/255"));
            options.Add(new PadOption($"Enjoyment · {c.Enjoyment}/255"));
        }
        var choice = await EditorMenu.ShowAsync(host, "Care", null, options.ToArray());
        if (choice is null) return false;
        var current = choice.StartsWith("OT", StringComparison.Ordinal) ? c.OriginalTrainerAffection
            : choice.StartsWith("Handler", StringComparison.Ordinal) ? c.HandlingTrainerAffection
            : choice.StartsWith("Fullness", StringComparison.Ordinal) ? c.Fullness : c.Enjoyment;
        var value = await StatsPopup.ShowSingleAsync(host, choice.Split('·')[0].Trim(), current, 255);
        if (value is not { } next || next == current) return false;
        var edit = choice.StartsWith("OT", StringComparison.Ordinal) ? new CosmeticEdit(OriginalTrainerAffection: next)
            : choice.StartsWith("Handler", StringComparison.Ordinal) ? new CosmeticEdit(HandlingTrainerAffection: next)
            : choice.StartsWith("Fullness", StringComparison.Ordinal) ? new CosmeticEdit(Fullness: next)
            : new CosmeticEdit(Enjoyment: next);
        session.ApplyCosmeticEdit(box, slot, edit);
        return true;
    }
}
