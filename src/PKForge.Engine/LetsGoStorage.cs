using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using PKForge.Domain;
using PKHeX.Core;

namespace PKForge.Engine;

/// <summary>
/// The storage of Let's Go: one list of a thousand Pokémon without gaps, shown as boxes of 25, and
/// a party that is six numbers pointing into it, a seventh one pointing at the partner. PKHeX reads
/// it, but every party edit it has is made for a party with data of its own: writing to a free
/// place throws, taking someone out shifts the Pokémon of the boxes, and a box that moves leaves
/// the numbers behind, on whoever stands there next. Everything that moves here goes through this.
/// </summary>
/// <remarks>A place of the party and the box slot it points at are the same place: trading with one trades with the other.</remarks>
internal static class LetsGoStorage
{
    private const int Places = 1000, Nobody = 1001, TeamSize = 6, Partner = 6, Fields = 7;

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "PokeListInfo")]
    private static extern ref readonly int[] Numbers(PokeListHeader header);

    private static int[] Numbers(SAV7b save) => Numbers(save.Blocks.Storage);

    public static bool IsPresent(SAV7b save, int index) => save.IsPKMPresent(Bytes(save, index));

    private static Span<byte> Bytes(SAV7b save, int index) => save.Data.Slice(save.GetBoxSlotOffset(index), save.SIZE_BOXSLOT);

    public static int IndexOf(SAV7b save, int box, int slot) => box * save.BoxSlotCount + slot;

    public static SlotRef PlaceOf(SAV7b save, int index) => new(index / save.BoxSlotCount, index % save.BoxSlotCount);

    /// <summary>The slots of the party, in its order.</summary>
    public static ReadOnlySpan<int> Team(SAV7b save) => Numbers(save).AsSpan(0, Math.Clamp(save.PartyCount, 0, TeamSize));

    /// <summary>The slot of the partner; -1 when the save has none yet.</summary>
    public static int PartnerIndex(SAV7b save) => Numbers(save)[Partner] is >= 0 and < Places and var at ? at : -1;

    /// <summary>The partner or someone of the party: whoever a slot that is emptied or written over must not be.</summary>
    public static bool IsHeld(SAV7b save, int index) => Team(save).Contains(index) || PartnerIndex(save) == index;

    /// <summary>Why whoever stands there can't leave the save; null when it can.</summary>
    public static string? WhyStays(SAV7b save, int index) =>
        PartnerIndex(save) == index ? "Your partner can't leave this save."
        : save.PartyCount <= 1 && Team(save).Contains(index) ? LastOne
        : null;

    private const string LastOne = "Your party needs at least one Pokémon.";

    // ── The party ──────────────────────────────────────────────────────────

    /// <summary>Stores a newcomer after the last Pokémon and gives it the party's next place. Null, or why it couldn't.</summary>
    public static string? Join(SAV7b save, PKM newcomer, EntityImportSettings settings)
    {
        if (save.PartyCount >= TeamSize) return "The party is full.";
        var free = 0;
        while (free < Places && IsPresent(save, free)) free++;
        if (free == Places) return "This save has no room left.";
        if (!newcomer.PartyStatsPresent) newcomer.ResetPartyStats();
        save.SetBoxSlotAtIndex(newcomer, free, settings);
        Enter(save, free);
        return null;
    }

    private static void Enter(SAV7b save, int index) => SetTeam(save, [.. Team(save), index]);

    private static void Leave(SAV7b save, int index)
    {
        if (save.PartyCount <= 1) throw new InvalidOperationException(LastOne);
        SetTeam(save, [.. Team(save).ToArray().Where(at => at != index)]);
        Rest(save, index);
    }

    /// <summary>A Pokémon back in the boxes has the mood and spirit of one at rest, as the game leaves it.</summary>
    private static void Rest(SAV7b save, int index)
    {
        if (Team(save).Contains(index) || !IsPresent(save, index)) return;
        if (save.GetBoxSlotAtIndex(index) is not PB7 { IsStarter: false } mon || (mon.Spirit, mon.Mood) == (PB7.InitialSpiritMood, PB7.InitialSpiritMood)) return;
        mon.ResetSpiritMood();
        mon.RefreshChecksum();
        save.SetBoxSlotAtIndex(mon, index, EntityImportSettings.None);
    }

    private static void SetTeam(SAV7b save, int[] team)
    {
        var numbers = Numbers(save);
        for (var place = 0; place < TeamSize; place++) numbers[place] = place < team.Length ? team[place] : Nobody;
        save.Blocks.Storage.PartyCount = team.Length;
        Store(save);
    }

    /// <summary>The numbers live beside the file's bytes until they are stored in them; a copy of the save is made from its bytes.</summary>
    private static void Store(SAV7b save)
    {
        var numbers = Numbers(save);
        var raw = save.Blocks.Storage.Data;
        for (var i = 0; i < Fields; i++) BinaryPrimitives.WriteUInt16LittleEndian(raw[(i * 2)..], (ushort)numbers[i]);
    }

    // ── Moving ─────────────────────────────────────────────────────────────

    /// <summary>One Pokémon taken from a place to another, whoever stands there taking the first one. Box -1 is the party.</summary>
    public static void Move(SAV7b save, SlotRef from, SlotRef to)
    {
        var team = Team(save).ToArray();
        if (from.Box == -1)
        {
            if ((uint)from.Slot >= (uint)team.Length) return;
            if (to.Box == -1) { Reorder(save, from.Slot, to.Slot); return; }
            var (own, there) = (team[from.Slot], IndexOf(save, to.Box, to.Slot));
            // Set down on somebody: the two trade, and that one has the place in the party.
            if (own != there && IsPresent(save, there)) { Trade(save, own, there); return; }
            Leave(save, own);
            if (own != there) Swap(save, own, there);
            return;
        }

        var index = IndexOf(save, from.Box, from.Slot);
        if (to.Box >= 0) { Swap(save, index, IndexOf(save, to.Box, to.Slot)); return; }
        if (Array.IndexOf(team, index) is >= 0 and var place) Reorder(save, place, to.Slot);
        else if (team.Length < TeamSize) Enter(save, index);
        else Trade(save, index, team[to.Slot]);
    }

    /// <summary>Two of the party trade places; past its last one, the Pokémon goes to the end.</summary>
    private static void Reorder(SAV7b save, int from, int to)
    {
        var team = Team(save).ToArray().ToList();
        if (to < team.Count) (team[from], team[to]) = (team[to], team[from]);
        else
        {
            var moving = team[from];
            team.RemoveAt(from);
            team.Add(moving);
        }
        SetTeam(save, [.. team]);
    }

    /// <summary>Two slots trade what they hold, everyone staying what they were: in the party, or the partner.</summary>
    public static void Swap(SAV7b save, int a, int b)
    {
        if (a == b) return;
        SwapBytes(save, a, b);
        Follow(save, index => index == a ? b : index == b ? a : index);
    }

    /// <summary>Two slots trade what they hold, and with it the place one of them has in the party.</summary>
    private static void Trade(SAV7b save, int a, int b)
    {
        SwapBytes(save, a, b);
        ref var partner = ref Numbers(save)[Partner];
        partner = partner == a ? b : partner == b ? a : partner;
        Store(save);
        Rest(save, a);
        Rest(save, b);
    }

    private static void SwapBytes(SAV7b save, int a, int b)
    {
        var held = Bytes(save, a).ToArray();
        Bytes(save, b).CopyTo(Bytes(save, a));
        held.CopyTo(Bytes(save, b));
    }

    /// <summary>The Pokémon were moved: the party and the partner are pointed at where they stand now.</summary>
    public static void Follow(SAV7b save, Func<int, int> now)
    {
        var numbers = Numbers(save);
        for (var i = 0; i < Fields; i++)
            if (numbers[i] is >= 0 and < Places and var at) numbers[i] = now(at);
        Store(save);
    }

    /// <summary>Empties a slot for good, the party closing up behind whoever had a place in it.</summary>
    public static void Release(SAV7b save, int index)
    {
        if (!IsPresent(save, index)) return;
        if (WhyStays(save, index) is { } reason) throw new InvalidOperationException(reason);
        if (Team(save).Contains(index)) Leave(save, index);
        save.SetBoxSlotAtIndex(save.BlankPKM, index, EntityImportSettings.None);
    }

    // ── The list ───────────────────────────────────────────────────────────

    /// <summary>Closes the gaps, as the game expects of the file, and tells who moved.</summary>
    public static ListPacking Pack(SAV7b save)
    {
        Settle(save);
        var moved = new Dictionary<SlotRef, SlotRef>();
        var next = 0;
        for (var index = 0; index < Places; index++)
        {
            if (!IsPresent(save, index)) continue;
            if (index != next) moved[PlaceOf(save, index)] = PlaceOf(save, next);
            next++;
        }
        save.FixStoragePreWrite();
        return moved.Count == 0 ? ListPacking.None : new ListPacking(moved);
    }

    /// <summary>Drops the places of the party that hold nobody, or somebody twice: closing the gaps would give them to a stranger.</summary>
    private static void Settle(SAV7b save)
    {
        var numbers = Numbers(save);
        int[] team = [.. numbers.Take(TeamSize).Where(at => at is >= 0 and < Places && IsPresent(save, at)).Distinct()];
        if (!Team(save).SequenceEqual(team)) SetTeam(save, team);
        if (PartnerIndex(save) is >= 0 and var partner && !IsPresent(save, partner))
        {
            numbers[Partner] = Enumerable.Range(0, Places).FirstOrDefault(at => save.GetBoxSlotAtIndex(at) is PB7 { IsStarter: true }, Nobody);
            Store(save);
        }
    }

    /// <summary>The file, its list without gaps; a save nobody edited comes back as it was.</summary>
    public static ReadOnlyMemory<byte> Write(SAV7b save, ReadOnlySpan<byte> original)
    {
        Store(save);
        var asIs = save.Write();
        if (asIs.Span.SequenceEqual(original)) return asIs;
        var packed = (SAV7b)save.Clone();
        Pack(packed);
        return packed.Write();
    }

    // ── What a write may change ────────────────────────────────────────────

    /// <summary>
    /// The write guard's rule for a list where one edit moves everybody after it: nobody the edit
    /// did not target may be missing or altered, no more may appear than it targeted, and the
    /// party and the partner must still be themselves. Null when that holds.
    /// </summary>
    public static string? Check(SAV7b before, SAV7b after, WriteScope? scope)
    {
        static string Id(SAV7b save, int index) => Convert.ToHexString(Bytes(save, index));
        static List<int> Present(SAV7b save) => [.. Enumerable.Range(0, Places).Where(index => IsPresent(save, index))];
        static bool Sound(SAV7b save) => Team(save).ToArray() is var team && team.Distinct().Count() == team.Length && team.All(at => at < Places && IsPresent(save, at));

        var (had, has) = (Present(before), Present(after));
        var known = had.Select(index => Id(before, index)).ToHashSet();
        foreach (var index in has)
            if (!after.GetBoxSlotAtIndex(index).ChecksumValid && !known.Contains(Id(after, index)))
                return $"{Name(after, index)} would hold a Pokémon that can't be read.";
        if (Sound(before) && !Sound(after)) return "the party would point at an empty slot.";
        if (Team(before).ToArray().Any(at => at < Places && IsPresent(before, at)) && after.PartyCount == 0) return "the party would be empty.";
        var (partner, partnerNow) = (PartnerIndex(before), PartnerIndex(after));
        if (partner >= 0 && !IsPresent(before, partner)) partner = -1; // it was already lost: nothing to hold the edit to
        if (partner >= 0 && (partnerNow < 0 || !IsPresent(after, partnerNow))) return "the partner would be gone.";
        if (scope is null) return null;

        var team = Team(before).ToArray();
        var targeted = scope.Slots.Select(at => at.Box >= 0 ? IndexOf(before, at.Box, at.Slot) : at.Slot < team.Length ? team[at.Slot] : -1).ToHashSet();
        var left = has.GroupBy(index => Id(after, index)).ToDictionary(same => same.Key, same => same.Count());
        foreach (var index in had.Where(index => !targeted.Contains(index)))
        {
            var id = Id(before, index);
            if (left.GetValueOrDefault(id) == 0) return $"{Name(before, index)} would have changed too.";
            left[id]--;
        }
        if (left.Values.Sum() > scope.Slots.Count) return "more Pokémon would appear than this edit places.";

        // A number that pointed at nobody is no member: closing up drops it.
        var others = team.Where(at => at < Places && IsPresent(before, at)).Distinct().Where(at => !targeted.Contains(at)).Select(at => Id(before, at)).ToList();
        var members = Team(after).ToArray().Select(at => Id(after, at)).ToList();
        bool kept;
        if (scope.Slots.Any(at => at.Box == -1)) kept = others.All(members.Remove); // each one found once: a copy of a member is one more
        else
        {
            // Out of the party's reach, they keep their order too.
            var next = 0;
            foreach (var member in members)
                if (next < others.Count && member == others[next]) next++;
            kept = next == others.Count;
        }
        if (!kept) return "the party would have changed too.";
        return partner >= 0 && !targeted.Contains(partner) && Id(after, partnerNow) != Id(before, partner)
            ? "the partner would have changed too." : null;
    }

    private static string Name(SAV7b save, int index) => PlaceOf(save, index) is var at ? $"Box {at.Box + 1}, slot {at.Slot + 1}" : "";
}
