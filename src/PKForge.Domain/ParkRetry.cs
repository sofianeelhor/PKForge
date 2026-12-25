namespace PKForge.Domain;

/// <summary>What could not be downloaded, and when to ask for it again: a minute later, then less and less often,
/// and one at a time until something arrives, so a park full of missing portraits never fills the queue while
/// offline. Not safe for several threads: its owner locks.</summary>
public sealed class ParkRetry
{
    private static readonly TimeSpan Wait = TimeSpan.FromMinutes(1), Gap = TimeSpan.FromSeconds(30);
    private readonly Dictionary<string, (DateTime At, int Times)> _lost = new(StringComparer.Ordinal);
    private DateTime _next;

    /// <summary>The network failed it.</summary>
    public void Failed(string id, DateTime now)
    {
        var times = _lost.GetValueOrDefault(id).Times;
        _lost[id] = (now + Wait * (1 << times), Math.Min(times + 1, 4));
        _next = now + Gap;
    }

    /// <summary>It arrived, or it is known not to exist: something answers, so the others need not wait.</summary>
    public void Settled(string id)
    {
        _lost.Remove(id);
        foreach (var other in _lost.Keys.ToArray()) _lost[other] = (default, _lost[other].Times);
        _next = default;
    }

    /// <summary>True when it is this one's turn: the caller then asks for it.</summary>
    public bool Due(string id, DateTime now)
    {
        if (!_lost.TryGetValue(id, out var lost) || now < lost.At || now < _next) return false;
        _next = now + Gap;
        return true;
    }
}
