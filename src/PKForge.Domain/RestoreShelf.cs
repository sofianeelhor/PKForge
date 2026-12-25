namespace PKForge.Domain;

/// <summary>One save with its restore points, newest first. No save when PKForge no longer finds the file.</summary>
public sealed record RestoreShelfEntry(DetectedSave? Save, string Game, IReadOnlyList<BackupInfo> Points)
{
    /// <summary>How many changes going back to a point undoes: its own and every later one. A snapshot changes nothing.</summary>
    public int UndoneBy(int index) => Points.Take(index + 1).Count(point => !SaveLibrary.IsSnapshot(point.ChangeDescription));

    /// <summary>The save a point goes back to. A damaged one is not found any more, but its points still know its
    /// file. Null when they don't.</summary>
    public DetectedSave? TargetOf(BackupInfo point)
    {
        ArgumentNullException.ThrowIfNull(point);
        var name = point.DisplayName ?? point.Format;
        return Save ?? (point.DocumentId is { } id ? new DetectedSave(id, name, name, EmulatorKind.LinkedFile, false, null, point.Generation) : null);
    }
}

/// <summary>Every restore point, by the save it belongs to: the one changed last first.</summary>
public static class RestoreShelf
{
    public static IReadOnlyList<RestoreShelfEntry> Build(IEnumerable<BackupInfo> points, IEnumerable<DetectedSave> saves)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(saves);
        var known = saves.DistinctBy(save => save.DocumentId).ToDictionary(save => save.DocumentId, StringComparer.Ordinal);
        var bySave = new Dictionary<string, List<BackupInfo>>(StringComparer.Ordinal);
        var lost = new Dictionary<string, List<BackupInfo>>(StringComparer.Ordinal);
        foreach (var point in points)
        {
            // Points made before they recorded their file go to every save they could be of:
            // the bytes settle it when one is restored.
            string[] owners = point.DocumentId is { } own ? known.ContainsKey(own) ? [own] : []
                : [.. known.Values.Where(save => save.Generation == point.Generation && save.EngineHint == point.DisplayName).Select(save => save.DocumentId)];
            foreach (var owner in owners) Add(bySave, owner, point);
            if (owners.Length == 0) Add(lost, point.DocumentId ?? $"{point.Generation}:{point.DisplayName}", point);
        }
        return
        [
            .. bySave.Select(pair => Entry(known[pair.Key], pair.Value)).Concat(lost.Values.Select(list => Entry(null, list)))
                .OrderByDescending(entry => entry.Points[0].CreatedUtc),
        ];

        static void Add(Dictionary<string, List<BackupInfo>> to, string key, BackupInfo point)
        {
            if (!to.TryGetValue(key, out var list)) to[key] = list = [];
            list.Add(point);
        }

        static RestoreShelfEntry Entry(DetectedSave? save, List<BackupInfo> list) =>
            new(save, save?.EngineHint ?? list[0].DisplayName ?? list[0].Format, [.. list.OrderByDescending(point => point.CreatedUtc)]);
    }
}
