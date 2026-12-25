using System.Text.Json;

namespace PKForge.App.Services;

/// <summary>
/// Per-save protection flags (locked boxes, release-locked mons) persisted in
/// Preferences keyed by document id. Locks are advisory inside the app: destructive
/// flows consult this store before touching storage.
/// </summary>
public sealed class ProtectionStore
{
    private sealed record LockedMon(int Box, int Slot, uint Pid);
    private sealed record DocumentProtection(HashSet<int> LockedBoxes, List<LockedMon> LockedMons);

    private readonly Dictionary<string, DocumentProtection> _cache = [];

    public bool IsBoxLocked(string documentId, int box) => Load(documentId).LockedBoxes.Contains(box);

    /// <summary>Toggles a box lock; returns the new state.</summary>
    public bool ToggleBox(string documentId, int box)
    {
        var doc = Load(documentId);
        if (!doc.LockedBoxes.Remove(box)) doc.LockedBoxes.Add(box);
        Save(documentId, doc);
        return doc.LockedBoxes.Contains(box);
    }

    public bool LocksAnyMon(string documentId) => Load(documentId).LockedMons.Count > 0;

    /// <param name="anywhere">The lock is the Pokémon's wherever it stands: Let's Go moves everyone when one leaves.</param>
    public bool IsMonLocked(string documentId, int box, int slot, uint pid, bool anywhere = false) =>
        Load(documentId).LockedMons.Exists(m => m.Pid == pid && (anywhere || (m.Box == box && m.Slot == slot)));

    /// <summary>Toggles a mon release-lock; returns the new state.</summary>
    public bool ToggleMon(string documentId, int box, int slot, uint pid, bool anywhere = false)
    {
        var doc = Load(documentId);
        var index = doc.LockedMons.FindIndex(m => m.Pid == pid && (anywhere || (m.Box == box && m.Slot == slot)));
        if (index >= 0) doc.LockedMons.RemoveAt(index);
        else doc.LockedMons.Add(new LockedMon(box, slot, pid));
        Save(documentId, doc);
        return index < 0;
    }

    /// <summary>A release is allowed when the slot holds no locked mon identity.</summary>
    public bool CanRelease(string documentId, int box, int slot, uint pid, bool anywhere = false) =>
        !IsMonLocked(documentId, box, slot, pid, anywhere);

    /// <summary>The Pokémon locked in these boxes (slot and identity), whether or not still there.</summary>
    public IReadOnlyList<(int Box, int Slot, uint Pid)> LockedMonsIn(string documentId, IReadOnlyCollection<int> boxes) =>
        [.. Load(documentId).LockedMons.Where(m => boxes.Contains(m.Box)).Select(m => (m.Box, m.Slot, m.Pid))];

    /// <summary>
    /// The save's boxes changed places: the locks follow their box. A Pokémon that left its box
    /// on the way (a deleted box's) is looked up again with <paramref name="find"/>, given its
    /// identity; its lock ends when it is nowhere.
    /// </summary>
    public void Remap(string documentId, Domain.BankBoxRemap remap, IReadOnlyCollection<int>? emptied = null,
        Func<uint, (int Box, int Slot)?>? find = null)
    {
        var doc = Load(documentId);
        if (doc.LockedBoxes.Count == 0 && doc.LockedMons.Count == 0) return;
        var boxes = doc.LockedBoxes.Select(box => remap.Map(box)).OfType<int>().ToHashSet();
        var mons = new List<LockedMon>();
        foreach (var mon in doc.LockedMons)
        {
            if (mon.Box < 0) mons.Add(mon); // the party stays where it is
            else if (emptied?.Contains(mon.Box) == true)
            {
                if (find?.Invoke(mon.Pid) is { } at) mons.Add(mon with { Box = at.Box, Slot = at.Slot });
            }
            else if (remap.Map(mon.Box) is { } box) mons.Add(mon with { Box = box });
        }
        var moved = new DocumentProtection(boxes, mons);
        _cache[documentId] = moved;
        Save(documentId, moved);
    }

    private DocumentProtection Load(string documentId)
    {
        if (_cache.TryGetValue(documentId, out var cached)) return cached;
        DocumentProtection doc;
        try
        {
            var raw = Preferences.Default.Get(Key(documentId), "");
            doc = raw.Length == 0
                ? new DocumentProtection([], [])
                : JsonSerializer.Deserialize<DocumentProtection>(raw) ?? new DocumentProtection([], []);
        }
        catch
        {
            doc = new DocumentProtection([], []);
        }
        _cache[documentId] = doc;
        return doc;
    }

    private static void Save(string documentId, DocumentProtection doc) =>
        Preferences.Default.Set(Key(documentId), JsonSerializer.Serialize(doc));

    private static string Key(string documentId) => $"pkforge.protection.{documentId}";
}
