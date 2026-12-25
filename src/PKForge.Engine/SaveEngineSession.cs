using PKForge.Domain;
using PKHeX.Core;
using PKHeX.Core.AutoMod;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace PKForge.Engine;

/// <summary>Holds a pinned PKHeX <see cref="SaveFile"/> and exposes entity access without leaking engine types.</summary>
public sealed class SaveEngineSession : ISaveEngineSession
{
    private readonly SaveFile _save;
    static SaveEngineSession() => LegalityRules.Apply();

    private readonly byte[] _originalBytes;
    private readonly string? _displayName;
    private readonly byte[]? _ranchRecord;
    private bool _disposed;

    public SaveEngineSession(ReadOnlyMemory<byte> bytes, string? displayName = null)
    {
        _originalBytes = bytes.ToArray();
        // PKHeX's parser normalizes its input buffer in place (Gen 7 zeroes the MemeCrypto
        // signature block). The baseline every restore point is cut from must stay the
        // pristine file bytes, so the parser gets its own scratch copy.
        if (!SaveParser.TryGetSaveFile(_originalBytes.ToArray(), out var save) || save is null)
            throw SaveParser.NotReadable(_originalBytes);
        _save = save;
        _displayName = displayName;
        SaveParser.ApplyVersionHint(_save, displayName);
    }

    /// <summary>
    /// PKHeX's own save-load step (PKHeX.WinForms: ParseSettings.InitFromSaveFileData): a Game
    /// Boy cartridge save allows the GB-era events (PCNY eggs, Pokémon Stadium gifts), which the
    /// 3DS Virtual Console rules used for every later save exclude. The era is process-wide, so
    /// only the save the player opens sets it, never the other saves a transfer or the Bank
    /// reads. PKHeX's active-trainer handler checks are not taken on: the era flags are set
    /// directly rather than through InitFromSaveFileData, which would publish this save as
    /// the process-wide active trainer, even for an instant. Any legality analysis running
    /// meanwhile on another thread (a box sweep, a preview) would then judge its Pokémon's
    /// current handler against this save and report a false "Invalid Current handler".
    /// </summary>
    public void MakeActive()
    {
        ThrowIfDisposed();
        // Same rules as PKHeX's ParseSettings.InitFromSaveFileData, minus the active trainer.
        ParseSettings.AllowEraCartGB = _save switch
        {
            SAV1 { IsVirtualConsole: true } => false,
            SAV2 { IsVirtualConsole: true } => false,
            { Generation: 1 or 2 } => true,
            _ => false,
        };
        var isVirtual3 = _save is SAV3 { IsVirtualConsole: true };
        // A Switch-era save can hold FR/LG Switch Virtual Console Pokémon that came through HOME (FRX/LGX).
        ParseSettings.AllowEraSwitchGBA = isVirtual3 || _save.Generation >= 8;
        ParseSettings.AllowEraCartGBA = !isVirtual3;
        // PKHeX.WinForms' load step also reads the Gen 3 e-Reader berry for the Enigma Berry check.
        if (_save is SAV3 gen3) EReaderBerrySettings.LoadFrom(gen3);
    }

    /// <summary>The generation a blank session was opened for (the Bank's "create for which era"),
    /// null for a real save or a blank of one exact game.</summary>
    internal int? BlankGeneration { get; init; }

    /// <summary>
    /// Wraps an already-built save (e.g. the throwaway save behind a single bank mon).
    /// We deliberately do NOT serialize it here: a freshly-built blank Gen3/4 save cannot
    /// be written out (SAV3.WriteSectors throws), and a standalone entity session is never
    /// written back to a save file - only its single mon is exported via ExportSlot.
    /// </summary>
    internal SaveEngineSession(SaveFile save, string? displayName, byte[]? ranchRecord = null)
    {
        _save = save;
        _originalBytes = [];
        _displayName = displayName;
        _ranchRecord = ranchRecord;
    }

    /// <summary>The bytes a snapshot was read from, beside it. Nothing here changes once made.</summary>
    private sealed record ReadSlots(byte[] Boxes, byte[] Party, int[] Team, int Partner, SaveSnapshot Snapshot);

    private volatile ReadSlots? _read;

    /// <summary>
    /// The slots as they are now, not as the file had them. Services write straight into the save, so no
    /// write can be relied on to announce itself: the slots' own bytes are compared with those the last
    /// snapshot was read from, and only the ones that differ are read again.
    /// </summary>
    public SaveSnapshot Snapshot
    {
        get
        {
            var letsGo = _save as SAV7b;
            int[] team = letsGo is null ? [] : LetsGoStorage.Team(letsGo).ToArray();
            var partner = letsGo is null ? -1 : LetsGoStorage.PartnerIndex(letsGo);
            var (perBox, stored) = (_save.BoxSlotCount, _save.BoxCount * _save.BoxSlotCount);
            if (!TryGetStorage(out var boxes, out var party, out var width) || Array.Exists(team, at => (uint)at >= (uint)stored))
                return BuildSnapshot();
            // Let's Go's party is numbers pointing into the boxes: it has no bytes of its own.
            var (members, partyWidth) = (letsGo is null ? SaveParser.PartySlots(_save) : 0, _save.SIZE_PARTY);

            // Each row of Let's Go says whether it is in the team: when that changes, they are all read again.
            var last = _read is { } read && read.Partner == partner && read.Team.AsSpan().SequenceEqual(team) ? read : null;
            var same = last is not null && last.Party.Length == members * partyWidth;
            for (var i = 0; same && i < stored; i++)
                same = boxes.Slice(_save.GetBoxSlotOffset(i / perBox, i % perBox), width).SequenceEqual(last!.Boxes.AsSpan(i * width, width));
            for (var i = 0; same && i < members; i++)
                same = party.Slice(_save.GetPartyOffset(i), partyWidth).SequenceEqual(last!.Party.AsSpan(i * partyWidth, partyWidth));
            if (same) return last!.Snapshot;

            // A row is read from the copy kept, never from the save: written to meanwhile, the two would not agree.
            var (boxBytes, partyBytes) = (new byte[stored * width], new byte[members * partyWidth]);
            var rows = new List<SlotSummary>(stored + 6);
            for (var i = 0; i < stored; i++)
            {
                var record = boxBytes.AsSpan(i * width, width);
                boxes.Slice(_save.GetBoxSlotOffset(i / perBox, i % perBox), width).CopyTo(record);
                rows.Add(last is not null && record.SequenceEqual(last.Boxes.AsSpan(i * width, width)) ? last.Snapshot.Slots[i]
                    : BoxRow(i / perBox, i % perBox, _save.GetDecryptedPKM(record.ToArray()), team, partner));
            }
            for (var i = 0; i < members; i++)
            {
                var record = partyBytes.AsSpan(i * partyWidth, partyWidth);
                party.Slice(_save.GetPartyOffset(i), partyWidth).CopyTo(record);
                rows.Add(PartyRow(i, _save.GetPartySlot(record), team, partner));
            }
            for (var i = 0; i < team.Length; i++)
                rows.Add(PartyRow(i, _save.GetDecryptedPKM(boxBytes.AsSpan(team[i] * width, width).ToArray()), team, partner));
            _read = new ReadSlots(boxBytes, partyBytes, team, partner, SnapshotOf(rows));
            return _read.Snapshot;
        }
    }

    /// <summary>
    /// Where the slots stand, for the saves whose rows are made of those bytes alone, and how many bytes of a
    /// box slot PKHeX reads. False for the others (the Game Boy, GameCube and Wii saves): small, and read each time.
    /// </summary>
    private bool TryGetStorage(out ReadOnlySpan<byte> boxes, out ReadOnlySpan<byte> party, out int width)
    {
        // Let's Go, Sword and Shield, BDSP, Scarlet and Violet and Legends: Z-A keep the party's stats in the boxes too.
        width = _save is SAV7b or SAV8SWSH or SAV8BS or SAV9SV or SAV9ZA ? _save.SIZE_PARTY : _save.SIZE_STORED;
        switch (_save)
        {
            case SAV9ZA za: boxes = za.BoxInfo.Data; party = za.PartyInfo.Data; return true;
            case SAV9SV sv: boxes = sv.BoxInfo.Data; party = sv.PartyInfo.Data; return true;
            case SAV8LA la: boxes = la.BoxInfo.Data; party = la.PartyInfo.Data; return true;
            case SAV8SWSH swsh: boxes = swsh.BoxInfo.Data; party = swsh.PartyInfo.Data; return true;
            case SAV8BS bs: boxes = bs.Data; party = bs.PartyInfo.Data; return true;
            case SAV7b or SAV7 or SAV6XY or SAV6AO or SAV5: boxes = party = _save.Data; return true;
            case SAV4 gen4: boxes = StorageOf(gen4).Span; party = gen4.General; return true;
            case SAV3 gen3: boxes = gen3.Storage; party = gen3.LargeBlock.PartyBuffer; return true;
            default: boxes = party = default; return false;
        }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "StorageBuffer")]
    private static extern ref readonly Memory<byte> StorageOf(SAV4 save);

    internal PKM GetEntity(int box, int slot)
    {
        ThrowIfDisposed();
        ValidateCoordinates(box, slot);
        return GetEntityCore(box, slot);
    }

    /// <summary>Writes one slot for a sibling service (eggs); <paramref name="registerDex"/> marks
    /// the species seen and caught, as the game does when an egg hatches. Surgical otherwise.</summary>
    internal void SetEntity(int box, int slot, PKM pk, bool registerDex = false)
    {
        ThrowIfDisposed();
        ValidateCoordinates(box, slot);
        var settings = registerDex ? ImportReceived : ImportNone;
        if (box == -1) _save.SetPartySlotAtIndex(pk, slot, settings);
        else _save.SetBoxSlotAtIndex(pk, box, slot, settings);
    }

    /// <summary>Box -1 addresses the party (0-5, compact like the games).</summary>
    private PKM GetEntityCore(int box, int slot)
        => box != -1 ? _save.GetBoxSlotAtIndex(box, slot)
            // A free place of Let's Go's party points nowhere, and reading there throws.
            : _save is SAV7b && slot >= _save.PartyCount ? _save.BlankPKM : _save.GetPartySlotAtIndex(slot);

    private void SetEntityCore(int box, int slot, PKM pk, EntityImportSettings? settings = null)
    {
        if (box == -1) _save.SetPartySlotAtIndex(pk, slot, settings ?? ImportNone);
        else _save.SetBoxSlotAtIndex(pk, box, slot, settings ?? ImportNone);
    }

    /// <summary>PKHeX's slot setters are import pipelines in disguise: with their
    /// default settings they also mark the dex seen/caught, bump trainer records, and
    /// rewrite handler data as if the mon were traded in. PKForge writes are surgical
    /// by contract, so every slot write disables all three; the dex, records, and
    /// handler state change only through their explicit editors and flows.</summary>
    private static readonly EntityImportSettings ImportNone = EntityImportSettings.None;

    /// <summary>
    /// For a Pokémon that ARRIVES from outside (bank transfer, .pk import, a catch):
    /// the engine's own dex routine, exactly as the game registers something you
    /// obtained. Handler and record rewrites stay off, so the mon is not silently
    /// re-stamped as traded, and edits to mons already in the save remain surgical.
    /// </summary>
    private static readonly EntityImportSettings ImportReceived =
        new(EntityImportOption.Disable, EntityImportOption.Enable, EntityImportOption.Disable);

    public EntityDetail ReadEntity(int box, int slot)
    {
        ThrowIfDisposed();
        ValidateCoordinates(box, slot);
        var entity = GetEntityCore(box, slot);
        if (entity.Species == 0)
            return new EntityDetail(box, slot, true, 0, string.Empty, 0, string.Empty, 0, 0, 0, 0, 0, 0, 0, 0, [0, 0, 0, 0, 0, 0], [0, 0, 0, 0, 0, 0], false, 0, string.Empty);

        var ivs = GetIVsInAppOrder(entity);
        var evs = GetEVsInAppOrder(entity);
        return new EntityDetail(
            box, slot, false,
            entity.Species,
            SpeciesName.GetSpeciesName(entity.Species, (int)LanguageID.English),
            entity.Form,
            entity.Nickname,
            entity.CurrentLevel,
            (int)entity.Nature,
            entity.Ability,
            entity.HeldItem,
            entity.Move1, entity.Move2, entity.Move3, entity.Move4,
            ivs, evs,
            entity.IsShiny,
            entity.Ball,
            entity.OriginalTrainerName,
            GetTypes(entity.Species, entity.Form),
            entity.Gender,
            entity.CurrentFriendship,
            ComputeStats(entity),
            entity.Stat_HPCurrent,
            (int)entity.Status_Condition,
            EntitySprite.Traits(entity),
            StatusFormat: entity.Format);
    }

    /// <summary>The mon's final battle stats (HP/Atk/Def/SpA/SpD/Spe) at its current level.</summary>
    private static int[] ComputeStats(PKM entity)
    {
        // Work on a clone: recomputing party stats must not mutate the stored slot.
        var clone = entity.Clone();
        clone.ResetPartyStats();
        return [clone.Stat_HPMax, clone.Stat_ATK, clone.Stat_DEF, clone.Stat_SPA, clone.Stat_SPD, clone.Stat_SPE];
    }

    /// <summary>
    /// What a nature edit writes on Gen 5+ formats. Gen 8+ store a separate stat nature
    /// (mints): an unminted mon's stats follow its new nature as the games do, while a
    /// minted mon keeps its mint. Earlier formats have one nature for both.
    /// </summary>
    internal static Nature NatureEditTarget(PKM entity, Nature nature, out Nature statNature)
    {
        var minted = entity.Format >= 8 && entity.StatAlignment != entity.Nature;
        statNature = minted ? entity.StatAlignment : nature;
        return nature;
    }

    public void ApplyEdit(int box, int slot, EntityEdit edit)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(edit);
        ValidateCoordinates(box, slot);
        var entity = GetEntityCore(box, slot);
        if (entity.Species == 0)
            throw new InvalidOperationException("Cannot edit an empty slot.");
        // Names are checked against the game's charset before any field is written: a name the
        // save cannot hold is mapped (half/full width) or refused, never silently dropped.
        if (edit.Nickname is { Length: > 0 } typedNickname && !string.Equals(entity.Nickname, typedNickname, StringComparison.Ordinal))
            edit = edit with { Nickname = NameCharset.FitNickname(entity, typedNickname) };
        if (edit.OriginalTrainer is { Length: > 0 } typedOt && !string.Equals(entity.OriginalTrainerName, typedOt, StringComparison.Ordinal))
            edit = edit with { OriginalTrainer = NameCharset.FitTrainerName(entity, typedOt) };

        var changed = false;
        var speciesChanged = false;
        if (edit.Species is { } species && entity.Species != species)
        {
            // A Pokémon without a nickname takes the new species' name, as it does when it
            // evolves; the editor's echo of the old name is not a nickname being typed.
            var defaultName = !entity.IsNicknamed ? entity.Nickname : null;
            entity.Species = (ushort)species;
            entity.Form = 0;
            if (defaultName is not null && (edit.Nickname is null || string.Equals(edit.Nickname, defaultName, StringComparison.Ordinal)))
            {
                entity.ClearNickname();
                edit = edit with { Nickname = null };
            }
            changed = speciesChanged = true;
        }
        if (edit.Nickname is { } nickname && !string.Equals(entity.Nickname, nickname, StringComparison.Ordinal))
        {
            entity.SetNickname(nickname);
            changed = true;
        }
        if (edit.Level is { } level && entity.CurrentLevel != Math.Clamp(level, 1, 100))
        {
            entity.CurrentLevel = (byte)Math.Clamp(level, 1, 100);
            changed = true;
        }
        if (edit.Nature is { } nature && (int)entity.Nature != nature)
        {
            // Gen 3/4 natures are PID-derived with an empty setter: the only way to
            // change them is re-rolling the personality. The roll keeps the shiny
            // state, gender, and ability slot intact (SetPIDNature alone un-shinies).
            if (entity is G3PKM or G4PKM)
            {
                // Said out loud: the player would otherwise save a nature that never changed.
                if (!TrySetPidDerived(entity, (Nature)nature, null))
                    throw new InvalidOperationException("No personality gives it this nature and keeps its shine, gender and ability.");
                changed = true;
            }
            else
            {
                entity.Nature = NatureEditTarget(entity, (Nature)nature, out var statNature);
                entity.StatAlignment = statNature;
                changed = true;
            }
        }
        // The id alone matching is not enough from Gen 5 on: a mon saved by an older build
        // (or another tool) can hold the hidden ability id over a regular slot, and choosing
        // that ability again must repair the slot instead of being skipped (issue #72).
        if (edit.Ability is { } ability && (entity.Ability != ability
            || (entity is not (G3PKM or G4PKM) && AbilitySlotSync.IsStale(entity, _save.Personal.GetFormEntry(entity.Species, entity.Form), ability))))
        {
            // Gen 3 stores the ability slot in the IV word (the Ability cache getter
            // is read-only) and Gen 4 derives it from the PID: both need their own
            // write path or the edit silently reverts (3) or desyncs the PID (4).
            if (entity is G3PKM or G4PKM)
            {
                var personal = _save.Personal.GetFormEntry(entity.Species, entity.Form);
                var slotIndex = -1;
                for (var i = 0; i < personal.AbilityCount; i++)
                {
                    if (personal.GetAbilityAtIndex(i) == ability)
                    {
                        slotIndex = i;
                        break;
                    }
                }
                if (slotIndex >= 0 && entity is G3PKM)
                {
                    entity.AbilityNumber = 1 << slotIndex;
                    changed = true;
                }
                else if (slotIndex >= 0 && TrySetPidDerived(entity, null, null, 1 << slotIndex))
                {
                    entity.Ability = ability;
                    changed = true;
                }
                else if (slotIndex < 0 && entity is G4PKM)
                {
                    // HaX: an off-table ability is written raw into the stored ability
                    // byte. Gen 3 computes its ability from the PID and the personal
                    // table, so there is nothing there to write.
                    entity.Ability = ability;
                    changed = true;
                }
            }
            else
            {
                AbilitySlotSync.Apply(entity, _save.Personal.GetFormEntry(entity.Species, entity.Form), ability);
                changed = true;
            }
        }
        if (edit.HeldItem is { } item && entity.HeldItem != item)
        {
            entity.HeldItem = item;
            changed = true;
        }
        // A move past the game's own table (a Generation 8 move on a FireRed Pokémon) would be
        // written as an id the game cannot read: it is left out, as the romhack sessions do.
        if (edit.Move1 is { } m1 && entity.Move1 != m1 && StoresMove(m1)) { SetMoveFresh(entity, 0, m1); changed = true; }
        if (edit.Move2 is { } m2 && entity.Move2 != m2 && StoresMove(m2)) { SetMoveFresh(entity, 1, m2); changed = true; }
        if (edit.Move3 is { } m3 && entity.Move3 != m3 && StoresMove(m3)) { SetMoveFresh(entity, 2, m3); changed = true; }
        if (edit.Move4 is { } m4 && entity.Move4 != m4 && StoresMove(m4)) { SetMoveFresh(entity, 3, m4); changed = true; }
        if (edit.IVs is { Count: 6 } ivs)
        {
            var values = ClampAll(ivs.ToArray(), TrainingCapsOf(entity).IvMax);
            if (!values.SequenceEqual(GetIVsInAppOrder(entity)))
            {
                SetIVsFromAppOrder(entity, values);
                // Legends: Arceus: a better IV leaves less room for Grit.
                if (entity is IGanbaru grit) SetGrit(entity, grit, GritOf(grit));
                changed = true;
            }
        }
        if (edit.EVs is { Count: 6 } evs)
        {
            var values = ClampAll(evs.ToArray(), TrainingCapsOf(entity).EvMax);
            if (!values.SequenceEqual(GetEVsInAppOrder(entity)))
            {
                SetEVsFromAppOrder(entity, values);
                changed = true;
            }
        }
        if (edit.IsShiny is { } shiny)
        {
            if (shiny && !entity.IsShiny) { entity.SetShiny(); changed = true; }
            else if (!shiny && entity.IsShiny) { ShinySwitch.TurnOff(entity); changed = true; }
        }
        if (edit.Ball is { } ball && entity.Ball != ball)
        {
            entity.Ball = (byte)ball;
            changed = true;
        }
        if (edit.OriginalTrainer is { } ot && !string.Equals(entity.OriginalTrainerName, ot, StringComparison.Ordinal))
        {
            SetOriginalTrainerName(entity, ot, _save);
            changed = true;
        }
        if (edit.Gender is { } gender && entity.Gender != Math.Clamp(gender, 0, 2))
        {
            var wanted = (byte)Math.Clamp(gender, 0, 2);
            // Gen 3-5 couple gender to the PID: writing the byte alone either no-ops
            // (Gen 3 derives it) or desyncs the stored bits from the personality
            // (Gen 4/5 legality flags the mismatch). Roll a PID that lands the
            // request and keeps everything else; Gen 6+ store gender directly.
            if (entity is G3PKM or G4PKM or PK5)
                changed |= TrySetPidDerived(entity, null, wanted);
            else
            {
                entity.Gender = wanted;
                changed = true;
            }
        }
        if (edit.Friendship is { } friendship && entity.CurrentFriendship != Math.Clamp(friendship, 0, 255))
        {
            entity.CurrentFriendship = (byte)Math.Clamp(friendship, 0, 255);
            changed = true;
        }

        if (!changed)
            return;

        FollowStatInputs(entity, box);
        entity.RefreshChecksum();
        // A new species is registered in the Pokédex, as PKHeX does when a Pokémon is set
        // into a save (SetUpdateDex) and as the game does for what the player obtains.
        SetEntityCore(box, slot, entity, speciesChanged ? NewcomerImport.For(_save, entity) : ImportNone);
    }

    /// <summary>Whether the record at <paramref name="box"/> carries the battle stats the game
    /// shows: the party, and every box slot of the formats whose boxes hold party records
    /// (BDSP, Sword/Shield, Let's Go, Legends Z-A), where the summary reads them as stored.</summary>
    internal bool CarriesStats(int box) => box == -1 || _save.SIZE_BOXSLOT >= _save.SIZE_PARTY;

    /// <summary>
    /// After an edit, the stored stats follow what they are computed from (species, form,
    /// level, nature, IVs, EVs) on a record that carries them; otherwise the game keeps showing
    /// and battling with the old stats. Like a level-up in the
    /// games, the HP gained is added to the current HP, damage stays taken, a fainted Pokémon
    /// stays fainted, and the status condition is kept. Stats that already agree are untouched;
    /// stale ones left by an older build are repaired by the next edit, as PKHeX's editor does.
    /// </summary>
    internal void FollowStatInputs(PKM entity, int box)
    {
        // Let's Go keeps its CP next to what it comes from, in every box; the partner's follows its own rule.
        if (entity is PB7 { IsStarter: false } letsGo) letsGo.ResetCP();
        if (!CarriesStats(box)) return;
        var stats = ComputeStats(entity);
        int[] stored = [entity.Stat_HPMax, entity.Stat_ATK, entity.Stat_DEF, entity.Stat_SPA, entity.Stat_SPD, entity.Stat_SPE];
        if (stats.SequenceEqual(stored) && entity.Stat_Level == entity.CurrentLevel) return;
        var oldMax = entity.Stat_HPMax;
        var oldHp = entity.Stat_HPCurrent;
        var status = entity.Status_Condition;
        entity.ResetPartyStats();
        if (oldMax != 0)
            entity.Stat_HPCurrent = oldHp == 0 ? 0 : Math.Clamp(oldHp + (entity.Stat_HPMax - oldMax), 1, entity.Stat_HPMax);
        entity.Status_Condition = status;
    }

    // ── Awards: Pokérus, ribbons, and marks ──

    public PokerusInfo GetPokerus(int box, int slot)
    {
        ThrowIfDisposed();
        ValidateCoordinates(box, slot);
        var entity = GetEntityCore(box, slot);
        if (entity.Species == 0)
            throw new InvalidOperationException("Cannot inspect an empty slot.");

        var supported = SupportsPokerus(entity);
        var status = entity.PokerusDays > 0
            ? PokerusStatus.Infectious
            : entity.PokerusStrain > 0 ? PokerusStatus.Cured : PokerusStatus.Susceptible;
        return new PokerusInfo(supported, status, entity.PokerusStrain, entity.PokerusDays);
    }

    public void SetPokerus(int box, int slot, PokerusStatus status)
    {
        ThrowIfDisposed();
        ValidateCoordinates(box, slot);
        var entity = GetEntityCore(box, slot);
        if (entity.Species == 0)
            throw new InvalidOperationException("Cannot edit an empty slot.");
        if (!SupportsPokerus(entity) && entity.PokerusStrain == 0 && entity.PokerusDays == 0)
            throw new NotSupportedException("This Pokémon format cannot carry Pokérus.");

        switch (status)
        {
            case PokerusStatus.Susceptible:
                entity.PokerusStrain = 0;
                entity.PokerusDays = 0;
                break;
            case PokerusStatus.Infectious:
                var strain = IsValidPokerusStrain(entity, entity.PokerusStrain) ? entity.PokerusStrain : 1;
                entity.PokerusStrain = strain;
                entity.PokerusDays = Pokerus.GetMaxDuration(strain);
                break;
            case PokerusStatus.Cured:
                entity.PokerusStrain = IsValidPokerusStrain(entity, entity.PokerusStrain) ? entity.PokerusStrain : 1;
                entity.PokerusDays = 0;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(status), status, null);
        }

        StoreEntity(box, slot, entity);
    }

    private static bool IsValidPokerusStrain(PKM entity, int strain) =>
        strain > 0 && (entity.Format <= 2 ? Pokerus.IsStrainValid2(strain) : Pokerus.IsStrainValid(strain));

    private static bool SupportsPokerus(PKM entity)
    {
        if (entity.Format <= 1 || entity.Context is EntityContext.Gen7b or EntityContext.Gen9 or EntityContext.Gen9a)
            return false;

        // Legends: Arceus can retain Pokérus only on a legitimately transferred entity.
        if (entity.Context != EntityContext.Gen8a)
            return true;
        var analysis = new LegalityAnalysis(entity);
        return Pokerus.IsObtainable(entity, analysis.EncounterMatch);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "PKHeX.Core is preserve=all in the Android linker descriptor; RibbonInfo is its canonical cross-format ribbon inventory.")]
    public IReadOnlyList<RibbonEntry> GetRibbons(int box, int slot)
    {
        ThrowIfDisposed();
        ValidateCoordinates(box, slot);
        var entity = GetEntityCore(box, slot);
        if (entity.Species == 0)
            throw new InvalidOperationException("Cannot inspect an empty slot.");

        var strings = GameInfo.Strings.Ribbons;
        var type = entity.GetType();
        return RibbonInfo.GetRibbonInfo(entity)
            .Select(r => new RibbonEntry(
                r.Name,
                strings.GetNameSafe(r.Name, out var name) ? name : HumanizeRibbonName(r.Name),
                r.Type == RibbonValueType.Boolean ? (r.HasRibbon ? 1 : 0) : r.RibbonCount,
                r.Type == RibbonValueType.Boolean ? 1 : r.MaxCount,
                r.Name.StartsWith("RibbonMark", StringComparison.Ordinal),
                !IsWritableRibbon(type, r.Name)))
            .OrderBy(r => r.IsMark)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "PKHeX.Core is preserve=all in the Android linker descriptor; ribbon properties are retained.")]
    public void SetRibbon(int box, int slot, string id, int value)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ValidateCoordinates(box, slot);
        var entity = GetEntityCore(box, slot);
        if (entity.Species == 0)
            throw new InvalidOperationException("Cannot edit an empty slot.");

        var ribbon = RibbonInfo.GetRibbonInfo(entity).SingleOrDefault(r => r.Name == id)
            ?? throw new ArgumentException($"Ribbon '{id}' is not stored by this Pokémon format.", nameof(id));
        // Gen 3's memory ribbon counts are totals of its contest and battle ribbons, not
        // stored values: refused before anything is touched (GetRibbons marks them read-only).
        if (!IsWritableRibbon(entity.GetType(), id))
            throw new InvalidOperationException($"{GetRibbonName(id)} is worked out from other ribbons in this game; change those instead.");
        var max = ribbon.Type == RibbonValueType.Boolean ? 1 : ribbon.MaxCount;
        value = Math.Clamp(value, 0, max);
        if (!ReflectUtil.SetValue(entity, id, ribbon.Type == RibbonValueType.Boolean ? value != 0 : (byte)value))
            throw new InvalidOperationException($"Ribbon '{id}' is read-only in this Pokémon format.");

        // Memory ribbons have a separate presence bit in Gen 6+.
        if (entity is IRibbonSetMemory6 memory)
        {
            if (id == nameof(IRibbonSetMemory6.RibbonCountMemoryContest))
                memory.HasContestMemoryRibbon = value != 0;
            else if (id == nameof(IRibbonSetMemory6.RibbonCountMemoryBattle))
                memory.HasBattleMemoryRibbon = value != 0;
        }

        StoreEntity(box, slot, entity);
    }

    // Ribbon legality comes from PKHeX's own per-encounter tables (RibbonApplicator
    // over a LegalityAnalysis), so the obtainable set is exactly what the pinned
    // engine considers legal for this species/form/origin — computed offline.

    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "PKHeX.Core is preserve=all in the Android linker descriptor; ribbon properties are retained.")]
    public IReadOnlyDictionary<string, int> GetObtainableRibbonMaxima(int box, int slot)
    {
        ThrowIfDisposed();
        ValidateCoordinates(box, slot);
        var entity = GetEntityCore(box, slot);
        if (entity.Species == 0)
            throw new InvalidOperationException("Cannot inspect an empty slot.");

        var probe = entity.Clone();
        RibbonApplicator.SetAllValidRibbons(probe);
        return RibbonValues(probe);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "PKHeX.Core is preserve=all in the Android linker descriptor; ribbon properties are retained.")]
    public int AwardAllObtainableRibbons(int box, int slot)
    {
        ThrowIfDisposed();
        ValidateCoordinates(box, slot);
        var entity = GetEntityCore(box, slot);
        if (entity.Species == 0)
            throw new InvalidOperationException("Cannot edit an empty slot.");

        var before = RibbonValues(entity);
        RibbonApplicator.SetAllValidRibbons(entity);
        var after = RibbonValues(entity);
        var changed = 0;
        foreach (var (id, value) in after)
            if (!before.TryGetValue(id, out var prior) || prior != value)
                changed++;
        StoreEntity(box, slot, entity);
        return changed;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "PKHeX.Core is preserve=all in the Android linker descriptor; ribbon properties are retained.")]
    public int RemoveAllRibbons(int box, int slot)
    {
        ThrowIfDisposed();
        ValidateCoordinates(box, slot);
        var entity = GetEntityCore(box, slot);
        if (entity.Species == 0)
            throw new InvalidOperationException("Cannot edit an empty slot.");

        var before = RibbonValues(entity);
        StripRibbons(entity);
        var after = RibbonValues(entity);
        var changed = after.Count(pair => before.TryGetValue(pair.Key, out var prior) && prior != pair.Value);
        if (changed > 0)
            StoreEntity(box, slot, entity);
        return changed;
    }

    /// <summary>Every ribbon and mark off, then back on only those the encounter requires
    /// (PKHeX's own RemoveAllValidRibbons). Only real ribbon properties are written, never
    /// the derived Gen 3 totals; a title whose ribbon is gone is cleared.</summary>
    internal static void StripRibbons(PKM entity)
    {
        RibbonApplicator.RemoveAllValidRibbons(entity);
        if (entity is IRibbonSetAffixed affixed and IRibbonIndex owned
            && affixed.AffixedRibbon is >= 0 and <= AffixedRibbon.Max && !owned.GetRibbon(affixed.AffixedRibbon))
            affixed.AffixedRibbon = AffixedRibbon.None;
        entity.RefreshChecksum();
    }

    [UnconditionalSuppressMessage("Trimming", "IL2075",
        Justification = "PKHeX.Core is preserve=all in the Android linker descriptor; ribbon properties are retained.")]
    private static bool IsWritableRibbon(Type type, string id) =>
        type.GetProperties().Any(p => p.Name == id && p.SetMethod is { IsPublic: true });

    private static string GetRibbonName(string id) =>
        GameInfo.Strings.Ribbons.GetNameSafe(id, out var name) ? name : HumanizeRibbonName(id);

    // Stored ribbons only: Gen 3's derived memory totals would count every change twice.
    private static Dictionary<string, int> RibbonValues(PKM entity) => RibbonInfo.GetRibbonInfo(entity)
        .Where(r => IsWritableRibbon(entity.GetType(), r.Name))
        .ToDictionary(
            r => r.Name,
            r => r.Type == RibbonValueType.Boolean ? (r.HasRibbon ? 1 : 0) : r.RibbonCount);

    public AffixedRibbonInfo GetAffixedRibbon(int box, int slot)
    {
        ThrowIfDisposed();
        ValidateCoordinates(box, slot);
        var entity = GetEntityCore(box, slot);
        if (entity.Species == 0)
            throw new InvalidOperationException("Cannot inspect an empty slot.");
        if (entity is not (IRibbonSetAffixed affixed and IRibbonIndex ribbons))
            return new AffixedRibbonInfo(false, AffixedRibbon.None, "None", []);

        var strings = GameInfo.Strings.Ribbons;
        var choices = new List<NamedChoice>();
        for (var i = 0; i <= AffixedRibbon.Max; i++)
        {
            if (!ribbons.GetRibbon(i))
                continue;
            choices.Add(new NamedChoice(i, GetRibbonDisplayName(strings, (RibbonIndex)i)));
        }

        var selected = affixed.AffixedRibbon;
        var selectedName = selected is >= 0 and <= AffixedRibbon.Max
            ? GetRibbonDisplayName(strings, (RibbonIndex)selected)
            : "None";
        return new AffixedRibbonInfo(true, selected, selectedName, choices);
    }

    public void SetAffixedRibbon(int box, int slot, int ribbonIndex)
    {
        ThrowIfDisposed();
        ValidateCoordinates(box, slot);
        var entity = GetEntityCore(box, slot);
        if (entity.Species == 0)
            throw new InvalidOperationException("Cannot edit an empty slot.");
        if (entity is not (IRibbonSetAffixed affixed and IRibbonIndex ribbons))
            throw new NotSupportedException("This Pokémon format cannot display an affixed ribbon or mark.");
        if (ribbonIndex < AffixedRibbon.None || ribbonIndex > AffixedRibbon.Max)
            throw new ArgumentOutOfRangeException(nameof(ribbonIndex));
        if (ribbonIndex != AffixedRibbon.None && !ribbons.GetRibbon(ribbonIndex))
            throw new ArgumentException("A Pokémon can only display a ribbon or mark it already owns.", nameof(ribbonIndex));

        affixed.AffixedRibbon = (sbyte)ribbonIndex;
        StoreEntity(box, slot, entity);
    }

    private static string GetRibbonDisplayName(RibbonStrings strings, RibbonIndex index)
    {
        var id = $"Ribbon{index}";
        return strings.GetNameSafe(id, out var name) ? name : HumanizeRibbonName(id);
    }

    internal static string HumanizeRibbonName(string id)
    {
        var text = id.StartsWith("Ribbon", StringComparison.Ordinal) ? id[6..] : id;
        return System.Text.RegularExpressions.Regex.Replace(text, "([a-z0-9])([A-Z])", "$1 $2");
    }

    private void StoreEntity(int box, int slot, PKM entity)
    {
        entity.RefreshChecksum();
        if (box == -1)
            _save.SetPartySlotAtIndex(entity, slot, ImportNone);
        else
            _save.SetBoxSlotAtIndex(entity, box, slot, ImportNone);
    }

    /// <summary>The file bytes as opened (empty for a session built around an in-memory save);
    /// the event-flag editor's "changed since open" baseline.</summary>
    internal ReadOnlyMemory<byte> OriginalBytes => _originalBytes;

    /// <summary>Engine-internal access for sibling adapters (legalizer); never leaves the assembly.</summary>
    internal PKHeX.Core.SaveFile SaveFile
    {
        get
        {
            ThrowIfDisposed();
            return _save;
        }
    }

    public bool DuplicateSlot(int fromBox, int fromSlot, int toBox, int toSlot)
    {
        ThrowIfDisposed();
        ValidateCoordinates(fromBox, fromSlot);
        ValidateCoordinates(toBox, toSlot);
        var source = GetEntityCore(fromBox, fromSlot);
        if (source.Species == 0) return false;
        if (toBox == -1)
        {
            if (_save.PartyCount >= 6) return false;
            InsertParty(source.Clone());
        }
        else
        {
            if (GetEntityCore(toBox, toSlot).Species != 0) return false;
            // PK6 and PK7 byte layouts overlap. The save already owns the exact
            // runtime type, so cloning must never round-trip through format detection.
            _save.SetBoxSlotAtIndex(source.Clone(), toBox, toSlot, ImportNone);
        }
        return true;
    }

    public void MoveSlot(int fromBox, int fromSlot, int toBox, int toSlot)
    {
        ThrowIfDisposed();
        if (fromBox == toBox && fromSlot == toSlot) return;

        var source = GetEntityCore(fromBox, fromSlot);
        if (source.Species == 0) return;
        if (_save is SAV7b letsGo)
        {
            LetsGoStorage.Move(letsGo, new SlotRef(fromBox, fromSlot), new SlotRef(toBox, toSlot));
            return;
        }

        if (fromBox == -1 && toBox == -1)
        {
            // Reorder inside the party as the games do: onto a Pokémon, the two swap; onto an
            // empty slot, the Pokémon moves to the end, so the party stays packed.
            var party = _save.PartyData.ToList();
            if ((uint)fromSlot >= party.Count) return;
            if (toSlot < party.Count)
            {
                (party[fromSlot], party[toSlot]) = (party[toSlot], party[fromSlot]);
            }
            else
            {
                var moving = party[fromSlot];
                party.RemoveAt(fromSlot);
                party.Add(moving);
            }
            WriteParty(party);
            return;
        }

        if (toBox == -1)
        {
            // Into the party: it joins at the end. A full party has no end to join: the two trade places.
            if (_save.PartyCount >= 6)
            {
                var leaving = GetEntityCore(-1, toSlot).Clone();
                var joining = EntityConverter.ConvertToType(source, _save.PKMType, out _) ?? source.Clone();
                _save.SetBoxSlotAtIndex(leaving, fromBox, fromSlot, ImportNone);
                _save.SetPartySlotAtIndex(joining, toSlot, ImportNone);
                return;
            }
            // Same-format moves return null from the converter; clone instead of aliasing
            // the live slot we are about to empty.
            var moved = EntityConverter.ConvertToType(source, _save.PKMType, out _) ?? source.Clone();
            DeleteEntityCore(fromBox, fromSlot);
            InsertParty(moved);
            return;
        }

        var target = _save.GetBoxSlotAtIndex(toBox, toSlot);
        if (fromBox == -1)
        {
            // Out of the party: the mon lands at the box slot; a displaced box mon joins
            // the party, in its place when the party is full.
            var srcClone = source.Clone();
            var full = target.Species != 0 && _save.PartyCount >= 6;
            var back = EntityConverter.ConvertToType(target, _save.PKMType, out _) ?? target.Clone();
            _save.SetBoxSlotAtIndex(srcClone, toBox, toSlot, ImportNone);
            if (full)
            {
                _save.SetPartySlotAtIndex(back, fromSlot, ImportNone);
                return;
            }
            DeleteEntityCore(-1, fromSlot);
            if (target.Species != 0)
                InsertParty(back);
            return;
        }

        // Box to box: plain swap.
        _save.SetBoxSlotAtIndex(source, toBox, toSlot, ImportNone);
        _save.SetBoxSlotAtIndex(target, fromBox, fromSlot, ImportNone);
    }

    /// <summary>Rewrites the whole party with surgical writes. The PartyData setter
    /// routes every element through PKHeX's import pipeline (dex, records, handler
    /// rewrites); PKForge reorders slots, it does not re-import them.</summary>
    private void WriteParty(IReadOnlyList<PKM> party)
    {
        for (var i = 0; i < party.Count; i++)
            _save.SetPartySlotAtIndex(party[i], i, ImportNone);
        for (var i = party.Count; i < 6; i++)
            _save.SetPartySlotAtIndex(_save.BlankPKM, i, ImportNone);
    }

    /// <summary>Appends a mon to the party (compacting, like the games).</summary>
    private void InsertParty(PKM pk, EntityImportSettings? settings = null)
    {
        if (JoinParty(_save, pk, settings ?? ImportNone) is { } refusal) throw new InvalidOperationException(refusal);
    }

    /// <summary>Gives a newcomer the party's next place, in any game. Null, or why it couldn't, nothing being written then.</summary>
    internal static string? JoinParty(SaveFile save, PKM pk, EntityImportSettings settings)
    {
        if (save is SAV7b letsGo) return LetsGoStorage.Join(letsGo, pk, settings);
        if (save.PartyCount >= 6) return "The party is full.";
        save.SetPartySlotAtIndex(pk, save.PartyCount, settings);
        return null;
    }

    /// <summary>Empties a slot; party slots compact instead of leaving a hole.</summary>
    private void DeleteEntityCore(int box, int slot)
    {
        if (_save is SAV7b letsGo)
        {
            if (IndexIn(letsGo, box, slot) is >= 0 and var index) LetsGoStorage.Release(letsGo, index);
        }
        else if (box == -1)
        {
            var party = _save.PartyData.ToList();
            party.RemoveAt(slot);
            WriteParty(party);
        }
        else
        {
            _save.SetBoxSlotAtIndex(_save.BlankPKM, box, slot, ImportNone);
        }
    }

    /// <summary>The slot of Let's Go's list behind a place of the party or of a box; -1 for a free place of the party.</summary>
    private static int IndexIn(SAV7b save, int box, int slot) =>
        box >= 0 ? LetsGoStorage.IndexOf(save, box, slot) : slot < save.PartyCount ? LetsGoStorage.Team(save)[slot] : -1;

    public string? WhyStays(int box, int slot)
    {
        ThrowIfDisposed();
        if (_save is SAV7b letsGo) return IndexIn(letsGo, box, slot) is >= 0 and var index ? LetsGoStorage.WhyStays(letsGo, index) : null;
        return box == -1 && _save.PartyCount <= 1 ? "Your party needs at least one Pokémon." : null;
    }

    public StorageShape Storage => _save switch
    {
        SAV1 or SAV2 => StorageShape.ListPerBox,
        SAV7b => StorageShape.OneList,
        _ => StorageShape.Places,
    };

    internal bool IsInParty(int box, int slot) => _save is SAV7b letsGo && LetsGoStorage.Team(letsGo).Contains(LetsGoStorage.IndexOf(letsGo, box, slot));

    /// <summary>Whoever a tool that fills or empties whole boxes must leave where it stands: Let's Go keeps its party and its partner there.</summary>
    private bool IsHeld(int box, int slot) => _save is SAV7b letsGo && LetsGoStorage.IsHeld(letsGo, LetsGoStorage.IndexOf(letsGo, box, slot));

    public int Generation => _save.Generation;

    /// <summary>Every concrete game this save file can be. Group ids have no display
    /// name of their own (a Diamond/Pearl file reports DP), so the name comes from the
    /// concrete games behind it.</summary>
    public IReadOnlyList<string> GameNames => _save is SAV4BR ? ["Battle Revolution"] :
        [.. EncounterDatabase.ConcreteVersions(_save.Version).Select(GameInfo.GetVersionName)];

    /// <summary>The bundled living dex file made for this save's exact game family, or null
    /// when none is shipped. Chosen by entity context, not generation: Sword/Shield, Brilliant
    /// Diamond/Shining Pearl and Legends: Arceus are all generation 8 but store different
    /// Pokémon formats (PK8, PB8, PA8), and so do Let's Go (PB7) and Z-A (PA9).</summary>
    public string? LivingDexBundle => LivingDexBundles.FileFor(_save.Context);

    public int PlaceLivingDex(byte[] compressedBundle)
    {
        ThrowIfDisposed();
        // Everything is parsed and checked before the first write: a bundle made for another
        // game is refused whole, never half-applied and never written as a foreign format.
        var mons = LivingDexBundles.Read(compressedBundle, _save.Context, _save.PKMType);
        var capacity = _save.BoxCount * _save.BoxSlotCount;
        var (placed, at) = (0, 0);
        foreach (var mon in mons)
        {
            while (at < capacity && IsHeld(at / _save.BoxSlotCount, at % _save.BoxSlotCount)) at++;
            if (at >= capacity) break;
            _save.SetBoxSlotAtIndex(mon, at / _save.BoxSlotCount, at % _save.BoxSlotCount, ImportNone);
            (placed, at) = (placed + 1, at + 1);
        }
        return placed;
    }

    public IReadOnlyList<(int Box, int Slot)> PreviewSortOrder(SortCriteria criteria, IReadOnlyList<int>? boxes = null, bool reverse = false)
    {
        ThrowIfDisposed();
        return [.. SortedSources(criteria, boxes, reverse, detach: false).Mons.Select(m => (m.Box, m.Slot))];
    }

    // The order a sort writes, read once from the target boxes in stable storage order. The
    // preview and the write share it, so what the Sort screen shows is what lands.
    private (List<int> Boxes, List<(PKM Mon, int Box, int Slot)> Mons) SortedSources(SortCriteria criteria, IReadOnlyList<int>? boxes, bool reverse, bool detach)
    {
        var targetBoxes = boxes ?? Enumerable.Range(0, _save.BoxCount).ToList();
        var slotsPerBox = _save.BoxSlotCount;
        var mons = new List<(PKM Mon, int Box, int Slot)>(targetBoxes.Count * slotsPerBox);
        var orderedBoxes = targetBoxes.Where(b => (uint)b < (uint)_save.BoxCount).OrderBy(b => b).ToList();
        foreach (var box in orderedBoxes)
            for (var slot = 0; slot < slotsPerBox; slot++)
            {
                var mon = GetEntityCore(box, slot);
                // PKHeX entities can be backed by the save's mutable storage. Sorting
                // rewrites that same storage, so every source must be detached before
                // the first destination write or later entries can turn into garbage.
                if (mon.Species != 0) mons.Add((detach ? mon.Clone() : mon, box, slot));
            }

        int TypeRank(PKM mon) => PersonalTypes.First(mon.PersonalInfo); // dex type order runs types 0..17
        // The day it was met, oldest first; a Pokémon without a date goes last.
        int MetDay(PKM mon) => mon.MetDate?.DayNumber ?? int.MaxValue;

        mons = criteria switch
        {
            SortCriteria.DexNumber => mons.OrderBy(m => m.Mon.Species).ThenBy(m => m.Mon.Form).ThenBy(m => m.Mon.TID16).ToList(),
            SortCriteria.Alphabetical => mons.OrderBy(m => GameInfo.Strings.specieslist[m.Mon.Species], StringComparer.OrdinalIgnoreCase)
                .ThenBy(m => m.Mon.Species).ToList(),
            SortCriteria.LevelDesc => mons.OrderByDescending(m => m.Mon.CurrentLevel).ThenBy(m => m.Mon.Species).ToList(),
            SortCriteria.IvTotalDesc => mons.OrderByDescending(m => m.Mon.IVTotal).ThenBy(m => m.Mon.Species).ToList(),
            SortCriteria.Type => mons.OrderBy(m => TypeRank(m.Mon)).ThenBy(m => m.Mon.Species).ThenBy(m => m.Mon.Form).ToList(),
            SortCriteria.AgeOldest => mons.OrderBy(m => MetDay(m.Mon)).ThenBy(m => m.Mon.Species).ToList(),
            SortCriteria.ShinyFirst => mons.OrderByDescending(m => m.Mon.IsShiny ? 1 : 0).ThenBy(m => m.Mon.Species).ThenBy(m => m.Mon.Form).ToList(),
            SortCriteria.OriginalTrainer => mons.OrderBy(m => m.Mon.OriginalTrainerName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(m => m.Mon.TID16).ThenBy(m => m.Mon.Species).ThenBy(m => m.Mon.Form).ToList(),
            _ => mons,
        };
        if (reverse) mons.Reverse();
        return (orderedBoxes, mons);
    }

    public int SortBoxes(SortCriteria criteria, IReadOnlyList<int>? boxes = null, bool reverse = false)
    {
        ThrowIfDisposed();
        var slotsPerBox = _save.BoxSlotCount;
        var (orderedBoxes, sources) = SortedSources(criteria, boxes, reverse, detach: true);
        var mons = sources.Select(m => m.Mon).ToList();

        // Compact: write back into the target boxes front-first, then blank the tails.
        var placed = 0;
        var now = new Dictionary<int, int>();
        foreach (var box in orderedBoxes)
        {
            for (var slot = 0; slot < slotsPerBox; slot++)
            {
                if (placed < mons.Count)
                {
                    now[sources[placed].Box * slotsPerBox + sources[placed].Slot] = box * slotsPerBox + slot;
                    SetEntityCore(box, slot, mons[placed++]);
                }
                else
                    SetEntityCore(box, slot, _save.BlankPKM);
            }
        }
        if (_save is SAV7b letsGo) LetsGoStorage.Follow(letsGo, index => now.GetValueOrDefault(index, index));
        return mons.Count;
    }

    public bool SupportsBoxTools => true;
    // Stock legality data describes retail games: on Luminescent Platinum (its own encounters,
    // often randomized) every Pokémon would read illegal, so the checks are off, as in PKLumiHex.
    public bool SupportsLegalityAnalysis => !Luminescent.LumiData.IsLumi(_save);

    public int BatchApply(IReadOnlyList<string> instructions, IReadOnlyList<int>? boxes = null)
    {
        ThrowIfDisposed();
        var targetBoxes = boxes ?? Enumerable.Range(0, _save.BoxCount).ToList();
        var touched = 0;
        foreach (var box in targetBoxes)
        {
            // Box -1 rides along: battle prep heals the party in the same write.
            var slotCount = box == -1 ? 6 : _save.BoxSlotCount;
            if (box != -1 && (uint)box >= (uint)_save.BoxCount) continue;
            for (var slot = 0; slot < slotCount; slot++)
                if (ApplyBatchToSlot(box, slot, instructions))
                    touched++;
        }
        return touched;
    }

    public int BatchApplySlots(IReadOnlyList<(int Box, int Slot)> slots, IReadOnlyList<string> instructions)
    {
        ThrowIfDisposed();
        var touched = 0;
        foreach (var (box, slot) in slots)
        {
            if (box != -1 && (uint)box >= (uint)_save.BoxCount) continue;
            if (slot < 0 || slot >= (box == -1 ? 6 : _save.BoxSlotCount)) continue;
            if (ApplyBatchToSlot(box, slot, instructions))
                touched++;
        }
        return touched;
    }

    /// <summary>Applies instructions to one slot; false when empty or nothing changed.</summary>
    private bool ApplyBatchToSlot(int box, int slot, IReadOnlyList<string> instructions)
    {
        var entity = GetEntityCore(box, slot);
        if (entity.Species == 0) return false;
        // Gen 3-5 box slots are stored encrypted: the entity we hold is a
        // decrypted copy, so every touched mon must be written back (re-encrypted)
        // or the batch edit lands raw plaintext into the save's storage bytes.
        if (!ApplyInstructions(entity, instructions)) return false;
        FollowStatInputs(entity, box);
        entity.RefreshChecksum();
        SetEntityCore(box, slot, entity);
        return true;
    }

    /// <summary>Parses ".Prop=Value" instructions against one entity, PKHeX batch-editor style.</summary>
    internal static bool ApplyInstructions(PKM entity, IReadOnlyList<string> instructions)
    {
        var changed = false;
        var rnd = Random.Shared;
        foreach (var raw in instructions)
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var eq = line.IndexOf('=');
            var prop = (eq > 0 ? line[..eq] : line).Trim().TrimStart('.').ToLowerInvariant();
            var value = eq > 0 ? line[(eq + 1)..].Trim() : "1";

            int ParseValue() => value switch
            {
                "$rand" => rnd.Next(0, 32),
                "$shiny" => 1,
                "$suggest" => 0,
                _ => int.TryParse(value, out var n) ? n : 0,
            };

            switch (prop)
            {
                case "level" or "lv": entity.CurrentLevel = (byte)Math.Clamp(ParseValue(), 1, 100); changed = true; break;
            case "nature":
            {
                // Same PID-derived rule as the single-mon editor: Gen 3/4 nature setters
                // are empty, so the batch editor must roll the personality instead or
                // the edit silently reverts on those games. The roll keeps the shiny
                // state, gender, and ability slot intact.
                var wanted = (Nature)Math.Clamp(ParseValue(), 0, 24);
                if (entity is G3PKM or G4PKM)
                    changed |= TrySetPidDerived(entity, wanted, null);
                else
                {
                    entity.Nature = wanted;
                    changed = true;
                }
                break;
            }
            case "hypertrain" when entity is IHyperTrain ht:
                if (value.Equals("$suggest", StringComparison.OrdinalIgnoreCase))
                {
                    // PKHeX's suggested training (BatchMods "HyperTrainFlags=$suggest"):
                    // only flawed IVs get trained, and the flags clear again when the
                    // mon is too low-level to hyper train - stays legal per mon.
                    entity.SetSuggestedHyperTrainingData();
                }
                else
                {
                    ht.HT_HP = ht.HT_ATK = ht.HT_DEF = ht.HT_SPA = ht.HT_SPD = ht.HT_SPE = true;
                }
                changed = true;
                break;
            case "heal" or "healpokemon":
                // PKHeX batch op "Heal" (BatchMods): full HP, status cured, stats
                // refreshed, and PP refilled to each move's current maximum.
                entity.Heal();
                changed = true;
                break;
            case "healpp":
                entity.HealPP();
                changed = true;
                break;
            case "move1_ppups": entity.Move1_PPUps = (byte)Math.Clamp(ParseValue(), 0, 3); changed = true; break;
            case "move2_ppups": entity.Move2_PPUps = (byte)Math.Clamp(ParseValue(), 0, 3); changed = true; break;
            case "move3_ppups": entity.Move3_PPUps = (byte)Math.Clamp(ParseValue(), 0, 3); changed = true; break;
            case "move4_ppups": entity.Move4_PPUps = (byte)Math.Clamp(ParseValue(), 0, 3); changed = true; break;
            case "isnicknamed" when value is "false" or "no" or "0":
                // PKHeX's nickname reset: back to the species name in the mon's language.
                entity.SetDefaultNickname();
                changed = true;
                break;
                case "friendship": entity.CurrentFriendship = (byte)Math.Clamp(ParseValue(), 0, 255); changed = true; break;
                case "ball": entity.Ball = (byte)Math.Clamp(ParseValue(), 0, 100); changed = true; break;
                case "helditem" or "item": entity.HeldItem = ParseValue(); changed = true; break;
                case "move1": entity.Move1 = (ushort)ParseValue(); changed = true; break;
                case "move2": entity.Move2 = (ushort)ParseValue(); changed = true; break;
                case "move3": entity.Move3 = (ushort)ParseValue(); changed = true; break;
                case "move4": entity.Move4 = (ushort)ParseValue(); changed = true; break;
                case "iv_hp": case "iv_atk": case "iv_def": case "iv_spa": case "iv_spd": case "iv_spe":
                {
                    var ivs = GetIVsInAppOrder(entity);
                    var index = prop switch { "iv_hp" => 0, "iv_atk" => 1, "iv_def" => 2, "iv_spa" => 3, "iv_spd" => 4, _ => 5 };
                    ivs[index] = Math.Clamp(ParseValue(), 0, TrainingCapsOf(entity).IvMax);
                    SetIVsFromAppOrder(entity, ivs);
                    changed = true;
                    break;
                }
                case "ev_hp": case "ev_atk": case "ev_def": case "ev_spa": case "ev_spd": case "ev_spe":
                {
                    var evs = GetEVsInAppOrder(entity);
                    var index = prop switch { "ev_hp" => 0, "ev_atk" => 1, "ev_def" => 2, "ev_spa" => 3, "ev_spd" => 4, _ => 5 };
                    evs[index] = Math.Clamp(ParseValue(), 0, TrainingCapsOf(entity).EvMax);
                    SetEVsFromAppOrder(entity, evs);
                    changed = true;
                    break;
                }
                case "shiny":
                {
                    var want = value.Equals("yes", StringComparison.OrdinalIgnoreCase) || ParseValue() == 1;
                    if (want && !entity.IsShiny) entity.SetShiny();
                    else if (!want) ShinySwitch.TurnOff(entity);
                    changed = true;
                    break;
                }
                case "nickname":
                    entity.SetNickname(value.Length == 0 ? value : NameCharset.FitNickname(entity, value));
                    changed = true;
                    break;
                case "ot" or "trainer":
                    SetOriginalTrainerName(entity, value.Length == 0 ? value : NameCharset.FitTrainerName(entity, value));
                    changed = true;
                    break;
            }
        }
        if (changed) entity.RefreshChecksum();
        return changed;
    }

    public string GetBoxName(int box)
    {
        ThrowIfDisposed();
        if ((uint)box >= (uint)_save.BoxCount) return $"BOX {box + 1:00}";
        var name = _save is IBoxDetailName details ? details.GetBoxName(box) : null;
        return string.IsNullOrWhiteSpace(name) ? $"BOX {box + 1:00}" : name;
    }

    public void SwapBoxes(int a, int b)
    {
        ThrowIfDisposed();
        if (a == b) return;
        if (_save is SAV7b letsGo)
        {
            for (var slot = 0; slot < _save.BoxSlotCount; slot++)
                LetsGoStorage.Swap(letsGo, LetsGoStorage.IndexOf(letsGo, a, slot), LetsGoStorage.IndexOf(letsGo, b, slot));
            return;
        }
        if (!_save.SwapBox(a, b))
            throw new InvalidOperationException("This save does not allow one of those boxes to move.");
    }

    public void DeleteBox(int box)
    {
        ThrowIfDisposed();
        if ((uint)box >= (uint)_save.BoxCount) return;
        // Merge into the first box with room; anything that fits nowhere is released.
        for (var slot = 0; slot < _save.BoxSlotCount; slot++)
        {
            var mon = GetEntityCore(box, slot);
            if (mon.Species == 0) continue;
            var landed = false;
            for (var targetBox = 0; targetBox < _save.BoxCount && !landed; targetBox++)
            {
                if (targetBox == box) continue;
                for (var targetSlot = 0; targetSlot < _save.BoxSlotCount; targetSlot++)
                {
                    if (GetEntityCore(targetBox, targetSlot).Species != 0) continue;
                    if (_save is SAV7b) MoveSlot(box, slot, targetBox, targetSlot);
                    else SetEntityCore(targetBox, targetSlot, mon);
                    landed = true;
                    break;
                }
            }
            if (!IsHeld(box, slot)) SetEntityCore(box, slot, _save.BlankPKM);
        }

        // Save formats have a fixed physical box count. Logical deletion closes the
        // ordering gap and leaves one new empty box at the end. PKHeX's MoveBox assumes
        // boxes are packed at exactly 30*SIZE_STORED bytes, but Gen 5 boxes carry a
        // 16-byte gap (stride 4096 vs 4080), so MoveBox shears the storage and the
        // written save reloads as invalid species. SwapBox uses each format's exact
        // GetBoxOffset, so chaining adjacent swaps moves the box safely on every format.
        for (var target = box; target < _save.BoxCount - 1; target++) SwapBoxes(target, target + 1);
    }

    public void ClearBox(int box)
    {
        ThrowIfDisposed();
        if ((uint)box >= (uint)_save.BoxCount) return;
        for (var slot = 0; slot < _save.BoxSlotCount; slot++)
            if (!IsHeld(box, slot)) SetEntityCore(box, slot, _save.BlankPKM);
    }

    public IReadOnlyList<int> GetSpeciesTypes(int species)
    {
        ThrowIfDisposed();
        return GetTypes((ushort)species, 0);
    }

    public int MaxSpeciesId
    {
        get
        {
            ThrowIfDisposed();
            return _save.MaxSpeciesID;
        }
    }

    public BaseStats GetBaseStats(int species)
    {
        ThrowIfDisposed();
        var personal = _save.Personal.GetFormEntry((ushort)species, 0);
        return new BaseStats(personal.HP, personal.ATK, personal.DEF, personal.SPA, personal.SPD, personal.SPE);
    }

    public SlotExport ExportSlot(int box, int slot)
    {
        ThrowIfDisposed();
        var entity = GetEntityCore(box, slot);
        if (_ranchRecord is not null && box == 0 && slot == 0)
        {
            // The Bank edits a PK4 view; keep the original Ranch-only ownership tail
            // instead of silently replacing the native entry with that portable view.
            var native = new RK4(_ranchRecord.ToArray());
            entity.WriteDecryptedDataStored(native.Data[..entity.SIZE_STORED]);
            native.RefreshChecksum();
            entity = native;
        }
        var data = new byte[entity.SIZE_PARTY];
        entity.WriteDecryptedDataParty(data);
        var safeName = string.Concat(entity.FileName.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or ' ' ? c : '_'));
        return new SlotExport(data, safeName, EntityBytes.FormatOf(entity));
    }

    public string GetShowdownText(int box, int slot)
    {
        ThrowIfDisposed();
        return ShowdownParsing.GetShowdownText(GetEntityCore(box, slot));
    }

    public string ExportBoxShowdown(int box)
    {
        ThrowIfDisposed();
        if ((uint)box >= (uint)_save.BoxCount) return string.Empty;
        var sets = new List<string>();
        for (var slot = 0; slot < _save.BoxSlotCount; slot++)
        {
            var entity = GetEntityCore(box, slot);
            if (entity.Species != 0)
                sets.Add(ShowdownParsing.GetShowdownText(entity));
        }
        return string.Join("\n\n", sets);
    }

    public RngInfo GetRngInfo(int box, int slot)
    {
        ThrowIfDisposed();
        ValidateCoordinates(box, slot);
        var entity = GetEntityCore(box, slot);
        return new RngInfo(
            entity.PID,
            entity.Format >= 6 ? entity.EncryptionConstant : null,
            (int)entity.Nature,
            entity.IsShiny,
            entity is not GBPKM,
            GetIVsInAppOrder(entity),
            entity.Ability,
            entity.Gender);
    }

    public BaseStats GetBaseStatsAt(int box, int slot)
    {
        ThrowIfDisposed();
        ValidateCoordinates(box, slot);
        var personal = GetEntityCore(box, slot).PersonalInfo;
        return new BaseStats(personal.HP, personal.ATK, personal.DEF, personal.SPA, personal.SPD, personal.SPE);
    }

    public TuneLimits GetTuneLimits(int box, int slot)
    {
        ThrowIfDisposed();
        ValidateCoordinates(box, slot);
        return EntityBench.LimitsOf(GetEntityCore(box, slot));
    }

    public TrainingCaps GetTrainingCaps() => _save.Context switch
    {
        EntityContext.Gen1 or EntityContext.Gen2 => new TrainingCaps(15, 65535),
        _ when _save.Generation <= 5 => new TrainingCaps(31, 255),
        _ => new TrainingCaps(31, 252),
    };

    /// <summary>Format truth: Gen 1/2 store 4-bit DVs and 16-bit stat experience;
    /// Gen 3-5 allow 255 EVs per stat; Gen 6+ enforce 252. Writing a bigger raw
    /// value would wrap the underlying storage, so every writer clamps to these.</summary>
    internal static TrainingCaps TrainingCapsOf(PKM entity) => entity switch
    {
        GBPKM => new(15, 65535),
        _ when entity.Format is <= 5 => new(31, 255),
        _ => new(31, 252),
    };

    internal static int[] ClampAll(int[] values, int max)
    {
        for (var i = 0; i < values.Length; i++)
            values[i] = Math.Clamp(values[i], 0, max);
        return values;
    }

    // PKHeX's array APIs use HP/ATK/DEF/SPE/SPA/SPD. PKForge's UI and domain use
    // the conventional display order HP/ATK/DEF/SPA/SPD/SPE. Keep that translation
    // at the engine boundary so every editor, preset and summary agrees on identity.
    internal static int[] GetIVsInAppOrder(PKM entity) =>
        [entity.IV_HP, entity.IV_ATK, entity.IV_DEF, entity.IV_SPA, entity.IV_SPD, entity.IV_SPE];

    internal static int[] GetEVsInAppOrder(PKM entity) =>
        [entity.EV_HP, entity.EV_ATK, entity.EV_DEF, entity.EV_SPA, entity.EV_SPD, entity.EV_SPE];

    internal static void SetIVsFromAppOrder(PKM entity, IReadOnlyList<int> values) =>
        entity.SetIVs([values[0], values[1], values[2], values[5], values[3], values[4]]);

    internal static void SetEVsFromAppOrder(PKM entity, IReadOnlyList<int> values) =>
        entity.SetEVs([values[0], values[1], values[2], values[5], values[3], values[4]]);

    public bool RerollNatureKeepShiny(int box, int slot, int nature)
    {
        ThrowIfDisposed();
        ValidateCoordinates(box, slot);
        var wanted = (Nature)Math.Clamp(nature, 0, 24);
        var entity = GetEntityCore(box, slot);
        if (entity.Species == 0 || entity is GBPKM) return false;

        if (entity is not (G3PKM or G4PKM))
        {
            // Gen 5+ store nature as its own byte: nothing to preserve. The stats follow it, unless a mint holds them.
            entity.Nature = NatureEditTarget(entity, wanted, out var statNature);
            entity.StatAlignment = statNature;
            FollowStatInputs(entity, box);
            entity.RefreshChecksum();
            SetEntityCore(box, slot, entity);
            return true;
        }

        // Gen 3/4: nature is PID % 25. Roll a personality that lands the nature and
        // keeps the shiny state, gender, ability slot, and FR/LG Unown letter.
        if (!TrySetPidDerived(entity, wanted, null))
            return false;
        FollowStatInputs(entity, box);
        entity.RefreshChecksum();
        SetEntityCore(box, slot, entity);
        return true;
    }

    /// <summary>Gen 3-5 PID-coupled edits: rolls a personality that lands the
    /// requested nature and/or gender (and optionally a specific ability slot) while
    /// keeping the shiny state and every other PID-derived field. Gen 3 ability bits
    /// live in the IV word and Gen 5 hidden abilities in their own byte, so both
    /// survive untouched. Returns false without touching the entity when the request
    /// is impossible (a fixed-gender species asking for the other gender, etc.).</summary>
    internal static bool TrySetPidDerived(PKM entity, Nature? nature, byte? gender, int? abilityNumber = null)
    {
        if (entity is GBPKM) return false;
        var personal = PersonalTable.B2W2[entity.Species];
        var ratio = personal.Gender;
        if (gender is { } wantedGender && (PersonalInfo.IsSingleGender(ratio) || ratio == PersonalInfo.RatioMagicGenderless))
        {
            // One-gender and genderless species: the request either already holds or
            // no personality can satisfy it.
            if (EntityGender.GetFromPIDAndRatio(entity.PID, ratio) != wantedGender)
                return false;
            gender = null; // nothing to search for
        }
        if (nature is null && gender is null && abilityNumber is null)
            return true;

        var work = entity.Clone();
        var wasShiny = work.IsShiny;
        var targetNature = nature ?? (work.Format <= 4 ? work.Nature : (Nature?)null);
        var targetGender = gender ?? work.Gender;
        var targetAbility = abilityNumber ?? work.AbilityNumber;
        var unown = work.Version is GameVersion.FR or GameVersion.LG && work.Species == (int)Species.Unown;
        foreach (var pid in PidCandidates(work, ratio, targetNature, targetGender, targetAbility, wasShiny))
        {
            if (targetNature is { } n && pid % 25 != (byte)n) continue;
            if (EntityGender.GetFromPIDAndRatio(pid, ratio) != targetGender) continue;
            if (unown && EntityPID.GetUnownForm3(pid) != work.Form) continue;
            work.PID = pid;
            if (work.AbilityNumber != targetAbility) continue;
            if (work.IsShiny != wasShiny) continue;

            entity.PID = pid;
            // Gen 4/5 cache the gender in their own bits: mirror the new personality.
            if (gender is { } landed && entity is G4PKM or PK5)
                entity.Gender = landed;
            entity.RefreshChecksum();
            return true;
        }
        return false;
    }

    /// <summary>
    /// Guided PID construction for the PID-coupled generations. The low byte is chosen
    /// for the target gender (carrying the Gen 3/4 ability bit in bit 0); a free byte is
    /// rolled; and the high word is then PINNED so the TID^SID^PID xor collapses to a
    /// 3-bit value (shiny, star/square variants) or a forced bit 8 (non-shiny). Only the
    /// nature modulus (and Unown letters) stay to chance at 1-in-25 each: a few dozen tries
    /// at worst, where a blind search can fail after 5,000,000 of them. Every candidate is
    /// re-verified by the caller before it is applied.
    /// </summary>
    internal static IEnumerable<uint> PidCandidates(PKM entity, byte ratio, Nature? nature, byte targetGender, int targetAbility, bool wasShiny)
    {
        var generation34 = entity.Format <= 4;
        // AbilityNumber is a slot flag (1/2, or 4 for Gen 5 hidden abilities); the PID
        // stores the raw slot bit. 1 << bit must reproduce the captured AbilityNumber.
        var abilityBit = targetAbility is 2 ? 1 : 0;
        var idXor = entity.TID16 ^ entity.SID16;
        var fixedGender = PersonalInfo.IsSingleGender(ratio) || ratio == PersonalInfo.RatioMagicGenderless;
        var rnd = Random.Shared;

        for (var attempt = 0; attempt < 10_000; attempt++)
        {
            var low = (byte)rnd.Next(256);
            if (!fixedGender && EntityGender.GetFromPIDAndRatio(low, ratio) != targetGender)
                continue;
            if (generation34 && (low & 1) != abilityBit)
                continue; // Gen 3/4: the ability slot is PID bit 0

            var free = (byte)rnd.Next(256);
            // Variants keep bit 0 available for Gen 5's ability slot (PID bit 16).
            var variant = (byte)((rnd.Next(4) << 1) | abilityBit);
            var partial = idXor ^ low ^ (free << 8);
            var hi = wasShiny
                ? (ushort)((partial & 0xFFF8) | variant)
                : (ushort)(((partial ^ 0x0100) & 0xFFF8) | variant);

            yield return (uint)hi << 16 | (uint)free << 8 | low;
        }
    }

    public IReadOnlyList<int> GetMissingSpecies()
    {
        ThrowIfDisposed();
        var owned = new HashSet<int>();
        for (var box = 0; box < _save.BoxCount; box++)
        for (var slot = 0; slot < _save.BoxSlotCount; slot++)
        {
            var species = GetEntityCore(box, slot).Species;
            if (species != 0) owned.Add(species);
        }
        var missing = new List<int>();
        for (ushort species = 1; species <= _save.MaxSpeciesID; species++)
            if (!owned.Contains(species)) missing.Add(species);
        return missing;
    }

    public DexEntryState GetDexEntry(int species)
    {
        ThrowIfDisposed();
        ArgumentOutOfRangeException.ThrowIfLessThan(species, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(species, _save.MaxSpeciesID);
        var id = (ushort)species;
        return new DexEntryState(_save.GetSeen(id), _save.GetCaught(id));
    }

    public void SetDexEntry(int species, bool seen, bool caught)
    {
        ThrowIfDisposed();
        ArgumentOutOfRangeException.ThrowIfLessThan(species, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(species, _save.MaxSpeciesID);
        var id = (ushort)species;
        SetDexFlagsCore(id, seen, caught);
    }

    public bool IsDexSpecies(int species)
    {
        ThrowIfDisposed();
        // Battle Revolution has every species and no Pokédex.
        return _save is not SAV4BR && species >= 1 && species <= _save.MaxSpeciesID && _save.Personal.IsSpeciesInGame((ushort)species);
    }

    /// <summary>Dex setters only exist on SaveFile for Gen 1/2/3/6 — every other
    /// generation writes its Zukan block directly or the edit silently no-ops.</summary>
    private void SetDexFlagsCore(ushort species, bool seen, bool caught)
    {
        switch (_save)
        {
            case SAV8BSLuminescent lumi:
                lumi.SetDexEntry(species, seen, caught); // 2.x packed national dex, or 1.x's BDSP dex
                return;
            case SAV5 { Zukan: { } z5 }:
                if (seen)
                {
                    z5.SetSeen(species, 0, false, true);
                    z5.SetSeen(species, 1, false, true);
                }
                else
                {
                    z5.ClearSeen(species);
                }
                z5.SetCaught(species, caught);
                return;
            case SAV7 { Zukan: { } z7 }:
                z7.SetSeen(species, seen);
                z7.SetCaught(species, caught);
                return;
            // Let's Go is not a SAV7 (both derive from SAV_BEEF), but its Zukan7b is a Zukan7.
            case SAV7b { Zukan: { } z7b }:
                z7b.SetSeen(species, seen);
                z7b.SetCaught(species, caught);
                return;
            case SAV8LA la:
                SetDexFlagsLegendsArceus(la, species, seen, caught);
                return;
            case SAV9ZA { Zukan: { } z9a }:
                // Like Zukan9a.CompleteDex: species the game lacks have no entry to set.
                if (!_save.Personal.IsSpeciesInGame(species)) return;
                if (!seen)
                {
                    z9a.ClearDexEntryAll(species);
                }
                else
                {
                    // Zukan9a only sets seen and caught together; a seen-only entry drops the
                    // caught forms (and the language/display data that goes with them) after.
                    z9a.SetDexEntryAll(species);
                    if (!caught) z9a.GetEntry(species).ClearCaught();
                }
                return;
            case SAV4 { Dex: { } z4 }:
                z4.SetSeen(species, seen);
                z4.SetCaught(species, caught);
                return;
            case SAV8SWSH { Zukan: { } z8 }:
                for (var region = 0; region < 4; region++)
                    z8.SetSeenRegion(species, 0, region, seen);
                z8.SetCaught(species, caught);
                return;
            case SAV8BS { Zukan: { } z8b }:
                z8b.SetState(species, caught ? ZukanState8b.Caught
                    : seen ? ZukanState8b.Seen
                    : ZukanState8b.None);
                return;
            case SAV9SV { Zukan: { } z9 }:
            {
                if (caught)
                {
                    z9.SetDexEntryAll(species);
                }
                else if (!seen)
                {
                    z9.ClearDexEntryAll(species);
                }
                else if (z9.GetRevision() == (int)DexBlockMode9.Kitakami)
                {
                    // 2.0+ saves only expose the combined entry API, which also marks the
                    // species caught; drop the obtained forms again for a seen-only entry.
                    z9.SetDexEntryAll(species);
                    z9.DexKitakami.Get(species).ClearCaught();
                }
                else
                {
                    var entry = z9.DexPaldea.Get(species);
                    entry.SetSeen(true);
                    entry.SetCaught(false);
                }
                return;
            }
            default:
                _save.SetSeen(species, seen);
                _save.SetCaught(species, caught);
                return;
        }
    }

    /// <summary>Legends: Arceus reads "seen" from the research entry's updated flag and
    /// "caught" from any form's obtain flags. The updated flag has no public clear (PKHeX's
    /// own editor can't unset it either), so an entry once seen stays seen.</summary>
    private static void SetDexFlagsLegendsArceus(SAV8LA save, ushort species, bool seen, bool caught)
    {
        var dex = save.PokedexSave;
        // Species outside the Hisui dex have no statistics entries; touching their research
        // entry would only leave a "seen" mark the game never shows.
        if (!PersonalTable.LA.IsSpeciesInGame(species)) return;
        if (seen || caught) dex.SetPokeHasBeenUpdated(species);

        if (!caught)
        {
            var count = PersonalTable.LA[species].FormCount;
            for (byte form = 0; form < count; form++)
                if (dex.HasAnyPokeObtainFlags(species, form)) dex.SetPokeObtainFlags(species, form, 0);
            return;
        }
        if (save.GetCaught(species)) return;

        // One obtain bit on the first form Hisui has (Growlithe's is form 1): plain
        // (non-shiny, non-alpha), first gender the species has (bit 0 male/genderless, bit 1 female).
        var forms = PersonalTable.LA[species].FormCount;
        for (byte form = 0; form < forms; form++)
        {
            var info = PersonalTable.LA[species, form];
            if (!info.IsPresentInGame) continue;
            dex.SetPokeObtainFlags(species, form, info.OnlyFemale ? (byte)2 : (byte)1);
            return;
        }
    }

    public IReadOnlyList<NuzlockeCatch> GetNuzlockeReport()
    {
        ThrowIfDisposed();
        var catches = new List<(PKM Mon, int Box, int Slot)>();
        for (var box = 0; box < _save.BoxCount; box++)
        for (var slot = 0; slot < _save.BoxSlotCount; slot++)
        {
            var entity = GetEntityCore(box, slot);
            if (entity.Species != 0 && !entity.IsEgg && entity.MetLocation != 0)
                catches.Add((entity.Clone(), box, slot));
        }

        var report = new List<NuzlockeCatch>();
        foreach (var group in catches.GroupBy(c => c.Mon.MetLocation).OrderBy(g => g.Key))
        {
            var ordered = group
                .OrderBy(c => c.Mon.MetDate?.DayNumber ?? int.MaxValue)
                .ThenBy(c => c.Box).ThenBy(c => c.Slot).ToList();
            var first = ordered[0].Mon;
            var route = LocationNames.Of(first, first.MetLocation, false)
                ?? $"#{first.MetLocation}";
            for (var i = 0; i < ordered.Count; i++)
            {
                var mon = ordered[i].Mon;
                report.Add(new NuzlockeCatch(
                    route, mon.Species,
                    mon.IsNicknamed ? mon.Nickname : SpeciesName.GetSpeciesName(mon.Species, (int)LanguageID.English),
                    FirstCatch: i == 0,
                    mon.MetDate?.ToString("yyyy-MM-dd")));
            }
        }
        return report;
    }

    // ── Encounter cards ──

    public IReadOnlyList<EncounterCard> GetEncounterCards(int species, int form)
    {
        ThrowIfDisposed();
        return BuildEncounterCards(species, form).Cards;
    }

    /// <summary>
    /// Cards plus their source encounters, in gallery order. A saved game keeps its pair
    /// id (Diamond/Pearl files both report DP), so every concrete game behind that id is
    /// described and identical entries collapse. Placement indexes the SAME list, so a
    /// card the user picked always materializes as the encounter they saw.
    /// </summary>
    private (List<EncounterCard> Cards, List<IEncounterable> Encounters) BuildEncounterCards(int species, int form)
    {
        var cards = new List<EncounterCard>();
        var encounters = new List<IEncounterable>();
        var seen = new HashSet<(string Kind, string Location, int Min, int Max)>();
        foreach (var version in EncounterDatabase.ConcreteVersions(_save.Version))
        {
            foreach (var encounter in EncounterDatabase.Enumerate(_save, species, form, version))
            {
                var card = EncounterDatabase.ToCard(encounter);
                if (!seen.Add((card.Kind, card.Location, card.LevelMin, card.LevelMax)))
                    continue;
                cards.Add(card);
                encounters.Add(encounter);
            }
        }

        var order = Enumerable.Range(0, cards.Count).ToList();
        order.Sort((x, y) => EncounterDatabase.Compare(cards[x], cards[y]));
        return ([.. order.Select(i => cards[i])], [.. order.Select(i => encounters[i])]);
    }

    public GenerationOutcome PlaceEncounter(int species, int form, int cardIndex, int targetBox, int targetSlot)
    {
        ThrowIfDisposed();
        ValidateCoordinates(targetBox, targetSlot);
        if (targetBox != -1 && GetEntityCore(targetBox, targetSlot).Species != 0)
            return new GenerationOutcome(false, "The destination slot is occupied.");

        var (_, encounters) = BuildEncounterCards(species, form);
        if ((uint)cardIndex >= (uint)encounters.Count)
            return new GenerationOutcome(false, "That encounter card no longer exists.");
        var enc = encounters[cardIndex];
        if (enc is not IEncounterConvertible convertible)
            return new GenerationOutcome(false, "This encounter cannot be turned into a Pokémon.");

        PKM placed;
        try { placed = convertible.ConvertToPKM(_save); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or FormatException)
        {
            return new GenerationOutcome(false, "This encounter could not be converted for this save.");
        }
        if (BattleRevolutionTrainers.FormRefusal(_save, placed.Species, placed.Form) is { } lacks)
            return new GenerationOutcome(false, lacks);
        placed = BattleRevolutionTrainers.Native(_save, placed);
        if (placed.Species == 0 || !new LegalityAnalysis(placed).Valid)
            return new GenerationOutcome(false, "The converted Pokémon would not be legal, so nothing was changed.");

        if (targetBox == -1)
        {
            if (_save.PartyCount >= 6)
                return new GenerationOutcome(false, "The party is full.");
            InsertParty(placed, ImportReceived);
        }
        else
        {
            // Caught here, so the save's dex registers it the way the game would.
            _save.SetBoxSlotAtIndex(placed, targetBox, targetSlot, ImportReceived);
        }

        var card = EncounterDatabase.ToCard(enc);
        var name = SpeciesName.GetSpeciesName(placed.Species, (int)LanguageID.English);
        var where = string.IsNullOrEmpty(card.Location) ? card.Kind.ToLowerInvariant() : $"from {card.Location}";
        return new GenerationOutcome(true, $"Placed a legal {name} {where}.");
    }

    public void ReleaseSlot(int box, int slot)
    {
        ThrowIfDisposed();
        ValidateCoordinates(box, slot);
        DeleteEntityCore(box, slot);
    }

    /// <summary>
    /// Imports through official routes only. A backwards (downgrade) conversion is refused
    /// here because this path has no way to show its warnings; the transfer flows, which
    /// preview them, go through <see cref="ImportSlotWithReport"/>.
    /// </summary>
    public bool ImportSlot(int box, int slot, byte[] fileBytes, string? format = null) =>
        ImportCore(box, slot, fileBytes, format, allowBackwards: false, out _) is not null;

    /// <summary>
    /// <see cref="ImportSlot"/> with the conversion's report, downgrades included: the landed
    /// entity, whether it went backwards, and every compromise made on the way. Null when
    /// nothing was written; <paramref name="refusal"/> then says why in plain language when
    /// a reason is known. Callers must show <see cref="TransferConversion.Warnings"/>.
    /// </summary>
    public TransferConversion? ImportSlotWithReport(int box, int slot, byte[] fileBytes, out string? refusal, string? format = null) =>
        ImportCore(box, slot, fileBytes, format, allowBackwards: true, out refusal);

    private TransferConversion? ImportCore(int box, int slot, byte[] fileBytes, string? format, bool allowBackwards, out string? refusal)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(fileBytes);
        refusal = null;
        // Same-size formats (PK6/PK7, PK8/PB8, PK9/PA9) are ambiguous from bytes alone. A
        // recorded format is authoritative; without one, prefer the target save's context.
        // A ROM hack's record is read for this very save.
        RadicalRed.CfruTraveler.Reading? traveler = null;
        if (HackEntity.Recognize(format, fileBytes) is { } hackFormat)
            traveler = HackEntity.For(fileBytes, hackFormat, _save, out refusal);
        var imported = traveler is not null ? traveler.Entity : refusal is null ? EntityBytes.Parse(fileBytes, format, _save.Context) : null;
        if (imported is null || imported.Species == 0)
        {
            refusal ??= "This is not a readable Pokémon file.";
            return null;
        }
        var conversion = CrossFormatConverter.Convert(imported, _save, out refusal, traveler?.Hack);
        if (conversion is null) return null;
        // Whatever the route, a slot never takes another species, or none, for the one that was sent.
        if (conversion.Entity.Species != imported.Species)
        {
            refusal = "PKForge can't convert this Pokémon for this game.";
            return null;
        }
        HistoryTripPlan? trip = null;
        // What a hack's record was read into is no copy it ever was: history has nothing to keep of it.
        if (traveler?.Hack is null && HistorySource?.Invoke() is { } history)
            (conversion, trip) = PokemonHistoryService.Apply(history, imported, conversion, _save);
        if (conversion.Backwards && !allowBackwards)
        {
            refusal = "Only the transfer flow can take a Pokémon back to an older game, because it shows what the downgrade changes.";
            return null;
        }
        if (box == -1)
        {
            if (_save.PartyCount >= 6)
            {
                refusal = "The party is full.";
                return null;
            }
            InsertParty(conversion.Entity, ImportReceived);
            QueueHistory(trip, conversion.Entity);
            return conversion;
        }
        // Received, so the save's dex registers it the way the game would.
        _save.SetBoxSlotAtIndex(conversion.Entity, box, slot, ImportReceived);
        QueueHistory(trip, conversion.Entity);
        return conversion;
    }

    /// <summary>
    /// Pokémon History for this session: the store while the player has it on, else null (the
    /// default: transfers behave exactly as without it). Imports read it to restore a Pokémon
    /// coming back to a format it has been in; what they moved is remembered only by
    /// <see cref="CommitHistory"/>, which the write paths call once the save is written, so a dry
    /// run (a transfer preview, the hex editor, a refused write) never leaves a trace.
    /// </summary>
    public Func<IPokemonHistoryStore?>? HistorySource { get; set; }

    private readonly List<(HistoryTripPlan Trip, PKM Landed)> _pendingHistory = [];

    /// <summary>Holds a transfer for the history until the save that took it is written.</summary>
    internal void QueueHistory(HistoryTripPlan? trip, PKM landed)
    {
        if (trip is not null) _pendingHistory.Add((trip, landed.Clone()));
    }

    /// <summary>The transfers waiting for this save's write, for tests and diagnostics.</summary>
    internal int PendingHistoryCount => _pendingHistory.Count;

    public void CommitHistory()
    {
        if (_pendingHistory.Count == 0) return;
        if (HistorySource?.Invoke() is { } store)
        {
            var now = DateTimeOffset.Now;
            foreach (var (trip, landed) in _pendingHistory)
            {
                try { PokemonHistoryService.Commit(store, trip, landed, now); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // History is a keepsake: a full disk never stops the save itself from being written.
                }
            }
        }
        _pendingHistory.Clear();
    }

    public IReadOnlyList<JournalMon> GetJournalRoster()
    {
        ThrowIfDisposed();
        var roster = new List<JournalMon>();
        void Add(PKM mon)
        {
            if (mon.Species == 0 || mon.IsEgg) return;
            // What the game never rewrites, so a Pokémon is still itself after it levels or evolves.
            var key = string.Join(':', mon.PID, mon.EncryptionConstant, mon.TID16, mon.SID16, mon.OriginalTrainerName,
                mon.IV_HP, mon.IV_ATK, mon.IV_DEF, mon.IV_SPA, mon.IV_SPD, mon.IV_SPE);
            string? met = null;
            if (mon.MetLocation != 0 || mon.Format >= 3)
                met = LocationNames.Of(mon, mon.MetLocation, false);
            roster.Add(new JournalMon(key, mon.Species, mon.Form, mon.CurrentLevel,
                mon.IsNicknamed ? mon.Nickname : null, string.IsNullOrWhiteSpace(met) ? null : met));
        }
        // Let's Go's party is in its boxes: read there, once.
        for (var slot = 0; _save.HasParty && slot < _save.PartyCount; slot++) Add(_save.GetPartySlotAtIndex(slot));
        for (var box = 0; box < _save.BoxCount; box++)
        for (var slot = 0; slot < _save.BoxSlotCount; slot++)
            Add(_save.GetBoxSlotAtIndex(box, slot));
        return roster;
    }

    public SaveBadges? GetBadges()
    {
        ThrowIfDisposed();
        try
        {
            return _save switch
            {
                SAV1 gen1 => SaveBadges.FromMask(BadgeSet.Kanto, gen1.Badges),
                // Johto's eight in the low byte, Kanto's in the next.
                SAV2 gen2 => SaveBadges.FromMask(BadgeSet.JohtoKanto, gen2.Badges),
                SAV3FRLG frlg => SaveBadges.FromMask(BadgeSet.Kanto, frlg.Badges),
                SAV3RS or SAV3E => SaveBadges.FromMask(BadgeSet.Hoenn, ((SAV3)_save).Badges),
                SAV4HGSS hgss => SaveBadges.FromMask(BadgeSet.JohtoKanto, hgss.Badges | (hgss.Badges16 << 8)),
                SAV4Sinnoh sinnoh => SaveBadges.FromMask(BadgeSet.Sinnoh, sinnoh.Badges),
                SAV5BW bw => SaveBadges.FromMask(BadgeSet.Unova, bw.Misc.Badges),
                SAV5B2W2 b2w2 => SaveBadges.FromMask(BadgeSet.Unova2, b2w2.Misc.Badges),
                SAV6XY xy => SaveBadges.FromMask(BadgeSet.Kalos, xy.Badges),
                SAV6AO oras => SaveBadges.FromMask(BadgeSet.Hoenn, oras.Badges),
                SAV8SWSH swsh => SaveBadges.FromMask(BadgeSet.Galar, swsh.Badges),
                // Brilliant Diamond / Shining Pearl keep eight system flags, read as a count.
                SAV8BS bdsp => SaveBadges.Counted(bdsp.FlagWork.BadgeCount(), BadgeSet.Sinnoh),
                _ => null,
            };
        }
        catch (Exception error) when (error is ArgumentException or IndexOutOfRangeException or InvalidOperationException)
        {
            return null; // a layout the badge offsets do not fit
        }
    }

    public TrainerInfo GetTrainer()
    {
        ThrowIfDisposed();
        return new TrainerInfo(_save.OT, _save.TID16, _save.SID16, ReadMoneySafe(), _save.Gender,
            _save.TrainerIDDisplayFormat == TrainerIDFormat.SixDigit);
    }

    public void SetTrainer(TrainerInfo trainer)
    {
        ThrowIfDisposed();
        // Battle Revolution takes a trainer without a name for a free place, and starts over in it.
        if (_save is SAV4BR && string.IsNullOrWhiteSpace(trainer.Name))
            throw new InvalidOperationException("A Battle Revolution trainer needs a name.");
        // Checked before anything is written, so a refused name leaves the save untouched.
        if (!string.Equals(_save.OT, trainer.Name, StringComparison.Ordinal) && trainer.Name.Length > 0)
            trainer = trainer with { Name = NameCharset.FitForSave(_save, trainer.Name, NameField.TrainerName, _save.MaxStringLengthTrainer) };
        if (_save is SAV3 sav3 && !string.Equals(_save.OT, trainer.Name, StringComparison.Ordinal))
            PrefillTrainerName3(sav3.SmallBlock.OriginalTrainerTrash, sav3.Japanese);
        _save.OT = trainer.Name;
        if (_save is SAV4BR revolution)
        {
            // Written only when it changes: what follows the name in its buffer is the game's own.
            if (!string.Equals(revolution.CurrentOT, trainer.Name, StringComparison.Ordinal)) revolution.CurrentOT = trainer.Name;
            _save.OT = revolution.CurrentOT;
        }
        if (!string.Equals(_save.OT, trainer.Name, StringComparison.Ordinal))
            throw new InvalidOperationException("This save's character set cannot store that trainer name.");
        _save.TID16 = (ushort)Math.Clamp(trainer.TID, 0, ushort.MaxValue);
        _save.SID16 = (ushort)Math.Clamp(trainer.SID, 0, ushort.MaxValue);
        if (_save is SAV4BR written) BattleRevolutionTrainers.ReadOwner(written);
        // Some contexts (SV blanks, for example) do not carry a typed money block;
        // identity edits must still work there.
        if (ReadMoneySafe() != trainer.Money)
        {
            try { _save.Money = trainer.Money; }
            catch (ArgumentOutOfRangeException) { }
        }
        _save.Gender = (byte)Math.Clamp(trainer.Gender, 0, 1);
    }

    private uint ReadMoneySafe()
    {
        try { return _save.Money; }
        catch (ArgumentOutOfRangeException) { return 0; }
    }

    public GenerationOutcome MakeMine(int box, int slot, TrainerProfile? profile = null)
    {
        ThrowIfDisposed();
        ValidateCoordinates(box, slot);
        var source = GetEntity(box, slot);
        if (source.Species == 0)
            return new GenerationOutcome(false, "Empty slot.");

        var entity = source.Clone();
        if (!MakeOwned(entity, profile, out var failure))
            return new GenerationOutcome(false, failure ?? "That ownership change is not legal, so nothing was changed.");

        if (box == -1)
            _save.SetPartySlotAtIndex(entity, slot, ImportNone);
        else
            _save.SetBoxSlotAtIndex(entity, box, slot, ImportNone);
        var ownerName = profile?.DisplayName ?? _save.OT;
        return new GenerationOutcome(true, $"Made yours using {ownerName}.");
    }

    /// <summary>Rewrites one entity's ownership in place. The caller must clone first
    /// when the source bytes must remain untouched on failure.</summary>
    internal bool MakeOwned(PKM entity, TrainerProfile? profile, out string? failure)
    {
        failure = null;
        var before = new LegalityAnalysis(entity);
        if (!IsPlayerOriginalTrainer(before.EncounterOriginal))
        {
            failure = "This Pokémon has a fixed event or in-game-trade OT and cannot be made yours legally.";
            return false;
        }

        // A profile name typed elsewhere may not exist in this game's charset (Latin on a
        // Japanese Gen 1-3 save): mapped, or refused before anything changes.
        var ownerName = profile?.OriginalTrainer ?? _save.OT;
        if (ownerName.Length > 0 && !string.Equals(ownerName, _save.OT, StringComparison.Ordinal))
        {
            try { ownerName = NameCharset.FitTrainerName(entity, ownerName); }
            catch (InvalidOperationException error)
            {
                failure = error.Message;
                return false;
            }
        }
        var wasShiny = entity.IsShiny;
        SetOriginalTrainerName(entity, ownerName, _save);
        entity.TID16 = (ushort)Math.Clamp(profile?.TID ?? _save.TID16, 0, ushort.MaxValue);
        entity.SID16 = entity.Format < 3 || entity.VC
            ? (ushort)0
            : (ushort)Math.Clamp(profile?.SID ?? _save.SID16, 0, ushort.MaxValue);
        entity.OriginalTrainerGender = (byte)Math.Clamp(profile?.Gender ?? _save.Gender, 0, 1);
        var ownerInfo = new SimpleTrainerInfo(_save)
        {
            OT = entity.OriginalTrainerName,
            TID16 = entity.TID16,
            SID16 = entity.SID16,
            Gender = entity.OriginalTrainerGender,
        };
        entity.SetHandlerAndMemory(ownerInfo, before.EncounterOriginal);
        // Handler repair follows PKHeX transfer rules (VC entities cannot store a SID,
        // for example); ownership is reapplied within those format limits.
        SetOriginalTrainerName(entity, ownerInfo.OT, _save);
        entity.TID16 = ownerInfo.TID16;
        entity.SID16 = entity.Format < 3 || entity.VC ? (ushort)0 : ownerInfo.SID16;
        entity.OriginalTrainerGender = ownerInfo.Gender;

        if (entity.IsShiny != wasShiny)
        {
            if (wasShiny) entity.SetShiny();
            else ShinySwitch.TurnOff(entity);
        }
        if (entity is IObedienceLevel obedience)
            // PKHeX suggests its present level to any Pokémon not from Scarlet or Violet; one caught in
            // Legends: Z-A obeys from the level it was met at too, or it is refused as the player's own.
            obedience.ObedienceLevel = entity.Version is GameVersion.ZA
                ? (byte)entity.MetLevel
                : obedience.GetSuggestedObedienceLevel(entity, (byte)entity.MetLevel);

        entity.RefreshChecksum();
        var after = new LegalityAnalysis(entity);
        if (!after.Valid)
        {
            var first = after.Report(verbose: false)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .FirstOrDefault() ?? "no legal combination";
            failure = $"That ownership change would make this Pokémon illegal ({first}), so nothing was changed.";
            return false;
        }
        return true;
    }

    /// <summary>Writes an OT name the way a Gen 3 Pokémon gets one. The games copy the save's
    /// name buffer byte for byte, and the naming screen pre-fills that buffer with terminators
    /// (Japanese: 5 characters and a terminator, the alignment bytes stay zero). A plain
    /// overwrite keeps the old name's tail after the new terminator, which PKHeX rightly flags
    /// as "Final terminator missing". Other formats have no such buffer rule.</summary>
    internal static void SetOriginalTrainerName(PKM entity, string name, SaveFile? owner = null)
    {
        if (entity is PK3 pk3)
        {
            var trash = pk3.OriginalTrainerTrash;
            if (owner is SAV3 sav3 && sav3.Japanese == pk3.Japanese && string.Equals(sav3.OT, name, StringComparison.Ordinal))
            {
                sav3.SmallBlock.OriginalTrainerTrash[..trash.Length].CopyTo(trash);
                return;
            }
            PrefillTrainerName3(trash, pk3.Japanese);
        }
        entity.OriginalTrainerName = name;
    }

    /// <summary>The Gen 3 naming screen's buffer before a name is written: terminators for
    /// every character the language allows plus one, zero beyond.</summary>
    private static void PrefillTrainerName3(Span<byte> buffer, bool japanese)
    {
        buffer.Clear();
        buffer[..Math.Min(buffer.Length, japanese ? 6 : 8)].Fill(StringConverter3.TerminatorByte);
    }

    /// <summary>Mirrors PKHeX's trainer-name verifier: fixed-OT trades, event gifts,
    /// and fixed-ID encounters cannot be rewritten as a player catch.</summary>
    private static bool IsPlayerOriginalTrainer(IEncounterTemplate encounter) => encounter switch
    {
        IFixedTrainer { IsFixedTrainer: true } => false,
        MysteryGift { IsEgg: false } => false,
        ITrainerID16ReadOnly => false,
        _ => true,
    };

    public DexProgress GetDexProgress()
    {
        ThrowIfDisposed();
        var seen = 0;
        var caught = 0;
        for (ushort species = 1; species <= _save.MaxSpeciesID; species++)
        {
            if (_save.GetSeen(species)) seen++;
            if (_save.GetCaught(species)) caught++;
        }
        return new DexProgress(seen, caught, _save is SAV4BR ? 0 : _save.MaxSpeciesID);
    }

    public void CompleteDex()
    {
        ThrowIfDisposed();
        for (ushort species = 1; species <= _save.MaxSpeciesID; species++)
            SetDexFlagsCore(species, seen: true, caught: true);
    }

    public IReadOnlyList<BagPouch> GetBag()
    {
        ThrowIfDisposed();
        return _save.Inventory.Pouches
            .Select(pouch => new BagPouch(
                pouch.Type.ToString(),
                pouch.Items.Where(item => item.Index != 0 && item.Count > 0)
                    .Select(item => new BagItem(item.Index, item.Count)).ToList()))
            .ToList();
    }

    public IReadOnlyList<string> GetItemNames()
    {
        ThrowIfDisposed();
        var names = GameInfo.Strings.GetItemStrings(_save.Context, _save.Version);
        // Legends: Z-A's table ends in ids PKHeX leaves without a string at all. Every reader
        // treats an empty name as "no such item", so an unnamed id is handed over as one.
        return names.Contains(null!) ? [.. names.Select(name => name ?? "")] : names;
    }

    public IReadOnlyList<int> GetPouchLegalItems(string pouchName)
    {
        ThrowIfDisposed();
        var bag = _save.Inventory;
        var pouch = bag.Pouches.FirstOrDefault(p => p.Type.ToString() == pouchName);
        if (pouch is null) return [];
        return bag.Info.GetItems(pouch.Type).ToArray().Select(id => (int)id).ToList();
    }

    public int SetItemCount(string pouchName, int itemId, int count)
    {
        ThrowIfDisposed();
        var bag = _save.Inventory;
        var pouch = bag.Pouches.FirstOrDefault(p => p.Type.ToString() == pouchName)
            ?? throw new InvalidOperationException($"No pouch named {pouchName}.");
        count = bag.Clamp(pouch.Type, itemId, count);

        var existing = pouch.Items.FirstOrDefault(i => i.Index == itemId);
        if (existing is not null)
        {
            existing.Count = count;
            if (count <= 0) existing.Clear();
        }
        else if (count > 0)
        {
            var emptyIndex = Array.FindIndex(pouch.Items, i => i.Index == 0 || i.Count <= 0);
            if (emptyIndex < 0) throw new InvalidOperationException("The pouch is full.");
            // Create a clean entry instead of retaining format-specific flags from a
            // stale zero-count slot. Gen IV in particular expects occupied entries to
            // form one dense prefix; PKHeX can parse entries beyond a hole that the
            // games themselves do not show.
            pouch.Items[emptyIndex] = pouch.GetEmpty(itemId, count);
        }
        pouch.ClearCount0();
        // These games keep their machines and berries by number, but Gen 4 only sorts them when it adds one itself.
        if (existing is null && count > 0 && _save is SAV3 or SAV4 && pouch.Type is InventoryType.TMHMs or InventoryType.Berries)
            pouch.SortBy<InventoryItem, int>(item => item.Index == 0 ? int.MaxValue : item.Index);
        bag.CopyTo(_save);
        return count;
    }

    public IReadOnlyList<CountedEntry> GetPokeBeans()
    {
        ThrowIfDisposed();
        if (_save is not SAV7 sav) return [];

        var names = ResortSave7.GetBeanIndexNames();
        var beans = new List<CountedEntry>(names.Length);
        for (var i = 0; i < names.Length; i++)
            beans.Add(new CountedEntry(i, names[i].Replace("LightBlue", "Light Blue", StringComparison.Ordinal), sav.ResortSave.GetPokebeanCount(i), byte.MaxValue));
        return beans;
    }

    public int SetPokeBeanCount(int index, int count)
    {
        ThrowIfDisposed();
        if (_save is not SAV7 sav)
            throw new NotSupportedException("This game has no Poké Pelago Bean storage.");
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)ResortSave7.BEANS_MAX);

        sav.ResortSave.SetPokebeanCount(index, count);
        return sav.ResortSave.GetPokebeanCount(index);
    }

    public IReadOnlyList<UndergroundItem> GetGrandUndergroundItems()
    {
        ThrowIfDisposed();
        if (_save is not SAV8BS sav) return [];

        // This BDSP-specific table includes spheres, statues, and pedestals, which do
        // not exist in the normal Bag item-name table.
        var names = Util.GetStringList("text_ug_item_en");
        return sav.Underground.ReadItems()
            .Where(item => item.Type != UgItemType.None)
            .Select(item => new UndergroundItem(
                item.Index,
                (uint)item.Index < (uint)names.Length && !string.IsNullOrWhiteSpace(names[item.Index])
                    ? names[item.Index]
                    : $"Underground item {item.Index}",
                item.Type.ToString(),
                Math.Clamp(item.Count, 0, item.MaxValue),
                item.MaxValue))
            .ToList();
    }

    public int SetGrandUndergroundItemCount(int itemId, int count)
    {
        ThrowIfDisposed();
        if (_save is not SAV8BS sav)
            throw new NotSupportedException("This game has no Grand Underground inventory.");

        var items = sav.Underground.ReadItems();
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)itemId, (uint)items.Count);
        var item = items[itemId];
        if (item.Type == UgItemType.None)
            throw new ArgumentOutOfRangeException(nameof(itemId), "This is not a Grand Underground item.");

        item.Count = Math.Clamp(count, 0, item.MaxValue);
        sav.Underground.WriteItems(items);
        return item.Count;
    }

    // ── Day Care / Nursery ─────────────────────────────────────────────────

    public DaycareInfo GetDaycare()
    {
        ThrowIfDisposed();
        var facilities = GetDaycareFacilities();
        if (facilities.Count == 0)
            return new DaycareInfo(false, []);

        var result = new List<DaycareFacility>(facilities.Count);
        for (var facilityIndex = 0; facilityIndex < facilities.Count; facilityIndex++)
        {
            var facility = facilities[facilityIndex];
            var slots = new List<DaycareSlot>(facility.DaycareSlotCount);
            for (var slot = 0; slot < facility.DaycareSlotCount; slot++)
            {
                var occupied = facility.IsDaycareOccupied(slot);
                if (!occupied)
                {
                    slots.Add(new DaycareSlot(slot, false, string.Empty, string.Empty, 0, null));
                    continue;
                }

                var entity = _save.GetStoredSlot(facility.GetDaycareSlot(slot).Span);
                slots.Add(new DaycareSlot(slot, entity.Species != 0,
                    entity.Species == 0 ? string.Empty : SpeciesName.GetSpeciesName(entity.Species, (int)LanguageID.English),
                    entity.Species == 0 ? string.Empty : entity.Nickname,
                    entity.Species == 0 ? 0 : entity.CurrentLevel,
                    facility is IDaycareExperience experience ? experience.GetDaycareEXP(slot) : null,
                    entity.Species, entity.Form, entity.IsShiny));
            }

            result.Add(new DaycareFacility(
                facilities.Count == 1 ? "Day Care" : $"Day Care {facilityIndex + 1}",
                facility is IDaycareEggState egg && egg.IsEggAvailable,
                slots));
        }
        return new DaycareInfo(true, result);
    }

    public DaycareWithdrawal WithdrawDaycareToFirstEmptyBox(int facilityIndex, int slot)
    {
        ThrowIfDisposed();
        var facilities = GetDaycareFacilities();
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)facilityIndex, (uint)facilities.Count);
        var facility = facilities[facilityIndex];
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)slot, (uint)facility.DaycareSlotCount);
        if (!facility.IsDaycareOccupied(slot))
            throw new InvalidOperationException("That Day Care slot is empty.");

        var entity = _save.GetStoredSlot(facility.GetDaycareSlot(slot).Span);
        if (entity.Species == 0)
            throw new InvalidOperationException("That Day Care slot contains no valid Pokémon.");
        if (!TryGetFirstEmptyBoxSlot(out var destinationBox, out var destinationSlot))
            throw new InvalidOperationException("Every PC box is full. Free a box slot before withdrawing this Pokémon.");

        // The entity is already native to this save. Suppress import-side dex, record,
        // and handler changes; this is the same operation as withdrawing in-game.
        _save.SetBoxSlotAtIndex(entity, destinationBox, destinationSlot, EntityImportSettings.None);

        // Implementations differ: some have an occupied flag, some infer it from the
        // entity, and some retain party-format padding. Clearing the supplied slot first
        // is the common invariant, then the format-specific flag is safely cleared.
        facility.GetDaycareSlot(slot).Span.Clear();
        facility.SetDaycareOccupied(slot, false);
        return new DaycareWithdrawal(destinationBox, destinationSlot,
            SpeciesName.GetSpeciesName(entity.Species, (int)LanguageID.English));
    }

    private List<IDaycareStorage> GetDaycareFacilities() => _save switch
    {
        IDaycareMulti multi => Enumerable.Range(0, multi.DaycareCount).Select(index => multi[index]).ToList(),
        IDaycareStorage storage => [storage],
        _ => [],
    };

    private bool TryGetFirstEmptyBoxSlot(out int box, out int slot)
    {
        for (box = 0; box < _save.BoxCount; box++)
        {
            for (slot = 0; slot < _save.BoxSlotCount; slot++)
            {
                if (_save.GetBoxSlotAtIndex(box, slot).Species == 0)
                    return true;
            }
        }
        box = slot = -1;
        return false;
    }

    // ── Fashion ────────────────────────────────────────────────────────────

    public bool SupportsLegalFashionUnlock => _save is SAV8SWSH or SAV6XY;

    public void UnlockAllLegalFashion()
    {
        ThrowIfDisposed();
        switch (_save)
        {
            case SAV8SWSH swsh: swsh.Fashion.UnlockAllLegal(); break;
            // PKHeX's X/Y routine writes the fixed "everything owned" pattern, which keeps
            // the unused and unobtainable bits clear.
            case SAV6XY xy: xy.Fashion.UnlockAllAccessories(); break;
            default: throw new NotSupportedException("Legal wardrobe unlocks are supported for Pokémon X, Y, Sword and Shield only.");
        }
    }

    /// <summary>The X/Y Style field is one byte; PKHeX's trainer editor accepts 0-255.</summary>
    public const int MaxStylePoints = byte.MaxValue;

    public bool SupportsStylePoints => _save is SAV6XY;

    public int GetStylePoints()
    {
        ThrowIfDisposed();
        return _save is SAV6XY xy ? xy.Situation.Style : 0;
    }

    public void SetStylePoints(int value)
    {
        ThrowIfDisposed();
        if (_save is not SAV6XY xy)
            throw new NotSupportedException("Style points exist in Pokémon X and Y only.");
        xy.Situation.Style = Math.Clamp(value, 0, MaxStylePoints);
    }

    // ── Mystery Gift inbox ────────────────────────────────────────────────

    public MysteryGiftInbox GetMysteryGiftInbox()
    {
        ThrowIfDisposed();
        if (_save is not IMysteryGiftStorageProvider provider)
            return new MysteryGiftInbox(false, []);

        var storage = provider.MysteryGiftStorage;
        var cards = new List<MysteryGiftCard>(storage.GiftCountMax);
        for (var slot = 0; slot < storage.GiftCountMax; slot++)
        {
            var gift = storage.GetMysteryGift(slot);
            if (gift.IsEmpty)
                continue;

            var title = gift.CardTitle.Replace('\u3000', ' ').Trim();
            if (string.IsNullOrWhiteSpace(title))
                title = $"Card {slot + 1}";
            cards.Add(new MysteryGiftCard(
                slot,
                gift.CardID,
                title,
                gift.Type,
                gift.IsEntity,
                gift.Species,
                gift.LevelMin,
                gift.GiftUsed,
                gift is WR7));
        }
        return new MysteryGiftInbox(true, cards);
    }

    public TrainerRecordsInfo GetTrainerRecords()
    {
        ThrowIfDisposed();
        if (_save is not ITrainerStatRecord records)
            return new TrainerRecordsInfo(false, []);
        var entries = new TrainerRecordEntry[records.RecordCount];
        for (var i = 0; i < entries.Length; i++)
            entries[i] = new TrainerRecordEntry(i, records.GetRecord(i), records.GetRecordMax(i));
        return new TrainerRecordsInfo(true, entries);
    }

    // ── Trainer statistics: playtime and currency counters ────────────────

    /// <summary>Every BP-bearing format caps at 9999 in-game, and the raw storages
    /// (u16 Gen 4-8, u32 Gen 7/BDSP) all hold it comfortably.</summary>
    private const int MaxBattlePoints = 9999;

    private bool SupportsBattlePoints => _save is SAV3E or SAV4 or SAV5 or SAV6 or SAV7 or SAV8SWSH or SAV8BS;
    private bool SupportsCoins => _save is SAV1 or SAV2 or SAV3 or SAV4;

    public TrainerStats GetTrainerStats()
    {
        ThrowIfDisposed();
        return new TrainerStats(
            SupportsPlayTime: true,
            PlayTimeHours: _save.PlayedHours,
            PlayTimeMinutes: _save.PlayedMinutes,
            PlayTimeHoursMax: _save is SAV1 ? byte.MaxValue : ushort.MaxValue,
            SupportsBP: SupportsBattlePoints,
            BP: SupportsBattlePoints ? ReadBattlePoints() : 0,
            BPMax: MaxBattlePoints,
            SupportsCoins: SupportsCoins,
            Coins: SupportsCoins ? ReadCoins() : 0,
            CoinsMax: _save.MaxCoins,
            SupportsWatts: SupportsWatts,
            Watts: SupportsWatts ? ReadWatts() : 0,
            WattsMax: MaxSevenDigits,
            SupportsFestaCoins: _save is SAV7,
            FestaCoins: _save is SAV7 s7 ? s7.Festa.FestaCoins : 0,
            FestaCoinsMax: MaxSevenDigits,
            SupportsLeaguePoints: SupportsLeaguePoints,
            LeaguePoints: SupportsLeaguePoints ? (int)Math.Min(((SAV9SV)_save).LeaguePoints, MaxSevenDigits) : 0,
            LeaguePointsMax: MaxSevenDigits,
            SupportsBlueberryPoints: SupportsBlueberryPoints,
            BlueberryPoints: SupportsBlueberryPoints ? (int)Math.Min(((SAV9SV)_save).BlueberryPoints, MaxSevenDigits) : 0,
            BlueberryPointsMax: MaxSevenDigits);
    }

    /// <summary>Watts, Festival Coins, League Points and Blueberry Points all show seven
    /// digits in-game; PKHeX caps Festival Coins and Sword/Shield Watts there too.</summary>
    private const int MaxSevenDigits = 9_999_999;

    private bool SupportsWatts => _save is SAV4HGSS or SAV8SWSH;

    // Scarlet/Violet keep both as u32 blocks. The Indigo Disk adds the Blueberry one, so an
    // older save has nowhere to keep them; a block not yet typed (as on a blank save) holds no value.
    private bool SupportsLeaguePoints => HasUInt32Block(SaveBlockAccessor9SV.KLeaguePoints);
    private bool SupportsBlueberryPoints => HasUInt32Block(SaveBlockAccessor9SV.KBlueberryPoints);

    private bool HasUInt32Block(uint key) =>
        _save is SAV9SV sv && sv.Blocks.TryGetBlock(key, out var block) && block.Type == SCTypeCode.UInt32;

    private int ReadWatts() => _save switch
    {
        SAV4HGSS hgss => (int)Math.Min(hgss.PokewalkerWatts, MaxSevenDigits),
        SAV8SWSH sw => (int)Math.Min(sw.MyStatus.Watt, MaxSevenDigits),
        _ => 0,
    };

    private void WriteWatts(int value)
    {
        var clamped = Math.Clamp(value, 0, MaxSevenDigits);
        switch (_save)
        {
            case SAV4HGSS hgss: hgss.PokewalkerWatts = (uint)clamped; break;
            case SAV8SWSH sw:
                sw.MyStatus.Watt = (uint)clamped;
                // The lifetime total never sits below what is held, as in the game.
                if (sw.GetRecord(Record8.WattTotal) < clamped)
                    sw.SetRecord(Record8.WattTotal, clamped);
                break;
        }
    }

    public void SetTrainerStats(TrainerStatsEdit edit)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(edit);
        // Hours are clamped before PKHeX sees them: Gen 1's raw setter wipes the
        // minute/second counters when an over-range value reaches it unclamped.
        if (edit.PlayTimeHours is int hours)
        {
            var (minute, second) = (_save.PlayedMinutes, _save.PlayedSeconds);
            _save.PlayedHours = Math.Clamp(hours, 0, _save is SAV1 ? byte.MaxValue : ushort.MaxValue);
            // Battle Revolution keeps one count of seconds, and PKHeX's hours write starts it over.
            if (_save is SAV4BR) (_save.PlayedMinutes, _save.PlayedSeconds) = (minute, second);
        }
        if (edit.PlayTimeMinutes is int minutes)
            _save.PlayedMinutes = Math.Clamp(minutes, 0, 59);
        if (edit.BP is int bp && SupportsBattlePoints)
            WriteBattlePoints(bp);
        if (edit.Coins is int coins && SupportsCoins)
            WriteCoins(coins);
        if (edit.Watts is int watts && SupportsWatts)
            WriteWatts(watts);
        // Festival Coins' setter also keeps the lifetime total in step with the coins spent.
        if (edit.FestaCoins is int festa && _save is SAV7 s7)
            s7.Festa.FestaCoins = Math.Clamp(festa, 0, MaxSevenDigits);
        if (edit.LeaguePoints is int lp && SupportsLeaguePoints)
            ((SAV9SV)_save).LeaguePoints = (uint)Math.Clamp(lp, 0, MaxSevenDigits);
        if (edit.BlueberryPoints is int bbp && SupportsBlueberryPoints)
            ((SAV9SV)_save).BlueberryPoints = (uint)Math.Clamp(bbp, 0, MaxSevenDigits);
    }

    private int ReadBattlePoints() => _save switch
    {
        SAV3E e => e.SmallBlock.BP,
        SAV4 s4 => s4.BP,
        SAV5 s5 => s5.BattleSubway.BP,
        SAV6 s6 => s6.BP,
        SAV7 s7 => (int)s7.Misc.BP,
        SAV8SWSH sw => sw.Misc.BP,
        SAV8BS bd => (int)bd.BattleTower.BP,
        _ => 0,
    };

    private void WriteBattlePoints(int value)
    {
        var clamped = Math.Clamp(value, 0, MaxBattlePoints);
        switch (_save)
        {
            case SAV3E e: e.SmallBlock.BP = (ushort)clamped; break;
            case SAV4 s4: s4.BP = clamped; break;
            case SAV5 s5: s5.BattleSubway.BP = clamped; break;
            case SAV6 s6: s6.BP = clamped; break;
            case SAV7 s7: s7.Misc.BP = (uint)clamped; break;
            case SAV8SWSH sw: sw.Misc.BP = clamped; break;
            case SAV8BS bd: bd.BattleTower.BP = (uint)clamped; break;
        }
    }

    private int ReadCoins() => _save switch
    {
        SAV1 s1 => (int)s1.Coin,
        SAV2 s2 => (int)s2.Coin,
        SAV3 s3 => (int)s3.Coin,
        SAV4 s4 => (int)s4.Coin,
        _ => 0,
    };

    private void WriteCoins(int value)
    {
        var clamped = (uint)Math.Clamp(value, 0, _save.MaxCoins);
        switch (_save)
        {
            case SAV1 s1: s1.Coin = clamped; break;
            case SAV2 s2: s2.Coin = clamped; break;
            case SAV3 s3: s3.Coin = clamped; break;
            case SAV4 s4: s4.Coin = clamped; break;
        }
    }

    // ── Real-time clock repair ────────────────────────────────────────────

    // Gen 3 script variable 0x402C (pret VAR_ENABLE_RESET_RTC) and the value the
    // game checks for (RESET_RTC_ENABLED); PKHeX indexes the work array raw,
    // so the slot is 0x2C. FireRed/LeafGreen have no real-time clock to reset.
    private const int ResetRTCWork = 0x2C;
    private const ushort ResetRTCEnabled = 2336;

    public bool SupportsRTCRepair => _save is SAV2 or SAV3RS or SAV3E;

    public void RepairRTC()
    {
        ThrowIfDisposed();
        switch (_save)
        {
            // Gen 2: the cartridge clock lives outside save data; arming the
            // game's own "set the clock at next boot" bit is the whole repair.
            case SAV2 sav2:
                sav2.ResetRTC();
                return;
            // Gen 3: a dead battery zeroes the clock; the game offers the password
            // protected reset dialog only while this variable holds its magic.
            case SAV3 rse when rse is SAV3RS or SAV3E:
                rse.SetWork(ResetRTCWork, ResetRTCEnabled);
                return;
            default:
                throw new NotSupportedException(
                    "RTC repair is available for Gen 2 (Gold/Silver/Crystal) and Gen 3 (Ruby/Sapphire/Emerald) saves only.");
        }
    }

    public MetInfo GetMetInfo(int box, int slot)
    {
        ThrowIfDisposed();
        ValidateCoordinates(box, slot);
        var e = GetEntityCore(box, slot);
        string Loc(bool egg, ushort loc) => LocationNames.Of(e, loc, egg) is { Length: > 0 } name ? name : $"#{loc}";
        var met = e.MetDate;
        var eggDate = e.EggMetDate;
        return new MetInfo(
            e.MetLocation, Loc(false, e.MetLocation), e.MetLevel,
            met?.ToString("yyyy-MM-dd") ?? "", met is not null || SupportsDate(e, egg: false),
            e.IsEgg, e.EggLocation, Loc(true, e.EggLocation),
            eggDate?.ToString("yyyy-MM-dd") ?? "", eggDate is not null || SupportsDate(e, egg: true),
            (int)e.Version, GameInfo.GetVersionName(e.Version),
            e.Language, LanguageName(e),
            e is IFatefulEncounter { FatefulEncounter: true },
            e.TID16, e.SID16,
            WasEgg: HatchedFromEgg(e), SupportsWasEgg: e.Format >= 4,
            SixDigitIds: e.TrainerIDDisplayFormat == TrainerIDFormat.SixDigit);
    }

    /// <summary>
    /// The egg location a Pokémon that never was an egg carries: BDSP writes 65535, every
    /// other format with the field writes 0. Reading "anything but 0" as hatched would make
    /// every BDSP catch look hatched.
    /// </summary>
    private static ushort NoEggLocation(PKM e) => e is PB8 ? Locations.Default8bNone : (ushort)0;

    /// <summary>Hatched from an egg (or still one). Gen 1-3 keep no egg location, so it reads false there.</summary>
    private static bool HatchedFromEgg(PKM e) => e.IsEgg || e.Format >= 4 && e.EggLocation != NoEggLocation(e);

    // MetDate/EggMetDate return null both when unset AND when unsupported by the format;
    // a probe write tells the two apart so the UI only offers dates the format keeps.
    private static bool SupportsDate(PKM e, bool egg)
    {
        if (egg) { var v = e.EggMetDate; return v is not null || TryProbeEggDate(e); }
        var m = e.MetDate; return m is not null || TryProbeMetDate(e);
    }

    private static bool TryProbeMetDate(PKM e)
    {
        var original = e.MetDate;
        e.MetDate = new DateOnly(2000, 1, 1);
        var supported = e.MetDate is not null;
        e.MetDate = original;
        return supported;
    }

    private static bool TryProbeEggDate(PKM e)
    {
        var original = e.EggMetDate;
        e.EggMetDate = new DateOnly(2000, 1, 1);
        var supported = e.EggMetDate is not null;
        e.EggMetDate = original;
        return supported;
    }

    private static string LanguageName(PKM e)
    {
        foreach (var choice in GameInfo.LanguageDataSource(e.Generation, e.Context))
            if (choice.Value == e.Language) return choice.Text;
        return $"#{e.Language}";
    }

    public void ApplyMetEdit(int box, int slot, MetEdit edit)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(edit);
        ValidateCoordinates(box, slot);
        var e = GetEntityCore(box, slot);
        if (e.Species == 0) throw new InvalidOperationException("Cannot edit an empty slot.");

        if (edit.Version is { } version) e.Version = (GameVersion)version;
        if (edit.Language is { } language) e.Language = language;
        if (edit.MetLocation is { } metLoc) e.MetLocation = (ushort)Math.Clamp(metLoc, 0, ushort.MaxValue);
        if (edit.MetLevel is { } metLevel) e.MetLevel = (byte)Math.Clamp(metLevel, 0, 100);
        if (edit.EggLocation is { } eggLoc) e.EggLocation = (ushort)Math.Clamp(eggLoc, 0, ushort.MaxValue);
        if (edit.IsEgg is { } isEgg) e.IsEgg = isEgg;
        // "Hatched from egg" is where it came from, not whether it is an egg now: No clears the
        // egg location and date (to the format's own "none"), Yes gives it the daycare.
        if (edit.WasEgg is { } wasEgg && e.Format >= 4 && !e.IsEgg && wasEgg != HatchedFromEgg(e))
        {
            if (wasEgg) e.EggLocation = EncounterSuggestion.GetSuggestedEncounterEggLocationEgg(e);
            else
            {
                e.EggLocation = NoEggLocation(e);
                e.EggMetDate = null;
            }
        }
        if (edit.Fateful is { } fateful && e is IFatefulEncounter f) f.FatefulEncounter = fateful;
        if (edit.TID is { } tid) e.TID16 = (ushort)Math.Clamp(tid, 0, ushort.MaxValue);
        if (edit.SID is { } sid) e.SID16 = (ushort)Math.Clamp(sid, 0, ushort.MaxValue);
        if (edit.MetDate is { } metDate) e.MetDate = ParseDate(metDate);
        if (edit.EggDate is { } eggDate) e.EggMetDate = ParseDate(eggDate);

        e.RefreshChecksum();
        SetEntityCore(box, slot, e);
    }

    private static DateOnly? ParseDate(string value) =>
        DateOnly.TryParse(value, out var date) ? date : null;

    public IReadOnlyList<NamedChoice> GetLocationChoices(int box, int slot, bool egg)
    {
        ThrowIfDisposed();
        ValidateCoordinates(box, slot);
        var e = GetEntityCore(box, slot);
        return GameInfo.GetLocationList(e.Version, e.Context, egg)
            .Select(c => new NamedChoice(c.Value, c.Text))
            .ToList();
    }

    public IReadOnlyList<NamedChoice> GetVersionChoices()
    {
        ThrowIfDisposed();
        return GameInfo.Sources.VersionDataSource
            .Where(c => c.Value > 0)
            .Select(c => new NamedChoice(c.Value, c.Text))
            .ToList();
    }

    public IReadOnlyList<NamedChoice> GetLanguageChoices(int box, int slot)
    {
        ThrowIfDisposed();
        ValidateCoordinates(box, slot);
        var e = GetEntityCore(box, slot);
        return GameInfo.LanguageDataSource(e.Generation, e.Context)
            .Select(c => new NamedChoice(c.Value, c.Text))
            .ToList();
    }

    public IReadOnlyList<string> GetFormChoices(int species)
    {
        ThrowIfDisposed();
        var strings = GameInfo.Strings; // app language, cached by the engine
        var list = FormConverter.GetFormList((ushort)species, strings.Types, strings.forms, _save.Context);
        return Luminescent.LumiData.IsLumi(_save) ? Luminescent.LumiData.FormList((ushort)species, list, strings.Types, strings.forms) : list;
    }

    public bool StoresAnyAbility => _save.Generation >= 4;

    public bool StoresMove(int move) => move == 0 || (move > 0 && move <= _save.MaxMoveID);

    public IReadOnlyList<int> GetAbilityChoices(int species, int form)
    {
        ThrowIfDisposed();
        var personal = _save.Personal.GetFormEntry((ushort)species, (byte)form);
        var abilities = new List<int>(personal.AbilityCount);
        for (var i = 0; i < personal.AbilityCount; i++)
        {
            var ability = personal.GetAbilityAtIndex(i);
            if (ability != 0 && !abilities.Contains(ability))
                abilities.Add(ability);
        }
        return abilities;
    }

    // ── Potential: Tera type, Hyper Training, ability slot (gen-gated) ──

    private static readonly string[] AbilitySlotLabels = ["Slot 1", "Slot 2", "Hidden"];

    public PotentialInfo GetPotential(int box, int slot)
    {
        ThrowIfDisposed();
        ValidateCoordinates(box, slot);
        var e = GetEntityCore(box, slot);
        var types = GameInfo.GetStrings("en").Types;
        string TypeName(int id) => id == TeraTypeUtil.Stellar ? types[TeraTypeUtil.StellarTypeDisplayStringIndex]
            : (uint)id < (uint)types.Count ? types[id] : $"#{id}";

        var supportsTera = e is ITeraType;
        var teraType = 0;
        var teraLocked = false;
        if (e is ITeraType tera)
        {
            teraType = (int)tera.GetTeraType();
            teraLocked = !TeraTypeUtil.CanChangeTeraType(e.Species);
        }

        var supportsHt = e is IHyperTrain;
        IReadOnlyList<bool> trained = e is IHyperTrain ht
            ? [ht.HT_HP, ht.HT_ATK, ht.HT_DEF, ht.HT_SPA, ht.HT_SPD, ht.HT_SPE]
            : new bool[6];

        // Ability slot (capsule / patch semantics): offered when the species has more than one slot.
        var personal = _save.Personal.GetFormEntry(e.Species, e.Form);
        var abilitySlot = e.AbilityNumber switch { 1 => 0, 2 => 1, 4 => 2, _ => 0 };
        var abilityNames = GameInfo.GetStrings("en").abilitylist;
        var slots = new List<NamedChoice>(personal.AbilityCount);
        for (var i = 0; i < personal.AbilityCount; i++)
        {
            var ability = personal.GetAbilityAtIndex(i);
            var name = (uint)ability < (uint)abilityNames.Length ? abilityNames[ability] : $"#{ability}";
            var label = (uint)i < (uint)AbilitySlotLabels.Length ? AbilitySlotLabels[i] : $"Slot {i + 1}";
            slots.Add(new NamedChoice(i, $"{label} · {name}"));
        }

        IReadOnlyList<int> awakening = e is IAwakened av
            ? [av.AV_HP, av.AV_ATK, av.AV_DEF, av.AV_SPA, av.AV_SPD, av.AV_SPE]
            : [];
        IReadOnlyList<int> ganbaru = e is IGanbaru gv ? GritOf(gv) : [];
        IReadOnlyList<int> ganbaruMaximums = e is IGanbaru ? [.. GetIVsInAppOrder(e).Select(GritMath.Most)] : [];

        return new PotentialInfo(
            supportsTera, teraType, TypeName(teraType), supportsTera ? TypeName((int)((ITeraType)e).TeraTypeOriginal) : "",
            teraLocked, supportsHt, trained, personal.AbilityCount > 1, abilitySlot, slots,
            e is IAwakened, awakening, e is IGanbaru, ganbaru, ganbaruMaximums);
    }

    public void ApplyPotentialEdit(int box, int slot, PotentialEdit edit)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(edit);
        ValidateCoordinates(box, slot);
        var e = GetEntityCore(box, slot);
        if (e.Species == 0) throw new InvalidOperationException("Cannot edit an empty slot.");

        if (edit.TeraType is { } teraType)
        {
            if (e is not ITeraType tera)
                throw new InvalidOperationException("This format has no Tera Type data.");
            if (!TeraTypeUtil.CanChangeTeraType(e.Species))
                throw new InvalidOperationException("This Pokémon's Tera Type is fixed.");
            // Only 0-17 or the Stellar magic value; anything else falls back to Normal.
            var value = teraType == TeraTypeUtil.Stellar ? (byte)TeraTypeUtil.Stellar
                : (byte)Math.Clamp(teraType, 0, TeraTypeUtil.MaxType);
            tera.SetTeraType(value);
        }
        if (edit.HyperTrained is { Count: 6 } trained)
        {
            if (e is not IHyperTrain ht)
                throw new InvalidOperationException("This format has no Hyper Training data.");
            ht.HT_HP = trained[0];
            ht.HT_ATK = trained[1];
            ht.HT_DEF = trained[2];
            ht.HT_SPA = trained[3];
            ht.HT_SPD = trained[4];
            ht.HT_SPE = trained[5];
        }
        if (edit.AbilitySlot is { } abilitySlot)
        {
            var personal = _save.Personal.GetFormEntry(e.Species, e.Form);
            if ((uint)abilitySlot >= personal.AbilityCount)
                throw new InvalidOperationException("This species has no ability in that slot.");
            e.RefreshAbility(abilitySlot);
        }
        if (edit.Awakening is { } awakening)
        {
            if (e is not IAwakened av || awakening.Count != 6)
                throw new InvalidOperationException("This format has no Awakening Value data.");
            av.AV_HP = ClampByte(Math.Min(awakening[0], AwakeningUtil.AwakeningMax));
            av.AV_ATK = ClampByte(Math.Min(awakening[1], AwakeningUtil.AwakeningMax));
            av.AV_DEF = ClampByte(Math.Min(awakening[2], AwakeningUtil.AwakeningMax));
            av.AV_SPA = ClampByte(Math.Min(awakening[3], AwakeningUtil.AwakeningMax));
            av.AV_SPD = ClampByte(Math.Min(awakening[4], AwakeningUtil.AwakeningMax));
            av.AV_SPE = ClampByte(Math.Min(awakening[5], AwakeningUtil.AwakeningMax));
        }
        if (edit.Ganbaru is { } ganbaru)
        {
            if (e is not IGanbaru gv || ganbaru.Count != 6)
                throw new InvalidOperationException("This format has no Grit Effort Level data.");
            SetGrit(e, gv, ganbaru);
        }

        FollowStatInputs(e, box);
        e.RefreshChecksum();
        SetEntityCore(box, slot, e);
    }

    private static int[] GritOf(IGanbaru gv) => [gv.GV_HP, gv.GV_ATK, gv.GV_DEF, gv.GV_SPA, gv.GV_SPD, gv.GV_SPE];

    /// <summary>Grit in display order, each level held under what its stat's IV leaves.</summary>
    private static void SetGrit(PKM entity, IGanbaru gv, IReadOnlyList<int> values)
    {
        var ivs = GetIVsInAppOrder(entity);
        byte Held(int stat) => (byte)Math.Clamp(values[stat], 0, GritMath.Most(ivs[stat]));
        gv.GV_HP = Held(0);
        gv.GV_ATK = Held(1);
        gv.GV_DEF = Held(2);
        gv.GV_SPA = Held(3);
        gv.GV_SPD = Held(4);
        gv.GV_SPE = Held(5);
    }

    public IReadOnlyList<NamedChoice> GetTeraTypeChoices()
    {
        ThrowIfDisposed();
        var types = GameInfo.GetStrings("en").Types;
        var choices = new List<NamedChoice>(TeraTypeUtil.MaxType + 2);
        for (var i = 0; i <= TeraTypeUtil.MaxType; i++)
            choices.Add(new NamedChoice(i, types[i]));
        choices.Add(new NamedChoice(TeraTypeUtil.Stellar, types[TeraTypeUtil.StellarTypeDisplayStringIndex]));
        return choices;
    }

    // ── Move details: PP, PP Ups, and relearn slots ──

    public MoveDetails GetMoveDetails(int box, int slot)
    {
        ThrowIfDisposed();
        ValidateCoordinates(box, slot);
        var e = GetEntityCore(box, slot);
        if (e.Species == 0) throw new InvalidOperationException("Cannot edit an empty slot.");

        ReadOnlySpan<ushort> moves = [e.Move1, e.Move2, e.Move3, e.Move4];
        ReadOnlySpan<int> pp = [e.Move1_PP, e.Move2_PP, e.Move3_PP, e.Move4_PP];
        ReadOnlySpan<int> ups = [e.Move1_PPUps, e.Move2_PPUps, e.Move3_PPUps, e.Move4_PPUps];
        var details = new MoveSlotDetail[4];
        for (var i = 0; i < details.Length; i++)
        {
            var ppUps = Math.Clamp(ups[i], 0, 3);
            var max = moves[i] == 0 ? 0 : e.GetMovePP(moves[i], ppUps);
            details[i] = new MoveSlotDetail(moves[i], Math.Clamp(pp[i], 0, max), max, ppUps);
        }

        // Relearn slots were introduced in Gen 6. PKM exposes virtual no-op properties
        // for older formats, therefore the format gate prevents a misleading editor there.
        var supportsRelearn = e.Format >= 6;
        return new MoveDetails(details, supportsRelearn,
            supportsRelearn ? e.RelearnMoves.Select(move => (int)move).ToArray() : []);
    }

    public void ApplyMoveDetails(int box, int slot, MoveDetailsEdit edit)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(edit);
        ValidateCoordinates(box, slot);
        var e = GetEntityCore(box, slot);
        if (e.Species == 0) throw new InvalidOperationException("Cannot edit an empty slot.");

        if (edit.PPUps is { } ppUps)
        {
            if (ppUps.Count != 4) throw new ArgumentException("PP Ups must contain four move slots.", nameof(edit));
            SetPPUps(e, ppUps);
        }
        if (edit.PP is { } pp)
        {
            if (pp.Count != 4) throw new ArgumentException("PP must contain four move slots.", nameof(edit));
            SetPP(e, pp);
        }
        if (edit.RelearnMoves is { } relearn)
        {
            if (relearn.Count != 4) throw new ArgumentException("Relearn moves must contain four slots.", nameof(edit));
            if (e.Format < 6) throw new InvalidOperationException("This format has no relearn move data.");
            e.SetRelearnMoves(relearn.Select(move => (ushort)Math.Clamp(move, 0, _save.MaxMoveID)).ToArray());
        }

        e.RefreshChecksum();
        SetEntityCore(box, slot, e);
    }

    /// <summary>
    /// Writes a move the way the games teach one: the slot starts with no PP Ups and full
    /// PP for that move in the entity's own generation (Recover is 20 PP in Gen 3, 5 in
    /// Gen 9). Keeping the old move's PP behind flags a boxed Pokémon whose PP must be
    /// healed ("PP should be 20"), and a newly filled slot would sit at 0 PP.
    /// </summary>
    private static void SetMoveFresh(PKM e, int index, int move)
    {
        var id = (ushort)move;
        var pp = id == 0 ? 0 : e.GetMovePP(id, 0);
        switch (index)
        {
            case 0: e.Move1 = id; e.Move1_PPUps = 0; e.Move1_PP = pp; break;
            case 1: e.Move2 = id; e.Move2_PPUps = 0; e.Move2_PP = pp; break;
            case 2: e.Move3 = id; e.Move3_PPUps = 0; e.Move3_PP = pp; break;
            default: e.Move4 = id; e.Move4_PPUps = 0; e.Move4_PP = pp; break;
        }
    }

    private static void SetPPUps(PKM e, IReadOnlyList<int> values)
    {
        var ups = values.Select(value => Math.Clamp(value, 0, 3)).ToArray();
        if (e.Move1 == 0) ups[0] = 0;
        if (e.Move2 == 0) ups[1] = 0;
        if (e.Move3 == 0) ups[2] = 0;
        if (e.Move4 == 0) ups[3] = 0;
        e.Move1_PPUps = ups[0]; e.Move2_PPUps = ups[1]; e.Move3_PPUps = ups[2]; e.Move4_PPUps = ups[3];
    }

    private static void SetPP(PKM e, IReadOnlyList<int> values)
    {
        e.Move1_PP = ClampPP(e, e.Move1, values[0], e.Move1_PPUps);
        e.Move2_PP = ClampPP(e, e.Move2, values[1], e.Move2_PPUps);
        e.Move3_PP = ClampPP(e, e.Move3, values[2], e.Move3_PPUps);
        e.Move4_PP = ClampPP(e, e.Move4, values[3], e.Move4_PPUps);
    }

    private static int ClampPP(PKM e, ushort move, int value, int ppUps) => move == 0
        ? 0
        : Math.Clamp(value, 0, e.GetMovePP(move, Math.Clamp(ppUps, 0, 3)));

    // ── Legends: Arceus Move Shop ──

    public MoveShopInfo GetMoveShop(int box, int slot)
    {
        ThrowIfDisposed();
        ValidateCoordinates(box, slot);
        var e = GetEntityCore(box, slot);
        if (e.Species == 0) throw new InvalidOperationException("Cannot edit an empty slot.");
        if (e is not PA8 shop)
            return new MoveShopInfo(false, []);

        var permit = shop.Permit;
        var entries = new List<MoveShopEntry>(permit.RecordCountUsed);
        for (var index = 0; index < permit.RecordCountUsed; index++)
        {
            if (!permit.IsRecordPermitted(index))
                continue;
            entries.Add(new MoveShopEntry(index, permit.RecordPermitIndexes[index],
                shop.GetPurchasedRecordFlag(index), shop.GetMasteredRecordFlag(index)));
        }
        return new MoveShopInfo(true, entries);
    }

    public void ApplyMoveShopEdit(int box, int slot, MoveShopEdit edit)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(edit);
        ValidateCoordinates(box, slot);
        var e = GetEntityCore(box, slot);
        if (e.Species == 0) throw new InvalidOperationException("Cannot edit an empty slot.");
        if (e is not PA8 shop)
            throw new InvalidOperationException("This format has no Legends: Arceus Move Shop data.");

        var permit = shop.Permit;
        if ((uint)edit.Index >= (uint)permit.RecordCountUsed || !permit.IsRecordPermitted(edit.Index))
            throw new ArgumentOutOfRangeException(nameof(edit), "The requested move is not available from this Pokémon's Move Shop list.");

        if (edit.Purchased is { } purchased)
            shop.SetPurchasedRecordFlag(edit.Index, purchased);
        if (edit.Mastered is { } mastered)
            shop.SetMasteredRecordFlag(edit.Index, mastered);

        e.RefreshChecksum();
        SetEntityCore(box, slot, e);
    }

    // ── Cosmetics: visual, care, and display metadata (format-gated) ──

    private static readonly string[] MarkingNames = ["Circle", "Triangle", "Square", "Heart", "Star", "Diamond"];

    public CosmeticInfo GetCosmetics(int box, int slot)
    {
        ThrowIfDisposed();
        ValidateCoordinates(box, slot);
        var e = GetEntityCore(box, slot);
        if (e.Species == 0) throw new InvalidOperationException("Cannot edit an empty slot.");

        var markings = new List<CosmeticMarking>();
        switch (e)
        {
            case IAppliedMarkings<bool> binary:
                for (var i = 0; i < binary.MarkingCount; i++)
                    markings.Add(new CosmeticMarking(MarkingName(i), binary.GetMarking(i) ? 1 : 0, 1));
                break;
            case IAppliedMarkings<MarkingColor> colored:
                for (var i = 0; i < colored.MarkingCount; i++)
                    markings.Add(new CosmeticMarking(MarkingName(i), (int)colored.GetMarking(i), 2));
                break;
        }

        IReadOnlyList<int> contests = e is IContestStats contest
            ? [contest.ContestCool, contest.ContestBeauty, contest.ContestCute, contest.ContestSmart, contest.ContestTough, contest.ContestSheen]
            : [];
        var size = e as IScaledSize;
        var scale = e as IScaledSize3;
        var affection = e as IAffection;
        var food = e as IFullnessEnjoyment;
        var favorite = e as IFavorite;
        var dynamax = e as IDynamaxLevel;
        var alpha = e as IAlpha;
        var sociability = e as ISociability;

        return new CosmeticInfo(
            markings,
            contests,
            size is not null, size?.HeightScalar ?? 0, size?.WeightScalar ?? 0, scale is not null, scale?.Scale ?? 0,
            affection is not null, affection?.OriginalTrainerAffection ?? 0, affection?.HandlingTrainerAffection ?? 0,
            food is not null, food?.Fullness ?? 0, food?.Enjoyment ?? 0,
            favorite is not null, favorite?.IsFavorite ?? false,
            dynamax is not null, dynamax?.DynamaxLevel ?? 0, (e as IGigantamax)?.CanGigantamax ?? false,
            alpha is not null, alpha?.IsAlpha ?? false,
            sociability is not null, sociability?.Sociability ?? 0);
    }

    public void ApplyCosmeticEdit(int box, int slot, CosmeticEdit edit)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(edit);
        ValidateCoordinates(box, slot);
        var e = GetEntityCore(box, slot);
        if (e.Species == 0) throw new InvalidOperationException("Cannot edit an empty slot.");

        if (edit.Markings is { } markings)
        {
            switch (e)
            {
                case IAppliedMarkings<bool> binary when markings.Count == binary.MarkingCount:
                    for (var i = 0; i < markings.Count; i++) binary.SetMarking(i, markings[i] != 0);
                    break;
                case IAppliedMarkings<MarkingColor> colored when markings.Count == colored.MarkingCount:
                    for (var i = 0; i < markings.Count; i++) colored.SetMarking(i, (MarkingColor)Math.Clamp(markings[i], 0, 2));
                    break;
                default:
                    throw new InvalidOperationException("These markings do not match this Pokémon format.");
            }
        }
        if (edit.ContestStats is { } contests)
        {
            if (e is not IContestStats contest || contests.Count != 6)
                throw new InvalidOperationException("This format has no contest stat data.");
            contest.ContestCool = ClampByte(contests[0]);
            contest.ContestBeauty = ClampByte(contests[1]);
            contest.ContestCute = ClampByte(contests[2]);
            contest.ContestSmart = ClampByte(contests[3]);
            contest.ContestTough = ClampByte(contests[4]);
            contest.ContestSheen = ClampByte(contests[5]);
        }
        if (edit.HeightScalar is { } height)
        {
            if (e is not IScaledSize size) throw new InvalidOperationException("This format has no size data.");
            size.HeightScalar = ClampByte(height);
        }
        if (edit.WeightScalar is { } weight)
        {
            if (e is not IScaledSize size) throw new InvalidOperationException("This format has no size data.");
            size.WeightScalar = ClampByte(weight);
        }
        if (edit.Scale is { } scale)
        {
            if (e is not IScaledSize3 sized) throw new InvalidOperationException("This format has no scale data.");
            sized.Scale = ClampByte(scale);
        }
        if (edit.OriginalTrainerAffection is { } otAffection)
        {
            if (e is not IAffection affection) throw new InvalidOperationException("This format has no affection data.");
            affection.OriginalTrainerAffection = ClampByte(otAffection);
        }
        if (edit.HandlingTrainerAffection is { } htAffection)
        {
            if (e is not IAffection affection) throw new InvalidOperationException("This format has no affection data.");
            affection.HandlingTrainerAffection = ClampByte(htAffection);
        }
        if (edit.Fullness is { } fullness)
        {
            if (e is not IFullnessEnjoyment food) throw new InvalidOperationException("This format has no care data.");
            food.Fullness = ClampByte(fullness);
        }
        if (edit.Enjoyment is { } enjoyment)
        {
            if (e is not IFullnessEnjoyment food) throw new InvalidOperationException("This format has no care data.");
            food.Enjoyment = ClampByte(enjoyment);
        }
        if (edit.IsFavorite is { } isFavorite)
        {
            if (e is not IFavorite favorite) throw new InvalidOperationException("This format has no favorite marker.");
            favorite.IsFavorite = isFavorite;
        }
        if (edit.DynamaxLevel is { } dynamaxLevel)
        {
            if (e is not IDynamaxLevel dynamax) throw new InvalidOperationException("This format has no Dynamax data.");
            dynamax.DynamaxLevel = (byte)Math.Clamp(dynamaxLevel, 0, 10);
        }
        if (edit.CanGigantamax is { } gigantamax)
        {
            if (e is not IGigantamax gmax) throw new InvalidOperationException("This format has no Gigantamax data.");
            gmax.CanGigantamax = gigantamax;
        }
        if (edit.IsAlpha is { } isAlpha)
        {
            if (e is not IAlpha alpha) throw new InvalidOperationException("This format has no Alpha data.");
            alpha.IsAlpha = isAlpha;
        }
        if (edit.Sociability is { } sociability)
        {
            if (e is not ISociability social) throw new InvalidOperationException("This format has no sociability data.");
            social.Sociability = sociability;
        }

        e.RefreshChecksum();
        SetEntityCore(box, slot, e);
    }

    internal static string MarkingName(int index) => (uint)index < (uint)MarkingNames.Length ? MarkingNames[index] : $"Mark {index + 1}";
    private static byte ClampByte(int value) => (byte)Math.Clamp(value, byte.MinValue, byte.MaxValue);

    private int[] GetTypes(ushort species, byte form)
    {
        return PersonalTypes.Of(_save.Personal.GetFormEntry(species, form));
    }

    public ListPacking PackListBoxes()
    {
        ThrowIfDisposed();
        if (_save is SAV7b letsGo) return LetsGoStorage.Pack(letsGo);
        if (_save is not (SAV1 or SAV2)) return ListPacking.None;
        var moved = new Dictionary<SlotRef, SlotRef>();
        for (var box = 0; box < _save.BoxCount; box++)
        {
            var stored = Enumerable.Range(0, _save.BoxSlotCount).Select(slot => _save.GetBoxSlotAtIndex(box, slot)).ToArray();
            var present = stored.Where(pk => pk.Species != 0).ToArray();
            // Already a list: every Pokémon sits before every empty slot.
            if (stored.Take(present.Length).All(pk => pk.Species != 0)) continue;
            var next = 0;
            for (var slot = 0; slot < stored.Length; slot++)
            {
                if (stored[slot].Species != 0 && next++ is var now && now != slot) moved[new SlotRef(box, slot)] = new SlotRef(box, now);
                _save.SetBoxSlotAtIndex(slot < present.Length ? present[slot] : _save.BlankPKM, box, slot, ImportNone);
            }
        }
        return moved.Count == 0 ? ListPacking.None : new ListPacking(moved);
    }

    public ReadOnlyMemory<byte> Serialize()
    {
        ThrowIfDisposed();
        if (_save is SAV7b letsGo) return LetsGoStorage.Write(letsGo, _originalBytes);
        var written = _save.Write().ToArray();
        if (_save is SAV3)
            KeepUntouchedExtraSectorFooters(written, _originalBytes);
        return SramPadding.Restore(written, _originalBytes);
    }

    /// <summary>
    /// PKHeX stamps a checksum at 0xFF4 of the four extra Gen 3 sectors (Hall of Fame,
    /// e-Reader / Trainer Hill, Recorded Battle) on every write. Emerald's recorded battle
    /// (sector 31) keeps its own checksum inside its data and leaves 0xFF4 at zero, so a
    /// vanilla save holding a recorded battle would not round-trip: the structural guard would
    /// call it a corrupting layout and lock it read-only (GitHub #22). When a sector's
    /// data is untouched, its original footer is handed back; an edited sector keeps
    /// PKHeX's checksum.
    /// </summary>
    private static void KeepUntouchedExtraSectorFooters(byte[] written, byte[] originalFile)
    {
        const int sectorSize = 0x1000, footer = 0xFF4, firstExtra = 0x1C000;
        // PKHeX keeps some emulator footers itself (the written image then has the file's length).
        var decoded = RetroArchSaveContainer.Decode(originalFile);
        var original = decoded.Length == written.Length ? decoded : SramPadding.Trim(decoded);
        if (original.Length != written.Length || written.Length < firstExtra + 4 * sectorSize)
            return;
        for (var sector = firstExtra; sector < firstExtra + 4 * sectorSize; sector += sectorSize)
        {
            if (!written.AsSpan(sector, footer).SequenceEqual(original.AsSpan(sector, footer)))
                continue;
            original.AsSpan(sector + footer, sectorSize - footer).CopyTo(written.AsSpan(sector + footer));
        }
    }

    public bool ValidateUnchangedRoundTrip()
    {
        return Serialize().Span.SequenceEqual(_originalBytes);
    }

    // ── Pokémon Compass (S/V romhack v2.1.x) ──
    // Compass keeps the vanilla S/V save format and adds SCBlocks keyed by FNV-1a
    // hashes of Compass_* names. Only settings confirmed by in-game toggling are
    // exposed; block keys and value tables come from the PKCompassHeX analysis.
    private sealed record CompassDefinition(uint Key, string Id, string Name, string[] Choices);

    private static readonly string[] CompassToggle = ["On", "Off"];

    private static readonly CompassDefinition[] CompassDefinitions =
    [
        new(CompassBlockKeys.KExpshare, "expshare", "Exp. Share", CompassToggle),
        new(CompassBlockKeys.KPicnicExp, "picnicexp", "Picnic EXP", CompassToggle),
        new(CompassBlockKeys.KRNGSkew, "capturebonuses", "Capture Bonuses", CompassToggle),
        new(CompassBlockKeys.KLetsGoEV, "letsgoev", "Let's Go EVs", ["Party", "Leader", "Disabled"]),
        new(CompassBlockKeys.KShinyNotification, "shinynotice", "Shiny Notices", ["Spoiler-Free", "Full", "Off"]),
        new(CompassBlockKeys.KAnimRate, "animrate", "Animation Rate", ["High", "Medium", "Low"]),
        new(CompassBlockKeys.KExpmulti, "expmulti", "EXP Multiplier",
            ["60%", "70%", "80%", "90%", "100%", "110%", "120%", "130%", "140%", "150%"]),
        new(CompassBlockKeys.KSpawnRate, "spawnrate", "Spawn Rate",
            [.. Enumerable.Range(0, 21).Select(value => (value * 10 + 10).ToString())]),
        new(CompassBlockKeys.KLevelcap, "levelcap", "Level Cap",
            ["No cap", .. Enumerable.Range(1, 99).Select(value => value.ToString())]),
    ];

    // The marker says "this is Compass"; the setting blocks only exist from v2.1 on,
    // so older saves label correctly but offer no settings editor.
    public bool SupportsCompassSettings => _save is SAV9SV sv && CompassBlockKeys.HasCompassSettingBlocks(sv);

    public IReadOnlyList<CompassSetting> GetCompassSettings()
    {
        if (_save is not SAV9SV sv || !sv.Blocks.HasBlock(CompassBlockKeys.KRNGSkew))
            return [];
        var settings = new List<CompassSetting>();
        foreach (var definition in CompassDefinitions)
        {
            if (!sv.Blocks.HasBlock(definition.Key))
                continue; // an older Compass revision may not carry every setting
            var block = sv.Blocks.GetBlock(definition.Key);
            if (block.Type != SCTypeCode.SByte)
                continue; // every confirmed setting is an SByte; anything else is unmapped
            var value = Math.Clamp((int)(sbyte)block.GetValue(), 0, definition.Choices.Length - 1);
            settings.Add(new CompassSetting(definition.Id, definition.Name, definition.Choices, value));
        }
        return settings;
    }

    public bool SetCompassSetting(string id, int choiceIndex)
    {
        if (_save is not SAV9SV sv)
            return false;
        var definition = Array.Find(CompassDefinitions, d => d.Id == id);
        if (definition is null || !sv.Blocks.HasBlock(definition.Key))
            return false;
        var block = sv.Blocks.GetBlock(definition.Key);
        if (block.Type != SCTypeCode.SByte || (uint)choiceIndex >= (uint)definition.Choices.Length)
            return false;
        block.SetValue((sbyte)choiceIndex);
        return true;
    }

    /// <summary>Every slot read from the save, whatever was read before.</summary>
    internal SaveSnapshot BuildSnapshot()
    {
        var rows = new List<SlotSummary>(_save.BoxCount * _save.BoxSlotCount + 6);
        var letsGo = _save as SAV7b;
        int[] team = letsGo is null ? [] : LetsGoStorage.Team(letsGo).ToArray();
        var partner = letsGo is null ? -1 : LetsGoStorage.PartnerIndex(letsGo);
        for (var box = 0; box < _save.BoxCount; box++)
        for (var slot = 0; slot < _save.BoxSlotCount; slot++)
            rows.Add(BoxRow(box, slot, _save.GetBoxSlotAtIndex(box, slot), team, partner));
        for (var i = 0; i < SaveParser.PartySlots(_save); i++)
            rows.Add(PartyRow(i, _save.GetPartySlotAtIndex(i), team, partner));
        return SnapshotOf(rows);
    }

    private SaveSnapshot SnapshotOf(IReadOnlyList<SlotSummary> rows) =>
        new(_save.Context.ToString(), _save.Generation, _originalBytes, rows, _displayName);

    /// <param name="team">Let's Go's party, as places in the list its boxes are; empty in every other game.</param>
    /// <param name="partner">Its partner's place; -1 in every other game.</param>
    private SlotSummary BoxRow(int box, int slot, PKM entity, int[] team, int partner)
    {
        var at = box * _save.BoxSlotCount + slot;
        return new SlotSummary(box, slot, entity.Species == 0 ? null : entity.Species,
            entity.IsNicknamed ? entity.Nickname : null, entity.IsShiny,
            entity.Species == 0 || entity.Valid, entity.Form, entity.IsEgg, entity.HeldItem, EntitySprite.Traits(entity))
        {
            Also = entity.Species != 0 && Array.IndexOf(team, at) is >= 0 and var place ? new SlotRef(-1, place) : null,
            IsPartner = entity.Species != 0 && partner == at,
        };
    }

    private SlotSummary PartyRow(int i, PKM entity, int[] team, int partner) =>
        new(-1, i, entity.Species == 0 ? null : entity.Species,
            entity.Species != 0 && entity.IsNicknamed ? entity.Nickname : null, entity.IsShiny, true, entity.Form, entity.IsEgg, entity.HeldItem, EntitySprite.Traits(entity))
        {
            Also = entity.Species != 0 && _save is SAV7b letsGo ? LetsGoStorage.PlaceOf(letsGo, team[i]) : null,
            IsPartner = entity.Species != 0 && team.Length > 0 && partner == team[i],
        };

    private void ValidateCoordinates(int box, int slot)
    {
        if (box == -1)
        {
            if ((uint)slot >= 6u)
                throw new ArgumentOutOfRangeException($"Party slot {slot} is outside this save's storage.");
            return;
        }
        if ((uint)box >= (uint)_save.BoxCount || (uint)slot >= (uint)_save.BoxSlotCount)
            throw new ArgumentOutOfRangeException($"Box/slot {box}/{slot} is outside this save's storage.");
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(SaveEngineSession));
    }

    public void Dispose() => _disposed = true;
}

/// <summary>Runs pinned PKHeX offline legality analysis and formats a human-readable report.</summary>
public sealed class LegalityService : ILegalityService
{
    public LegalityReport Analyze(ISaveEngineSession session, int box, int slot)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session is not SaveEngineSession engineSession)
            throw new ArgumentException("Session was not created by this engine.", nameof(session));

        var detail = engineSession.ReadEntity(box, slot);
        if (detail.IsEmpty)
            return new LegalityReport(true, ["Empty slot."]);
        if (!engineSession.SupportsLegalityAnalysis)
            return new LegalityReport(true, ["Legality is not checked for this game."]);

        var entity = engineSession.GetEntity(box, slot);
        // A Pokémon of Let's Go's party may be in any mood, one in the boxes may not: they are the same slots.
        var analysis = engineSession.SaveFile is SAV7b && (box == -1 || engineSession.IsInParty(box, slot))
            ? new LegalityAnalysis(entity, StorageSlotType.Party) : new LegalityAnalysis(entity);
        var report = analysis.Report(verbose: false);
        var lines = report.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return new LegalityReport(analysis.Valid, lines.Length == 0 ? ["No findings."] : lines, LegalityChecks.Group(analysis));
    }

    public IReadOnlyList<SlotLegality> Sweep(ISaveEngineSession session,
        Action<int, int>? onProgress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session is not SaveEngineSession engineSession)
            throw new ArgumentException("Session was not created by this engine.", nameof(session));

        if (!engineSession.SupportsLegalityAnalysis) return []; // no verdicts, so no red dots

        // Snapshot once: it re-parses every slot, and the verdicts must describe one
        // consistent generation of the save even if the UI mutates mid-sweep.
        var occupied = engineSession.Snapshot.Slots.Where(s => s.Species is not null).ToList();
        var results = new List<SlotLegality>(occupied.Count);
        for (var i = 0; i < occupied.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var summary = occupied[i];
            // Shown in a box and in the party (Let's Go), it is judged once: the boxes come first.
            if (summary is { Box: < 0, Also: { } stored } && results.Find(r => r.Box == stored.Box && r.Slot == stored.Slot) is { } judged)
            {
                results.Add(judged with { Box = summary.Box, Slot = summary.Slot });
                continue;
            }
            var report = Analyze(engineSession, summary.Box, summary.Slot);
            results.Add(new SlotLegality(
                summary.Box, summary.Slot, report.Valid,
                report.Valid ? string.Empty : report.Lines.FirstOrDefault() ?? "Illegal.",
                report.Lines, report.Checks));
            onProgress?.Invoke(i + 1, occupied.Count);
        }
        return results;
    }
}
