using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PKForge.Domain;

namespace PKForge.App.Services;

/// <param name="Soul">Who the Pokémon is whatever slot it came from (<see cref="ParkIdentity.Soul"/>);
/// empty when its data could not be read.</param>
public sealed record ParkPokemon(string Id, int Species, int Form, bool Shiny, string Name, string Source,
    string GameName = "", string TrainerName = "", string Origin = "", string Soul = "")
{
    /// <summary>One per park: the Pokémon's identity, or its visit id when that is unknown.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Identity => Soul.Length > 0 ? Soul : Id;
}
public enum PokeparkSource { Both, Bank, Save, Disabled }
public sealed record PokeparkSettings
{
    public PokeparkSource Source { get; init; } = PokeparkSource.Both;
    public bool Random { get; init; } = true;
    public int Count { get; init; } = 6;
    public string[] SelectedIds { get; init; } = [];
    /// <summary>The daycare writes EXP and eggs back to saves and the Bank, where the game allows it.</summary>
    public bool DaycareWritesBack { get; init; } = true;
}

public sealed class PokeparkService(IBankService bank, ISaveSessionService saves, IGameDataService data)
{
    private readonly object _initializationGate = new();
    private const string SettingsKey = "pkforge.pokepark.settings.v1";
    private const string ResidentsKey = "pkforge.pokepark.residents.v1";
    private const string RosterKey = "pkforge.pokepark.roster.v1";
    public PokeparkSettings Settings => Normalize(Read<PokeparkSettings>(SettingsKey) ?? new());

    public IReadOnlyList<ParkPokemon> GetCandidates()
    {
        var result = bank.GetAll().Where(e => e.Info.Species > 0).Select(e =>
            new ParkPokemon($"bank:{e.Id:N}", e.Info.Species, e.Info.Form, e.Info.Shiny,
                Name(e.Info.Nickname, e.Info.Species), $"Bank · Box {e.Box + 1} · Slot {e.Slot + 1}",
                GameName: $"Gen {e.Info.Generation}", TrainerName: "", Origin: e.Info.SourceName,
                Soul: BankSoul(e))).ToList();
        var session = saves.CurrentSession;
        var document = saves.Current?.Document;
        if (session is null || document is null) return result;
        var documentId = ParkIds.DocumentKey(document.DocumentId);
        var trainer = session.GetTrainer().Name;
        var gameName = $"Gen {session.Generation}";
        // Include the party as well as PC boxes. Party entries use Box == -1
        // and are valid save-backed Poképark candidates.
        foreach (var slot in session.Snapshot.Slots.Once().Where(s => s.Species is > 0 && !s.IsEgg))
        {
            var species = slot.Species!.Value;
            result.Add(new ParkPokemon($"save:{documentId}:{slot.Box}:{slot.Slot}",
                species, slot.Form, slot.IsShiny,
                string.IsNullOrWhiteSpace(slot.Nickname) ? SpeciesName(species) : slot.Nickname,
                $"{document.DisplayName} · {(slot.Box < 0 || slot.Also is not null ? "Party" : $"Box {slot.Box + 1}")} · Slot {(slot.Also?.Slot ?? slot.Slot) + 1}",
                GameName: gameName, TrainerName: trainer, Origin: document.DisplayName,
                Soul: SoulOf(() => PKForge.Engine.ParkSourceReader.Soul(session, slot.Box, slot.Slot))));
        }
        return result;
    }

    private readonly Dictionary<Guid, string> _bankSouls = new();

    // A Bank entry's bytes never move under its id, so its identity is read once.
    private string BankSoul(BankEntry entry)
    {
        lock (_bankSouls) if (_bankSouls.TryGetValue(entry.Id, out var known)) return known;
        var soul = SoulOf(() => PKForge.Engine.ParkSourceReader.Soul(bank.GetData(entry.Id), entry.Info.Format));
        lock (_bankSouls) _bankSouls[entry.Id] = soul;
        return soul;
    }

    /// <summary>The Pokémon's identity from its own data, empty when it cannot be read.</summary>
    private static string SoulOf(Func<string> read)
    {
        try { return read(); }
        catch (Exception ex) when (Unreadable(ex)) { return ""; }
    }

    /// <summary>What reading a Pokémon can fail with; NotSupportedException is what a ROM hack's engine
    /// answers for something it does not read.</summary>
    private static bool Unreadable(Exception ex) => ex is InvalidOperationException or NotSupportedException or ArgumentException
        or IndexOutOfRangeException or IOException or FormatException;

    /// <summary>A resident saved before identities were kept, given its identity when its source can be read.</summary>
    private ParkPokemon WithSoul(ParkPokemon mon)
    {
        if (mon.Soul.Length > 0 && !ParkIdentity.IsSharedGameBoyLegacy(mon.Soul)) return mon;
        var parts = mon.Id.Split(':');
        if (parts is ["bank", var guid, ..] && Guid.TryParse(guid, out var id) && bank.GetAll().FirstOrDefault(e => e.Id == id) is { } entry)
            return mon with { Soul = BankSoul(entry) };
        return SourceOf(mon) is { BankId: null } source ? mon with { Soul = SoulOf(() => PKForge.Engine.ParkSourceReader.Soul(source.Data, source.Format)) } : mon;
    }

    /// <summary>The species name, the same table every picker shows.</summary>
    public string SpeciesName(int species) =>
        (uint)species < (uint)data.SpeciesNames.Count ? data.SpeciesNames[species] : $"#{species}";

    private const string InitializedKey = "pkforge.pokepark.initialized.v2";
    private const string AutoFillSuppressedKey = "pkforge.pokepark.autofill-suppressed.v1";
    public const int MaximumResidents = ParkLife.MostResidents;

    /// <summary>Called once at app startup. Opening the park never chooses new residents.</summary>
    public void EnsureInitialized()
    {
        lock (_initializationGate)
        {
            // Home and a deep-linked park can appear nearly together. Only one of
            // them may enumerate/export/hash the open save at a time.
            if (Read<bool>(InitializedKey)) return;
            var roster = LoadRoster();
            if (roster.Count == 0 && Settings.Source != PokeparkSource.Disabled)
            {
                var candidates = GetCandidates().Where(p => Settings.Source == PokeparkSource.Both ||
                    p.Id.StartsWith(Settings.Source == PokeparkSource.Bank ? "bank:" : "save:"));
                roster = ParkSelection.Select(candidates, p => p.Identity, true, Settings.Count, []);
            }
            SaveRoster(roster);
        }
    }

    public int RefreshAutoFill()
    {
        if (Read<bool>(AutoFillSuppressedKey)) return 0;
        var previous = LoadRoster();
        return FillAutomatically(previous);
    }

    private int FillAutomatically(IReadOnlyList<ParkPokemon> previous)
    {
        if (Read<bool>(AutoFillSuppressedKey)) return 0;
        var settings = Settings;
        if (settings.Source == PokeparkSource.Disabled) return 0;
        var candidates = GetCandidates().Where(p => settings.Source == PokeparkSource.Both ||
            p.Id.StartsWith(settings.Source == PokeparkSource.Bank ? "bank:" : "save:"));
        var available = candidates.ToArray();
        if (available.Length == 0) return 0;
        var fresh = available.Where(p => !previous.Any(old => old.Identity == p.Identity)).ToArray();
        if (fresh.Length >= Math.Min(settings.Count, MaximumResidents))
            available = fresh;
        // In combined mode, guarantee representation from both Save and
        // Bank whenever both are available and the requested count allows it.
        var roster = settings.Source == PokeparkSource.Both
            ? ParkSelection.SelectBalanced(available, p => p.Identity,
                p => p.Id.StartsWith("save:", StringComparison.Ordinal) ? "save" : "bank",
                settings.Count)
            : ParkSelection.Select(available, p => p.Identity, true, settings.Count, []);
        if (roster.Count == 0) return 0;
        SaveRoster(roster);
        return roster.Count;
    }

    /// <summary>Brings the park up to the auto-fill size from the auto-fill source, keeping everyone
    /// already there (a smaller size removes nobody). Returns how many arrived.</summary>
    public int TopUpAutoFill()
    {
        var settings = Settings;
        if (settings.Source == PokeparkSource.Disabled) return 0;
        var roster = LoadRoster();
        var candidates = GetCandidates().Where(p => settings.Source == PokeparkSource.Both ||
            p.Id.StartsWith(settings.Source == PokeparkSource.Bank ? "bank:" : "save:"));
        var filled = ParkSelection.TopUp(roster, candidates, p => p.Identity, settings.Count);
        if (filled.Count == roster.Count) return 0;
        Write(AutoFillSuppressedKey, false);
        SaveRoster(filled);
        return filled.Count - roster.Count;
    }

    public void SaveSettings(PokeparkSettings settings)
    {
        var normalized = Normalize(settings);
        Write(SettingsKey, normalized);
        if (normalized.Source != PokeparkSource.Disabled) Write(AutoFillSuppressedKey, false);
        if (LoadRoster().Count == 0) Write(InitializedKey, false);
    }

    /// <summary>Persisted visual snapshots survive save switches and source deletion.</summary>
    public IReadOnlyList<ParkPokemon> LoadRoster()
    {
        var roster = Read<ParkPokemon[]>(RosterKey) ?? [];
        if (!Read<bool>(InitializedKey))
        {
            // A park saved by an older version: the visitors picked by hand come before a random sample.
            var settings = Settings;
            var selected = (Read<ParkPokemon[]>(ResidentsKey) ?? [])
                .Where(p => settings.SelectedIds.Contains(p.Id)).ToArray();
            if (!settings.Random && selected.Length > 0) roster = selected;
        }

        // Rosters saved by older versions name some residents "Pokémon #25": they get the
        // species' name.
        var healed = false;
        // Residents saved before identities were kept get theirs when their source can be read,
        // and a Pokémon that ended up in the park twice (once auto-filled, once invited) stays once.
        roster = roster.Select(p =>
        {
            var named = IsLegacyFallbackName(p.Name, p.Species) ? p with { Name = SpeciesName(p.Species) } : p;
            // A Gen 1/2 resident kept under the PID identity every Gen 1/2 Pokémon shared is
            // given its own (ParkIdentity.GameBoySoul) when its source can be read.
            var known = named.Soul.Length > 0 && !ParkIdentity.IsSharedGameBoyLegacy(named.Soul) ? named : WithSoul(named);
            if (known != p) healed = true;
            return known;
        }).ToArray();
        var unique = roster.Where(p => p.Species > 0).DistinctBy(p => p.Id).DistinctBy(p => p.Identity).Take(MaximumResidents).ToArray();
        if (healed || unique.Length != roster.Length) SaveRoster(unique);
        return unique;
    }

    /// <summary>Matches exactly the fallback name of older versions, "Pokémon #N" (and its ASCII
    /// spelling), never a real nickname the user could have typed.</summary>
    private static bool IsLegacyFallbackName(string name, int species) =>
        name.Equals($"Pokémon #{species}", StringComparison.OrdinalIgnoreCase) ||
        name.Equals($"Pokemon #{species}", StringComparison.OrdinalIgnoreCase);

    /// <summary>What a send to the park did: who moved in, and the one sentence that says it.</summary>
    /// <param name="Arrival">Who moved in; null when nobody did.</param>
    /// <param name="Left">Who did not and why; null when everybody sent moved in.</param>
    public sealed record ParkSend(IReadOnlyList<ParkPokemon> Joined, string? Arrival, string? Left)
    {
        public string Message => string.Join(' ', new[] { Arrival, Left }.Where(line => line is not null));
    }

    /// <summary>Sends Bank Pokémon to the park, as many as there is room for, in one write. They stay in the Bank too.</summary>
    public ParkSend AddBankVisitors(IReadOnlyList<Guid> ids)
    {
        var entries = bank.GetAll().ToDictionary(e => e.Id);
        return AddVisitors(ids, _ => false, id => entries.TryGetValue(id, out var entry) && entry.Info.Species > 0
            ? new ParkPokemon($"bank:{entry.Id:N}", entry.Info.Species, entry.Info.Form,
                entry.Info.Shiny, Name(entry.Info.Nickname, entry.Info.Species),
                $"Bank · Box {entry.Box + 1} · Slot {entry.Slot + 1}",
                GameName: $"Gen {entry.Info.Generation}", TrainerName: "", Origin: entry.Info.SourceName, Soul: BankSoul(entry))
            : null, "This Pokémon is no longer in the Bank.");
    }

    /// <summary>Sends Pokémon of the open save to the park, as many as there is room for, in one write. They stay in the save too.</summary>
    public ParkSend AddSaveVisitors(IReadOnlyList<(int Box, int Slot)> slots)
    {
        var session = saves.CurrentSession;
        var document = saves.Current?.Document;
        if (session is null || document is null) return new([], null, "Open a save to send a Pokémon to the Poképark.");
        var documentId = ParkIds.DocumentKey(document.DocumentId);
        var trainer = session.GetTrainer().Name;
        var eggs = PKForge.Engine.ParkSourceReader.Eggs(session);
        return AddVisitors(slots, eggs.Contains, at =>
        {
            var (box, slot) = at;
            var detail = session.ReadEntity(box, slot);
            if (detail.IsEmpty || detail.Species <= 0) return null;
            var soul = SoulOf(() => PKForge.Engine.ParkSourceReader.Soul(session, box, slot));
            var fingerprint = Convert.ToHexString(SHA256.HashData(PKForge.Engine.ParkSourceReader.Export(session, box, slot)?.Data
                ?? Encoding.UTF8.GetBytes(soul.Length > 0 ? soul : $"{detail.OriginalTrainer}:{detail.Nickname}:{string.Join('.', detail.IVs)}")));
            return new ParkPokemon($"save:{documentId}:{box}:{slot}:{fingerprint}", detail.Species,
                detail.Form, detail.IsShiny, string.IsNullOrWhiteSpace(detail.Nickname) ? detail.SpeciesName : detail.Nickname,
                $"{document.DisplayName} · {(box < 0 ? "Party" : $"Box {box + 1}")} · Slot {slot + 1}",
                GameName: $"Gen {session.Generation}", TrainerName: trainer, Origin: document.DisplayName,
                Soul: soul);
        }, "This Pokémon could not be read.");
    }

    private readonly Dictionary<string, int> _natures = new();

    private readonly Dictionary<string, DateOnly> _metDates = new();

    /// <summary>The day the player met the resident (Gen 4 and later), from the Bank or the open save.</summary>
    public DateOnly? MetDateOf(ParkPokemon mon)
    {
        lock (_metDates) if (_metDates.TryGetValue(mon.Id, out var known)) return known;
        DateOnly? met = null;
        try
        {
            var parts = mon.Id.Split(':');
            if (parts is ["bank", var guid, ..] && Guid.TryParse(guid, out var id) && bank.GetAll().FirstOrDefault(e => e.Id == id) is { } entry)
                met = PKForge.Engine.EntityBytes.Parse(entry, bank.GetData(id))?.MetDate;
            else if (parts is ["save", var document, var boxText, var slotText, ..] && saves.CurrentSession is { } session &&
                     saves.Current?.Document is { } open &&
                     ParkIds.DocumentKey(open.DocumentId) == document &&
                     int.TryParse(boxText, out var box) && int.TryParse(slotText, out var slot) &&
                     Standing(session, mon, box, slot) is { } at &&
                     session.GetMetInfo(at.Box, at.Slot) is { SupportsMetDate: true } info &&
                     DateOnly.TryParse(info.MetDate, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
                met = parsed;
        }
        catch (Exception ex) when (Unreadable(ex))
        {
            // No date to celebrate.
        }
        if (met is { } found) lock (_metDates) _metDates[mon.Id] = found;
        return met;
    }

    /// <summary>A nature's name, in the game data's language.</summary>
    public string NatureName(int nature) => (uint)nature < (uint)data.NatureNames.Count ? data.NatureNames[nature] : $"#{nature}";

    /// <summary>The resident's nature, read from the Bank or from the open save (for its berry
    /// tastes); null when its save is not open.</summary>
    public int? NatureOf(ParkPokemon mon)
    {
        lock (_natures) if (_natures.TryGetValue(mon.Id, out var known)) return known;
        int? nature = null;
        try
        {
            var parts = mon.Id.Split(':');
            if (parts is ["bank", var guid, ..] && Guid.TryParse(guid, out var id) && bank.GetAll().FirstOrDefault(e => e.Id == id) is { } entry)
                nature = PKForge.Engine.EntityBytes.Parse(entry, bank.GetData(id)) is { } pk ? (int)pk.Nature : null;
            else if (parts is ["save", var document, var boxText, var slotText, ..] && saves.CurrentSession is { } session &&
                     saves.Current?.Document is { } open &&
                     ParkIds.DocumentKey(open.DocumentId) == document &&
                     int.TryParse(boxText, out var box) && int.TryParse(slotText, out var slot) &&
                     Standing(session, mon, box, slot) is { } at &&
                     session.ReadEntity(at.Box, at.Slot) is { } detail && detail.Species == mon.Species)
                nature = detail.Nature;
        }
        catch (Exception ex) when (Unreadable(ex))
        {
            // An unreadable entry keeps the taste the park gives it from its id.
        }
        if (nature is { } found) lock (_natures) _natures[mon.Id] = found;
        return nature;
    }

    /// <summary>Where a resident's real data lives: a Bank entry, or a slot of the open save.</summary>
    public sealed record ParkSource(byte[] Data, string? Format, Guid? BankId, int Box, int Slot, string SourceName);

    /// <summary>The resident's real data, from the Bank or from the open save (null when its save is not open).</summary>
    public ParkSource? SourceOf(ParkPokemon mon)
    {
        try
        {
            var parts = mon.Id.Split(':');
            if (parts is ["bank", var guid, ..] && Guid.TryParse(guid, out var id) && bank.GetAll().FirstOrDefault(e => e.Id == id) is { } entry)
                return new(bank.GetData(id), entry.Info.Format, id, entry.Box, entry.Slot, entry.Info.SourceName);
            if (parts is ["save", var document, var boxText, var slotText, ..] && saves.CurrentSession is { } session &&
                saves.Current?.Document is { } open &&
                ParkIds.DocumentKey(open.DocumentId) == document &&
                int.TryParse(boxText, out var box) && int.TryParse(slotText, out var slot) &&
                Standing(session, mon, box, slot) is { } at &&
                session.ReadEntity(at.Box, at.Slot) is { } detail && detail.Species == mon.Species)
            {
                var export = session.ExportSlot(at.Box, at.Slot);
                return new(export.Data, export.Format, null, at.Box, at.Slot, open.DisplayName);
            }
        }
        catch (Exception ex) when (Unreadable(ex))
        {
            // Unreadable: the park keeps it as it is.
        }
        return null;
    }

    /// <summary>
    /// Where a resident stands in the open save: where it was sent from, or in Let's Go, whose boxes
    /// close up behind everyone who leaves, wherever it is now. Null when it is not there any more.
    /// </summary>
    private static SlotRef? Standing(ISaveEngineSession session, ParkPokemon mon, int box, int slot)
    {
        if (session.Storage != StorageShape.OneList || mon.Soul.Length == 0) return new(box, slot);
        bool Is(int box, int slot) => PKForge.Engine.ParkSourceReader.Soul(session, box, slot) == mon.Soul;
        if (Is(box, slot)) return new(box, slot);
        return session.Snapshot.Slots.Once().Where(s => s.Species == mon.Species).Select(s => new SlotRef(s.Box, s.Slot))
            .Where(at => Is(at.Box, at.Slot)).Select(at => (SlotRef?)at).FirstOrDefault();
    }

    /// <summary>The Poképark resident that came from this slot of the open save, if it is still the same Pokémon.</summary>
    public string? VisitorAt(int box, int slot)
    {
        if (saves.CurrentSession is not { } session || saves.Current?.Document is not { } open) return null;
        var save = $"save:{ParkIds.DocumentKey(open.DocumentId)}:";
        var place = $"{save}{box}:{slot}";
        try
        {
            var detail = session.ReadEntity(box, slot);
            if (detail.IsEmpty) return null;
            var soul = session.Storage == StorageShape.OneList ? PKForge.Engine.ParkSourceReader.Soul(session, box, slot) : "";
            return LoadRoster().FirstOrDefault(p => p.Species == detail.Species && (soul.Length > 0 && p.Soul.Length > 0
                ? p.Soul == soul && p.Id.StartsWith(save, StringComparison.Ordinal)
                : p.Id == place || p.Id.StartsWith(place + ":", StringComparison.Ordinal)))?.Id;
        }
        catch (Exception ex) when (Unreadable(ex))
        {
            return null;
        }
    }

    public bool RemoveVisitor(string id)
    {
        var roster = LoadRoster();
        if (!roster.Any(p => p.Id == id)) return false;
        SaveRoster(roster.Where(p => p.Id != id).ToArray());
        Write(AutoFillSuppressedKey, true);
        return true;
    }

    public int RemoveAllVisitors()
    {
        var count = LoadRoster().Count;
        if (count > 0) SaveRoster([]);
        Write(AutoFillSuppressedKey, true);
        return count;
    }

    private ParkSend AddVisitors<T>(IReadOnlyList<T> sent, Func<T, bool> isEgg, Func<T, ParkPokemon?> read, string gone)
    {
        var roster = LoadRoster();
        ParkPokemon? last = null;
        // A resident kept without an identity is told by its visit id.
        var here = roster.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var outcome = ParkInvitations.Invite(roster, sent, isEgg, one =>
        {
            last = read(one);
            return last is { } mon && here.Contains(mon.Id) ? roster.First(p => p.Id == mon.Id) : last;
        }, p => p.Identity, MaximumResidents);
        if (outcome.Joined.Count > 0)
        {
            Write(AutoFillSuppressedKey, false);
            SaveRoster([.. roster, .. outcome.Joined]);
        }
        // One sent alone is answered by name.
        var left = sent.Count != 1 || outcome.Joined.Count == 1 ? ParkInvitations.Left(outcome)
            : outcome.Eggs == 1 ? "Eggs can visit the Poképark after they hatch."
            : outcome.AlreadyThere == 1 ? $"{last!.Name} already lives in the Poképark."
            : outcome.NoRoom == 1 ? "The Poképark is full. Remove a resident first."
            : gone;
        return new ParkSend(outcome.Joined, ParkInvitations.Arrival(outcome, p => p.Name), left);
    }

    private static void SaveRoster(IReadOnlyList<ParkPokemon> roster)
    {
        Write(RosterKey, roster);
        Write(InitializedKey, true);
    }

    private string Name(string name, int species) => string.IsNullOrWhiteSpace(name) ? SpeciesName(species) : name;
    private static PokeparkSettings Normalize(PokeparkSettings settings) => settings with
    {
        Source = Enum.IsDefined(settings.Source) ? settings.Source : PokeparkSource.Both,
        Count = Math.Clamp(settings.Count, 1, MaximumResidents),
        SelectedIds = (settings.SelectedIds ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().Take(MaximumResidents).ToArray()
    };
    private static T? Read<T>(string key)
    {
        try { return JsonSerializer.Deserialize<T>(Preferences.Default.Get(key, "null")); }
        catch (JsonException) { return default; }
    }
    private static void Write<T>(string key, T value) => Preferences.Default.Set(key, JsonSerializer.Serialize(value));
}
