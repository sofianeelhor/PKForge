namespace PKForge.Domain;

/// <summary>What happens to those not kept when they are released: who goes, from where, and who stays and why.</summary>
/// <param name="Staying">Its place among those compared, and why it stays: "it's locked".</param>
public sealed record OthersPlan(IReadOnlyList<(int Box, int Slot)> FromSave, IReadOnlyList<Guid> FromBank, IReadOnlyList<(int Index, string Why)> Staying)
{
    public int Going => FromSave.Count + FromBank.Count;
}

/// <summary>Works out who can be released when a line-up is done, without releasing anybody.</summary>
public static class CompareOthers
{
    /// <param name="kept">The ones to keep, by their place in <paramref name="all"/>: they are in no list of the answer.</param>
    /// <param name="openDocument">The save that is open; null when none is. Nobody is released from another one.</param>
    /// <param name="whyStays">Why the Pokémon of a box and slot of the open save can't go, in a few words; null when it can.</param>
    /// <param name="lockedBankBoxes">The Bank's boxes nobody leaves.</param>
    /// <param name="party">How many the party of the open save has: it always keeps one.</param>
    public static OthersPlan For(IReadOnlyList<ComparePlace> all, IReadOnlyCollection<int> kept, string? openDocument,
        Func<int, int, string?> whyStays, IReadOnlySet<int> lockedBankBoxes, int party)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(kept);
        ArgumentNullException.ThrowIfNull(whyStays);
        ArgumentNullException.ThrowIfNull(lockedBankBoxes);
        var save = new List<(int, int)>();
        var bank = new List<Guid>();
        var staying = new List<(int, string)>();
        for (var i = 0; i < all.Count; i++)
        {
            if (kept.Contains(i)) continue;
            var place = all[i];
            if (place.Home == CompareHome.Bank)
            {
                if (place.EntryId is not { } id) staying.Add((i, "it's gone"));
                else if (lockedBankBoxes.Contains(place.Box)) staying.Add((i, "its box is locked"));
                else bank.Add(id);
            }
            else if (place.DocumentId is null || place.DocumentId != openDocument) staying.Add((i, "its save isn't open"));
            else if (whyStays(place.Box, place.Slot) is { } why) staying.Add((i, why));
            else if (place.Box < 0 && --party < 1) staying.Add((i, "your party needs it"));
            else save.Add((place.Box, place.Slot));
        }
        return new(save, bank, staying);
    }

    /// <summary>Who won't go, before anybody does: "Garchomp stays, it's locked", "2 stay, they're locked"; empty when all go.</summary>
    /// <param name="nameOf">The name of one, by its place among those compared.</param>
    public static string Stays(OthersPlan plan, Func<int, string> nameOf)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(nameOf);
        if (plan.Staying is [var (one, only)]) return $"{nameOf(one)} stays, {only}";
        var why = plan.Staying.Select(s => s.Why).Distinct().ToList();
        return why.Count switch { 0 => "", 1 => $"{plan.Staying.Count} stay, {Many(why[0])}", _ => $"{plan.Staying.Count} stay" };
    }

    /// <summary>What to say when it is done: "Released 3 Pokémon. 1 stayed, it's locked."</summary>
    public static string Told(int released, OthersPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var gone = released == 0 ? "Nothing was released." : $"Released {released} Pokémon.";
        if (plan.Staying.Count == 0) return gone;
        var why = plan.Staying.Select(s => s.Why).Distinct().ToList();
        return $"{gone} {plan.Staying.Count} stayed{(why.Count == 1 ? $", {(plan.Staying.Count == 1 ? why[0] : Many(why[0]))}" : "")}.";
    }

    // "it's locked", "its box is locked", "it has changed", "your party needs it", said of several.
    private static string Many(string why) => why.StartsWith("it's", StringComparison.Ordinal) ? "they're" + why[4..]
        : why.StartsWith("its", StringComparison.Ordinal) ? "their" + why[3..]
        : why.StartsWith("it has", StringComparison.Ordinal) ? "they have" + why[6..]
        : why.EndsWith("needs it", StringComparison.Ordinal) ? why[..^2] + "them" : why;
}
