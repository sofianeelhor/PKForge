using PKForge.Domain;
using PKHeX.Core;

namespace PKForge.Engine.BoundlessBlack2;

/// <summary>
/// The egg tools on a Boundless Black 2 save, by the hack's own tables: the hatch counter up to the
/// species' egg cycles, hatching as Black 2 writes it, the moves an egg can start with (its level-1
/// moves, its egg moves, the level-up moves both parents can pass on) and turning a Pokémon into an
/// egg of its line. There is no legality check for the hack, so nothing is judged here.
/// </summary>
internal sealed partial class BoundlessBlack2EngineSession
{
    private const int StepsPerCycle = 257; // Gen 5
    private const byte HatchedFriendship = 120; // Gen 2-7

    internal EggStatus EggStatus(int box, int slot)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var mon = ReadableMon(box, slot);
        var name = _tables.SpeciesName(mon.Species);
        var moves = mon.Moves.Where(move => move != 0).ToList();
        if (!mon.IsEgg)
            return new EggStatus(false, name, 5, 0, 0, 0, 0, moves, true, MakeEggRefusal(mon, box, slot), Judged: false);
        var counter = mon.Friendship;
        return new EggStatus(true, name, 5, counter, 0, Math.Max(counter, _tables.HatchCycles(mon.Species)),
            (counter + 1) * StepsPerCycle, moves, true, "It is already an egg.", Judged: false);
    }

    internal GenerationOutcome SetHatchCounter(int box, int slot, int cycles)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireWritable();
        var mon = ReadableMon(box, slot);
        if (!mon.IsEgg) return new GenerationOutcome(false, "Only an egg has a hatch counter.");
        var max = Math.Max(mon.Friendship, _tables.HatchCycles(mon.Species));
        if (cycles < 0 || cycles > max)
            return new GenerationOutcome(false, $"A {_tables.SpeciesName(mon.Species)} egg holds 0 to {max} cycles.");
        mon.Friendship = cycles;
        Store(box, slot, mon);
        return new GenerationOutcome(true, cycles <= 1 ? "The egg is about to hatch." : $"The egg hatches in {cycles} cycles.");
    }

    /// <summary>Hatches the egg as Black 2 does: the species' name, friendship 120, met where PKHeX
    /// places a Black 2 hatch, today, at level 1, and the Pokédex entry.</summary>
    internal GenerationOutcome Hatch(int box, int slot)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireWritable();
        var mon = ReadableMon(box, slot);
        if (!mon.IsEgg) return new GenerationOutcome(false, "This Pokémon is not an egg.");
        var view = ViewOf(mon);
        view.IsEgg = false;
        view.OriginalTrainerFriendship = HatchedFriendship;
        if (view.EggLocation == Locations.LinkTrade5) view.EggLocation = view.MetLocation;
        view.MetLocation = Locations.HatchLocation5;
        view.MetLevel = EggStateLegality.EggMetLevel;
        view.MetDate = EncounterDate.GetDateNDS();
        mon.TakeStored(view.Data[..BoundlessBlack2Mon.StoredSize]);
        mon.SetNickname(_tables.GameName(mon.Species));
        mon.IsNicknamed = false;
        RefreshPartyTail(mon);
        Store(box, slot, mon);
        Register(mon, caught: true);
        var where = LocationNames.Of(view, view.MetLocation, false) is { Length: > 0 } place ? $" at {place}" : "";
        return new GenerationOutcome(true, $"{_tables.SpeciesName(mon.Species)} hatched{where}.");
    }

    /// <summary>The moves an egg of this species can start with in the hack: its level-1 moves, its egg
    /// moves, and its other level-up moves (Black 2 passes one on when both parents know it).</summary>
    internal IReadOnlyList<EggMoveChoice> EggMoveChoices(int box, int slot)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var mon = ReadableMon(box, slot);
        if (!mon.IsEgg) return [];
        var choices = new Dictionary<int, EggMoveChoice>();
        void Add(int move, string why)
        {
            if (move > 0 && _tables.IsKnownMove(move)) choices.TryAdd(move, new EggMoveChoice(move, _tables.MoveName(move), why));
        }
        var learnset = _tables.LevelUpMoves(mon.Species, mon.Form);
        foreach (var move in mon.Moves) Add(move, "Known now");
        foreach (var (move, level) in learnset.Where(entry => entry.Level == 1)) Add(move, "Level 1");
        foreach (var move in _tables.EggMoves(mon.Species)) Add(move, "Egg move");
        foreach (var (move, _) in learnset.Where(entry => entry.Level > 1)) Add(move, "From both parents");
        return [.. choices.Values.OrderBy(c => c.Source switch { "Known now" => 0, "Egg move" => 1, "Level 1" => 2, _ => 3 })
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)];
    }

    internal GenerationOutcome SetEggMoves(int box, int slot, IReadOnlyList<int> moves)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireWritable();
        var mon = ReadableMon(box, slot);
        if (!mon.IsEgg) return new GenerationOutcome(false, "Only an egg's starting moves are set here; use the move editor for a hatched Pokémon.");
        var set = moves.Where(move => move > 0).Distinct().Take(4).ToArray();
        if (set.Length == 0) return new GenerationOutcome(false, "An egg needs at least one move.");
        var allowed = EggMoveChoices(box, slot).Select(choice => choice.Move).ToHashSet();
        if (set.Where(move => !allowed.Contains(move)).Select(_tables.MoveName).ToList() is { Count: > 0 } bad)
            return new GenerationOutcome(false, $"An egg cannot start with {string.Join(", ", bad)} here.");
        StartWith(mon, set);
        Store(box, slot, mon);
        return new GenerationOutcome(true, $"The egg starts with {string.Join(", ", set.Select(_tables.MoveName))}.");
    }

    /// <summary>These moves in order, at full PP, no PP Ups, the rest empty.</summary>
    private void StartWith(BoundlessBlack2Mon mon, IReadOnlyList<int> moves)
    {
        var padded = moves.Concat(Enumerable.Repeat(0, 4)).Take(4).ToArray();
        mon.Moves = padded;
        mon.PpUps = new int[4];
        mon.Pp = [.. padded.Select(_tables.MoveBasePp)];
    }

    private static void ClearBits(Span<byte> data, int offset, uint mask) =>
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(data[offset..],
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]) & ~mask);

    /// <summary>The first stage an egg of this species hatches into (national id, the hack's form), or
    /// null when the hack lacks the species or it never comes from an egg.</summary>
    internal (int Species, int Form)? EggLineOf(int national)
    {
        var species = _tables.SpeciesFromNational(national);
        if (species <= 0) return null;
        var (first, form) = _tables.BaseOf(species, 0);
        var firstNational = _tables.NationalIdOf(first);
        return Breeding.CanHatchAsEgg((ushort)firstNational) ? (firstNational, form) : null;
    }

    private string? MakeEggRefusal(BoundlessBlack2Mon mon, int box, int slot)
    {
        if (mon.IsEgg) return "It is already an egg.";
        var (species, _) = _tables.BaseOf(mon.Species, mon.Form);
        if (!Breeding.CanHatchAsEgg((ushort)_tables.NationalIdOf(species)))
            return $"{_tables.SpeciesName(mon.Species)} never comes from an egg.";
        if (box == -1 && !Enumerable.Range(0, PartyCount).Where(i => i != slot).Any(i => TryMon(-1, i) is { IsEgg: false }))
            return "The party needs at least one Pokémon that is not an egg.";
        return null;
    }

    /// <summary>
    /// A fresh egg of the Pokémon's line, as the Day Care hands one to this save's trainer today: the
    /// base species (and the form the line keeps), level 1 with its level-1 moves, the egg cycles of
    /// the species, no item, EVs, ribbons or Pokérus. Nature, IVs, the ability slot, gender and
    /// shininess stay; so does the ball.
    /// </summary>
    internal GenerationOutcome MakeEgg(int box, int slot)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireWritable();
        var mon = ReadableMon(box, slot);
        if (MakeEggRefusal(mon, box, slot) is { } refusal) return new GenerationOutcome(false, refusal);
        var before = _tables.SpeciesName(mon.Species);
        var (species, form) = _tables.BaseOf(mon.Species, mon.Form);
        var shiny = mon.IsShiny;
        var trainer = GetTrainer();
        var language = (LanguageID)Trainer[LanguageOffset] is var saved && saved is >= LanguageID.Japanese and <= LanguageID.Korean
            && saved != LanguageID.UNUSED_6 ? saved : LanguageID.English;

        ChangeSpecies(mon, species, form);
        var view = ViewOf(mon);
        view.EXP = 0;
        view.HeldItem = 0;
        view.SetEVs(new int[6]);
        // Every ribbon bit PK5 keeps (PK5.RibbonCount's masks), and the contest stats.
        ClearBits(view.Data, 0x24, 0x0FFF_FFFF);
        ClearBits(view.Data, 0x3C, 0xFFFF_FFFF);
        ClearBits(view.Data, 0x60, 0x000F_FFFF);
        view.Data[0x1E..0x24].Clear();
        view.PokerusState = 0;
        view.FatefulEncounter = false;
        view.IsEgg = true;
        view.OriginalTrainerFriendship = (byte)_tables.HatchCycles(species);
        view.TID16 = (ushort)trainer.TID;
        view.SID16 = (ushort)trainer.SID;
        view.OriginalTrainerGender = (byte)Math.Clamp(trainer.Gender, 0, 1);
        view.Language = (int)language;
        view.Version = GameVersion.B2;
        view.MetLocation = 0;
        view.MetDate = null;
        view.MetLevel = EggStateLegality.EggMetLevel;
        view.EggLocation = Locations.Daycare5;
        view.EggMetDate = EncounterDate.GetDateNDS();
        mon.TakeStored(view.Data[..BoundlessBlack2Mon.StoredSize]);
        mon.SetOriginalTrainerName(trainer.Name.Length > 0 ? trainer.Name : mon.OriginalTrainerName);
        mon.SetNickname(SpeciesName.GetEggName((int)language, 5));
        mon.IsNicknamed = true;
        // The level-1 moves, the last four learned, as the game gives them.
        var first = _tables.LevelUpMoves(species, form).Where(entry => entry.Level == 1).Select(entry => entry.Move).Distinct().TakeLast(4).ToList();
        StartWith(mon, first.Count > 0 ? first : [mon.Moves.FirstOrDefault(move => move != 0)]);
        // A new trainer id moves the shiny value: the PID's high half takes it back.
        if (mon.IsShiny != shiny) mon.SetShiny(shiny);
        if (mon.Party) mon.StatusCondition = 0;
        RefreshPartyTail(mon);
        Store(box, slot, mon);
        var name = _tables.SpeciesName(species);
        return new GenerationOutcome(true, $"{before} is now a {name} egg, with its nature, IVs and shininess.");
    }
}
