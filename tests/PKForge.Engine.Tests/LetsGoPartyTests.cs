using System.Buffers.Binary;
using PKForge.Domain;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// Let's Go has no party data of its own: six numbers point into a list of a thousand Pokémon the
/// app shows as boxes, and a seventh points at the partner. PKHeX's way of writing a party throws,
/// shifts the boxes or leaves the numbers on strangers, so no edit goes through it. Each
/// test reads the result back from the bytes that would be written.
/// </summary>
public sealed class LetsGoPartyTests
{
    private static readonly SaveEngine Engine = new();
    private const int Pikachu = 25, Bulbasaur = 1, Charmander = 4, Squirtle = 7, Pidgey = 16, Rattata = 19, Ekans = 23, Oddish = 43;

    /// <summary>A file with Pikachu the partner first, then the given species; the party is the first <paramref name="team"/> of them.</summary>
    internal static byte[] File(int team, params int[] species)
    {
        var save = (SAV7b)BlankSaveFile.Get(GameVersion.GP, "RED", LanguageID.English);
        // What a real file has and PKHeX's blank lacks: the marks it is recognized by.
        BinaryPrimitives.WriteUInt32LittleEndian(save.Zukan.Data, 0x2F120F17);
        BinaryPrimitives.WriteUInt32LittleEndian(save.Data[0xB8610..], 0x42454546);
        BinaryPrimitives.WriteUInt16LittleEndian(save.Data[0xB86B0..], 0x13);
        save.SetBoxSlotAtIndex(Mon(save, Pikachu, form: 8), 0, EntityImportSettings.None);
        for (var i = 0; i < species.Length; i++) save.SetBoxSlotAtIndex(Mon(save, species[i]), i + 1, EntityImportSettings.None);
        for (var place = 0; place < team; place++) LetsGoStorage.Move(save, LetsGoStorage.PlaceOf(save, place), new SlotRef(-1, place));
        save.Blocks.Storage.StarterIndex = 0;
        LetsGoStorage.Pack(save);
        return save.Write().ToArray();
    }

    private static PB7 Mon(SaveFile save, int species, byte form = 0)
    {
        var mon = new PB7 { Species = (ushort)species, Form = form, CurrentLevel = 20, OriginalTrainerName = "RED", Version = GameVersion.GP, Language = 2, Ball = 4, Move1 = 33 };
        mon.EncryptionConstant = 0x1000u + (uint)species;
        mon.PID = 0x2000u + (uint)species;
        mon.Nickname = SpeciesName.GetSpeciesNameGeneration((ushort)species, 2, 7);
        mon.TID16 = save.TID16;
        mon.ResetSpiritMood();
        mon.ResetPartyStats();
        mon.ResetCP();
        mon.RefreshChecksum();
        return mon;
    }

    private static int[] Boxes(ISaveEngineSession session, int count) =>
        [.. Enumerable.Range(0, count).Select(at => session.ReadEntity(at / 25, at % 25) is { IsEmpty: false } mon ? mon.Species : 0)];

    private static int[] Team(ISaveEngineSession session) =>
        [.. session.Snapshot.Slots.Where(s => s is { Box: -1, Species: not null }).OrderBy(s => s.Slot).Select(s => s.Species!.Value)];

    private static int Partner(ISaveEngineSession session) => session.Snapshot.Slots.Single(s => s is { Box: >= 0, IsPartner: true }).Species!.Value;

    /// <summary>Does the edit, closes the gaps, and checks that the file says the same as the screen.</summary>
    private static void Edit(byte[] file, Action<ISaveEngineSession> edit, int[] boxes, int[] team, params SlotRef[] scope)
    {
        using var session = Engine.OpenSession(file);
        edit(session);
        session.PackListBoxes();
        var written = session.Serialize();
        using var reopened = Engine.OpenSession(written);
        foreach (var seen in new[] { session, reopened })
        {
            Assert.Equal([.. boxes, 0, 0], Boxes(seen, boxes.Length + 2));
            Assert.Equal(team, Team(seen));
            Assert.Equal(Pikachu, Partner(seen));
        }
        Assert.Equal(boxes.Length, ((SAV7b)SaveFileOf(written)).Blocks.Storage.Count);
        Assert.Null(Engine.CheckWriteSafety(file, written, null));
        if (scope.Length > 0) Assert.Null(Engine.CheckWriteSafety(file, written, WriteScope.Only(scope)));
    }

    private static SaveFile SaveFileOf(ReadOnlyMemory<byte> bytes) =>
        SaveParser.TryGetSaveFile(bytes.ToArray(), out var save) && save is not null ? save : throw new InvalidDataException();

    private static SlotRef Box(int slot, int box = 0) => new(box, slot);
    private static SlotRef Party(int place) => new(-1, place);

    private static void Move(ISaveEngineSession session, SlotRef from, SlotRef to) => session.MoveSlot(from.Box, from.Slot, to.Box, to.Slot);

    [Fact]
    public void A_save_nobody_edited_comes_back_as_it_was()
    {
        var file = File(2, Bulbasaur, Charmander);
        using var session = Engine.OpenSession(file);
        Assert.Equal(StorageShape.OneList, session.Storage);
        Assert.True(((SaveEngineSession)session).ValidateUnchangedRoundTrip());
        Assert.False(session.PackListBoxes().Moved);
        Assert.Equal(file, session.Serialize().ToArray());
    }

    [Fact]
    public void A_save_with_gaps_nobody_edited_comes_back_as_it_was_too()
    {
        // An older PKForge left gaps: opening the save is no reason to rewrite it.
        var save = (SAV7b)SaveFileOf(File(1, Bulbasaur, Charmander));
        save.SetBoxSlotAtIndex(save.BlankPKM, 1, EntityImportSettings.None);
        var file = save.Write().ToArray();
        using var session = Engine.OpenSession(file);
        Assert.Equal(file, session.Serialize().ToArray());
    }

    [Fact]
    public void A_team_member_is_one_Pokemon_shown_in_two_places()
    {
        using var session = Engine.OpenSession(File(2, Bulbasaur, Charmander));
        var slots = session.Snapshot.Slots.Where(s => s.Species is not null).ToList();
        Assert.Equal(5, slots.Count);
        Assert.Equal([Pikachu, Bulbasaur, Charmander], slots.Once().Select(s => s.Species!.Value));
        Assert.Equal(Party(1), slots.Single(s => s.Box == 0 && s.Slot == 1).Also);
        Assert.Equal(Box(1), slots.Single(s => s.Box == -1 && s.Slot == 1).Also);
        Assert.Null(slots.Single(s => s.Box == 0 && s.Slot == 2).Also);
    }

    [Fact]
    public void A_free_place_of_the_party_reads_as_empty()
    {
        using var session = Engine.OpenSession(File(1, Bulbasaur));
        for (var place = 1; place < 6; place++) Assert.True(session.ReadEntity(-1, place).IsEmpty);
    }

    [Fact]
    public void From_the_boxes_into_the_party_it_stays_where_it_is_stored() => Edit(File(1, Bulbasaur, Charmander),
        s => Move(s, Box(2), Party(4)), [Pikachu, Bulbasaur, Charmander], [Pikachu, Charmander], Box(2), Party(4));

    [Fact]
    public void Someone_already_in_the_party_only_changes_place_there() => Edit(File(3, Bulbasaur, Charmander),
        s => Move(s, Box(2), Party(0)), [Pikachu, Bulbasaur, Charmander], [Charmander, Bulbasaur, Pikachu], Box(2), Party(0));

    [Fact]
    public void Two_of_the_party_trade_places() => Edit(File(3, Bulbasaur, Charmander),
        s => Move(s, Party(0), Party(2)), [Pikachu, Bulbasaur, Charmander], [Charmander, Bulbasaur, Pikachu], Party(0), Party(2));

    [Fact]
    public void Past_the_last_of_the_party_it_goes_to_the_end() => Edit(File(3, Bulbasaur, Charmander),
        s => Move(s, Party(0), Party(5)), [Pikachu, Bulbasaur, Charmander], [Bulbasaur, Charmander, Pikachu], Party(0), Party(5));

    [Fact]
    public void Into_a_full_party_the_two_trade_places() => Edit(File(6, Bulbasaur, Charmander, Squirtle, Pidgey, Rattata, Ekans),
        s => Move(s, Box(6), Party(2)), [Pikachu, Bulbasaur, Ekans, Squirtle, Pidgey, Rattata, Charmander],
        [Pikachu, Bulbasaur, Ekans, Squirtle, Pidgey, Rattata], Box(6), Party(2));

    [Fact]
    public void Out_of_the_party_onto_an_empty_slot_it_goes_to_the_end_of_the_list() => Edit(File(3, Bulbasaur, Charmander, Squirtle),
        s => Move(s, Party(1), Box(10, box: 7)), [Pikachu, Charmander, Squirtle, Bulbasaur], [Pikachu, Charmander], Party(1), Box(10, box: 7));

    [Fact]
    public void Out_of_the_party_onto_its_own_slot_it_only_leaves() => Edit(File(3, Bulbasaur, Charmander, Squirtle),
        s => Move(s, Party(1), Box(1)), [Pikachu, Bulbasaur, Charmander, Squirtle], [Pikachu, Charmander], Party(1), Box(1));

    [Fact]
    public void Out_of_the_party_onto_somebody_that_one_takes_its_place() => Edit(File(2, Bulbasaur, Charmander),
        s => Move(s, Party(1), Box(2)), [Pikachu, Charmander, Bulbasaur], [Pikachu, Charmander], Party(1), Box(2));

    [Fact]
    public void The_partner_can_leave_the_party_and_stays_the_partner() => Edit(File(2, Bulbasaur, Charmander),
        s => Move(s, Party(0), Box(20)), [Bulbasaur, Charmander, Pikachu], [Bulbasaur], Party(0), Box(20));

    [Fact]
    public void Moved_between_boxes_a_team_member_stays_in_the_party() => Edit(File(2, Bulbasaur, Charmander),
        s => Move(s, Box(1), Box(2)), [Pikachu, Charmander, Bulbasaur], [Pikachu, Bulbasaur], Box(1), Box(2));

    [Fact]
    public void Released_from_the_middle_everyone_after_moves_up_and_the_party_follows() => Edit(File(1, Bulbasaur, Charmander, Squirtle), s =>
    {
        Move(s, Box(3), Party(1));
        s.ReleaseSlot(0, 1);
    }, [Pikachu, Charmander, Squirtle], [Pikachu, Squirtle], Box(1), Box(3), Party(1));

    [Theory, InlineData(-1, 1), InlineData(0, 1)]
    public void A_team_member_released_from_either_place_is_gone_from_both(int box, int slot) => Edit(File(3, Bulbasaur, Charmander),
        s => s.ReleaseSlot(box, slot), [Pikachu, Charmander], [Pikachu, Charmander], new SlotRef(box, slot));

    [Fact]
    public void The_partner_and_the_last_of_the_party_stay()
    {
        var file = File(2, Bulbasaur, Charmander);
        using var session = Engine.OpenSession(file);
        Assert.Contains("partner", session.WhyStays(0, 0));
        Assert.Contains("partner", session.WhyStays(-1, 0));
        Assert.Null(session.WhyStays(0, 1));
        Assert.Throws<InvalidOperationException>(() => session.ReleaseSlot(0, 0));
        Move(session, Party(0), Box(0)); // the partner leaves the party, Bulbasaur is alone in it
        Assert.Contains("at least one", session.WhyStays(-1, 0));
        Assert.Contains("at least one", session.WhyStays(0, 1));
        Assert.Throws<InvalidOperationException>(() => session.ReleaseSlot(-1, 0));
        Assert.Throws<InvalidOperationException>(() => Move(session, Party(0), Box(9)));
        Assert.Equal([Bulbasaur], Team(session));
        Assert.Equal([Pikachu, Bulbasaur, Charmander], Boxes(session, 3));
    }

    [Fact]
    public void One_out_of_the_party_has_the_mood_of_a_Pokemon_at_rest()
    {
        var save = (SAV7b)SaveFileOf(File(2, Bulbasaur));
        var happy = (PB7)save.GetBoxSlotAtIndex(1);
        (happy.Spirit, happy.Mood) = (180, 200);
        happy.RefreshChecksum();
        save.SetBoxSlotAtIndex(happy, 1, EntityImportSettings.None);
        using var session = (SaveEngineSession)Engine.OpenSession(save.Write().ToArray());
        Assert.Equal(200, ((PB7)session.GetEntity(-1, 1)).Mood);
        Move(session, Party(1), Box(1));
        Assert.Equal(PB7.InitialSpiritMood, ((PB7)session.GetEntity(0, 1)).Mood);
        Assert.Equal(PB7.InitialSpiritMood, ((PB7)session.GetEntity(0, 1)).Spirit);
    }

    [Fact]
    public void Sorted_boxes_keep_the_party_and_the_partner() => Edit(File(2, Squirtle, Bulbasaur, Charmander),
        s => s.SortBoxes(SortCriteria.DexNumber), [Bulbasaur, Charmander, Squirtle, Pikachu], [Pikachu, Squirtle]);

    [Fact]
    public void Swapped_boxes_keep_the_party_and_the_partner()
    {
        int[] many = [Bulbasaur, .. Enumerable.Repeat(Pidgey, 23), Charmander, Squirtle];
        Edit(File(2, many), s =>
        {
            Move(s, Box(1, box: 1), Party(2));
            s.SwapBoxes(0, 1);
        }, [Charmander, Squirtle, Pikachu, Bulbasaur, .. Enumerable.Repeat(Pidgey, 23)], [Pikachu, Bulbasaur, Squirtle]);
    }

    [Fact]
    public void A_deleted_box_loses_nobody()
    {
        int[] many = [Bulbasaur, .. Enumerable.Repeat(Pidgey, 23), Charmander, Squirtle];
        using var session = Engine.OpenSession(File(2, many));
        session.DeleteBox(0);
        session.PackListBoxes();
        using var reopened = Engine.OpenSession(session.Serialize());
        Assert.Equal(27, reopened.Snapshot.Slots.Once().Count(s => s.Species is not null));
        Assert.Equal([Pikachu, Bulbasaur], Team(reopened));
        Assert.Equal(Pikachu, Partner(reopened));
    }

    [Fact]
    public void An_emptied_box_keeps_the_party_and_the_partner() => Edit(File(2, Bulbasaur, Charmander, Squirtle), s =>
    {
        Move(s, Party(0), Box(0));
        s.ClearBox(0);
    }, [Pikachu, Bulbasaur], [Bulbasaur]);

    [Fact]
    public void A_copy_into_the_party_is_a_Pokemon_more() => Edit(File(1, Bulbasaur),
        s => Assert.True(s.DuplicateSlot(0, 1, -1, 1)), [Pikachu, Bulbasaur, Bulbasaur], [Pikachu, Bulbasaur]);

    [Fact]
    public void Made_into_the_party_it_is_there_and_in_the_file()
    {
        var file = File(1, Bulbasaur);
        using var session = Engine.OpenSession(file);
        var made = new LegalizerService().Generate(session, -1, 1, new GenerationRequest(Oddish, 30, false, null, null, null, []));
        Assert.True(made.Success, made.Message);
        session.PackListBoxes();
        var written = session.Serialize();
        using var reopened = (SaveEngineSession)Engine.OpenSession(written);
        Assert.Equal([Pikachu, Oddish], Team(reopened));
        Assert.Equal([Pikachu, Bulbasaur, Oddish, 0], Boxes(reopened, 4));
        var mon = (PB7)reopened.GetEntity(-1, 1);
        Assert.Equal((mon.CalcCP, 30), (mon.Stat_CP, mon.Stat_Level));
        Assert.True(new LegalityAnalysis(mon).Valid);
        Assert.Null(Engine.CheckWriteSafety(file, written, null));
    }

    [Fact]
    public void A_full_party_takes_nobody_and_nothing_is_written()
    {
        var file = File(6, Bulbasaur, Charmander, Squirtle, Pidgey, Rattata);
        using var session = Engine.OpenSession(file);
        var made = new LegalizerService().Generate(session, -1, 0, new GenerationRequest(Oddish, 30, false, null, null, null, []));
        Assert.Equal((false, "The party is full."), (made.Success, made.Message));
        Assert.Equal(file, session.Serialize().ToArray());
    }

    /// <summary>The copy of a member has the same bytes: it must not be taken for a change to the party.</summary>
    [Fact]
    public void A_copy_of_a_member_can_join_and_move_like_any_other()
    {
        var file = Copied(File(2, Bulbasaur, Charmander)); // party: Pikachu, Bulbasaur; a second Bulbasaur in slot 3
        Edit(file, s => Move(s, Box(3), Party(2)), [Pikachu, Bulbasaur, Charmander, Bulbasaur], [Pikachu, Bulbasaur, Bulbasaur], Box(3), Party(2));
        Edit(file, s => Move(s, Box(3), Box(2)), [Pikachu, Bulbasaur, Bulbasaur, Charmander], [Pikachu, Bulbasaur], Box(3), Box(2));
        Edit(file, s => Move(s, Box(1), Box(2)), [Pikachu, Charmander, Bulbasaur, Bulbasaur], [Pikachu, Bulbasaur], Box(1), Box(2));

        static byte[] Copied(byte[] file)
        {
            var save = (SAV7b)SaveFileOf(file);
            save.SetBoxSlotAtIndex(save.GetBoxSlotAtIndex(1), 3, EntityImportSettings.None);
            return save.Write().ToArray();
        }
    }

    /// <summary>Older versions could leave the party pointing at an empty slot: such a save can still be edited.</summary>
    [Fact]
    public void A_party_place_that_points_at_nobody_does_not_stop_an_edit()
    {
        var save = (SAV7b)SaveFileOf(File(3, Bulbasaur, Charmander, Squirtle, Pidgey));
        save.SetBoxSlotAtIndex(save.BlankPKM, 2, EntityImportSettings.None);
        var file = save.Write().ToArray();
        using var session = Engine.OpenSession(file);
        Move(session, Box(3), Box(4));
        session.PackListBoxes();
        Assert.Null(Engine.CheckWriteSafety(file, session.Serialize(), WriteScope.Only(Box(3), Box(4))));
        Assert.Equal([Pikachu, Bulbasaur], Team(session));
    }

    /// <summary>Its only member released by an older version: "the party would be empty" is no refusal when it already is.</summary>
    [Fact]
    public void A_party_that_pointed_at_nobody_at_all_does_not_stop_an_edit_either()
    {
        var save = (SAV7b)SaveFileOf(File(2, Bulbasaur, Charmander));
        LetsGoStorage.Move(save, new SlotRef(-1, 0), Box(3));
        LetsGoStorage.Pack(save);
        save.SetBoxSlotAtIndex(save.BlankPKM, LetsGoStorage.Team(save)[0], EntityImportSettings.None);
        var file = save.Write().ToArray();
        using var session = Engine.OpenSession(file);
        session.ReleaseSlot(0, Boxes(session, 6).ToList().IndexOf(Charmander));
        session.PackListBoxes();
        Assert.Empty(Team(session));
        Assert.Null(Engine.CheckWriteSafety(file, session.Serialize(), null));
    }

    [Fact]
    public void The_guard_refuses_a_Pokemon_the_edit_did_not_target()
    {
        var file = File(3, Bulbasaur, Charmander, Squirtle);
        using var session = Engine.OpenSession(file);
        session.ReleaseSlot(0, 3);
        session.PackListBoxes();
        Assert.Null(Engine.CheckWriteSafety(file, session.Serialize(), WriteScope.Only(Box(3))));
        Assert.NotNull(Engine.CheckWriteSafety(file, session.Serialize(), WriteScope.Only(Box(2))));
    }

    [Fact]
    public void The_guard_refuses_a_party_that_points_at_others()
    {
        var file = File(3, Bulbasaur, Charmander, Squirtle);
        // PKHeX's way: the boxes move, the numbers do not.
        var save = (SAV7b)SaveFileOf(file);
        var (one, three) = (save.GetBoxSlotAtIndex(1), save.GetBoxSlotAtIndex(3));
        save.SetBoxSlotAtIndex(three, 1, EntityImportSettings.None);
        save.SetBoxSlotAtIndex(one, 3, EntityImportSettings.None);
        Assert.Contains("party", Engine.CheckWriteSafety(file, save.Write(), WriteScope.Only(Box(0))));
        // And a place left on an empty slot is refused whatever the edit.
        save.SetBoxSlotAtIndex(save.BlankPKM, 2, EntityImportSettings.None);
        Assert.Contains("empty slot", Engine.CheckWriteSafety(file, save.Write(), null));
    }
}
