namespace PKForge.Domain;

/// <summary>
/// How the destination pickers (Send to a game, the Item Bank's game picker, the transfer sheet)
/// list the saves on the shelf. A backup copy the player put back on Home (<see cref="DetectedSave.IsCopy"/>,
/// see <see cref="SaveNoise"/>) would stand under the very same name as its live save, and a
/// Pokémon could be sent into the copy by mistake. Live saves come first, a copy says so right after the game's name (where no truncation hides it), and
/// its folder and date go on the line underneath.
/// </summary>
public static class SaveTargets
{
    /// <summary>The live saves first, then the copies; each keeps its order otherwise.</summary>
    public static IReadOnlyList<DetectedSave> LiveFirst(IEnumerable<DetectedSave> saves) =>
        [.. saves.Select((save, i) => (save, i)).OrderBy(x => x.save.IsCopy).ThenBy(x => x.i).Select(x => x.save)];

    /// <summary>
    /// One label per save, unique within the list (the menus answer with the label). Twins of one
    /// game are told apart by trainer, file and date, then a number; a copy reads
    /// "Pokémon Platinum (backup)" so it can never pass for the live save.
    /// </summary>
    public static string[] Labels(IReadOnlyList<DetectedSave> saves)
    {
        var labels = saves.Select(save =>
        {
            var label = save.IsCopy ? $"{save.GameLabel} (backup)" : save.GameLabel;
            if (saves.Count(other => other.GameLabel == save.GameLabel && other.IsCopy == save.IsCopy) > 1)
            {
                if (!string.IsNullOrEmpty(save.TrainerName)) label += $" · {save.TrainerName}";
                label += $" · {save.FileName}";
                if (save.LastModified is { } modified) label += $" · {modified:yyyy-MM-dd}";
            }
            return label;
        }).ToArray();
        var pristine = labels.ToArray();
        for (var i = 0; i < labels.Length; i++)
        {
            if (pristine.Count(label => label == pristine[i]) <= 1) continue;
            labels[i] += $" (#{Enumerable.Range(0, i + 1).Count(j => pristine[j] == pristine[i])})";
        }
        return labels;
    }

    /// <summary>The quiet line under a destination: where the file lives, and for a copy that it is one.</summary>
    public static string Detail(DetectedSave save) =>
        save.IsCopy ? $"Backup copy · {Where(save)}" : Where(save);

    /// <summary>"backup/POKEMON_PL.sav · 2026-11-12": the file's folder, name and date.</summary>
    public static string Where(DetectedSave save)
    {
        var place = string.IsNullOrEmpty(save.FolderHint) ? save.FileName : $"{save.FolderHint}/{save.FileName}";
        return save.LastModified is { } modified ? $"{place} · {modified:yyyy-MM-dd}" : place;
    }

    /// <summary>What a copy an emulator or the player set aside is called beside the save itself.</summary>
    public const string Backup = "Backup";

    /// <summary>
    /// The shortest names that tell two files apart: their emulators, else the backup from the save it was
    /// made of, else their folders, else the files themselves, else the nearest folders above that differ.
    /// </summary>
    public static (string First, string Second) ShortNames(DetectedSave first, DetectedSave second, Func<EmulatorKind, string> emulatorName)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        ArgumentNullException.ThrowIfNull(emulatorName);
        if (Tells(emulatorName(first.Emulator), emulatorName(second.Emulator)) is { } emulators) return emulators;
        if (first.IsCopy != second.IsCopy) return (Kind(first), Kind(second));
        var (here, there) = (Folders(first), Folders(second));
        if (Folder(0) is { } last) return last;
        // "Fire Red.sav" and "Fire Red 2.sav" say no more than without their ends.
        if (Tells(Path.GetFileNameWithoutExtension(first.FileName), Path.GetFileNameWithoutExtension(second.FileName)) is { } stems) return Ends(stems);
        if (Tells(first.FileName, second.FileName) is { } files) return files;
        for (var up = 1; up < Math.Max(here.Length, there.Length); up++)
            if (Folder(up) is { } above) return above;
        return (first.FileName, second.FileName);

        string Kind(DetectedSave save) => save.IsCopy ? Backup : emulatorName(save.Emulator);

        // Long names that start the same are told by the words after that.
        static (string, string) Ends((string A, string B) names)
        {
            if (Math.Max(names.A.Length, names.B.Length) <= 18) return names;
            var same = names.A.Zip(names.B).TakeWhile(pair => char.ToUpperInvariant(pair.First) == char.ToUpperInvariant(pair.Second)).Count();
            if (same == 0 || same == Math.Min(names.A.Length, names.B.Length)) return names;
            var word = names.A.LastIndexOfAny([' ', '_', '-'], same - 1) + 1;
            return names.A[word..].Trim() is { Length: > 0 } a && names.B[word..].Trim() is { Length: > 0 } b ? (a, b) : names;
        }

        (string, string)? Folder(int up) => up < here.Length && up < there.Length ? Tells(here[^(up + 1)], there[^(up + 1)]) : null;
        static (string, string)? Tells(string a, string b) =>
            a.Length > 0 && b.Length > 0 && !string.Equals(a, b, StringComparison.OrdinalIgnoreCase) ? (a, b) : null;
        static string[] Folders(DetectedSave save) => (save.FolderHint ?? "").Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }
}
