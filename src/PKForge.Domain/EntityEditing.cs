using System.Globalization;
using System.Text.Json.Serialization;

namespace PKForge.Domain;

/// <summary>An engine-owned mutable save document. All access goes through this session; callers never see engine types.</summary>
public interface ISaveEngineSession : IDisposable
{
    /// <summary>Called when this save becomes the one the player has open (legality era).</summary>
    void MakeActive() { }

    SaveSnapshot Snapshot { get; }
    EntityDetail ReadEntity(int box, int slot);
    void ApplyEdit(int box, int slot, EntityEdit edit);
    /// <summary>The save's bytes as they would be written. Side-effect free: a preview, a hex
    /// view or a write that is then refused leaves no trace anywhere.</summary>
    ReadOnlyMemory<byte> Serialize();

    /// <summary>
    /// Records what this session's transfers did in Pokémon History (when the player has it on).
    /// Call it only once the bytes from <see cref="Serialize"/> were written; until then the trips
    /// wait in the session, and they are dropped with it when the write is refused or discarded.
    /// </summary>
    void CommitHistory() { }

    /// <summary>Ability ids this species/form can legally have in the open save's game.</summary>
    IReadOnlyList<int> GetAbilityChoices(int species, int form);

    /// <summary>
    /// <see cref="GetAbilityChoices"/> with the slot each one is in (0, 1, 2 the hidden one), for the
    /// picker's tags. By default the list's order is the slot order.
    /// </summary>
    IReadOnlyList<(int Ability, int Slot)> GetAbilitySlots(int species, int form) =>
        [.. GetAbilityChoices(species, form).Select((id, i) => (id, Math.Min(i, 2)))];

    /// <summary>
    /// False where a Pokémon records which of its species' abilities it has, not the ability
    /// itself (Generation 3 and the hacks built on it): an ability from outside its species
    /// cannot be written there, so no mode should offer one.
    /// </summary>
    bool StoresAnyAbility => true;

    /// <summary>
    /// Whether the open game can hold this national move id (0, no move, always). A pick it
    /// cannot hold would be dropped on save, so move pickers offer only these.
    /// </summary>
    bool StoresMove(int move) => true;

    /// <summary>Console generation of the open save (1-9): selects the living dex bundle.</summary>
    int Generation { get; }

    /// <summary>Display names of every game the open save can be (a Diamond/Pearl file
    /// stands for both), for surfaces that compare this game against others.</summary>
    IReadOnlyList<string> GameNames { get; }

    /// <summary>The open game's own item name table, indexed by its item ids. Modern
    /// lists misname Gen 1-4 ids (Rare Candy et al); this is per-context truth.</summary>
    IReadOnlyList<string> GetItemNames();

    /// <summary>Names for the held-item ids <see cref="EntityDetail.HeldItem"/> and the slot
    /// summaries carry. The game's own table, except for an engine that bridges held items to
    /// PKHeX's modern ids (the CFRU hacks) while its bag keeps the ROM's.</summary>
    IReadOnlyList<string> GetHeldItemNames() => GetItemNames();

    /// <summary>Display names of every form this species has in the open save's game,
    /// indexed by form id. One entry (or an empty name at 0) means no form choice.</summary>
    IReadOnlyList<string> GetFormChoices(int species);

    /// <summary>Moves (or swaps, when the target is occupied) two box slots.</summary>
    void MoveSlot(int fromBox, int fromSlot, int toBox, int toSlot);

    /// <summary>Copies within this save without guessing or converting the entity format.
    /// Box destinations must be empty; a party destination appends and respects its six-slot cap.</summary>
    bool DuplicateSlot(int fromBox, int fromSlot, int toBox, int toSlot);

    /// <summary>Type ids (0-17) of a species' base form in the open save's game.</summary>
    IReadOnlyList<int> GetSpeciesTypes(int species);

    /// <summary>Highest species id this save format can store. Species pickers stay
    /// inside it: no mod extends a save's species table.</summary>
    int MaxSpeciesId { get; }

    /// <summary>Base stats of a species' base form (HP/Atk/Def/SpA/SpD/Spe).</summary>
    BaseStats GetBaseStats(int species);

    /// <summary>Decrypted .pk* file bytes + canonical file name for the slot's mon.</summary>
    SlotExport ExportSlot(int box, int slot);

    /// <summary>Showdown-format text for the slot's mon.</summary>
    string GetShowdownText(int box, int slot);

    /// <summary>Showdown text for every mon in a box, blank-line separated.</summary>
    string ExportBoxShowdown(int box);

    /// <summary>Raw RNG facts speedrunners care about: PID, EC, IVs, nature, shiny.</summary>
    RngInfo GetRngInfo(int box, int slot);

    /// <summary>Per-format training caps: Gen 1/2 DVs max 15 with 65535 stat
    /// experience; Gen 3-5 EVs max 255; Gen 6+ EVs max 252. IVs cap at 31 elsewhere.</summary>
    TrainingCaps GetTrainingCaps();

    /// <summary>
    /// What can be changed of this Pokémon's level, nature, IVs and training here, and how far. A part
    /// that carries a reason is one <see cref="ApplyEdit"/> refuses.
    /// </summary>
    TuneLimits GetTuneLimits(int box, int slot) => TuneLimits.For(Generation, GetTrainingCaps());

    /// <summary>Base stats of the Pokémon in this slot, its form included.</summary>
    BaseStats GetBaseStatsAt(int box, int slot) => GetBaseStats(ReadEntity(box, slot).Species);

    /// <summary>
    /// Changes a mon's nature without losing its shiny state, gender or ability slot.
    /// Gen 3/4 reroll the PID (PID-derived nature); Gen 5+ write the nature byte.
    /// False on Gen 1/2 (no natures) or empty slots.
    /// </summary>
    bool RerollNatureKeepShiny(int box, int slot, int nature);

    /// <summary>Species ids (1..Max) with no copy anywhere in PC storage.</summary>
    IReadOnlyList<int> GetMissingSpecies();

    /// <summary>Reads one dex cell's state.</summary>
    DexEntryState GetDexEntry(int species);

    /// <summary>Sets one dex cell (seen/caught).</summary>
    void SetDexEntry(int species, bool seen, bool caught);

    /// <summary>Whether the game has a dex cell for this species. Newer games cut most of
    /// the National Dex (no Alakazam in Scarlet/Violet); setting such a
    /// species writes nothing.</summary>
    bool IsDexSpecies(int species);

    /// <summary>
    /// Rule-aware Nuzlocke view built from met data: first catch per route plus
    /// later duplicates, so runs can be audited after the fact.
    /// </summary>
    IReadOnlyList<NuzlockeCatch> GetNuzlockeReport();

    /// <summary>Empties the slot (release). Irreversible except via restore points.</summary>
    void ReleaseSlot(int box, int slot);

    /// <summary>Why the Pokémon of this slot can't leave the save (the last of the party, the partner of
    /// Let's Go), in words for the player; null when it can. Asked before it is sent anywhere.</summary>
    string? WhyStays(int box, int slot) =>
        box == -1 && Snapshot.Slots.Count(s => s.Box == -1 && s.Species is not null) <= 1 ? "Your party needs at least one Pokémon." : null;

    /// <summary>How this game keeps its boxes.</summary>
    StorageShape Storage => StorageShape.Places;

    /// <summary>
    /// The Game Boy games store a box as a list with no gaps, and Let's Go all of its boxes as
    /// one, so their save file closes any gap an edit leaves. This closes the same gaps in the
    /// session, keeping what is shown equal to what is written, and tells who changed places;
    /// other games never pack.
    /// </summary>
    ListPacking PackListBoxes() => ListPacking.None;
    /// <summary>
    /// Fills the storage with the pre-generated living dex bundle (built by tools/DexGen,
    /// shipped as an asset): one of each species, copied byte-for-byte. Zero on-device
    /// legalization. Returns how many mons were placed.
    /// </summary>
    int PlaceLivingDex(byte[] compressedBundle);
    /// <summary>
    /// The bundled living dex file made for this save's exact game (its entity format, not
    /// just its generation), or null when none fits: the tool is then not offered.
    /// </summary>
    string? LivingDexBundle => null;
    /// <summary>
    /// Sorts the given boxes (null = every box). Mons compact to the front of the
    /// FIRST target box, overflow continues into the next; empties pool at the end.
    /// <paramref name="reverse"/> flips the final order (e.g. weakest first).
    /// Party is untouched. One write on Save.
    /// </summary>
    /// <returns>How many mons were placed.</returns>
    int SortBoxes(SortCriteria criteria, IReadOnlyList<int>? boxes = null, bool reverse = false);

    /// <summary>
    /// Where each Pokémon of a <see cref="SortBoxes"/> with the same arguments would come from,
    /// in the order it would be written (compacted from the first target box). Writes nothing.
    /// Null when this format cannot sort.
    /// </summary>
    IReadOnlyList<(int Box, int Slot)>? PreviewSortOrder(SortCriteria criteria, IReadOnlyList<int>? boxes = null, bool reverse = false) => null;

    /// <summary>Applies an instruction ("Prop=Value", $suggest/$rand/$shiny) to every non-empty
    /// slot in the given boxes (null = all boxes; -1 = the party). Returns how many mons were touched.</summary>
    int BatchApply(IReadOnlyList<string> instructions, IReadOnlyList<int>? boxes = null);

    /// <summary>Applies batch instructions to an explicit slot list (box -1 = the party);
    /// empty and out-of-range slots are skipped. Returns how many mons were touched.</summary>
    int BatchApplySlots(IReadOnlyList<(int Box, int Slot)> slots, IReadOnlyList<string> instructions);

    /// <summary>Batch instructions run on copies by a session with its own records (no legality is
    /// judged); null when the stock rehearsal (<c>IMonInfoService.DryRunBatch</c>) applies.</summary>
    BatchDryRun? RehearseBatch(IReadOnlyList<string> instructions, IReadOnlyList<int>? boxes = null, IReadOnlyList<(int Box, int Slot)>? slots = null) => null;

    /// <summary>Whether this session implements the box-level bulk tools (sort, batch
    /// editor, battle prep). Romhack sessions refuse them; the UI hides those entries.</summary>
    bool SupportsBoxTools { get; }

    /// <summary>Display name of a box (wallpaper names like HEAL, FOREST); "BOX" default.</summary>
    string GetBoxName(int box);

    /// <summary>Whether <see cref="SwapBoxes"/> and <see cref="DeleteBox"/> work on this save;
    /// most ROM hack sessions refuse them, and the box manager then offers neither.</summary>
    bool CanArrangeBoxes => true;

    /// <summary>Swaps two boxes' entire contents (order management: box 1 with box 2).</summary>
    void SwapBoxes(int a, int b);

    /// <summary>Deletes a box by merging: its mons move to the first box with room (or are
    /// released when the storage is full). Box order closes the gap. Gen1-8 fixed-storage
    /// formats fall back to clearing the box instead.</summary>
    void DeleteBox(int box);

    /// <summary>Deletes the box outright (mon loss possible) - the explicit destructive path.</summary>
    void ClearBox(int box);

    /// <summary>Imports a .pk* file's bytes into the slot; false if the bytes are not a compatible entity.</summary>
    /// <remarks><paramref name="format"/>: the bytes' exact entity format when known (a bank
    /// entry's <see cref="BankEntryInfo.Format"/>, <see cref="SlotExport.Format"/>); null reads
    /// them by PKHeX's heuristics with this save as the preferred context.</remarks>
    bool ImportSlot(int box, int slot, byte[] fileBytes, string? format = null);

    // ── Trainer card ──
    TrainerInfo GetTrainer();

    /// <summary>The gym badges the save records, or null where the game keeps none PKForge can read.</summary>
    SaveBadges? GetBadges() => null;

    /// <summary>Every Pokémon in the party and boxes, as the game journal follows it; empty where PKForge cannot tell one from another.</summary>
    IReadOnlyList<JournalMon> GetJournalRoster() => [];
    void SetTrainer(TrainerInfo trainer);
    /// <summary>Makes a Pokémon owned by the current save or a named trainer profile.
    /// Fixed-OT encounters are refused and the edit is committed only when it remains legal.</summary>
    GenerationOutcome MakeMine(int box, int slot, TrainerProfile? profile = null);

    // ── Trainer statistics: playtime and currency counters ──
    /// <summary>Playtime, Battle Points, and coins with per-field support flags and
    /// storage maxima; the UI only offers what the open format actually keeps.
    /// Money stays on <see cref="TrainerInfo"/>, the identity surface that already writes it.</summary>
    TrainerStats GetTrainerStats();
    /// <summary>Partial mutation: only non-null fields apply, each clamped to the
    /// format's storage maximum. Unsupported fields are ignored.</summary>
    void SetTrainerStats(TrainerStatsEdit edit);

    // ── Pokédex ──
    DexProgress GetDexProgress();

    // ── Bag ──
    IReadOnlyList<BagPouch> GetBag();
    /// <summary>Item ids the pouch may legally contain (for the add-item picker).</summary>
    IReadOnlyList<int> GetPouchLegalItems(string pouchName);
    /// <summary>Sets an item's count in a pouch (0 removes; adds when absent), clamped
    /// to that game's per-item limit. Returns the count actually stored.</summary>
    int SetItemCount(string pouchName, int itemId, int count);

    // ── Game-specific inventories ──
    /// <summary>Poké Pelago's 15 Poké Bean counters (SM/USUM); empty for every other format.</summary>
    IReadOnlyList<CountedEntry> GetPokeBeans();
    /// <summary>Sets a Poké Bean counter, clamped to the game's 0-255 range.</summary>
    int SetPokeBeanCount(int index, int count);

    // ── Grand Underground (BDSP / Luminescent) ──
    /// <summary>Grand Underground spheres, treasures, statues, and pedestals. Empty outside BDSP-based saves.</summary>
    IReadOnlyList<UndergroundItem> GetGrandUndergroundItems();
    /// <summary>Sets one Grand Underground item's count, clamped to its game-defined stack maximum.</summary>
    int SetGrandUndergroundItemCount(int itemId, int count);

    // ── Day Care / Nursery ──
    /// <summary>Deposited Pokémon and egg availability for formats with a supported Day Care or Nursery.</summary>
    DaycareInfo GetDaycare();
    /// <summary>Withdraws a deposited Pokémon to the first empty PC box slot. No egg or RNG state is changed.</summary>
    DaycareWithdrawal WithdrawDaycareToFirstEmptyBox(int facility, int slot);

    // ── Fashion ──
    /// <summary>Whether this save supports PKForge's legal wardrobe-unlock action.</summary>
    bool SupportsLegalFashionUnlock { get; }
    /// <summary>Unlocks only clothing the current game/version can legitimately own.</summary>
    void UnlockAllLegalFashion();
    /// <summary>Whether this save has the X/Y Style value (Lumiose boutique and restaurant access).</summary>
    bool SupportsStylePoints { get; }
    int GetStylePoints();
    void SetStylePoints(int value);

    // ── Mystery Gift inbox ──
    /// <summary>Cards and received-gift records stored by the save. This surface is read-only.</summary>
    MysteryGiftInbox GetMysteryGiftInbox();

    // ── Trainer records ──
    /// <summary>Read-only trainer-stat records for formats exposing a stable PKHeX record table.</summary>
    TrainerRecordsInfo GetTrainerRecords();

    // ── Met / origin (the identity block behind legality) ──
    MetInfo GetMetInfo(int box, int slot);
    void ApplyMetEdit(int box, int slot, MetEdit edit);
    /// <summary>Location names valid for this mon's origin game (met, or egg-hatch when <paramref name="egg"/>).</summary>
    IReadOnlyList<NamedChoice> GetLocationChoices(int box, int slot, bool egg);
    /// <summary>Origin games this mon could carry.</summary>
    IReadOnlyList<NamedChoice> GetVersionChoices();
    /// <summary>Languages valid for this mon's generation.</summary>
    IReadOnlyList<NamedChoice> GetLanguageChoices(int box, int slot);

    // ── Potential: Tera type, Hyper Training, ability slot (gen-gated) ──
    PotentialInfo GetPotential(int box, int slot);
    void ApplyPotentialEdit(int box, int slot, PotentialEdit edit);
    /// <summary>Tera type choices (0-17 elemental, 99 Stellar), for the picker.</summary>
    IReadOnlyList<NamedChoice> GetTeraTypeChoices();

    // ── Move details: PP, PP Ups, and relearn slots ──
    MoveDetails GetMoveDetails(int box, int slot);
    void ApplyMoveDetails(int box, int slot, MoveDetailsEdit edit);

    // ── Legends: Arceus Move Shop ──
    /// <summary>Purchased and mastered Move Shop entries for a PLA Pokémon; unsupported formats return no entries.</summary>
    MoveShopInfo GetMoveShop(int box, int slot);
    /// <summary>Updates one species-permitted PLA Move Shop entry.</summary>
    void ApplyMoveShopEdit(int box, int slot, MoveShopEdit edit);

    // ── Cosmetics: format-gated visual, care, and display metadata ──
    CosmeticInfo GetCosmetics(int box, int slot);
    void ApplyCosmeticEdit(int box, int slot, CosmeticEdit edit);

    // ── Awards: Pokérus, ribbons, and marks ──
    PokerusInfo GetPokerus(int box, int slot);
    void SetPokerus(int box, int slot, PokerusStatus status);
    IReadOnlyList<RibbonEntry> GetRibbons(int box, int slot);
    /// <summary>False when <see cref="GetRibbons"/> is empty because this ROM hack's ribbons aren't read, not because there are none.</summary>
    bool KeepsRibbons => true;
    /// <summary>Sets a boolean ribbon/mark to 0 or 1, or a counted ribbon to its format-specific range.</summary>
    void SetRibbon(int box, int slot, string id, int value);
    /// <summary>The ribbon or mark currently shown as this Pokémon's title in supported Gen 8+ formats.</summary>
    AffixedRibbonInfo GetAffixedRibbon(int box, int slot);
    /// <summary>Selects an already-owned ribbon/mark as the Pokémon's title; use -1 to clear it.</summary>
    void SetAffixedRibbon(int box, int slot, int ribbonIndex);
    /// <summary>The most of each ribbon this Pokémon can legally have; empty when the save has no legality analysis.</summary>
    IReadOnlyDictionary<string, int> GetObtainableRibbonMaxima(int box, int slot) => new Dictionary<string, int>();
    /// <summary>Awards every obtainable ribbon (see <see cref="GetObtainableRibbonMaxima"/>)
    /// in place. Returns how many ribbon values changed.</summary>
    int AwardAllObtainableRibbons(int box, int slot);
    /// <summary>Removes every ribbon and mark the Pokémon's legality does not require (an event's
    /// own ribbon stays), skipping read-only totals. Returns how many ribbon values changed.</summary>
    int RemoveAllRibbons(int box, int slot) => 0;

    /// <summary>Whether offline legality analysis covers this save: stock engine formats
    /// yes; romhack sessions have no legality tables, so their surfaces skip the flows.</summary>
    bool SupportsLegalityAnalysis { get; }

    // ── Pokémon Compass (S/V romhack) ──
    /// <summary>True when the open save carries Compass-only blocks (the romhack's marker).</summary>
    bool SupportsCompassSettings { get; }
    /// <summary>Editable Compass settings with their confirmed value tables; empty on vanilla saves.</summary>
    IReadOnlyList<CompassSetting> GetCompassSettings();

    /// <summary>Applies a choice index to a setting in-session; commit through the usual safe write.</summary>
    bool SetCompassSetting(string id, int choiceIndex);

    // ── Encounter cards: every legal way to obtain a species line ──
    /// <summary>Every way this species line can legally be obtained in the open game,
    /// including pre-evolution encounters (Raichu via Pichu). Species-first on purpose:
    /// the question is asked about Pokémon you do not have yet. Read-only; the save is
    /// never mutated. Unsupported formats return an empty list.</summary>
    IReadOnlyList<EncounterCard> GetEncounterCards(int species, int form);

    /// <summary>Builds a legal Pokémon from one encounter card and places it in the
    /// target slot (which must be empty). Nothing is read from or written to any other
    /// slot.</summary>
    GenerationOutcome PlaceEncounter(int species, int form, int cardIndex, int targetBox, int targetSlot);
}

/// <summary>One Pokémon Compass setting: its choices (display labels) and the current one.</summary>
public sealed record CompassSetting(string Id, string Name, string[] Choices, int Selected);

/// <summary>A pick-list entry the engine hands the UI: stable id + display name.</summary>
public sealed record NamedChoice(int Id, string Name);

/// <summary>The met / origin block of one Pokémon. Dates are "yyyy-MM-dd" or empty when unset.</summary>
public sealed record MetInfo(
    int MetLocation, string MetLocationName, int MetLevel, string MetDate, bool SupportsMetDate,
    bool IsEgg, int EggLocation, string EggLocationName, string EggDate, bool SupportsEggDate,
    int Version, string VersionName, int Language, string LanguageName,
    bool Fateful, int TID, int SID,
    bool WasEgg = false, bool SupportsWasEgg = false, bool SixDigitIds = false)
{
    public TrainerIds Ids => new(TID, SID, SixDigitIds);
}

/// <summary>A partial met/origin mutation; only non-null fields apply. Dates: null = no change, "" = clear.
/// TID and SID are the 16-bit halves, as in <see cref="TrainerIds"/>.</summary>
public sealed record MetEdit(
    int? MetLocation = null,
    int? MetLevel = null,
    string? MetDate = null,
    bool? IsEgg = null,
    int? EggLocation = null,
    string? EggDate = null,
    int? Version = null,
    int? Language = null,
    bool? Fateful = null,
    int? TID = null,
    int? SID = null,
    bool? WasEgg = null);

/// <summary>
/// The potential block of one Pokémon: Tera type (Gen IX), Hyper Training (Gen VII+),
/// and ability slot (ability capsule / patch semantics). Each surface is reported as
/// unsupported when the mon's format cannot carry it, so the UI only shows what applies.
/// HyperTrained uses the app's stat order: HP, Atk, Def, SpA, SpD, Spe.
/// </summary>
public sealed record PotentialInfo(
    bool SupportsTera,
    int TeraType,
    string TeraTypeName,
    string TeraTypeOriginalName,
    bool TeraLocked,
    bool SupportsHyperTrain,
    IReadOnlyList<bool> HyperTrained,
    bool SupportsAbilitySlot,
    int AbilitySlot,
    IReadOnlyList<NamedChoice> AbilitySlots,
    bool SupportsAwakening,
    IReadOnlyList<int> Awakening,
    bool SupportsGanbaru,
    IReadOnlyList<int> Ganbaru,
    IReadOnlyList<int> GanbaruMaximums);

/// <summary>A partial potential mutation; only non-null fields apply.</summary>
public sealed record PotentialEdit(
    int? TeraType = null,
    IReadOnlyList<bool>? HyperTrained = null,
    int? AbilitySlot = null,
    IReadOnlyList<int>? Awakening = null,
    IReadOnlyList<int>? Ganbaru = null);

public sealed record MoveSlotDetail(int Move, int PP, int MaxPP, int PPUps);
public sealed record MoveDetails(IReadOnlyList<MoveSlotDetail> Moves, bool SupportsRelearn, IReadOnlyList<int> RelearnMoves);
public sealed record MoveDetailsEdit(IReadOnlyList<int>? PP = null, IReadOnlyList<int>? PPUps = null, IReadOnlyList<int>? RelearnMoves = null);

/// <summary>Format-gated Day Care / Nursery data. The game owns breeding and egg state; PKForge only displays it.</summary>
public sealed record DaycareInfo(bool Supported, IReadOnlyList<DaycareFacility> Facilities);
public sealed record DaycareFacility(string Name, bool EggAvailable, IReadOnlyList<DaycareSlot> Slots);
public sealed record DaycareSlot(int Index, bool Occupied, string SpeciesName, string Nickname, int Level, uint? Experience,
    int Species = 0, int Form = 0, bool Shiny = false);
/// <summary>Destination of a successful Day Care withdrawal.</summary>
public sealed record DaycareWithdrawal(int Box, int Slot, string SpeciesName);

/// <summary>Read-only Mystery Gift card storage exposed by formats PKHeX can describe safely.</summary>
public sealed record MysteryGiftInbox(bool Supported, IReadOnlyList<MysteryGiftCard> Cards);

/// <summary>One non-empty in-save Mystery Gift card or received-record entry.</summary>
public sealed record MysteryGiftCard(
    int Slot,
    int CardId,
    string Title,
    string Type,
    bool IsEntity,
    int Species,
    int Level,
    bool GiftUsed,
    bool IsReceivedRecord);

public sealed record TrainerRecordEntry(int Index, int Value, int Maximum);
public sealed record TrainerRecordsInfo(bool Supported, IReadOnlyList<TrainerRecordEntry> Records);

/// <summary>One Move Shop offering that the species can learn in Legends: Arceus.</summary>
public sealed record MoveShopEntry(int Index, int Move, bool Purchased, bool Mastered);
public sealed record MoveShopInfo(bool Supported, IReadOnlyList<MoveShopEntry> Entries);
/// <summary>Partial edit of one PLA Move Shop flag pair. Null leaves that flag unchanged.</summary>
public sealed record MoveShopEdit(int Index, bool? Purchased = null, bool? Mastered = null);

/// <summary>One player-applied box marking. Values are off/on in Gen 3-6 and
/// off/blue/pink in Gen 7 onward.</summary>
public sealed record CosmeticMarking(string Name, int Value, int MaxValue);

/// <summary>The six visual contest attributes: Cool, Beauty, Cute, Smart, Tough, and Sheen.</summary>
public sealed record CosmeticInfo(
    IReadOnlyList<CosmeticMarking> Markings,
    IReadOnlyList<int> ContestStats,
    bool SupportsSize, int HeightScalar, int WeightScalar, bool SupportsScale, int Scale,
    bool SupportsAffection, int OriginalTrainerAffection, int HandlingTrainerAffection,
    bool SupportsFullnessEnjoyment, int Fullness, int Enjoyment,
    bool SupportsFavorite, bool IsFavorite,
    bool SupportsDynamax, int DynamaxLevel, bool CanGigantamax,
    bool SupportsAlpha, bool IsAlpha,
    bool SupportsSociability, uint Sociability);

/// <summary>A partial cosmetic mutation. Only fields supported by the stored format are written.</summary>
public sealed record CosmeticEdit(
    IReadOnlyList<int>? Markings = null,
    IReadOnlyList<int>? ContestStats = null,
    int? HeightScalar = null,
    int? WeightScalar = null,
    int? Scale = null,
    int? OriginalTrainerAffection = null,
    int? HandlingTrainerAffection = null,
    int? Fullness = null,
    int? Enjoyment = null,
    bool? IsFavorite = null,
    int? DynamaxLevel = null,
    bool? CanGigantamax = null,
    bool? IsAlpha = null,
    uint? Sociability = null);

/// <summary>Pokérus lifecycle stored by games that support the mechanic.</summary>
public enum PokerusStatus
{
    Susceptible,
    Infectious,
    Cured,
}

public sealed record PokerusInfo(
    bool Supported,
    PokerusStatus Status,
    int Strain,
    int Days);

/// <summary>A format-supported ribbon, mark, or counted legacy ribbon. A read-only entry is a
/// total the format derives from other ribbons (Gen 3's contest and battle memory counts): it is
/// shown for information and never edited.</summary>
public sealed record RibbonEntry(
    string Id,
    string Name,
    int Value,
    int MaxValue,
    bool IsMark,
    bool IsReadOnly = false)
{
    /// <summary>
    /// The name of a ribbon's art, as PKHeX names its sprites: Gen 3's contest counts by rank
    /// (G3Cool, G3CoolSuper…), a full memory count by its "2" art.
    /// </summary>
    public static string ArtName(string id, int maxValue = 1, int value = 0)
    {
        var name = id.Replace("CountG3", "G3", StringComparison.Ordinal).ToLowerInvariant();
        if (maxValue == 4)
            return name + value switch { 2 => "super", 3 => "hyper", 4 => "master", _ => "" };
        return maxValue > 1 && value >= maxValue ? name + "2" : name;
    }
}

/// <summary>A Gen 8+ title selection. Choices contains only ribbons and marks the Pokémon owns.</summary>
public sealed record AffixedRibbonInfo(
    bool Supported,
    int SelectedIndex,
    string SelectedName,
    IReadOnlyList<NamedChoice> Choices);

/// <summary>
/// The engine's own display-name tables (indexed by id), so the UI always speaks
/// names and never asks the user for raw ids.
/// </summary>
public interface IGameDataService
{
    IReadOnlyList<string> SpeciesNames { get; }
    IReadOnlyList<string> MoveNames { get; }
    IReadOnlyList<string> ItemNames { get; }
    IReadOnlyList<string> AbilityNames { get; }
    IReadOnlyList<string> NatureNames { get; }
    IReadOnlyList<string> BallNames { get; }
    /// <summary>Form facts per species id (index 0 unused), derived from the modern form tables.</summary>
    IReadOnlyList<SpeciesFormFlags> FormFlags { get; }
}

/// <summary>What kinds of alternate faces a species has (mega, g-max, regional, any).</summary>
public sealed record SpeciesFormFlags(bool HasForms, bool Mega, bool Gigantamax, bool Regional);

/// <summary>Runs offline legality analysis through the pinned engine.</summary>
public interface ILegalityService
{
    LegalityReport Analyze(ISaveEngineSession session, int box, int slot);

    /// <summary>One verdict per occupied slot across the party and every box, with the
    /// full PKHeX report retained for drill-in. CPU-heavy; callers run it off-thread.</summary>
    IReadOnlyList<SlotLegality> Sweep(ISaveEngineSession session,
        Action<int, int>? onProgress = null, CancellationToken cancellationToken = default);
}

/// <summary>
/// Offline legal-Pokémon factory (Auto Legality Mod in-process): generates a legal mon
/// into a slot from a structured request or a pasted Showdown set, and repairs
/// illegal mons in place. All mutations stay in the session until safely written.
/// </summary>
public interface ILegalizerService
{
    GenerationOutcome Generate(ISaveEngineSession session, int box, int slot, GenerationRequest request);
    /// <param name="allowUnsupportedSpecies">HaX mode: build species beyond the save's
    /// table directly, without legality and without guarantees.</param>
    GenerationOutcome GenerateFromShowdown(ISaveEngineSession session, int box, int slot, string showdownText, bool allowUnsupportedSpecies = false);
    GenerationOutcome LegalizeSlot(ISaveEngineSession session, int box, int slot);
    /// <summary>Legalizes every given slot (box -1 = the party) in one mutation: legal
    /// and empty slots are skipped. Progress reports (done, total) as slots are examined.</summary>
    GenerationOutcome LegalizeSlots(ISaveEngineSession session, IReadOnlyList<(int Box, int Slot)> slots,
        Action<int, int>? onProgress = null, CancellationToken cancellationToken = default);

    /// <summary>Fills the PC from box 0 slot 0 with a legal living dex (overwrites; caller confirms + backs up).</summary>
    GenerationOutcome FillLivingDex(ISaveEngineSession session, byte[] compressedBundle, Action<int, int>? onProgress = null, CancellationToken cancellationToken = default);

    /// <summary>Generates a legal mon as raw bytes + facts, without touching the save (bank deposits).</summary>
    GeneratedEntity? GenerateData(ISaveEngineSession session, GenerationRequest request);

    /// <inheritdoc cref="GenerateData(ISaveEngineSession, GenerationRequest)"/>
    GeneratedEntity? GenerateDataFromShowdown(ISaveEngineSession session, string showdownText, bool allowUnsupportedSpecies = false);

    /// <summary>The same, with what is said when it could not be made.</summary>
    GeneratedEntity? GenerateData(ISaveEngineSession session, GenerationRequest request, out GenerationOutcome outcome);

    /// <inheritdoc cref="GenerateData(ISaveEngineSession, GenerationRequest, out GenerationOutcome)"/>
    GeneratedEntity? GenerateDataFromShowdown(ISaveEngineSession session, string showdownText, bool allowUnsupportedSpecies, out GenerationOutcome outcome);

    /// <summary>Why what was asked could not be made, when that can be told; null when nothing asked explains it.</summary>
    GenerationRefusal? WhyNot(ISaveEngineSession session, GenerationRequest request) => null;

    /// <summary>What a pasted set asks for, as this game reads it; null when it names no Pokémon.</summary>
    AskedSet? ReadSet(ISaveEngineSession session, string showdownText) => null;

    /// <summary>Generates legal mons for the requested species into the first empty PC slots.</summary>
    GenerationOutcome FillSpecies(ISaveEngineSession session, IReadOnlyList<int> species, Action<int, int>? onProgress = null, CancellationToken cancellationToken = default);

    /// <summary>Generates hatchable eggs for the requested species into the first empty PC slots.</summary>
    GenerationOutcome GenerateEggs(ISaveEngineSession session, IReadOnlyList<int> species, EggOptions options, Action<int, int>? onProgress = null, CancellationToken cancellationToken = default);
}

public sealed record GeneratedEntity(byte[] Data, BankEntryInfo Info);

/// <summary>Why a Pokémon could not be made.</summary>
/// <param name="Choice">The one choice that stops it; null when it is not one alone.</param>
/// <param name="Message">Said after the Pokémon's name.</param>
public sealed record GenerationRefusal(BirthChoice? Choice, string Message)
{
    /// <summary>What a creation that was given up on says: nothing asked is to blame.</summary>
    public const string TookTooLong = "This took too long and was stopped.";
}

/// <summary>What a pasted set asks for; null where it leaves the choice open.</summary>
/// <param name="Level">Showdown's own, 100, when the set has no level line (<paramref name="SaysLevel"/>).</param>
public sealed record AskedSet(int Species, int Form, bool Shiny, int Level, int? Nature, int? Ability, int Item, IReadOnlyList<int> Moves, string? Ball,
    bool SaysLevel = true, bool Gigantamax = false)
{
    /// <summary>What it settles.</summary>
    public IReadOnlySet<BirthChoice> Settled
    {
        get
        {
            var set = new HashSet<BirthChoice> { BirthChoice.Level };
            if (Nature is not null) set.Add(BirthChoice.Nature);
            if (Ability is not null) set.Add(BirthChoice.Ability);
            if (Item > 0) set.Add(BirthChoice.Item);
            if (Moves.Count > 0) set.Add(BirthChoice.Moves);
            if (Ball is not null) set.Add(BirthChoice.Ball);
            return set;
        }
    }
}

/// <summary>
/// The offline Mystery Gift archive: every real event distribution the engine knows,
/// filtered to what the open save can receive.
/// </summary>
public interface IEventDatabaseService
{
    IReadOnlyList<EventGift> GetGifts(ISaveEngineSession session);
    GenerationOutcome Receive(ISaveEngineSession session, int giftId, int box, int slot);
    /// <summary>Delivers an item card's items into the open save's bag.</summary>
    GenerationOutcome ReceiveItems(ISaveEngineSession session, int giftId);
    /// <summary>The card itself as a gift file (.pcd/.pgf/.wc6...), or null when unknown.</summary>
    SlotExport? ExportCard(ISaveEngineSession session, int giftId);
    /// <summary>The Pokémon the card delivers, converted for the open save's trainer, as
    /// decrypted party bytes (.pk file / Bank deposit); null for item cards.</summary>
    SlotExport? ExportEntity(ISaveEngineSession session, int giftId);
    /// <summary>The open save's identity for the gallery's compatibility filter and
    /// injected-history keys; null when the session is not an engine save (compatibility
    /// then can never apply and browsing stays unchanged).</summary>
    EventGiftSaveProfile? GetSaveProfile(ISaveEngineSession session);
    /// <summary>Blank saves of a generation's games with the open save's trainer, for its cards to be read from and made for.</summary>
    IReadOnlyList<ISaveEngineSession> StandIns(ISaveEngineSession session, int generation) => [];
}

/// <summary>One distributable wondercard. Id is the receive index into the open save's
/// card table (unstable); CardId is the distribution's own card number. Language is the
/// card's language restriction (0 = distributed in every language) and Year comes from the
/// card date when the format carries one - the facts the gallery filters and the
/// injected-history ledger key on.</summary>
public sealed record EventGift(
    int Id, string Title, string Header, int Species, int Level, bool Shiny,
    int CardId, int Generation, int Language, int? Year,
    EventGiftKind Kind = EventGiftKind.Pokemon, EventGiftDetails? Details = null);

/// <summary>What a card delivers: a Pokémon into a box, or items into the bag (or a mission: see <see cref="EventGiftDetails.Opens"/>).</summary>
public enum EventGiftKind { Pokemon, Item }

/// <summary>One bag item a card delivers.</summary>
public sealed record EventGiftItem(int ItemId, string Name, int Quantity);

/// <summary>
/// The printed facts of a card, already resolved to English names by the engine: what the
/// album shows (OT/ID, ball, held item, moves, met location, date) and where the card came
/// from (its gallery file, when the archive supplied it). Every field has a neutral default
/// so a sparse card still renders.
/// </summary>
public sealed record EventGiftDetails
{
    public int Form { get; init; }
    public bool IsEgg { get; init; }
    public int Ball { get; init; }
    public string BallName { get; init; } = "";
    public int HeldItem { get; init; }
    public string HeldItemName { get; init; } = "";
    public IReadOnlyList<string> Moves { get; init; } = [];
    /// <summary>The same moves as ids, for their type, power and accuracy.</summary>
    public IReadOnlyList<int> MoveIds { get; init; } = [];
    /// <summary>The nature the card always gives; empty when it is random.</summary>
    public string FixedNature { get; init; } = "";
    /// <summary>The ability the card always gives; empty when the receiving roll decides.</summary>
    public string FixedAbility { get; init; } = "";
    /// <summary>How many IVs the card guarantees at 31.</summary>
    public int PerfectIvs { get; init; }
    /// <summary>Card OT; empty when the receiving trainer becomes the OT.</summary>
    public string OriginalTrainer { get; init; } = "";
    /// <summary>Card ID as the games print it; empty when the receiving trainer's ID is used.</summary>
    public string TrainerId { get; init; } = "";
    public string MetLocation { get; init; } = "";
    public DateOnly? Date { get; init; }
    /// <summary>The gallery path the card was loaded from (event name, language, region).</summary>
    public string? SourceFile { get; init; }
    /// <summary>The card format, e.g. "PCD" or "WC7".</summary>
    public string Format { get; init; } = "";
    public IReadOnlyList<EventGiftItem> Items { get; init; } = [];
    /// <summary>What the card opens in the game ("Mewtwo's mission"), on top of its items; empty for a plain gift.</summary>
    public string Opens { get; init; } = "";
}

/// <summary>What the user asked for; null fields mean "let the legalizer decide".
/// <paramref name="Ivs"/> and <paramref name="AddRibbons"/> left null follow the app's
/// generator settings (<see cref="IGenerationOwnershipSettings"/>).</summary>
public sealed record GenerationRequest(
    int Species,
    int? Level,
    bool Shiny,
    int? Nature,
    int? Ability,
    int? Ball,
    IReadOnlyList<int>? Moves,
    int Form = 0,
    bool AllowUnsupportedSpecies = false,
    GeneratedIvMode? Ivs = null,
    bool? AddRibbons = null,
    CreatableForm? Look = null);

/// <summary>How a created Pokémon's IVs are chosen. Whatever the mode, an encounter that fixes
/// its IVs, or guarantees some perfect ones, keeps them: the Pokémon always stays legal.</summary>
public enum GeneratedIvMode
{
    /// <summary>31 everywhere the encounter allows it (Auto-Legality's default).</summary>
    Perfect,
    /// <summary>Rolled at random within what the encounter allows.</summary>
    Random,
    /// <summary>As low as the encounter allows: 0, except the perfect IVs it guarantees.</summary>
    LegalMinimum,
}

/// <param name="Searched">It was looked for and nothing was found: only then can what was asked be to blame
/// (see <see cref="ILegalizerService.WhyNot"/>). Any other refusal says exactly what is wrong.</param>
public sealed record GenerationOutcome(bool Success, string Message, bool Searched = false)
{
    /// <summary>All that is said when there is nothing more to tell; a restore point keeps it too (see <see cref="RestoreTales"/>).</summary>
    public const string MadeLegal = "Created, and it's legal.";
}

public sealed record BaseStats(int Hp, int Atk, int Def, int SpA, int SpD, int Spe)
{
    /// <summary>For an empty slot, or a species whose data only its ROM has.</summary>
    public static BaseStats None { get; } = new(0, 0, 0, 0, 0, 0);

    /// <summary>From six values in display order.</summary>
    public static BaseStats Of(IReadOnlyList<int> values) => new(values[0], values[1], values[2], values[3], values[4], values[5]);
}

/// <param name="Format">The exact PKHeX entity type of <paramref name="Data"/> ("PB8", "PK6", ...),
/// so a deposit can record it: same-size formats cannot be told apart from the bytes alone.</param>
public sealed record SlotExport(byte[] Data, string FileName, string? Format = null);

/// <summary>
/// A trainer's ID number and secret ID. Every game stores them as one 32-bit number:
/// <paramref name="Tid"/> and <paramref name="Sid"/> are its 16-bit halves, which is also what games up
/// to Gen 6 show. Since Gen 7 (<paramref name="SixDigits"/>) they show its last six decimal digits as
/// the ID number, and the rest is the secret ID.
/// </summary>
public readonly record struct TrainerIds(int Tid, int Sid, bool SixDigits = false)
{
    private const uint Digits = 1_000_000;

    private uint Whole => (uint)Sid << 16 | (ushort)Tid;

    public int ShownTid => SixDigits ? (int)(Whole % Digits) : Tid;
    public int ShownSid => SixDigits ? (int)(Whole / Digits) : Sid;

    /// <summary>The largest ID number that can go with the current secret ID, and the reverse: the two
    /// together must fit in 32 bits.</summary>
    public int MaxShownTid => !SixDigits ? ushort.MaxValue : ShownSid == uint.MaxValue / Digits ? (int)(uint.MaxValue % Digits) : (int)Digits - 1;
    public int MaxShownSid => !SixDigits ? ushort.MaxValue : (int)(uint.MaxValue / Digits) - (ShownTid > uint.MaxValue % Digits ? 1 : 0);

    public string TidText => ShownTid.ToString(SixDigits ? "000000" : "00000", CultureInfo.InvariantCulture);
    public string SidText => ShownSid.ToString(SixDigits ? "0000" : "00000", CultureInfo.InvariantCulture);

    public TrainerIds WithShownTid(int tid) => From(Math.Clamp(tid, 0, MaxShownTid), ShownSid);
    public TrainerIds WithShownSid(int sid) => From(ShownTid, Math.Clamp(sid, 0, MaxShownSid));

    private TrainerIds From(int tid, int sid)
    {
        if (!SixDigits) return new(tid, sid);
        var whole = (uint)sid * Digits + (uint)tid;
        return new((int)(whole & ushort.MaxValue), (int)(whole >> 16), true);
    }

    public override string ToString() => $"{TidText}/{SidText}";
}

public sealed record TrainerInfo(string Name, int TID, int SID, uint Money, int Gender, bool SixDigitIds = false)
{
    public TrainerIds Ids => new(TID, SID, SixDigitIds);

    public TrainerInfo With(TrainerIds ids) => this with { TID = ids.Tid, SID = ids.Sid };
}

/// <summary>A reusable ownership identity. DisplayName labels the preset and is never written into a save.
/// SixDigitIds is how the game it was saved from shows its IDs.</summary>
public sealed record TrainerProfile(string Id, string DisplayName, string OriginalTrainer, int TID, int SID, int Gender, bool SixDigitIds = false)
{
    [JsonIgnore] public TrainerIds Ids => new(TID, SID, SixDigitIds);
}

/// <summary>Trainer-card counters with per-field support flags and storage maxima.
/// PlayTimeHoursMax is 255 on Gen 1's one-byte counter, 65535 on later formats.
/// Watts are the Pokéwalker's (HeartGold, SoulSilver) or the Wild Area's (Sword, Shield);
/// Festival Coins are Sun/Moon's Festival Plaza; League Points and Blueberry Points are
/// Scarlet/Violet's (the latter only once The Indigo Disk has added its block).</summary>
public sealed record TrainerStats(
    bool SupportsPlayTime, int PlayTimeHours, int PlayTimeMinutes, int PlayTimeHoursMax,
    bool SupportsBP, int BP, int BPMax,
    bool SupportsCoins, int Coins, int CoinsMax,
    bool SupportsWatts = false, int Watts = 0, int WattsMax = 0,
    bool SupportsFestaCoins = false, int FestaCoins = 0, int FestaCoinsMax = 0,
    bool SupportsLeaguePoints = false, int LeaguePoints = 0, int LeaguePointsMax = 0,
    bool SupportsBlueberryPoints = false, int BlueberryPoints = 0, int BlueberryPointsMax = 0);

/// <summary>Partial trainer-stat mutation; only non-null fields apply.</summary>
public sealed record TrainerStatsEdit(
    int? PlayTimeHours = null,
    int? PlayTimeMinutes = null,
    int? BP = null,
    int? Coins = null,
    int? Watts = null,
    int? FestaCoins = null,
    int? LeaguePoints = null,
    int? BlueberryPoints = null);

/// <summary>App-owned generation preferences consumed by the engine without depending on MAUI.</summary>
public interface IGenerationOwnershipSettings
{
    bool UseCurrentTrainerForGeneration { get; }

    /// <summary>ON (the default) lets the legalizer award every ribbon the Pokémon could have
    /// earned; OFF keeps only the ribbons its legality requires (an event's own ribbon).</summary>
    bool AddRibbonsToGenerated => true;

    /// <summary>How created Pokémon get their IVs; perfect by default.</summary>
    GeneratedIvMode GeneratedIvs => GeneratedIvMode.Perfect;
}

public sealed record DexProgress(int Seen, int Caught, int Total);

public sealed record DexEntryState(bool Seen, bool Caught);

public sealed record RngInfo(
    uint Pid,
    uint? EncryptionConstant,
    int Nature,
    bool Shiny,
    bool NatureRerollSupported,
    IReadOnlyList<int> IVs, // HP, Atk, Def, SpA, SpD, Spe
    int Ability,
    int Gender);

public sealed record TrainingCaps(int IvMax, int EvMax);

public sealed record EggOptions(bool MaxIv, bool Shiny);

public sealed record NuzlockeCatch(string Route, int Species, string Name, bool FirstCatch, string? MetDate);

/// <summary>One legal way to obtain a species line in the open game: where, at which
/// levels, and through which method (hatched, caught, traded, or received).</summary>
public sealed record EncounterCard(
    string Kind,
    string Location,
    int LevelMin,
    int LevelMax,
    string GameName,
    string Detail,
    bool ShinyGuaranteed,
    bool ShinyLocked);

/// <summary>One game's answer to "can I get this species here, and how?".</summary>
public sealed record GameEncounterListing(
    string GameName,
    int Generation,
    bool Obtainable,
    IReadOnlyList<EncounterCard> Cards);

/// <summary>
/// "How do I get this?" without an open save: describes every mainline game where a
/// species line can be obtained, using the offline encounter database. Read-only,
/// independent of the currently open save.
/// </summary>
public interface IEncounterLookup
{
    IReadOnlyList<GameEncounterListing> Describe(int species, int form);
}

public sealed record BagPouch(string Name, IReadOnlyList<BagItem> Items);

public sealed record BagItem(int Id, int Count);

/// <summary>A named, game-owned counter such as a Poké Bean stack.</summary>
public sealed record CountedEntry(int Id, string Name, int Count, int MaxCount);

/// <summary>A fixed Grand Underground inventory entry in BDSP-based saves.</summary>
public sealed record UndergroundItem(int Id, string Name, string Type, int Count, int MaxCount);

/// <summary>Common editable fields of one Pokémon entity.</summary>
public enum SortCriteria
{
    /// <summary>National dex number, then form.</summary>
    DexNumber,
    /// <summary>Species display name, A-Z.</summary>
    Alphabetical,
    /// <summary>Current level, strongest first.</summary>
    LevelDesc,
    /// <summary>IV total, best first.</summary>
    IvTotalDesc,
    /// <summary>Primary type (dex type order), then dex number: type-run boxes.</summary>
    Type,
    /// <summary>Met date, oldest team first (nulls last).</summary>
    AgeOldest,
    /// <summary>Shinies first, then dex number.</summary>
    ShinyFirst,
    /// <summary>Original trainer's name A-Z, then trainer ID, then dex number: each trainer's catches together.</summary>
    OriginalTrainer,
}


public sealed record EntityDetail(
    int Box,
    int Slot,
    bool IsEmpty,
    int Species,
    string SpeciesName,
    int Form,
    string Nickname,
    int Level,
    int Nature,
    int Ability,
    int HeldItem,
    int Move1,
    int Move2,
    int Move3,
    int Move4,
    IReadOnlyList<int> IVs, // HP, Atk, Def, SpA, SpD, Spe
    IReadOnlyList<int> EVs, // HP, Atk, Def, SpA, SpD, Spe
    bool IsShiny,
    int Ball,
    string OriginalTrainer,
    IReadOnlyList<int>? Types = null,
    int Gender = 2,
    int Friendship = 0,
    IReadOnlyList<int>? Stats = null,
    int CurrentHp = 0,
    int StatusCondition = 0,
    SpriteTraits Traits = default,
    string? AbilityName = null,
    IReadOnlyList<string?>? MoveNames = null,
    int StatusFormat = 3,
    string? FormName = null)
{
    // FormName: what a ROM hack calls the form, when its own data names it.
    // StatusFormat: the entity format (PKHeX's PKM.Format) that says how StatusCondition is
    // encoded: a bitfield through Gen 4, a single status id from Gen 5 on. The ROM hack engines
    // are all Gen 3/4 records, so the default fits them.
    // AbilityName / MoveNames: what a ROM hack engine calls an ability or move that has no
    // PKHeX id (Ability or MoveN is then 0), or one it cannot decode. Shown read-only in place
    // of the id's name; null where the id says it all.

    /// <summary>The sprite key (gender art, Alcremie sweet, cosplay via <see cref="Traits"/>).</summary>
    public SpriteLook Look => new(Species, Form, IsShiny, Traits);

    /// <summary>The party status condition, decoded for <see cref="StatusFormat"/>.</summary>
    public PartyStatus Status => PartyStatusCodec.Decode(StatusCondition, StatusFormat);
}

/// <summary>A partial entity mutation; only non-null fields are applied.</summary>
public sealed record EntityEdit(
    int? Species = null,
    string? Nickname = null,
    int? Level = null,
    int? Nature = null,
    int? Ability = null,
    int? HeldItem = null,
    int? Move1 = null,
    int? Move2 = null,
    int? Move3 = null,
    int? Move4 = null,
    IReadOnlyList<int>? IVs = null,
    IReadOnlyList<int>? EVs = null,
    bool? IsShiny = null,
    int? Ball = null,
    string? OriginalTrainer = null,
    int? Gender = null,
    int? Friendship = null);

/// <summary>Human-readable legality result for one slot, with its checks grouped by topic.</summary>
public sealed record LegalityReport(bool Valid, IReadOnlyList<string> Lines, IReadOnlyList<LegalityCheck>? Checks = null);

/// <summary>How a legality check came out, worst last.</summary>
public enum LegalityJudgement { Valid, Fishy, Invalid }

/// <summary>
/// One topic of the legality analysis (Encounter, PID / IVs, Moves...): its worst outcome and
/// the reasons behind anything that is not valid.
/// </summary>
public sealed record LegalityCheck(string Name, LegalityJudgement Judgement, IReadOnlyList<string> Reasons);
