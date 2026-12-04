namespace PKForge.Domain;

/// <summary>What sending Pokémon to the Poképark did.</summary>
/// <param name="Joined">Who moved in, in the order they were sent.</param>
/// <param name="AlreadyThere">How many lived there already.</param>
/// <param name="Eggs">How many are still Eggs.</param>
/// <param name="NoRoom">How many found the park full.</param>
/// <param name="Unreadable">How many are no longer where they were, or cannot be read.</param>
public sealed record ParkInvitation<T>(IReadOnlyList<T> Joined, int AlreadyThere = 0, int Eggs = 0, int NoRoom = 0, int Unreadable = 0);

/// <summary>Sends Pokémon to the Poképark, one or many at once: as many as there is room for, each one once.</summary>
public static class ParkInvitations
{
    /// <summary>
    /// Goes through <paramref name="sent"/> in order. <paramref name="read"/> gives a Pokémon's
    /// resident, or null when it cannot be read; it is not called any more once the park is full,
    /// so marking every box stays quick.
    /// </summary>
    public static ParkInvitation<TResident> Invite<TSent, TResident>(IReadOnlyList<TResident> residents, IReadOnlyList<TSent> sent,
        Func<TSent, bool> isEgg, Func<TSent, TResident?> read, Func<TResident, string> identity, int most = ParkLife.MostResidents)
        where TResident : class
    {
        ArgumentNullException.ThrowIfNull(residents);
        ArgumentNullException.ThrowIfNull(sent);
        var present = residents.Select(identity).ToHashSet(StringComparer.Ordinal);
        var joined = new List<TResident>();
        int there = 0, eggs = 0, noRoom = 0, unreadable = 0;
        // One sent alone to a full park is still read: "already lives there" is the answer then.
        var full = sent.Count > 1;
        foreach (var one in sent)
        {
            if (isEgg(one)) eggs++;
            else if (full && residents.Count + joined.Count >= most) noRoom++;
            else if (read(one) is not { } resident) unreadable++;
            else if (present.Contains(identity(resident))) there++;
            else if (residents.Count + joined.Count >= most) noRoom++;
            else
            {
                present.Add(identity(resident));
                joined.Add(resident);
            }
        }
        return new ParkInvitation<TResident>(joined, there, eggs, noRoom, unreadable);
    }

    /// <summary>Who moved in: "Pixel now lives in the Poképark."; null when nobody did.</summary>
    public static string? Arrival<T>(ParkInvitation<T> invitation, Func<T, string> name) => invitation.Joined.Count switch
    {
        0 => null,
        1 => $"{name(invitation.Joined[0])} now lives in the Poképark.",
        var count => $"{count} Pokémon now live in the Poképark.",
    };

    /// <summary>Who did not, and why; null when everybody sent moved in.</summary>
    public static string? Left<T>(ParkInvitation<T> invitation)
    {
        var lines = new List<string>();
        if (invitation.AlreadyThere > 0)
            lines.Add(invitation.AlreadyThere == 1 ? "1 was already in the Poképark." : $"{invitation.AlreadyThere} were already in the Poképark.");
        if (invitation.Eggs > 0)
            lines.Add(invitation.Eggs == 1 ? "1 Egg can go once it hatches." : $"{invitation.Eggs} Eggs can go once they hatch.");
        if (invitation.NoRoom > 0)
            lines.Add(invitation.NoRoom == 1 ? "The park is full: 1 found no room." : $"The park is full: {invitation.NoRoom} found no room.");
        if (invitation.Unreadable > 0)
            lines.Add(invitation.Unreadable == 1 ? "1 could not be read." : $"{invitation.Unreadable} could not be read.");
        return lines.Count == 0 ? null : string.Join(' ', lines);
    }
}
