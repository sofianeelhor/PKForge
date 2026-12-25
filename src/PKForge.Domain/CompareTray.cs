using System.Security.Cryptography;

namespace PKForge.Domain;

/// <summary>What keeps a compared Pokémon.</summary>
public enum CompareHome { Save, Bank }

/// <summary>Where a compared Pokémon lives, and the bytes it had when it was read.</summary>
/// <param name="Box">Its box, from 0; -1 for the party.</param>
/// <param name="Fingerprint"><see cref="Print"/> of its bytes: another one there now, or this one changed, has another.</param>
public sealed record ComparePlace(CompareHome Home, string? DocumentId, int Box, int Slot, Guid? EntryId, string Fingerprint)
{
    /// <summary>The save's game, for the words; null in the Bank.</summary>
    public string? Game { get; init; }

    /// <summary>The same address: a save by document, box and slot, the Bank by entry, which it keeps from box to box.</summary>
    public bool Is(ComparePlace other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Home == other.Home && (Home == CompareHome.Bank ? EntryId == other.EntryId
            : DocumentId == other.DocumentId && Box == other.Box && Slot == other.Slot);
    }

    /// <summary>The same address with the same Pokémon, unchanged.</summary>
    public bool Matches(ComparePlace other) => Is(other) && Fingerprint == other.Fingerprint;

    public static string Print(ReadOnlySpan<byte> data) => Convert.ToHexString(SHA256.HashData(data));

    /// <summary>What to call it: "Black, Box 1", "Black, Party", "Bank, Box 3".</summary>
    /// <param name="game">The save's game; null for the Bank.</param>
    /// <param name="name">What its box is called in the game.</param>
    public static string Words(string? game, int box, string? name = null) =>
        $"{(string.IsNullOrWhiteSpace(game) ? "Bank" : game)}, {(box < 0 ? "Party" : string.IsNullOrWhiteSpace(name) ? $"Box {box + 1}" : name.Trim())}";
}

/// <summary>One Pokémon picked to be compared: what it is, where it lives, and a copy of its bytes to count with.</summary>
public sealed record CompareEntry(MonSummary Summary, string Where, ComparePlace Place, byte[] Data, string? Format)
{
    /// <summary>What it is called here: an egg doesn't say what is in it.</summary>
    public string Name => MonComparison.NameOf(Summary);

    /// <summary>Its legality was asked already, whatever the answer: a ROM hack's stays unknown.</summary>
    public bool Judged { get; init; }
}

/// <summary>The stats of all those compared, counted at the lowest of their levels; one list for each, in their order.</summary>
public sealed record CompareLevel(int Level, IReadOnlyList<IReadOnlyList<int>> Stats);

/// <summary>What became of a pick.</summary>
public enum CompareTrayAnswer
{
    /// <summary>It waits for another one.</summary>
    Waits,
    /// <summary>There is another one to compare it with.</summary>
    Ready,
    /// <summary>It was waiting already; it was read again.</summary>
    Already,
    /// <summary>Six wait: no room.</summary>
    Full,
}

/// <summary>
/// Those who wait to be compared: picked in a save or the Bank, any generation, one after the
/// other or several at once. They wait while the player goes from one to the other.
/// </summary>
public sealed class CompareTray
{
    public const int Most = 6;

    private readonly List<CompareEntry> _waiting = [];

    public IReadOnlyList<CompareEntry> Waiting => _waiting;

    /// <summary>The seats of those the player marked to keep, by their place in <see cref="Waiting"/>.</summary>
    public IReadOnlyList<int> Kept { get; private set; } = [];

    /// <summary>Who waits: "Pepper", "3 Pokémon"; null when nobody does.</summary>
    public string? Words => Name(_waiting);

    /// <summary>Who waits for the Pokémon at <paramref name="place"/>: itself doesn't count, not even as it was before a change.</summary>
    public string? WordsFor(ComparePlace place) => Name([.. _waiting.Where(w => !w.Place.Is(place))]);

    private static string? Name(IReadOnlyList<CompareEntry> all) => all.Count switch { 0 => null, 1 => all[0].Name, var n => $"{n} Pokémon" };

    /// <summary>Adds one. The same address again is not another Pokémon: the new reading takes the old one's seat.</summary>
    public CompareTrayAnswer Add(CompareEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var seat = _waiting.FindIndex(w => w.Place.Is(entry.Place));
        if (seat >= 0)
        {
            _waiting[seat] = entry;
            return CompareTrayAnswer.Already;
        }
        if (_waiting.Count >= Most) return CompareTrayAnswer.Full;
        _waiting.Add(entry);
        return _waiting.Count > 1 ? CompareTrayAnswer.Ready : CompareTrayAnswer.Waits;
    }

    /// <summary>Whether the Pokémon at <paramref name="place"/> waits, as it is now.</summary>
    public bool Holds(ComparePlace place) => _waiting.Exists(w => w.Place.Matches(place));

    public bool Remove(ComparePlace place)
    {
        var seat = _waiting.FindIndex(w => w.Place.Is(place));
        if (seat < 0) return false;
        _waiting.RemoveAt(seat);
        Kept = [.. Kept.Where(k => k != seat).Select(k => k > seat ? k - 1 : k)];
        return true;
    }

    /// <summary>One that waits stands somewhere else now, or was read again: it keeps its seat.</summary>
    public void Follow(ComparePlace from, CompareEntry now)
    {
        var seat = _waiting.FindIndex(w => w.Place.Is(from));
        if (seat >= 0) _waiting[seat] = now;
    }

    /// <summary>Puts a whole line-up back, to add another one to it; the kept ones stay kept.</summary>
    public void Put(IReadOnlyList<CompareEntry> entries, IReadOnlyList<int>? kept = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        Clear();
        _waiting.AddRange(entries.Take(Most));
        Kept = [.. (kept ?? []).Where(k => k >= 0 && k < _waiting.Count)];
    }

    /// <summary>Takes everybody out, to compare them.</summary>
    public (IReadOnlyList<CompareEntry> Entries, IReadOnlyList<int> Kept) Take()
    {
        (IReadOnlyList<CompareEntry>, IReadOnlyList<int>) all = ([.. _waiting], Kept);
        Clear();
        return all;
    }

    public void Clear()
    {
        _waiting.Clear();
        Kept = [];
    }
}
