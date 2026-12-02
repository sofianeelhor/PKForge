using PKForge.App.ViewModels;
using PKForge.Domain;
using PKForge.Engine;
using PKForge.Engine.Roms;

namespace PKForge.App.Services;

/// <summary>
/// Where a Bank Pokémon came from, as the player knows it: the save it was deposited from under
/// the name the player gave that save (a rename later follows), else the name stored at deposit
/// (its file name, or a label such as "QR transfer").
/// </summary>
public static class BankOrigins
{
    private static ISaveIdentityStore? Identities => IPlatformApplication.Current?.Services.GetService<ISaveIdentityStore>();

    /// <summary>The name to show for where <paramref name="info"/> came from.</summary>
    public static string NameOf(BankEntryInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        return info.SourceDocumentId is { } document && Identities?.Get(document)?.DisplayName is { Length: > 0 } named
            ? named
            : info.SourceName;
    }

    /// <summary>
    /// Links entries deposited before their save was recorded. An entry stored the name the save
    /// was opened under: its file name when picked as a file, the game's label when opened from
    /// the shelf ("FireRed" for Pokémon Clover, read as FireRed). The saves PKForge knows with that
    /// file name or label are the candidates; when several are, the Pokémon's original trainer
    /// picks the save that is its trainer's (two FireRed-labelled saves are told apart). One
    /// candidate left, or one working save among it and its backup copies, is the entry's save. Returns how many were linked. UI thread (it reads the save list).
    /// </summary>
    public static int LinkOld(IBankService bank)
    {
        ArgumentNullException.ThrowIfNull(bank);
        var services = IPlatformApplication.Current?.Services;
        var known = new List<KnownSave>();
        if (services?.GetService<SavePickerViewModel>() is { } picker)
            known.AddRange(picker.AllDetected.Select(s =>
                new KnownSave(s.DocumentId, [s.FileName, s.EngineHint], s.IsCopy, s.TrainerName, s.TrainerId)));
        if (services?.GetService<ISaveSessionService>()?.Current?.Document is { } open && known.All(s => s.DocumentId != open.DocumentId))
            known.Add(new KnownSave(open.DocumentId, [open.DisplayName], false, null, null));
        if (known.Count == 0)
            return 0;
        var updates = new List<(Guid, BankEntryInfo)>();
        foreach (var entry in bank.GetAll())
        {
            if (entry.Info.SourceDocumentId is not null || entry.Info.SourceName.Length == 0)
                continue;
            var stored = NameKey(entry.Info.SourceName);
            var named = known.Where(s => s.Names.Any(name => NameKey(name) == stored)).ToList();
            if (named.Count == 0)
                continue;
            var saves = named.DistinctBy(s => s.DocumentId).ToList();
            // Several saves share the name (two FireRed-labelled saves): those of the Pokémon's
            // original trainer, by trainer id where the save has one, else by name (a name read
            // through the wrong layout can carry a stray character: Super Mariomon's "ェIgnica").
            // A gift or trade has another trainer, so a check that rules out every save is not
            // used, and one save alone is taken whoever the trainer is.
            if (saves.Count > 1 && Trainer(bank, entry) is { } trainer
                && saves.Where(s => s.TrainerId is { } id ? trainer.Ids.Contains(id)
                    : s.TrainerName is { Length: > 0 } name && SameTrainerName(name, trainer.Name)).ToList() is { Count: > 0 } theirs)
                saves = theirs;
            var document = saves.Count == 1 ? saves[0].DocumentId
                : saves.Where(s => !s.IsCopy).ToList() is [var only] ? only.DocumentId : null;
            if (document is not null)
                updates.Add((entry.Id, entry.Info with { SourceDocumentId = document }));
        }
        return updates.Count == 0 ? 0 : bank.UpdateInfo(updates);
    }

    /// <summary>A stored name as compared: without case, and without the "Pokémon " the shelf's
    /// cards leave off ("Team Rocket Edition" is the save labelled "Pokémon Team Rocket Edition").</summary>
    private static string NameKey(string name)
    {
        var trimmed = name.Trim();
        foreach (var prefix in new[] { "Pokémon ", "Pokemon " })
            if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                trimmed = trimmed[prefix.Length..].TrimStart();
        return trimmed.ToUpperInvariant();
    }

    /// <summary>Trainer names compared by their letters and digits (punctuation and spacing aside).</summary>
    private static bool SameTrainerName(string a, string b)
    {
        static string Core(string name) => new([.. name.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant)]);
        var core = Core(a);
        return core.Length > 0 && core == Core(b);
    }

    /// <param name="Names">What an entry from it may have stored: its file name, its game label.</param>
    private sealed record KnownSave(string DocumentId, string[] Names, bool IsCopy, string? TrainerName, int? TrainerId);

    /// <summary>The stored Pokémon's original trainer: name and the ids a save may give (16-bit,
    /// and the displayed one from Gen 7); null when the bytes cannot be read.</summary>
    private static (string Name, int[] Ids)? Trainer(IBankService bank, BankEntry entry)
    {
        try
        {
            var data = bank.GetData(entry.Id);
            if (Gen3RomRecord.Read(data, entry.Info.Format ?? "") is { } record)
                return (record.OriginalTrainer, [record.TrainerId]);
            if (EntityBytes.Parse(data, entry.Info.Format) is { } pk)
                return (pk.OriginalTrainerName, [pk.TID16, (int)pk.DisplayTID]);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
        {
            // Unreadable: the trainer is not compared.
        }
        return null;
    }
}
