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

    // Longer than this, a file is told by the words after those it shares with the others.
    private const int LongFile = 18;

    /// <summary>
    /// What tells each save from the others of its name: hacks of one game all read as that game, and often
    /// have the same player. The file without "Pokemon" in front, else its folder; null when its name is
    /// enough, or when neither says more. Copies are only told from copies.
    /// </summary>
    public static IReadOnlyList<string?> FilesApart(IReadOnlyList<(string Name, DetectedSave Save)> saves)
    {
        ArgumentNullException.ThrowIfNull(saves);
        var told = new string?[saves.Count];
        foreach (var group in Enumerable.Range(0, saves.Count).GroupBy(i => (saves[i].Name, saves[i].Save.IsCopy)))
        {
            int[] twins = [.. group];
            if (twins.Length < 2) continue;
            string[] files = [.. twins.Select(i => Path.GetFileNameWithoutExtension(saves[i].Save.FileName))];
            string[] folders = [.. twins.Select(i => (saves[i].Save.FolderHint ?? "").Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? "")];
            var shorter = Shorter(files);
            for (var k = 0; k < twins.Length; k++)
                told[twins[k]] = Alone(files, k) ? shorter[k] : Alone(folders, k) ? folders[k] : null;
        }
        return told;

        static bool Alone(string[] all, int k) => all[k].Length > 0 && all.Count(other => string.Equals(other, all[k], StringComparison.OrdinalIgnoreCase)) == 1;

        static string[] Shorter(string[] files)
        {
            string[] bare = [.. files.Select(WithoutPokemon)];
            if (bare.Max(file => file.Length) <= LongFile) return bare;
            var same = 0;
            while (bare.All(file => file.Length > same && char.ToUpperInvariant(file[same]) == char.ToUpperInvariant(bare[0][same]))) same++;
            if (same == 0) return bare;
            var word = bare[0].LastIndexOfAny([' ', '_', '-'], same - 1) + 1;
            string[] ends = [.. bare.Select(file => file[word..].Trim(' ', '_', '-'))];
            // "2" and "2 gap" would say nothing.
            return ends.All(end => end.Length > 3) ? ends : bare;
        }

        static string WithoutPokemon(string file)
        {
            var name = file.Normalize(System.Text.NormalizationForm.FormC);
            foreach (var word in (string[])["Pokemon", "Pokémon"])
                if (name.StartsWith(word, StringComparison.OrdinalIgnoreCase) && name[word.Length..] is [' ' or '_' or '-', ..] rest && rest.Trim(' ', '_', '-') is { Length: > 0 } bare)
                    return bare;
            return name;
        }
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
