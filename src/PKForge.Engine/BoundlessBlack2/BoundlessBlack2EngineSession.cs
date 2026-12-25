using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using PKForge.Domain;
using PKHeX.Core;
using static PKForge.Engine.BoundlessBlack2.BoundlessBlack2Format;

namespace PKForge.Engine.BoundlessBlack2;

/// <summary>
/// A Pokémon Boundless Black 2 save as a PKForge session (see <see cref="BoundlessBlack2Format"/> for
/// the file). The party, the 40 boxes, the bag, the trainer and the Pokédex are read and written in
/// the hack's own terms: its species and form numbers, its ability ids, its items, Black 2's moves.
/// The editor speaks national ids; this session maps them both ways with <see cref="BoundlessBlack2Data"/>
/// and refuses what the hack does not have.
///
/// Party stats are recomputed with the hack's base stats and the games' formula, which gives what the
/// game itself computes (checked on six Pokémon in the game). Gender follows the PID as the game reads
/// it, and the ability slot follows PID bit 16 and the hidden-ability flag. Legality is not judged:
/// PKHeX has neither the hack's species nor its encounters.
/// </summary>
internal sealed partial class BoundlessBlack2EngineSession : ISaveEngineSession
{
    internal const string GameName = "Boundless Black 2";
    internal const string SnapshotTag = "BOUNDLESSB2";

    private const int Boxes = 40;
    private const int SlotsPerBox = 30;
    private const int PartyCountOffset = 4;
    private const int PartySlotsOffset = 8;
    private const int UnlockedBoxesOffset = 0x3DD;
    private const int BoxNameStride = 0x28;
    private const int BoxNameSize = 0x14;
    private const int TrainerNameOffset = 0x04;
    private const int TrainerIdOffset = 0x14;
    private const int SecretIdOffset = 0x16;
    private const int LanguageOffset = 0x1E;
    private const int GenderOffset = 0x21;
    private const int PlayTimeOffset = 0x24;
    private const int BadgesOffset = 0x04;
    private const uint MaxMoney = 9_999_999;
    private const int MaxBp = 9999;
    private const int MaxHours = 999;
    private const int LastBall = 25; // Dream Ball: Black 2's last

    private readonly byte[] _originalBytes;
    private readonly byte[] _decoded;
    private readonly Layout _layout;
    private readonly byte[] _main;
    private readonly byte[] _payload;
    private readonly HashSet<int> _changed = [];
    private bool _payloadChanged;
    private readonly string? _displayName;
    private readonly BoundlessBlack2Data _tables = BoundlessBlack2Data.Instance;
    private bool _disposed;

    public BoundlessBlack2EngineSession(ReadOnlyMemory<byte> bytes, string? displayName = null)
    {
        _originalBytes = bytes.ToArray();
        _decoded = RetroArchSaveContainer.Decode(bytes.Span);
        var image = Image(_decoded);
        _layout = Read(image) ?? throw new InvalidDataException("These bytes are not a Pokémon Boundless Black 2 save.");
        _main = image.Slice(_layout.Copy, CopyEnd).ToArray();
        _payload = _layout.LiveSlot >= 0 ? image.Slice(Payload(_layout.LiveSlot), PayloadLength(image, _layout.LiveSlot)).ToArray() : [];
        _displayName = displayName;
    }

    /// <summary>Why this save cannot be written, or null.</summary>
    internal string? ReadOnlyReason => _layout.ReadOnly;

    public SaveSnapshot Snapshot => BuildSnapshot();
    public int Generation => 5;
    public IReadOnlyList<string> GameNames => ["Pokémon " + GameName];
    public int MaxSpeciesId => 1025;

    // ── Where things are ──

    private static int BlockStart(int block) => Blocks[block].Offset;

    private Span<byte> Block(int block, bool write = false)
    {
        if (write) _changed.Add(block);
        return _main.AsSpan(Blocks[block].Offset, Blocks[block].Length);
    }

    private static int BoxRecord(int box, int slot) => BlockStart(BoxBlock(box)) + slot * BoundlessBlack2Mon.StoredSize;

    private static int PartyRecord(int slot) => BlockStart(PartyBlock) + PartySlotsOffset + slot * BoundlessBlack2Mon.PartySize;

    private int PartyCount => Math.Min((int)_main[BlockStart(PartyBlock) + PartyCountOffset], 6);

    private void SetPartyCount(int count) => Block(PartyBlock, write: true)[PartyCountOffset] = (byte)count;

    private Span<byte> RecordBytes(int box, int slot) => box == -1
        ? _main.AsSpan(PartyRecord(slot), BoundlessBlack2Mon.PartySize)
        : _main.AsSpan(BoxRecord(box, slot), BoundlessBlack2Mon.StoredSize);

    private static bool Exists(int box, int slot) =>
        box == -1 ? (uint)slot < 6 : (uint)box < Boxes && (uint)slot < SlotsPerBox;

    /// <summary>The Pokémon in a slot, or null when the slot is empty or does not exist.</summary>
    private BoundlessBlack2Mon? TryMon(int box, int slot)
    {
        if (!Exists(box, slot) || box == -1 && slot >= PartyCount)
            return null;
        var mon = new BoundlessBlack2Mon(RecordBytes(box, slot));
        return mon.IsEmpty ? null : mon;
    }

    private BoundlessBlack2Mon ReadableMon(int box, int slot) =>
        TryMon(box, slot) is { LooksValid: true } mon ? mon
        : throw new InvalidOperationException(TryMon(box, slot) is null ? "That slot is empty." : "That Pokémon's record cannot be read.");

    private void Store(int box, int slot, BoundlessBlack2Mon mon)
    {
        var bytes = mon.Encrypted();
        if (bytes.Length != RecordBytes(box, slot).Length)
            throw new InvalidOperationException("A party record cannot go into a box slot, nor a box record into the party.");
        bytes.CopyTo(RecordBytes(box, slot));
        _changed.Add(box == -1 ? PartyBlock : BoxBlock(box));
        if (box >= 0) UnlockThrough(box);
    }

    private void ClearRecord(int box, int slot)
    {
        var empty = new byte[box == -1 ? BoundlessBlack2Mon.PartySize : BoundlessBlack2Mon.StoredSize];
        PokeCrypto.Encrypt45(empty);
        empty.CopyTo(RecordBytes(box, slot));
        _changed.Add(box == -1 ? PartyBlock : BoxBlock(box));
    }

    /// <summary>The game shows boxes up to its unlocked count (8 at first, then 8 more at a time): a
    /// Pokémon put past it gets its box unlocked, with the boxes before it.</summary>
    private void UnlockThrough(int box)
    {
        var unlocked = _main[BlockStart(BoxNamesBlock) + UnlockedBoxesOffset];
        if (box < unlocked) return;
        Block(BoxNamesBlock, write: true)[UnlockedBoxesOffset] = (byte)Math.Min(Boxes, (box / 8 + 1) * 8);
    }

    // ── Snapshot ──

    private SaveSnapshot BuildSnapshot()
    {
        var slots = new List<SlotSummary>(Boxes * SlotsPerBox + 6);
        for (var box = 0; box < Boxes; box++)
        for (var slot = 0; slot < SlotsPerBox; slot++)
            slots.Add(SummaryOf(box, slot));
        for (var slot = 0; slot < 6; slot++)
            slots.Add(SummaryOf(-1, slot));
        return new SaveSnapshot(SnapshotTag, 5, _originalBytes.ToArray(), slots, _displayName);

        SlotSummary SummaryOf(int box, int slot)
        {
            var mon = TryMon(box, slot);
            if (mon is null) return new SlotSummary(box, slot, null, null, false, true);
            if (!mon.LooksValid) return new SlotSummary(box, slot, null, null, false, false);
            var (form, traits) = BoundlessBlack2Entity.LookOf(mon);
            return new SlotSummary(box, slot, _tables.NationalIdOf(mon.Species), mon.Nickname, mon.IsShiny, true, form, mon.IsEgg,
                BoundlessBlack2Entity.HeldItemId(mon), traits);
        }
    }

    internal IEnumerable<SlotImage> SlotImages()
    {
        for (var box = -1; box < Boxes; box++)
        for (var slot = 0; slot < (box == -1 ? 6 : SlotsPerBox); slot++)
        {
            if (box == -1 && slot >= PartyCount)
            {
                yield return new SlotImage(new SlotRef(box, slot), [], Empty: true, Valid: true);
                continue;
            }
            var mon = new BoundlessBlack2Mon(RecordBytes(box, slot));
            yield return new SlotImage(new SlotRef(box, slot), RecordBytes(box, slot).ToArray(), mon.IsEmpty, mon.IsEmpty || mon.LooksValid);
        }
    }

    // ── Reading a Pokémon ──

    public EntityDetail ReadEntity(int box, int slot)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (TryMon(box, slot) is not { LooksValid: true } mon)
            return new EntityDetail(box, slot, true, 0, string.Empty, 0, string.Empty, 0, 0, 0, 0, 0, 0, 0, 0,
                [0, 0, 0, 0, 0, 0], [0, 0, 0, 0, 0, 0], false, 0, string.Empty, StatusFormat: 5);
        var (form, traits) = BoundlessBlack2Entity.LookOf(mon);
        var level = LevelOf(mon);
        var stats = mon.Party ? mon.PartyStats : StatsOf(mon, level);
        var ability = _tables.AbilityToNational(mon.Ability);
        var moves = mon.Moves;
        return new EntityDetail(
            box, slot, false,
            _tables.NationalIdOf(mon.Species), _tables.SpeciesName(mon.Species), form,
            mon.Nickname, level, mon.Nature, ability, mon.HeldItem,
            moves[0], moves[1], moves[2], moves[3],
            mon.Ivs, mon.Evs, mon.IsShiny, mon.Ball, mon.OriginalTrainerName,
            _tables.Types(mon.Species, mon.Form), mon.Gender, mon.Friendship,
            stats, mon.Party ? mon.CurrentHp : stats[0], mon.StatusCondition, traits,
            AbilityName: ability == 0 && mon.Ability != 0 ? _tables.AbilityName(mon.Ability) : null,
            StatusFormat: 5);
    }

    private int LevelOf(BoundlessBlack2Mon mon) =>
        mon.Party && mon.Level is >= 1 and <= 100 ? mon.Level : LevelFor(mon.Species, mon.Experience);

    private int LevelFor(int species, uint experience) =>
        Math.Clamp((int)Experience.GetLevel(experience, (byte)_tables.GrowthRate(species)), 1, 100);

    private uint ExperienceAt(int species, int level) =>
        Experience.GetEXP((byte)Math.Clamp(level, 1, 100), (byte)_tables.GrowthRate(species));

    /// <summary>Stats in the app's order HP, Atk, Def, SpA, SpD, Spe, by the games' formula from the
    /// hack's base stats for the Pokémon's form.</summary>
    private int[] StatsOf(BoundlessBlack2Mon mon, int level) =>
        Stats(_tables.BaseStats(mon.Species, mon.Form), mon.Ivs, mon.Evs, mon.Nature, level, _tables.NationalIdOf(mon.Species) == (int)PKHeX.Core.Species.Shedinja);

    internal static int[] Stats(IReadOnlyList<int> bases, IReadOnlyList<int> ivs, IReadOnlyList<int> evs, int nature, int level, bool oneHp = false)
    {
        var stats = new int[6];
        stats[0] = oneHp ? 1 : (2 * bases[0] + ivs[0] + evs[0] / 4) * level / 100 + level + 10;
        // Natures raise and lower Atk, Def, Spe, SpA, SpD in that order (app indexes 1, 2, 5, 3, 4).
        int[] natureOrder = [1, 2, 5, 3, 4];
        var up = natureOrder[nature / 5 % 5];
        var down = natureOrder[nature % 5];
        for (var i = 1; i < 6; i++)
        {
            var stat = (2 * bases[i] + ivs[i] + evs[i] / 4) * level / 100 + 5;
            if (up != down)
                stat = i == up ? stat * 110 / 100 : i == down ? stat * 90 / 100 : stat;
            stats[i] = stat;
        }
        return stats;
    }

    /// <summary>The party tail as the game keeps it: level from the EXP, stats from the tables, current HP
    /// moved by what the maximum gained (a full Pokémon stays full).</summary>
    private void RefreshPartyTail(BoundlessBlack2Mon mon)
    {
        if (!mon.Party) return;
        var level = LevelFor(mon.Species, mon.Experience);
        var before = mon.PartyStats;
        var stats = StatsOf(mon, level);
        var hp = mon.CurrentHp;
        mon.Level = level;
        mon.PartyStats = stats;
        mon.CurrentHp = before.Length == 0 || hp >= before[0] ? stats[0] : Math.Clamp(hp + Math.Max(0, stats[0] - before[0]), 0, stats[0]);
    }

    // ── Editing a Pokémon ──

    public void ApplyEdit(int box, int slot, EntityEdit edit)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireWritable();
        var mon = ReadableMon(box, slot);
        var original = mon.Species;
        var before = mon.Plain();
        var partyBefore = mon.Party ? mon.PartyStats : [];

        // Everything is checked before anything is written: a refused field leaves the Pokémon as it was.
        var species = mon.Species;
        if (edit.Species is { } national && national != _tables.NationalIdOf(mon.Species))
        {
            species = _tables.SpeciesFromNational(national);
            if (species == 0)
                throw Missing(SpeciesNameOf(national));
        }
        string? nickname = null;
        if (edit.Nickname is { Length: > 0 } wantedNickname && wantedNickname != mon.Nickname)
            nickname = FitName(wantedNickname, 10, NameField.Nickname, mon.Language);
        string? trainer = null;
        if (edit.OriginalTrainer is { Length: > 0 } wantedTrainer && wantedTrainer != mon.OriginalTrainerName)
            trainer = FitName(wantedTrainer, 7, NameField.TrainerName, mon.Language);
        int? ability = null;
        if (edit.Ability is { } wantedAbility && wantedAbility != _tables.AbilityToNational(mon.Ability))
        {
            ability = _tables.AbilityFromNational(wantedAbility);
            if (ability == 0)
                throw Missing(GameInfo.GetStrings("en").abilitylist.ElementAtOrDefault(wantedAbility) ?? $"ability {wantedAbility}");
        }
        if (edit.HeldItem is { } item && item != mon.HeldItem && !_tables.IsKnownItem(item))
            throw Missing($"item {item}");
        int?[] wantedMoves = [edit.Move1, edit.Move2, edit.Move3, edit.Move4];
        var moves = mon.Moves;
        foreach (var move in wantedMoves)
            if (move is { } m && !moves.Contains(m) && !_tables.IsKnownMove(m))
                throw Missing(GameInfo.GetStrings("en").movelist.ElementAtOrDefault(m) ?? $"move {m}");
        if (edit.Ball is { } ball && ball != mon.Ball && ball is < 1 or > LastBall)
            throw Missing(GameInfo.GetStrings("en").balllist.ElementAtOrDefault(ball) ?? $"ball {ball}");

        if (species != mon.Species)
            ChangeSpecies(mon, species);
        if (nickname is not null)
        {
            mon.SetNickname(nickname);
            mon.IsNicknamed = nickname != _tables.GameName(mon.Species);
        }
        if (trainer is not null)
            mon.SetOriginalTrainerName(trainer);
        // Only a changed level rewrites the EXP: the editor sends every field back, and snapping the
        // EXP to the level's floor on an unchanged save would erase progress.
        if (edit.Level is { } level && Math.Clamp(level, 1, 100) != LevelOf(mon))
            mon.Experience = ExperienceAt(mon.Species, level);
        if (edit.Nature is { } nature && nature is >= 0 and < 25)
            mon.Nature = nature;
        if (ability is { } hackAbility)
            SetAbility(mon, hackAbility);
        if (edit.HeldItem is { } heldItem)
            mon.HeldItem = heldItem;
        SetMoves(mon, wantedMoves);
        if (edit.IVs is { Count: 6 } ivs && !ivs.SequenceEqual(mon.Ivs))
            mon.Ivs = [.. ivs.Select(v => Math.Clamp(v, 0, 31))];
        if (edit.EVs is { Count: 6 } evs && !evs.SequenceEqual(mon.Evs))
            mon.Evs = [.. evs.Select(v => Math.Clamp(v, 0, 255))];
        if (edit.IsShiny is { } shiny && shiny != mon.IsShiny)
            mon.SetShiny(shiny);
        if (edit.Gender is { } gender && gender != mon.Gender)
            SetGender(mon, gender);
        if (edit.Ball is { } newBall)
            mon.Ball = newBall;
        if (edit.Friendship is { } friendship)
            mon.Friendship = friendship;

        if (mon.Plain().AsSpan().SequenceEqual(before) && (!mon.Party || mon.PartyStats.SequenceEqual(partyBefore)))
            return;
        RefreshPartyTail(mon);
        Store(box, slot, mon);
        if (mon.Species != original)
            Register(mon, caught: true);
    }

    private string SpeciesNameOf(int national) =>
        GameInfo.GetStrings("en").specieslist.ElementAtOrDefault(national) is { Length: > 0 } name ? name : $"species {national}";

    private static string FitName(string wanted, int max, NameField field, int language) =>
        NameCharset.Fit(wanted, candidate =>
        {
            var buffer = new byte[(candidate.Length + 1) * 2];
            StringConverter5.SetString(buffer, candidate, candidate.Length, language);
            return StringConverter5.GetString(buffer);
        }, max, field, language == (int)LanguageID.Japanese);

    /// <summary>A new species keeps the Pokémon's ability slot and gets its gender from the PID, as an
    /// evolution does; it takes <paramref name="form"/> and an un-nicknamed Pokémon takes the new name.</summary>
    private void ChangeSpecies(BoundlessBlack2Mon mon, int species, int form = 0)
    {
        var slot = AbilitySlotOf(mon);
        mon.Species = species;
        mon.Form = form;
        mon.Gender = GenderFromPid(mon.Pid, _tables.GenderRatio(species));
        mon.Ability = AbilityIn(_tables.Abilities(species, form), slot);
        if (!mon.IsNicknamed)
            mon.SetNickname(_tables.GameName(species));
    }

    /// <summary>0 or 1 from PID bit 16, 2 when the hidden-ability flag is set.</summary>
    private static int AbilitySlotOf(BoundlessBlack2Mon mon) => mon.HiddenAbility ? 2 : (int)(mon.Pid >> 16 & 1);

    /// <summary>The ability in that slot, the first one when the species leaves the slot empty, as the
    /// game reads it (Rotom's forms and Vaporeon have no second ability).</summary>
    private static int AbilityIn(int[] abilities, int slot) =>
        slot is 1 or 2 && abilities[slot] != 0 ? abilities[slot] : abilities[0];

    /// <summary>Stores the ability, and puts the slot fields (PID bit 16, hidden-ability flag) on the slot
    /// the species has it in. Flipping bit 16 moves the shiny value by one, which never crosses 8.</summary>
    private void SetAbility(BoundlessBlack2Mon mon, int ability)
    {
        mon.Ability = ability;
        var abilities = _tables.Abilities(mon.Species, mon.Form);
        var slot = Array.IndexOf(abilities, ability);
        if (slot < 0) return;
        mon.HiddenAbility = slot == 2;
        if (slot < 2 && abilities[0] != abilities[1])
            mon.Pid = mon.Pid & ~0x1_0000u | (uint)slot << 16;
    }

    private void SetMoves(BoundlessBlack2Mon mon, IReadOnlyList<int?> wanted)
    {
        var moves = mon.Moves;
        var pp = mon.Pp;
        var ups = mon.PpUps;
        var changed = false;
        for (var i = 0; i < 4; i++)
        {
            if (wanted[i] is not { } move || move == moves[i]) continue;
            moves[i] = move;
            pp[i] = move == 0 ? 0 : _tables.MoveBasePp(move) * (5 + ups[i]) / 5;
            if (move == 0) ups[i] = 0;
            changed = true;
        }
        if (!changed) return;
        mon.Moves = moves;
        mon.Pp = pp;
        mon.PpUps = ups;
    }

    /// <summary>Gen 3-5 gender: fixed by the ratio, else female when the PID's low byte is under it.</summary>
    internal static int GenderFromPid(uint pid, int ratio) => ratio switch
    {
        255 => 2,
        254 => 1,
        0 => 0,
        _ => (pid & 0xFF) < ratio ? 1 : 0,
    };

    /// <summary>The gender through the PID (<see cref="BoundlessBlack2Mon.SetGender"/>); a species of one
    /// gender keeps it.</summary>
    private void SetGender(BoundlessBlack2Mon mon, int gender)
    {
        var ratio = _tables.GenderRatio(mon.Species);
        if (ratio is 0 or 254 or 255 || gender is not (0 or 1))
            throw new NotSupportedException($"{_tables.SpeciesName(mon.Species)} is always {(ratio == 255 ? "genderless" : ratio == 254 ? "female" : "male")}.");
        mon.SetGender(gender, ratio);
    }

    private void RequireWritable()
    {
        if (_layout.ReadOnly is { } why)
            throw new NotSupportedException($"This Pokémon {GameName} save is read-only here: {why}.");
    }

    private NotSupportedException Missing(string what) =>
        new($"Pokémon {GameName} doesn't have {what}.");

    private static NotSupportedException ReadOnly(string what, string why) =>
        new($"{what} cannot be changed in a Pokémon {GameName} save: {why}.");

    private static NotSupportedException NotYet(string what) =>
        HackRefusal.NotYet($"{what} is not available for Pokémon {GameName}.");

    // ── Moving Pokémon ──

    public void MoveSlot(int fromBox, int fromSlot, int toBox, int toSlot)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireWritable();
        if (fromBox == toBox && fromSlot == toSlot) return;
        if (!Exists(toBox, toSlot)) throw new InvalidOperationException("The destination slot does not exist.");
        var source = TryMon(fromBox, fromSlot) ?? throw new InvalidOperationException("The source slot is empty.");

        if (fromBox == -1 && toBox == -1)
        {
            var count = PartyCount;
            if (toSlot < count)
            {
                // Inside the party two Pokémon swap places, as in the game.
                var held = RecordBytes(-1, toSlot).ToArray();
                RecordBytes(-1, fromSlot).CopyTo(RecordBytes(-1, toSlot));
                held.CopyTo(RecordBytes(-1, fromSlot));
                _changed.Add(PartyBlock);
                return;
            }
            // Dropped past the last member: it goes to the end, the party stays dense.
            var moving = RecordBytes(-1, fromSlot).ToArray();
            CompactPartyFrom(fromSlot);
            moving.CopyTo(RecordBytes(-1, count - 1));
            SetPartyCount(count);
            return;
        }

        var target = TryMon(toBox, toSlot);
        if (toBox == -1)
        {
            if (target is null)
            {
                if (PartyCount >= 6) throw new InvalidOperationException("The party is full.");
                AddToParty(Readable(source));
                ClearRecord(fromBox, fromSlot);
                return;
            }
            // A box Pokémon dropped on a party member: they swap.
            var outgoing = Readable(target);
            var incoming = Readable(source).AsParty();
            RefreshPartyTail(incoming);
            Store(-1, toSlot, incoming);
            Store(fromBox, fromSlot, BoundlessBlack2Mon.FromPlain(outgoing.Plain()));
            return;
        }

        if (fromBox == -1)
        {
            var leaving = BoundlessBlack2Mon.FromPlain(Readable(source).Plain());
            if (target is null)
            {
                if (PartyCount <= 1) throw new InvalidOperationException("The party cannot be left empty.");
                Store(toBox, toSlot, leaving);
                CompactPartyFrom(fromSlot);
                return;
            }
            var joining = Readable(target).AsParty();
            RefreshPartyTail(joining);
            Store(toBox, toSlot, leaving);
            Store(-1, fromSlot, joining);
            return;
        }

        // Box to box: the two records swap as they are.
        var kept = RecordBytes(toBox, toSlot).ToArray();
        RecordBytes(fromBox, fromSlot).CopyTo(RecordBytes(toBox, toSlot));
        kept.CopyTo(RecordBytes(fromBox, fromSlot));
        _changed.Add(BoxBlock(fromBox));
        _changed.Add(BoxBlock(toBox));
        UnlockThrough(toBox);
    }

    private static BoundlessBlack2Mon Readable(BoundlessBlack2Mon mon) => mon.LooksValid
        ? mon
        : throw new InvalidOperationException("That Pokémon's record cannot be read, so it cannot change between the party and a box.");

    private void AddToParty(BoundlessBlack2Mon mon)
    {
        var count = PartyCount;
        var member = mon.AsParty();
        RefreshPartyTail(member);
        SetPartyCount(count + 1);
        Store(-1, count, member);
    }

    private void CompactPartyFrom(int removed)
    {
        var count = PartyCount;
        for (var i = removed; i < count - 1; i++)
            RecordBytes(-1, i + 1).CopyTo(RecordBytes(-1, i));
        ClearRecord(-1, count - 1);
        SetPartyCount(count - 1);
    }

    public bool DuplicateSlot(int fromBox, int fromSlot, int toBox, int toSlot)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireWritable();
        if (TryMon(fromBox, fromSlot) is not { LooksValid: true } source) return false;
        if (toBox == -1)
        {
            if (PartyCount >= 6) return false;
            AddToParty(source);
            return true;
        }
        if (!Exists(toBox, toSlot) || TryMon(toBox, toSlot) is not null) return false;
        Store(toBox, toSlot, BoundlessBlack2Mon.FromPlain(source.Plain()));
        return true;
    }

    public void ReleaseSlot(int box, int slot)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireWritable();
        if (TryMon(box, slot) is null) return;
        if (box == -1)
        {
            if (PartyCount <= 1) throw new InvalidOperationException("The party cannot be left empty.");
            CompactPartyFrom(slot);
            return;
        }
        ClearRecord(box, slot);
    }

    public void ClearBox(int box)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireWritable();
        if ((uint)box >= Boxes) return;
        for (var slot = 0; slot < SlotsPerBox; slot++)
            if (TryMon(box, slot) is not null)
                ClearRecord(box, slot);
    }

    // ── Box order: a box's Pokémon, name and wallpaper move together. Boxes 1-24 keep their names and
    // wallpapers in Black 2's block; the hack's boxes 25-40 keep theirs in its own block, names then
    // wallpapers (read on the #98 save, whose boxes 25 and 40 show Beach and Cave). ──

    private const int WallpapersOffset = 0x3C4;
    private const int NewWallpapersOffset = 0x280;

    private static int BoxNameOffset(int box) =>
        box < 24 ? BlockStart(BoxNamesBlock) + 4 + box * BoxNameStride : BlockStart(NewBoxNamesBlock) + (box - 24) * BoxNameStride;

    private static int WallpaperOffset(int box) =>
        box < 24 ? BlockStart(BoxNamesBlock) + WallpapersOffset + box : BlockStart(NewBoxNamesBlock) + NewWallpapersOffset + box - 24;

    public bool CanArrangeBoxes => true;

    public void SwapBoxes(int a, int b)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (a == b) return;
        if ((uint)a >= Boxes || (uint)b >= Boxes)
            throw new ArgumentOutOfRangeException(nameof(b), "There is no such box.");
        RequireWritable();
        Swap(BlockStart(BoxBlock(a)), BlockStart(BoxBlock(b)), SlotsPerBox * BoundlessBlack2Mon.StoredSize);
        Swap(BoxNameOffset(a), BoxNameOffset(b), BoxNameSize);
        Swap(WallpaperOffset(a), WallpaperOffset(b), 1);
        _changed.UnionWith([BoxBlock(a), BoxBlock(b), a < 24 ? BoxNamesBlock : NewBoxNamesBlock, b < 24 ? BoxNamesBlock : NewBoxNamesBlock]);
        // A box with Pokémon moved past the unlocked count gets unlocked, as a Pokémon put there would.
        foreach (var box in new[] { a, b })
            if (Enumerable.Range(0, SlotsPerBox).Any(slot => TryMon(box, slot) is not null))
                UnlockThrough(box);
    }

    private void Swap(int first, int second, int length)
    {
        var kept = _main.AsSpan(first, length).ToArray();
        _main.AsSpan(second, length).CopyTo(_main.AsSpan(first, length));
        kept.CopyTo(_main.AsSpan(second, length));
    }

    /// <summary>The box's Pokémon go to the first free slots of the other boxes, then the boxes after
    /// it move up one; the emptied box, with its name and wallpaper, ends up last.</summary>
    public void DeleteBox(int box)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if ((uint)box >= Boxes) return;
        RequireWritable();
        using var free = Enumerable.Range(0, Boxes).Where(other => other != box)
            .SelectMany(other => Enumerable.Range(0, SlotsPerBox).Select(slot => (Box: other, Slot: slot)))
            .Where(place => TryMon(place.Box, place.Slot) is null)
            .GetEnumerator();
        for (var slot = 0; slot < SlotsPerBox; slot++)
        {
            if (TryMon(box, slot) is null) continue;
            if (free.MoveNext())
            {
                RecordBytes(box, slot).CopyTo(RecordBytes(free.Current.Box, free.Current.Slot));
                _changed.Add(BoxBlock(free.Current.Box));
                UnlockThrough(free.Current.Box);
            }
            ClearRecord(box, slot); // released when every other slot is taken, as PKForge does in every game
        }
        for (var moving = box; moving < Boxes - 1; moving++)
            SwapBoxes(moving, moving + 1);
    }

    public string GetBoxName(int box)
    {
        if ((uint)box >= Boxes) return string.Empty;
        var name = StringConverter5.GetString(_main.AsSpan(BoxNameOffset(box), BoxNameSize));
        return string.IsNullOrWhiteSpace(name) ? $"Box {box + 1}" : name;
    }

    /// <summary>A box name as Black 2 keeps it: 8 characters the game can show, in its own block.</summary>
    internal void SetBoxName(int box, string name)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)box, (uint)Boxes, nameof(box));
        RequireWritable();
        var fitted = FitName(name, 8, NameField.BoxName, Language);
        StringConverter5.SetString(_main.AsSpan(BoxNameOffset(box), BoxNameSize), fitted, 8, Language, StringConverterOption.ClearZero);
        _changed.Add(box < 24 ? BoxNamesBlock : NewBoxNamesBlock);
    }

    internal int BoxTotal => Boxes;

    internal int GetWallpaper(int box) => _main[WallpaperOffset(box)];

    internal void SetWallpaper(int box, int wallpaper)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)box, (uint)Boxes, nameof(box));
        RequireWritable();
        _main[WallpaperOffset(box)] = (byte)wallpaper;
        _changed.Add(box < 24 ? BoxNamesBlock : NewBoxNamesBlock);
    }

    // ── Trainer ──

    private Span<byte> Trainer => _main.AsSpan(BlockStart(TrainerBlock), Blocks[TrainerBlock].Length);
    private int Language => Trainer[LanguageOffset];

    public TrainerInfo GetTrainer() => new(
        StringConverter5.GetString(Trainer.Slice(TrainerNameOffset, 0x10)),
        BinaryPrimitives.ReadUInt16LittleEndian(Trainer[TrainerIdOffset..]),
        BinaryPrimitives.ReadUInt16LittleEndian(Trainer[SecretIdOffset..]),
        BinaryPrimitives.ReadUInt32LittleEndian(_main.AsSpan(BlockStart(MiscBlock))),
        Trainer[GenderOffset]);

    public void SetTrainer(TrainerInfo trainer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var current = GetTrainer();
        if (trainer.TID != current.TID || trainer.SID != current.SID)
            throw ReadOnly("The trainer ID", "every Pokémon the player caught records it");
        if (trainer.Gender != current.Gender)
            throw ReadOnly("The trainer's gender", "the game keeps the player's look elsewhere too");
        if (trainer.Name is { Length: > 0 } name && name != current.Name)
        {
            RequireWritable();
            name = FitName(name, 7, NameField.TrainerName, Language);
            StringConverter5.SetString(Block(TrainerBlock, write: true).Slice(TrainerNameOffset, 0x10), name, 7, Language, StringConverterOption.ClearZero);
        }
        if (trainer.Money != current.Money)
        {
            RequireWritable();
            BinaryPrimitives.WriteUInt32LittleEndian(Block(MiscBlock, write: true), Math.Min(trainer.Money, MaxMoney));
        }
    }

    /// <summary>The save's language as a tag for the shelf ("EN"), or null.</summary>
    internal string? LanguageTag => (LanguageID)Language switch
    {
        LanguageID.Japanese => "JA",
        LanguageID.English => "EN",
        LanguageID.French => "FR",
        LanguageID.Italian => "IT",
        LanguageID.German => "DE",
        LanguageID.Spanish => "ES",
        LanguageID.Korean => "KO",
        _ => null,
    };

    internal string PlayTimeText() =>
        $"{BinaryPrimitives.ReadUInt16LittleEndian(Trainer[PlayTimeOffset..])}:{Trainer[PlayTimeOffset + 2]:00}:{Trainer[PlayTimeOffset + 3]:00}";

    public SaveBadges? GetBadges() => SaveBadges.FromMask(BadgeSet.Unova2, _main[BlockStart(MiscBlock) + BadgesOffset]);

    internal int BadgeMask => _main[BlockStart(MiscBlock) + BadgesOffset];

    /// <summary>Black 2's badge byte, which the hack shows on the Continue screen and the card.</summary>
    internal void SetBadgeMask(int mask)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireWritable();
        _main[BlockStart(MiscBlock) + BadgesOffset] = (byte)mask;
        _changed.Add(MiscBlock);
    }

    public TrainerStats GetTrainerStats() => new(
        true, BinaryPrimitives.ReadUInt16LittleEndian(Trainer[PlayTimeOffset..]), Trainer[PlayTimeOffset + 2], MaxHours,
        true, BinaryPrimitives.ReadUInt16LittleEndian(_main.AsSpan(BlockStart(SubwayBlock))), MaxBp,
        false, 0, 0);

    public void SetTrainerStats(TrainerStatsEdit edit)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (edit.PlayTimeHours is null && edit.PlayTimeMinutes is null && edit.BP is null) return;
        RequireWritable();
        if (edit.PlayTimeHours is { } hours)
            BinaryPrimitives.WriteUInt16LittleEndian(Block(TrainerBlock, write: true)[PlayTimeOffset..], (ushort)Math.Clamp(hours, 0, MaxHours));
        if (edit.PlayTimeMinutes is { } minutes)
            Block(TrainerBlock, write: true)[PlayTimeOffset + 2] = (byte)Math.Clamp(minutes, 0, 59);
        if (edit.BP is { } bp)
            BinaryPrimitives.WriteUInt16LittleEndian(Block(SubwayBlock, write: true), (ushort)Math.Clamp(bp, 0, MaxBp));
    }

    public GenerationOutcome MakeMine(int box, int slot, TrainerProfile? profile = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireWritable();
        if (TryMon(box, slot) is not { LooksValid: true } mon)
            return new GenerationOutcome(false, "That slot is empty.");
        var trainer = GetTrainer();
        var name = FitName(profile?.OriginalTrainer ?? trainer.Name, 7, NameField.TrainerName, mon.Language);
        var xor = mon.ShinyXor;
        mon.TrainerId = profile?.TID ?? trainer.TID;
        mon.SecretId = profile?.SID ?? trainer.SID;
        // A new trainer ID would change shininess: the PID's high half follows it, so the Pokémon stays as it is.
        mon.Pid = (uint)((mon.TrainerId ^ mon.SecretId ^ xor ^ (int)(mon.Pid & 0xFFFF)) & 0xFFFF) << 16 | mon.Pid & 0xFFFF;
        mon.SetOriginalTrainerName(name);
        mon.OriginalTrainerGender = profile?.Gender ?? trainer.Gender;
        Store(box, slot, mon);
        return new GenerationOutcome(true, $"{mon.Nickname} now belongs to {name}.");
    }

    // ── Bag ──

    private readonly record struct Pocket(string Name, string Table, int Offset, int Capacity, int MaxCount);

    private static readonly Pocket[] Pockets =
    [
        new("Items", "Items", 0x000, 310, 999),
        new("KeyItems", "Key", 0x4D8, 83, 1),
        new("TMHMs", "TMs", 0x624, 109, 1),
        new("Medicine", "Medicine", 0x7D8, 48, 999),
        new("Berries", "Berries", 0x898, 64, 999),
    ];

    private List<BagItem> ReadPocket(Pocket pocket)
    {
        var bag = _main.AsSpan(BlockStart(BagBlock) + pocket.Offset, pocket.Capacity * 4);
        var items = new List<BagItem>();
        for (var i = 0; i < pocket.Capacity; i++)
        {
            var id = BinaryPrimitives.ReadUInt16LittleEndian(bag[(i * 4)..]);
            if (id != 0)
                items.Add(new BagItem(id, BinaryPrimitives.ReadUInt16LittleEndian(bag[(i * 4 + 2)..])));
        }
        return items;
    }

    public IReadOnlyList<BagPouch> GetBag() => [.. Pockets.Select(pocket => new BagPouch(pocket.Name, ReadPocket(pocket)))];

    public IReadOnlyList<int> GetPouchLegalItems(string pouchName) =>
        Array.Find(Pockets, p => p.Name == pouchName) is { Name: not null } pocket
            ? [.. Enumerable.Range(1, ItemCount - 1).Where(id => _tables.ItemPocket(id) == pocket.Table)]
            : [];

    public int SetItemCount(string pouchName, int itemId, int count)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var pocket = Array.Find(Pockets, p => p.Name == pouchName);
        if (pocket.Name is null || itemId <= 0 || _tables.ItemPocket(itemId) != pocket.Table)
            return 0;
        RequireWritable();
        var items = ReadPocket(pocket);
        var index = items.FindIndex(item => item.Id == itemId);
        count = Math.Clamp(count, 0, pocket.MaxCount);
        if (count == 0)
        {
            if (index < 0) return 0;
            items.RemoveAt(index);
        }
        else if (index >= 0)
        {
            items[index] = new BagItem(itemId, count);
        }
        else
        {
            if (items.Count >= pocket.Capacity) return 0;
            items.Add(new BagItem(itemId, count));
        }
        // The pocket is written back packed, in the order it was, as the game keeps it.
        var bag = Block(BagBlock, write: true).Slice(pocket.Offset, pocket.Capacity * 4);
        bag.Clear();
        for (var i = 0; i < items.Count; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(bag[(i * 4)..], (ushort)items[i].Id);
            BinaryPrimitives.WriteUInt16LittleEndian(bag[(i * 4 + 2)..], (ushort)items[i].Count);
        }
        return count;
    }

    /// <summary>Adds an official game's item (a Mystery Gift's) to the pocket the hack keeps it in;
    /// false when the hack has no such item or the pocket takes no more.</summary>
    internal bool GiveItem(int national, int quantity)
    {
        var id = _tables.ItemFromNational(national);
        if (id == 0 || quantity <= 0) return false;
        var pocket = Array.Find(Pockets, p => p.Table == _tables.ItemPocket(id));
        if (pocket.Name is null) return false;
        var have = ReadPocket(pocket).Where(item => item.Id == id).Sum(item => item.Count);
        return have < pocket.MaxCount && SetItemCount(pocket.Name, id, have + quantity) > have;
    }

    private static int ItemCount => BoundlessBlack2Data.Instance.MaxItem + 1;

    // ── Pokédex: the B2DEXEXT arrays for every species, Black 2's block for 1-649 ──

    private const int ExtCaught = 0x000;
    private const int ExtSeen = 0x200;
    private const int ExtDisplayed = 0xA00;
    private const int ExtRegion = 0x200;
    private const int ExtForms = 0x2000;
    private const int DexCaught = 0x08;
    private const int DexSeen = 0x5C;
    private const int DexDisplayed = 0x1AC;
    private const int DexRegion = 0x54;
    private const int DexLanguages = 0x328;
    private const int LastVanilla = 649;
    private const int LastWithLanguages = 493;

    private bool HasArrays => _payload.Length >= ExtForms + 2 * 4096;

    private static bool Bit(ReadOnlySpan<byte> data, int offset, int bit) => (data[offset + (bit >> 3)] & 1 << (bit & 7)) != 0;

    private static void Bit(Span<byte> data, int offset, int bit, bool value)
    {
        ref var cell = ref data[offset + (bit >> 3)];
        cell = (byte)(value ? cell | 1 << (bit & 7) : cell & ~(1 << (bit & 7)));
    }

    private bool Seen(int species)
    {
        if (HasArrays)
        {
            for (var region = 0; region < 4; region++)
                if (Bit(_payload, ExtSeen + region * ExtRegion, species)) return true;
            return false;
        }
        var dex = Block(DexBlock);
        for (var region = 0; region < 4; region++)
            if (species <= LastVanilla && Bit(dex, DexSeen + region * DexRegion, species - 1)) return true;
        return false;
    }

    private bool Caught(int species) => HasArrays
        ? Bit(_payload, ExtCaught, species)
        : species <= LastVanilla && Bit(Block(DexBlock), DexCaught, species - 1);

    public bool IsDexSpecies(int species) => _tables.SpeciesFromNational(species) != 0;

    public DexEntryState GetDexEntry(int species)
    {
        var id = _tables.SpeciesFromNational(species);
        return id == 0 ? new DexEntryState(false, false) : new DexEntryState(Seen(id), Caught(id));
    }

    public DexProgress GetDexProgress()
    {
        var ids = _tables.SpeciesIds.ToList();
        return new DexProgress(ids.Count(Seen), ids.Count(Caught), ids.Count);
    }

    public void SetDexEntry(int species, bool seen, bool caught)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var id = _tables.SpeciesFromNational(species);
        if (id == 0) return;
        RequireDexWritable();
        SetDex(id, seen || caught, caught, female: _tables.GenderRatio(id) == 254, shiny: false);
    }

    public void CompleteDex()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireDexWritable();
        foreach (var id in _tables.SpeciesIds)
            SetDex(id, true, true, female: _tables.GenderRatio(id) == 254, shiny: false);
    }

    /// <summary>A Pokémon that changed species is registered as the game would: seen as it is, caught.</summary>
    private void Register(BoundlessBlack2Mon mon, bool caught)
    {
        // An egg counts in the Pokédex once it hatches, as in the game.
        if (!HasArrays || mon.IsEgg) return;
        SetDex(mon.Species, true, caught, female: mon.Gender == 1, shiny: mon.IsShiny);
    }

    private void RequireDexWritable()
    {
        RequireWritable();
        if (!HasArrays)
            throw NotYet("The Pokédex of this save");
    }

    /// <summary>
    /// Seen sets the seen bit of one region (male or genderless, female; shiny or not) and, when the
    /// species shows in no region yet, its displayed bit and form 0. Unseen clears them all. Caught sets
    /// the caught bit and, for species 1-493, the save's language. Species 1-649 get the same bits in
    /// Black 2's block, as the game writes them; the count the game shows comes from the arrays.
    /// </summary>
    private void SetDex(int id, bool seen, bool caught, bool female, bool shiny)
    {
        var region = (shiny ? 2 : 0) | (female ? 1 : 0);
        var vanilla = id <= LastVanilla;
        var dex = vanilla ? Block(DexBlock, write: true) : Span<byte>.Empty;
        _payloadChanged = true;

        Bit(_payload, ExtCaught, id, caught);
        if (vanilla)
        {
            Bit(dex, DexCaught, id - 1, caught);
            if (caught && id <= LastWithLanguages && DexLanguageIndex(Language) is { } language)
                Bit(dex, DexLanguages, (id - 1) * 7 + language, true);
        }
        if (!seen)
        {
            for (var r = 0; r < 4; r++)
            {
                Bit(_payload, ExtSeen + r * ExtRegion, id, false);
                Bit(_payload, ExtDisplayed + r * ExtRegion, id, false);
                if (vanilla)
                {
                    Bit(dex, DexSeen + r * DexRegion, id - 1, false);
                    Bit(dex, DexDisplayed + r * DexRegion, id - 1, false);
                }
            }
            BinaryPrimitives.WriteUInt16LittleEndian(_payload.AsSpan(ExtForms + 2 * id), 0xFFFF);
            return;
        }
        Bit(_payload, ExtSeen + region * ExtRegion, id, true);
        if (vanilla) Bit(dex, DexSeen + region * DexRegion, id - 1, true);
        var shown = false;
        for (var r = 0; r < 4; r++)
            shown |= Bit(_payload, ExtDisplayed + r * ExtRegion, id);
        if (!shown)
        {
            Bit(_payload, ExtDisplayed + region * ExtRegion, id, true);
            if (vanilla) Bit(dex, DexDisplayed + region * DexRegion, id - 1, true);
        }
        if (BinaryPrimitives.ReadUInt16LittleEndian(_payload.AsSpan(ExtForms + 2 * id)) == 0xFFFF)
            BinaryPrimitives.WriteUInt16LittleEndian(_payload.AsSpan(ExtForms + 2 * id), 0);
    }

    /// <summary>The bit of a language in Black 2's Pokédex (Japanese, English, French, Italian, German,
    /// Spanish, Korean), or null.</summary>
    private static int? DexLanguageIndex(int language) => (LanguageID)language switch
    {
        LanguageID.Japanese => 0,
        LanguageID.English => 1,
        LanguageID.French => 2,
        LanguageID.Italian => 3,
        LanguageID.German => 4,
        LanguageID.Spanish => 5,
        LanguageID.Korean => 6,
        _ => null,
    };

    public IReadOnlyList<int> GetMissingSpecies() =>
        [.. _tables.SpeciesIds.Where(id => !Caught(id)).Select(_tables.NationalIdOf).Order()];

    // ── Names, types, stats ──

    public IReadOnlyList<int> GetAbilityChoices(int species, int form) =>
        [.. GetAbilitySlots(species, form).Select(choice => choice.Ability)];

    /// <summary>The species' abilities with their slots: an empty second slot is skipped, so the hidden
    /// one is still tagged hidden (Mewtwo: Pressure, then Unnerve hidden).</summary>
    public IReadOnlyList<(int Ability, int Slot)> GetAbilitySlots(int species, int form)
    {
        var id = _tables.SpeciesFromNational(species);
        var choices = new List<(int Ability, int Slot)>();
        var abilities = _tables.Abilities(id, FormOfNational(id, form));
        for (var slot = 0; slot < Math.Min(abilities.Length, 3); slot++)
            if (_tables.AbilityToNational(abilities[slot]) is > 0 and var national && !choices.Exists(c => c.Ability == national))
                choices.Add((national, slot));
        return choices.Count > 0 ? choices : [(0, 0)];
    }

    /// <summary>The game form behind a PKHeX form of a species, or 0.</summary>
    private int FormOfNational(int id, int pkhexForm) => Math.Max(_tables.GameForm(id, pkhexForm), 0);

    public bool StoresAnyAbility => true;
    public bool StoresMove(int move) => _tables.IsKnownMove(move);

    public IReadOnlyList<string> GetItemNames()
    {
        var names = new string[ItemCount];
        for (var id = 0; id < names.Length; id++)
            names[id] = _tables.IsKnownItem(id) ? _tables.ItemName(id) : string.Empty;
        return HackNames.WithNoItem(names);
    }

    public IReadOnlyList<string> GetFormChoices(int species)
    {
        // Named like the form editor's list; a battle form is left unnamed, so the generator skips it.
        var id = _tables.SpeciesFromNational(species);
        return id == 0 ? [""] : [.. Enumerable.Range(0, _tables.FormCount(id)).Select(form =>
            form > 0 && FormLook(id, form) is (var name, false) ? name : "")];
    }

    public IReadOnlyList<int> GetSpeciesTypes(int species) => _tables.Types(_tables.SpeciesFromNational(species));

    public BaseStats GetBaseStats(int species)
    {
        var stats = _tables.BaseStats(_tables.SpeciesFromNational(species));
        return new BaseStats(stats[0], stats[1], stats[2], stats[3], stats[4], stats[5]);
    }

    public TrainingCaps GetTrainingCaps() => new(31, 255);

    public TuneLimits GetTuneLimits(int box, int slot) =>
        TuneLimits.For(Generation, GetTrainingCaps()).Locked(_layout.ReadOnly is null ? null : TuneLimits.NotHere);

    public BaseStats GetBaseStatsAt(int box, int slot) =>
        TryMon(box, slot) is { LooksValid: true } mon ? BaseStats.Of(_tables.BaseStats(mon.Species, mon.Form)) : BaseStats.None;

    public string GetShowdownText(int box, int slot)
    {
        if (TryMon(box, slot) is not { LooksValid: true } mon) return string.Empty;
        var name = _tables.SpeciesName(mon.Species);
        var formName = _tables.FormName(mon.Species, mon.Form);
        var lines = new List<string>
        {
            (mon.IsNicknamed ? $"{mon.Nickname} ({name})" : name) + (formName.Length > 0 ? $" [{formName}]" : "")
                + (mon.HeldItem != 0 ? $" @ {_tables.ItemName(mon.HeldItem)}" : ""),
            $"Ability: {_tables.AbilityName(mon.Ability)}",
            $"Level: {LevelOf(mon)}",
        };
        if (mon.IsShiny) lines.Add("Shiny: Yes");
        lines.Add($"{GameInfo.GetStrings("en").natures[mon.Nature % 25]} Nature");
        string[] statNames = ["HP", "Atk", "Def", "SpA", "SpD", "Spe"];
        var evs = mon.Evs.Select((ev, i) => ev > 0 ? $"{ev} {statNames[i]}" : null).OfType<string>().ToList();
        if (evs.Count > 0) lines.Add("EVs: " + string.Join(" / ", evs));
        var ivs = mon.Ivs.Select((iv, i) => iv < 31 ? $"{iv} {statNames[i]}" : null).OfType<string>().ToList();
        if (ivs.Count > 0) lines.Add("IVs: " + string.Join(" / ", ivs));
        lines.AddRange(mon.Moves.Where(move => move != 0).Select(move => $"- {_tables.MoveName(move)}"));
        return string.Join("\n", lines);
    }

    public string ExportBoxShowdown(int box) =>
        string.Join("\n\n", Enumerable.Range(0, SlotsPerBox).Select(slot => GetShowdownText(box, slot)).Where(text => text.Length > 0));

    public RngInfo GetRngInfo(int box, int slot) => TryMon(box, slot) is { LooksValid: true } mon
        ? new RngInfo(mon.Pid, null, mon.Nature, mon.IsShiny, true, mon.Ivs, _tables.AbilityToNational(mon.Ability), mon.Gender)
        : new RngInfo(0, null, 0, false, false, [0, 0, 0, 0, 0, 0], 0, 2);

    public bool RerollNatureKeepShiny(int box, int slot, int nature)
    {
        // Gen 5 keeps the nature in a byte of its own: nothing else moves.
        if (TryMon(box, slot) is not { LooksValid: true } mon || nature is < 0 or >= 25) return false;
        RequireWritable();
        mon.Nature = nature;
        RefreshPartyTail(mon);
        Store(box, slot, mon);
        return true;
    }

    public MoveDetails GetMoveDetails(int box, int slot)
    {
        if (TryMon(box, slot) is not { LooksValid: true } mon) return new MoveDetails([], false, []);
        var moves = mon.Moves;
        var pp = mon.Pp;
        var ups = mon.PpUps;
        return new MoveDetails(
            [.. Enumerable.Range(0, 4).Select(i => new MoveSlotDetail(moves[i], pp[i], _tables.MoveBasePp(moves[i]) * (5 + ups[i]) / 5, ups[i]))],
            false, []);
    }

    public void ApplyMoveDetails(int box, int slot, MoveDetailsEdit edit)
    {
        if (TryMon(box, slot) is not { LooksValid: true } mon) return;
        if (edit.PP is null && edit.PPUps is null) return;
        RequireWritable();
        var moves = mon.Moves;
        var ups = mon.PpUps;
        if (edit.PPUps is { Count: 4 } wantedUps)
            for (var i = 0; i < 4; i++)
                ups[i] = moves[i] == 0 ? 0 : Math.Clamp(wantedUps[i], 0, 3);
        var pp = mon.Pp;
        for (var i = 0; i < 4; i++)
        {
            var max = _tables.MoveBasePp(moves[i]) * (5 + ups[i]) / 5;
            pp[i] = edit.PP is { Count: 4 } wantedPp ? Math.Clamp(wantedPp[i], 0, max) : Math.Min(pp[i], max);
        }
        mon.PpUps = ups;
        mon.Pp = pp;
        Store(box, slot, mon);
    }

    // ── Ability slot ──

    public PotentialInfo GetPotential(int box, int slot)
    {
        var mon = TryMon(box, slot) is { LooksValid: true } valid ? valid : null;
        return new PotentialInfo(false, 0, string.Empty, string.Empty, false, false, [false, false, false, false, false, false],
            mon is not null, mon is null ? 0 : ShownAbilitySlot(mon), mon is null ? [] : AbilitySlots(mon),
            false, [], false, [], []);
    }

    private static readonly string[] AbilitySlotLabels = ["Slot 1", "Slot 2", "Hidden"];

    /// <summary>The ability slots in slot order, as official saves list them (the editor reads the list
    /// at the slot): the first two always, an empty second one holding the first ability as the game
    /// reads it, and the hidden one when the species has one.</summary>
    private List<NamedChoice> AbilitySlots(BoundlessBlack2Mon mon)
    {
        var abilities = _tables.Abilities(mon.Species, mon.Form);
        return [.. Enumerable.Range(0, abilities[2] != 0 ? 3 : 2)
            .Select(i => new NamedChoice(i, $"{AbilitySlotLabels[i]} · {_tables.AbilityName(AbilityIn(abilities, i))}"))];
    }

    /// <summary>The slot the list shows: a hidden-ability flag on a species without one (a Pokémon that
    /// came from another game) shows the slot PID bit 16 names.</summary>
    private int ShownAbilitySlot(BoundlessBlack2Mon mon) =>
        AbilitySlotOf(mon) is 2 && _tables.Abilities(mon.Species, mon.Form)[2] == 0 ? (int)(mon.Pid >> 16 & 1) : AbilitySlotOf(mon);

    public void ApplyPotentialEdit(int box, int slot, PotentialEdit edit)
    {
        if (edit.TeraType is not null || edit.HyperTrained is not null)
            throw NotYet("Tera types and Hyper Training");
        if (edit.AbilitySlot is not { } wanted || TryMon(box, slot) is not { LooksValid: true } mon || wanted == AbilitySlotOf(mon)) return;
        RequireWritable();
        var abilities = _tables.Abilities(mon.Species, mon.Form);
        if (wanted is < 0 or > 2 || wanted == 2 && abilities[2] == 0) return;
        mon.HiddenAbility = wanted == 2;
        if (wanted < 2) mon.Pid = mon.Pid & ~0x1_0000u | (uint)wanted << 16;
        mon.Ability = AbilityIn(abilities, wanted);
        Store(box, slot, mon);
    }

    // ── The rest of Black 2's record: origin, Pokérus, ribbons, markings, contest stats ──
    // The hack keeps these fields where Black 2 does, so PKHeX's PK5 reads and edits them on a copy of
    // the record. Only the fields edited change: the hack's species id and B2A ability mark ride along.

    private static PK5 ViewOf(BoundlessBlack2Mon mon)
    {
        var view = new PK5();
        mon.Plain().CopyTo(view.Data);
        return view;
    }

    private void EditRecord(int box, int slot, Action<PK5> edit)
    {
        var mon = ReadableMon(box, slot);
        RequireWritable();
        var view = ViewOf(mon);
        edit(view);
        mon.TakeStored(view.Data[..BoundlessBlack2Mon.StoredSize]);
        Store(box, slot, mon);
    }

    public MetInfo GetMetInfo(int box, int slot)
    {
        if (TryMon(box, slot) is not { LooksValid: true } mon)
            return new MetInfo(0, string.Empty, 0, string.Empty, false, false, 0, string.Empty, string.Empty, false,
                0, string.Empty, 0, string.Empty, false, 0, 0);
        var e = ViewOf(mon);
        string Place(ushort location, bool egg) => LocationNames.Of(e, location, egg) is { Length: > 0 } name ? name : $"#{location}";
        return new MetInfo(
            e.MetLocation, Place(e.MetLocation, false), e.MetLevel, e.MetDate?.ToString("yyyy-MM-dd") ?? string.Empty, true,
            e.IsEgg, e.EggLocation, Place(e.EggLocation, true), e.EggMetDate?.ToString("yyyy-MM-dd") ?? string.Empty, true,
            (int)e.Version, GameInfo.GetVersionName(e.Version), e.Language, LanguageName(e.Language),
            e.FatefulEncounter, e.TID16, e.SID16, WasEgg: e.IsEgg || e.EggLocation != 0, SupportsWasEgg: true);
    }

    private static string LanguageName(int language) =>
        GameInfo.LanguageDataSource(5, EntityContext.Gen5).FirstOrDefault(c => c.Value == language)?.Text ?? $"#{language}";

    public void ApplyMetEdit(int box, int slot, MetEdit edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        EditRecord(box, slot, e =>
        {
            if (edit.Version is { } version) e.Version = (GameVersion)version;
            if (edit.Language is { } language) e.Language = language;
            if (edit.MetLocation is { } met) e.MetLocation = (ushort)Math.Clamp(met, 0, ushort.MaxValue);
            if (edit.MetLevel is { } level) e.MetLevel = (byte)Math.Clamp(level, 0, 100);
            if (edit.EggLocation is { } egg) e.EggLocation = (ushort)Math.Clamp(egg, 0, ushort.MaxValue);
            if (edit.IsEgg is { } isEgg) e.IsEgg = isEgg;
            // Hatched or not is where it came from: no clears the egg location and date, yes gives
            // it the Day Care's, as Black 2 writes for a hatched Pokémon.
            if (edit.WasEgg is { } wasEgg && !e.IsEgg && wasEgg != (e.EggLocation != 0))
            {
                e.EggLocation = wasEgg ? Locations.Daycare5 : (ushort)0;
                if (!wasEgg) e.EggMetDate = null;
            }
            if (edit.Fateful is { } fateful) e.FatefulEncounter = fateful;
            if (edit.TID is { } tid) e.TID16 = (ushort)Math.Clamp(tid, 0, ushort.MaxValue);
            if (edit.SID is { } sid) e.SID16 = (ushort)Math.Clamp(sid, 0, ushort.MaxValue);
            if (edit.MetDate is { } metDate) e.MetDate = DateOnly.TryParse(metDate, out var d) ? d : null;
            if (edit.EggDate is { } eggDate) e.EggMetDate = DateOnly.TryParse(eggDate, out var d) ? d : null;
        });
    }

    public IReadOnlyList<NamedChoice> GetLocationChoices(int box, int slot, bool egg) =>
        [.. GameInfo.GetLocationList(ViewOf(ReadableMon(box, slot)).Version, EntityContext.Gen5, egg).Select(c => new NamedChoice(c.Value, c.Text))];

    public IReadOnlyList<NamedChoice> GetVersionChoices() =>
        [.. GameInfo.Sources.VersionDataSource.Where(c => c.Value > 0).Select(c => new NamedChoice(c.Value, c.Text))];

    public IReadOnlyList<NamedChoice> GetLanguageChoices(int box, int slot) =>
        [.. GameInfo.LanguageDataSource(5, EntityContext.Gen5).Select(c => new NamedChoice(c.Value, c.Text))];

    // ── Bank and transfers: the decrypted 136-byte record, under its own format ──

    public SlotExport ExportSlot(int box, int slot)
    {
        if (TryMon(box, slot) is not { LooksValid: true } mon)
            throw new InvalidOperationException("That slot is empty.");
        return new SlotExport(mon.Plain(), $"{_tables.SpeciesName(mon.Species)}.pk5bb2", BoundlessBlack2Entity.Format);
    }

    /// <summary>Takes its own record as it was stored, and another game's Pokémon as
    /// <see cref="BoundlessBlack2Entity.Welcome"/> fits it. Either is registered as caught, as a trade is.</summary>
    public bool ImportSlot(int box, int slot, byte[] fileBytes, string? format = null)
    {
        RequireWritable();
        BoundlessBlack2Mon? arriving;
        if (HackEntity.Recognize(format, fileBytes) == BoundlessBlack2Entity.Format)
            arriving = BoundlessBlack2Mon.FromPlain(fileBytes) is { LooksValid: true } own ? own : null;
        else
            arriving = BoundlessBlack2Entity.Welcome(fileBytes, format, out _);
        if (arriving is null) return false;
        if (box == -1)
        {
            if (PartyCount >= 6) return false;
            AddToParty(arriving);
        }
        else
        {
            if (!Exists(box, slot) || TryMon(box, slot) is not null) return false;
            Store(box, slot, arriving);
        }
        Register(arriving, caught: true);
        return true;
    }

    /// <summary>Where PKForge makes a Pokémon for this save, in order: Black 2, whose record the hack
    /// keeps, then the newest official games, for the species and forms Black 2 does not have.</summary>
    internal static readonly GameVersion[] MakingGames =
        [GameVersion.B2, GameVersion.SL, GameVersion.SW, GameVersion.BD, GameVersion.PLA, GameVersion.US, GameVersion.AS];

    /// <summary>The first of <see cref="MakingGames"/> that has this species and (PKHeX) form, or null.</summary>
    internal static GameVersion? MakingGameFor(int species, int form) =>
        MakingGames.Cast<GameVersion?>().FirstOrDefault(game => GameData.GetPersonal(game!.Value) is var table
            && species is > 0 && species <= table.MaxSpeciesID && form is >= 0 and <= byte.MaxValue
            && table.IsPresentInGame((ushort)species, (byte)form));

    /// <summary>The PKHeX form behind one of this game's forms of a national species, or -1 when it has
    /// none (a Gigantamax form is the hack's own: no official game makes one).</summary>
    internal int PkhexForm(int species, int form) =>
        _tables.FormOf(_tables.SpeciesFromNational(species), form) is var (pkhex, traits) && !traits.Gigantamax ? pkhex : -1;

    /// <summary>A blank save of <paramref name="game"/> with this save's trainer (name, IDs, gender,
    /// language), where PKForge makes a Pokémon for it: PKHeX knows the official games' encounters.</summary>
    internal SaveFile StandIn(GameVersion game)
    {
        var trainer = GetTrainer();
        var language = (LanguageID)Trainer[LanguageOffset];
        if (language is LanguageID.None or LanguageID.UNUSED_6 || !Enum.IsDefined(language) || language > LanguageID.Korean)
            language = LanguageID.English;
        var save = BlankSaveFile.Get(game, trainer.Name.Length > 0 ? trainer.Name : "PKForge", language);
        save.TID16 = (ushort)trainer.TID;
        save.SID16 = (ushort)trainer.SID;
        save.Gender = (byte)Math.Clamp(trainer.Gender, 0, 1);
        return save;
    }

    /// <summary>Every empty box slot, box by box.</summary>
    internal IReadOnlyList<(int Box, int Slot)> EmptyBoxSlots() =>
        [.. Enumerable.Range(0, Boxes * SlotsPerBox).Select(index => (Box: index / SlotsPerBox, Slot: index % SlotsPerBox))
            .Where(place => new BoundlessBlack2Mon(RecordBytes(place.Box, place.Slot)).IsEmpty)];

    /// <summary>A Pokémon made for this save (see <see cref="StandIn"/>) brought into a slot the way <see cref="ImportSlot"/> brings one;
    /// null when it came, else why it cannot. What the hack changes on the way goes into <paramref name="adjustments"/>.</summary>
    internal string? Receive(int box, int slot, PKM made, List<string> adjustments)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireWritable();
        var notes = new List<string>();
        if (BoundlessBlack2Entity.FitMade(made, notes, out var refusal) is not { } fitted
            || BoundlessBlack2Entity.Arrive(fitted, null, out refusal, notes) is not { } mon)
            return refusal ?? $"PKForge can't bring it into {GameName}.";
        if (box == -1)
        {
            if (PartyCount >= 6) return "The party is full.";
            AddToParty(mon);
        }
        else
        {
            if (!Exists(box, slot)) return "That slot does not exist.";
            if (TryMon(box, slot) is not null) return "That slot is not empty.";
            Store(box, slot, mon);
        }
        Register(mon, caught: true);
        adjustments.AddRange(notes);
        return null;
    }

    // ── Writing the file ──

    public ReadOnlyMemory<byte> Serialize()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_changed.Count == 0 && !_payloadChanged)
            return _originalBytes.ToArray();
        RequireWritable();
        var decoded = _decoded.ToArray();
        Write(decoded.AsSpan(0, FileSize), _main, _changed.Order(), _layout.LiveSlot, _payload);
        return RetroArchSaveContainer.Repack(decoded, _originalBytes);
    }

    // ── Box tools: sorting and the batch editor, on the hack's own records ──

    public bool SupportsBoxTools => true;

    /// <summary>Black 2's: the hack keeps its record.</summary>
    public string? LivingDexBundle => LivingDexBundles.FileFor(EntityContext.Gen5);

    /// <summary>Black 2's living dex from the first slot on, each Pokémon brought in as a trade is; one
    /// the hack cannot take is left out. Everything is read before the first write.</summary>
    public int PlaceLivingDex(byte[] compressedBundle)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireWritable();
        var arriving = LivingDexBundles.Read(compressedBundle, EntityContext.Gen5, typeof(PK5))
            .Select(pk => BoundlessBlack2Entity.Arrive(pk, null, out _))
            .OfType<BoundlessBlack2Mon>()
            .Take(Boxes * SlotsPerBox)
            .ToList();
        for (var i = 0; i < arriving.Count; i++)
        {
            Store(i / SlotsPerBox, i % SlotsPerBox, arriving[i]);
            Register(arriving[i], caught: true);
        }
        return arriving.Count;
    }

    public IReadOnlyList<(int Box, int Slot)> PreviewSortOrder(SortCriteria criteria, IReadOnlyList<int>? boxes = null, bool reverse = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return [.. SortedSources(criteria, boxes, reverse).Sources];
    }

    /// <summary>The records move as they are stored (Gen 5's encryption follows the PID, not the slot),
    /// compacted from the first target box; the party stays.</summary>
    public int SortBoxes(SortCriteria criteria, IReadOnlyList<int>? boxes = null, bool reverse = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireWritable();
        var (targets, sources) = SortedSources(criteria, boxes, reverse);
        var records = sources.Select(source => RecordBytes(source.Box, source.Slot).ToArray()).ToList();
        var placed = 0;
        foreach (var box in targets)
        for (var slot = 0; slot < SlotsPerBox; slot++)
        {
            var record = RecordBytes(box, slot);
            if (placed < records.Count)
            {
                var next = records[placed++];
                if (record.SequenceEqual(next)) continue;
                next.CopyTo(record);
                _changed.Add(BoxBlock(box));
            }
            else if (!new BoundlessBlack2Mon(record).IsEmpty)
                ClearRecord(box, slot);
        }
        return records.Count;
    }

    /// <summary>The order a sort writes, read once in storage order, so the preview is what lands. A
    /// record that does not read keeps its bytes and goes after the sorted ones.</summary>
    private (List<int> Boxes, List<(int Box, int Slot)> Sources) SortedSources(SortCriteria criteria, IReadOnlyList<int>? boxes, bool reverse)
    {
        var targets = (boxes ?? Enumerable.Range(0, Boxes)).Where(box => (uint)box < Boxes).Distinct().Order().ToList();
        var readable = new List<(BoundlessBlack2Mon Mon, int Box, int Slot)>();
        var unreadable = new List<(int Box, int Slot)>();
        foreach (var box in targets)
        for (var slot = 0; slot < SlotsPerBox; slot++)
        {
            if (TryMon(box, slot) is not { } mon) continue;
            if (mon.LooksValid) readable.Add((mon, box, slot));
            else unreadable.Add((box, slot));
        }

        int Dex(BoundlessBlack2Mon mon) => _tables.NationalIdOf(mon.Species);
        // The day it was met, oldest first; a Pokémon without a date goes last.
        int MetDay(BoundlessBlack2Mon mon) => mon.MetDate is var (year, month, day) && month is >= 1 and <= 12 && day is >= 1 and <= 31
            ? year * 10_000 + month * 100 + day : int.MaxValue;
        var sorted = criteria switch
        {
            SortCriteria.DexNumber => readable.OrderBy(m => Dex(m.Mon)).ThenBy(m => m.Mon.Form).ThenBy(m => m.Mon.TrainerId),
            SortCriteria.Alphabetical => readable.OrderBy(m => _tables.SpeciesName(m.Mon.Species), StringComparer.OrdinalIgnoreCase).ThenBy(m => Dex(m.Mon)),
            SortCriteria.LevelDesc => readable.OrderByDescending(m => LevelOf(m.Mon)).ThenBy(m => Dex(m.Mon)),
            SortCriteria.IvTotalDesc => readable.OrderByDescending(m => m.Mon.Ivs.Sum()).ThenBy(m => Dex(m.Mon)),
            SortCriteria.Type => readable.OrderBy(m => _tables.Types(m.Mon.Species, m.Mon.Form)[0]).ThenBy(m => Dex(m.Mon)).ThenBy(m => m.Mon.Form),
            SortCriteria.AgeOldest => readable.OrderBy(m => MetDay(m.Mon)).ThenBy(m => Dex(m.Mon)),
            SortCriteria.ShinyFirst => readable.OrderByDescending(m => m.Mon.IsShiny).ThenBy(m => Dex(m.Mon)).ThenBy(m => m.Mon.Form),
            SortCriteria.OriginalTrainer => readable.OrderBy(m => m.Mon.OriginalTrainerName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(m => m.Mon.TrainerId).ThenBy(m => Dex(m.Mon)).ThenBy(m => m.Mon.Form),
            _ => readable.AsEnumerable(),
        };
        var order = sorted.Select(m => (m.Box, m.Slot)).ToList();
        if (reverse) order.Reverse();
        order.AddRange(unreadable);
        return (targets, order);
    }

    public int BatchApply(IReadOnlyList<string> instructions, IReadOnlyList<int>? boxes = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return BatchApplySlots(BatchTargets(boxes, null), instructions);
    }

    public int BatchApplySlots(IReadOnlyList<(int Box, int Slot)> slots, IReadOnlyList<string> instructions)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(slots);
        RequireWritable();
        var plan = BatchPlanOf(instructions);
        var touched = 0;
        foreach (var (box, slot) in slots.Distinct())
        {
            if (TryMon(box, slot) is not { LooksValid: true } mon || !Rehearse(mon, plan)) continue;
            Store(box, slot, mon);
            touched++;
        }
        return touched;
    }

    /// <summary>The batch run on copies: how many Pokémon it would change. Legality is not judged here.</summary>
    public BatchDryRun? RehearseBatch(IReadOnlyList<string> instructions, IReadOnlyList<int>? boxes = null, IReadOnlyList<(int Box, int Slot)>? slots = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var plan = BatchPlanOf(instructions);
        int targeted = 0, affected = 0;
        foreach (var (box, slot) in BatchTargets(boxes, slots))
        {
            if (TryMon(box, slot) is not { LooksValid: true } mon) continue;
            targeted++;
            if (Rehearse(mon, plan)) affected++;
        }
        return new BatchDryRun(targeted, affected, 0, 0);
    }

    private static List<(int Box, int Slot)> BatchTargets(IReadOnlyList<int>? boxes, IReadOnlyList<(int Box, int Slot)>? slots) =>
        slots is not null
            ? [.. slots.Distinct()]
            : [.. (boxes ?? Enumerable.Range(0, Boxes)).Distinct().SelectMany(box => box == -1
                ? Enumerable.Range(0, 6).Select(slot => (box, slot))
                : (uint)box < Boxes ? Enumerable.Range(0, SlotsPerBox).Select(slot => (box, slot)) : [])];

    /// <summary>A batch read for this game, the stock editor's lines ("Prop=Value") with Black 2's
    /// rules: what the hack lacks (an item, a move, a ball) refuses the whole batch before anything is written.</summary>
    private sealed record BatchPlan(IReadOnlyList<Action<BoundlessBlack2Mon>> Steps, bool Heal);

    private BatchPlan BatchPlanOf(IReadOnlyList<string> instructions)
    {
        ArgumentNullException.ThrowIfNull(instructions);
        var steps = new List<Action<BoundlessBlack2Mon>>();
        var heal = false;
        var unknown = new List<string>();
        string[] stats = ["hp", "atk", "def", "spa", "spd", "spe"];
        foreach (var raw in instructions)
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var eq = line.IndexOf('=');
            var prop = (eq > 0 ? line[..eq] : line).Trim().TrimStart('.').ToLowerInvariant();
            var value = eq > 0 ? line[(eq + 1)..].Trim() : "1";
            int Number() => value switch
            {
                "$rand" => Random.Shared.Next(0, 32),
                "$shiny" => 1,
                "$suggest" => 0,
                _ => int.TryParse(value, out var n) ? n : 0,
            };

            switch (prop)
            {
                case "level" or "lv":
                    steps.Add(mon =>
                    {
                        // Only a changed level rewrites the EXP, as in the editor: progress inside the level stays.
                        var level = Math.Clamp(Number(), 1, 100);
                        if (!mon.IsEgg && level != LevelOf(mon)) mon.Experience = ExperienceAt(mon.Species, level);
                    });
                    break;
                case "nature":
                    steps.Add(mon => mon.Nature = Math.Clamp(Number(), 0, 24));
                    break;
                case "heal" or "healpokemon":
                    heal = true;
                    steps.Add(RefillPp);
                    break;
                case "healpp":
                    steps.Add(RefillPp);
                    break;
                case "move1_ppups" or "move2_ppups" or "move3_ppups" or "move4_ppups":
                {
                    var index = prop[4] - '1';
                    steps.Add(mon =>
                    {
                        var moves = mon.Moves;
                        var ups = mon.PpUps;
                        var pp = mon.Pp;
                        ups[index] = moves[index] == 0 ? 0 : Math.Clamp(Number(), 0, 3);
                        pp[index] = Math.Min(pp[index], MaxPp(moves[index], ups[index]));
                        mon.PpUps = ups;
                        mon.Pp = pp;
                    });
                    break;
                }
                case "isnicknamed" when value is "false" or "no" or "0":
                    steps.Add(mon =>
                    {
                        if (mon.IsEgg) return;
                        mon.SetNickname(_tables.GameName(mon.Species));
                        mon.IsNicknamed = false;
                    });
                    break;
                case "friendship":
                    // An egg keeps its hatch counter there.
                    steps.Add(mon => { if (!mon.IsEgg) mon.Friendship = Math.Clamp(Number(), 0, 255); });
                    break;
                case "ball":
                {
                    var ball = Number();
                    if (ball is < 1 or > LastBall)
                        throw Missing(GameInfo.GetStrings("en").balllist.ElementAtOrDefault(ball) is { Length: > 0 } ballName ? ballName : $"ball {ball}");
                    steps.Add(mon => mon.Ball = ball);
                    break;
                }
                case "helditem" or "item":
                {
                    var item = Number();
                    if (!_tables.IsKnownItem(item))
                        throw Missing($"item {item}");
                    steps.Add(mon => { if (!mon.IsEgg) mon.HeldItem = item; });
                    break;
                }
                case "move1" or "move2" or "move3" or "move4":
                {
                    var index = prop[4] - '1';
                    var move = Number();
                    if (!_tables.IsKnownMove(move) || move == 0 && index == 0)
                        throw Missing(GameInfo.GetStrings("en").movelist.ElementAtOrDefault(move) is { Length: > 0 } moveName ? moveName : $"move {move}");
                    var wanted = new int?[4];
                    wanted[index] = move;
                    steps.Add(mon => SetMoves(mon, wanted));
                    break;
                }
                case var iv when iv.StartsWith("iv_", StringComparison.Ordinal) && Array.IndexOf(stats, iv[3..]) is >= 0 and var ivIndex:
                    steps.Add(mon =>
                    {
                        var ivs = mon.Ivs;
                        ivs[ivIndex] = Math.Clamp(Number(), 0, 31);
                        mon.Ivs = ivs;
                    });
                    break;
                case var ev when ev.StartsWith("ev_", StringComparison.Ordinal) && Array.IndexOf(stats, ev[3..]) is >= 0 and var evIndex:
                    steps.Add(mon =>
                    {
                        var evs = mon.Evs;
                        evs[evIndex] = Math.Clamp(Number(), 0, 255);
                        mon.Evs = evs;
                    });
                    break;
                case "shiny":
                {
                    var shiny = value.Equals("yes", StringComparison.OrdinalIgnoreCase) || value.Equals("true", StringComparison.OrdinalIgnoreCase) || Number() == 1;
                    steps.Add(mon => { if (mon.IsShiny != shiny) mon.SetShiny(shiny); });
                    break;
                }
                case "nickname" when value.Length > 0:
                    steps.Add(mon =>
                    {
                        if (mon.IsEgg) return;
                        var name = FitName(value, 10, NameField.Nickname, mon.Language);
                        mon.SetNickname(name);
                        mon.IsNicknamed = name != _tables.GameName(mon.Species);
                    });
                    break;
                case "ot" or "trainer" when value.Length > 0:
                    steps.Add(mon => mon.SetOriginalTrainerName(FitName(value, 7, NameField.TrainerName, mon.Language)));
                    break;
                default:
                    // Hyper Training, what Black 2 has no field for, a line this reader doesn't know:
                    // the whole batch is refused rather than run without it.
                    unknown.Add(eq > 0 ? line[..eq].Trim() : line);
                    break;
            }
        }
        if (unknown.Count > 0)
            throw new NotSupportedException($"A Pokémon {GameName} save doesn't take these lines: {string.Join(", ", unknown.Distinct())}.");
        return new BatchPlan(steps, heal);

        void RefillPp(BoundlessBlack2Mon mon)
        {
            var moves = mon.Moves;
            var ups = mon.PpUps;
            mon.Pp = [.. Enumerable.Range(0, 4).Select(i => MaxPp(moves[i], ups[i]))];
        }
    }

    private int MaxPp(int move, int ups) => move == 0 ? 0 : _tables.MoveBasePp(move) * (5 + ups) / 5;

    /// <summary>Runs the plan on the Pokémon; true when its record changed. A party member's level and
    /// stats follow, and Heal fills its HP and cures it after them.</summary>
    private bool Rehearse(BoundlessBlack2Mon mon, BatchPlan plan)
    {
        var before = mon.Encrypted();
        var stored = mon.Plain();
        foreach (var step in plan.Steps)
            step(mon);
        if (!mon.Plain().AsSpan().SequenceEqual(stored))
            RefreshPartyTail(mon);
        if (plan.Heal && mon.Party && !mon.IsEgg)
        {
            mon.CurrentHp = mon.PartyStats[0];
            mon.StatusCondition = 0;
        }
        return !mon.Encrypted().AsSpan().SequenceEqual(before);
    }

    // ── What this game does not have, or PKForge does not do for it yet ──

    public bool SupportsLegalityAnalysis => false;

    /// <summary>The first catch on each route, from the met data Black 2 keeps, as for an official save.</summary>
    public IReadOnlyList<NuzlockeCatch> GetNuzlockeReport()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var catches = new List<(BoundlessBlack2Mon Mon, PK5 View, int Box, int Slot)>();
        for (var box = 0; box < Boxes; box++)
        for (var slot = 0; slot < SlotsPerBox; slot++)
            if (TryMon(box, slot) is { LooksValid: true, IsEgg: false } mon && ViewOf(mon) is { MetLocation: not 0 } view)
                catches.Add((mon, view, box, slot));

        var report = new List<NuzlockeCatch>();
        foreach (var group in catches.GroupBy(c => c.View.MetLocation).OrderBy(g => g.Key))
        {
            var ordered = group.OrderBy(c => c.View.MetDate?.DayNumber ?? int.MaxValue).ThenBy(c => c.Box).ThenBy(c => c.Slot).ToList();
            var first = ordered[0].View;
            var route = LocationNames.Of(first, first.MetLocation, false) is { Length: > 0 } place ? place : $"#{first.MetLocation}";
            for (var i = 0; i < ordered.Count; i++)
            {
                var (mon, view, _, _) = ordered[i];
                report.Add(new NuzlockeCatch(route, _tables.NationalIdOf(mon.Species),
                    mon.IsNicknamed ? mon.Nickname : _tables.SpeciesName(mon.Species), FirstCatch: i == 0, view.MetDate?.ToString("yyyy-MM-dd")));
            }
        }
        return report;
    }
    public IReadOnlyList<EncounterCard> GetEncounterCards(int species, int form) => [];
    public GenerationOutcome PlaceEncounter(int species, int form, int cardIndex, int targetBox, int targetSlot) =>
        throw NotYet("Encounter cards");

    public IReadOnlyList<CountedEntry> GetPokeBeans() => [];
    public int SetPokeBeanCount(int index, int count) => 0;
    public IReadOnlyList<UndergroundItem> GetGrandUndergroundItems() => [];
    public int SetGrandUndergroundItemCount(int itemId, int count) => 0;
    // ── Day Care: Black 2's block where Black 2 has it (the #98 save's is Black 2's to the byte: two
    // empty slots, then the egg seed). A slot is a u32 occupied flag, a party record and the EXP gained. ──

    private const int DaycareSlotSize = 4 + BoundlessBlack2Mon.PartySize + 4;
    private const int DaycareEggOffset = 0x1C8;

    private int DaycareSlotStart(int slot) => BlockStart(DaycareBlock) + slot * DaycareSlotSize;

    /// <summary>The Pokémon left in a Day Care slot; null when the slot is free or what it holds does not read.</summary>
    private BoundlessBlack2Mon? DaycareMon(int slot)
    {
        var start = DaycareSlotStart(slot);
        if (BinaryPrimitives.ReadUInt32LittleEndian(_main.AsSpan(start)) != 1) return null;
        var mon = new BoundlessBlack2Mon(_main.AsSpan(start + 4, BoundlessBlack2Mon.PartySize));
        return mon is { IsEmpty: false, LooksValid: true } ? mon : null;
    }

    public DaycareInfo GetDaycare()
    {
        var slots = new List<DaycareSlot>(2);
        for (var slot = 0; slot < 2; slot++)
        {
            if (DaycareMon(slot) is not { } mon)
            {
                slots.Add(new DaycareSlot(slot, false, string.Empty, string.Empty, 0, null));
                continue;
            }
            var (form, _) = BoundlessBlack2Entity.LookOf(mon);
            slots.Add(new DaycareSlot(slot, true, _tables.SpeciesName(mon.Species), mon.Nickname, LevelOf(mon),
                BinaryPrimitives.ReadUInt32LittleEndian(_main.AsSpan(DaycareSlotStart(slot) + 4 + BoundlessBlack2Mon.PartySize)),
                _tables.NationalIdOf(mon.Species), form, mon.IsShiny));
        }
        var egg = (_main[BlockStart(DaycareBlock) + DaycareEggOffset] & 1) != 0;
        return new DaycareInfo(true, [new DaycareFacility("Day Care", egg, slots)]);
    }

    /// <summary>As PKForge does in Black 2: the Pokémon goes to the first free box slot as it was left,
    /// and the slot is cleared; the egg and its seed stay.</summary>
    public DaycareWithdrawal WithdrawDaycareToFirstEmptyBox(int facility, int slot)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNotEqual(facility, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)slot, 2u);
        var mon = DaycareMon(slot) ?? throw new InvalidOperationException("That Day Care slot is empty.");
        var free = Enumerable.Range(0, Boxes * SlotsPerBox).Select(index => (Box: index / SlotsPerBox, Slot: index % SlotsPerBox))
            .FirstOrDefault(place => TryMon(place.Box, place.Slot) is null, (Box: -1, Slot: -1));
        if (free.Box < 0)
            throw new InvalidOperationException("Every PC box is full. Free a box slot before withdrawing this Pokémon.");
        RequireWritable();
        Store(free.Box, free.Slot, BoundlessBlack2Mon.FromPlain(mon.Plain()));
        var left = Block(DaycareBlock, write: true)[(slot * DaycareSlotSize)..];
        left.Slice(4, BoundlessBlack2Mon.PartySize).Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(left, 0);
        return new DaycareWithdrawal(free.Box, free.Slot, _tables.SpeciesName(mon.Species));
    }
    public bool SupportsLegalFashionUnlock => false;
    public void UnlockAllLegalFashion() { }
    public bool SupportsStylePoints => false;
    public int GetStylePoints() => 0;
    public void SetStylePoints(int value) { }
    public MysteryGiftInbox GetMysteryGiftInbox() => new(false, []);
    public TrainerRecordsInfo GetTrainerRecords() => new(false, []);

    public IReadOnlyList<NamedChoice> GetTeraTypeChoices() => [];
    public MoveShopInfo GetMoveShop(int box, int slot) => new(false, []);
    public void ApplyMoveShopEdit(int box, int slot, MoveShopEdit edit) { }

    /// <summary>Black 2's six markings and the contest stats its record still carries.</summary>
    public CosmeticInfo GetCosmetics(int box, int slot)
    {
        var e = ViewOf(ReadableMon(box, slot));
        return new CosmeticInfo(
            [.. Enumerable.Range(0, e.MarkingCount).Select(i => new CosmeticMarking(SaveEngineSession.MarkingName(i), e.GetMarking(i) ? 1 : 0, 1))],
            [e.ContestCool, e.ContestBeauty, e.ContestCute, e.ContestSmart, e.ContestTough, e.ContestSheen],
            false, 0, 0, false, 0, false, 0, 0, false, 0, 0, false, false, false, 0, false, false, false, false, 0);
    }

    public void ApplyCosmeticEdit(int box, int slot, CosmeticEdit edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        if (edit with { Markings = null, ContestStats = null } != new CosmeticEdit())
            throw new InvalidOperationException("Black 2's record keeps only markings and contest stats.");
        if (edit.Markings is { } markings && markings.Count != 6 || edit.ContestStats is { } stats && stats.Count != 6)
            throw new InvalidOperationException("These markings or contest stats do not match Black 2's record.");
        if (edit.Markings is null && edit.ContestStats is null) return;
        EditRecord(box, slot, e =>
        {
            if (edit.Markings is { } marks)
                for (var i = 0; i < 6; i++) e.SetMarking(i, marks[i] != 0);
            if (edit.ContestStats is { } contest)
            {
                byte Byte(int value) => (byte)Math.Clamp(value, 0, 255);
                (e.ContestCool, e.ContestBeauty, e.ContestCute) = (Byte(contest[0]), Byte(contest[1]), Byte(contest[2]));
                (e.ContestSmart, e.ContestTough, e.ContestSheen) = (Byte(contest[3]), Byte(contest[4]), Byte(contest[5]));
            }
        });
    }

    public PokerusInfo GetPokerus(int box, int slot)
    {
        var e = ViewOf(ReadableMon(box, slot));
        var status = e.PokerusDays > 0 ? PokerusStatus.Infectious : e.PokerusStrain > 0 ? PokerusStatus.Cured : PokerusStatus.Susceptible;
        return new PokerusInfo(true, status, e.PokerusStrain, e.PokerusDays);
    }

    public void SetPokerus(int box, int slot, PokerusStatus status) => EditRecord(box, slot, e =>
    {
        var strain = e.PokerusStrain > 0 ? e.PokerusStrain : 1;
        (e.PokerusStrain, e.PokerusDays) = status switch
        {
            PokerusStatus.Susceptible => (0, 0),
            PokerusStatus.Infectious => (strain, Pokerus.GetMaxDuration(strain)),
            PokerusStatus.Cured => (strain, 0),
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
        };
    });

    // Ribbons: every one Black 2's record stores. Nothing tells which the hack can award, so none is
    // called obtainable, and "remove all" removes them all.

    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "PKHeX.Core is preserve=all in the Android linker descriptor; RibbonInfo is its canonical cross-format ribbon inventory.")]
    public IReadOnlyList<RibbonEntry> GetRibbons(int box, int slot)
    {
        var strings = GameInfo.Strings.Ribbons;
        return [.. RibbonInfo.GetRibbonInfo(ViewOf(ReadableMon(box, slot)))
            .Select(r => new RibbonEntry(r.Name, strings.GetNameSafe(r.Name, out var name) ? name : SaveEngineSession.HumanizeRibbonName(r.Name),
                r.Type == RibbonValueType.Boolean ? (r.HasRibbon ? 1 : 0) : r.RibbonCount, r.Type == RibbonValueType.Boolean ? 1 : r.MaxCount, false))
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)];
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "PKHeX.Core is preserve=all in the Android linker descriptor; ribbon properties are retained.")]
    public void SetRibbon(int box, int slot, string id, int value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        EditRecord(box, slot, e =>
        {
            var ribbon = RibbonInfo.GetRibbonInfo(e).SingleOrDefault(r => r.Name == id)
                ?? throw new ArgumentException($"Ribbon '{id}' is not stored by Black 2's record.", nameof(id));
            var boolean = ribbon.Type == RibbonValueType.Boolean;
            value = Math.Clamp(value, 0, boolean ? 1 : ribbon.MaxCount);
            if (!ReflectUtil.SetValue(e, id, boolean ? value != 0 : (byte)value))
                throw new InvalidOperationException($"Ribbon '{id}' cannot be written.");
        });
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "PKHeX.Core is preserve=all in the Android linker descriptor; ribbon properties are retained.")]
    public int RemoveAllRibbons(int box, int slot)
    {
        var owned = GetRibbons(box, slot).Where(r => r.Value != 0).ToList();
        if (owned.Count == 0) return 0;
        EditRecord(box, slot, e =>
        {
            foreach (var ribbon in owned)
                ReflectUtil.SetValue(e, ribbon.Id, ribbon.MaxValue == 1 ? false : (object)(byte)0);
        });
        return owned.Count;
    }

    public AffixedRibbonInfo GetAffixedRibbon(int box, int slot) => new(false, -1, string.Empty, []);
    public void SetAffixedRibbon(int box, int slot, int ribbonIndex) { }
    public int AwardAllObtainableRibbons(int box, int slot) => 0;

    public bool SupportsCompassSettings => false;
    public IReadOnlyList<CompassSetting> GetCompassSettings() => [];
    public bool SetCompassSetting(string id, int choiceIndex) => false;

    public void Dispose() => _disposed = true;
}
