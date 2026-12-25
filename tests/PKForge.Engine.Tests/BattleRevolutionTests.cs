using System.Reflection;
using PKForge.Domain;
using PKForge.Engine;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>Pokémon Battle Revolution (Wii): one encrypted file, up to four trainers, 18 boxes each.</summary>
public sealed class BattleRevolutionTests
{
    private static readonly SaveEngine Engine = new();

    /// <summary>A save as the game writes it: two encrypted halves, trainers where <paramref name="names"/> has one.</summary>
    internal static byte[] Build(params string?[] names)
    {
        var save = new SAV4BR(new byte[SaveUtil.SIZE_G4BR], decrypt: false);
        for (var place = 0; place < names.Length; place++)
        {
            if (names[place] is not { } name) continue;
            save.CurrentSlot = place;
            save.Language = (int)LanguageID.English;
            save.CurrentOT = name;
            (save.TID16, save.SID16, save.Money) = ((ushort)(1000 + place), (ushort)(2000 + place), 500);
            save.PlayedHours = 12;
            save.PlayedMinutes = 34;
            save.PlayedSeconds = 56;
            save.SetPartySlotAtIndex(Mon(Species.Pikachu, name, save, 50), 0);
            save.SetPartySlotAtIndex(Mon(Species.Staraptor, name, save, 60), 1);
            save.SetBoxSlotAtIndex(Mon(Species.Garchomp, name, save, 78), 0, 0);
            save.SetBoxSlotAtIndex(Mon(Species.Lucario, name, save, 44), 2, 5);
        }
        save.CurrentSlot = 0;
        return save.Write().ToArray();
    }

    private static BK4 Mon(Species species, string trainer, ITrainerID32 ids, byte level)
    {
        var pk = new PK4
        {
            Species = (ushort)species, PID = 0x1234_5600u + (uint)species, TID16 = ids.TID16, SID16 = ids.SID16, OriginalTrainerName = trainer,
            Language = (int)LanguageID.English, Version = GameVersion.Pt, Ball = 4, MetLocation = 16, MetLevel = 5, Move1 = 33,
        };
        pk.Ability = PersonalTable.Pt[(int)species].Ability1;
        pk.Gender = EntityGender.GetFromPID((ushort)species, pk.PID);
        pk.CurrentLevel = level;
        pk.ClearNickname();
        pk.ResetPartyStats();
        pk.RefreshChecksum();
        return pk.ConvertToBK4();
    }

    private static byte[] Decrypted(ReadOnlyMemory<byte> file)
    {
        var bytes = file.ToArray();
        SAV4BR.Decrypt(bytes);
        return bytes;
    }

    private static int CountOf(ISaveEngineSession session) => session.Snapshot.Slots.Count(slot => slot.Species is not null);

    [Fact]
    public void It_is_recognised_by_its_content_whatever_its_name()
    {
        var bytes = Build("ASH");
        Assert.True(Engine.Validate(bytes));
        var said = Engine.TryDescribe(bytes, "PbrSaveData")!;
        Assert.Equal(("Battle Revolution", 4, "ASH", "12:34:56", 1000), (said.GameName, said.Generation, said.TrainerName, said.PlayTime, said.TrainerId));
        Assert.Equal((int)Species.Pikachu, said.Lead?.Species);
        Assert.Null(Engine.TryDescribe(new byte[SaveUtil.SIZE_G4BR - 1], "PbrSaveData"));
    }

    [Fact]
    public void Written_unchanged_it_is_the_same_file()
    {
        var bytes = Build("ASH", "MAY");
        using var session = Engine.OpenSession(bytes, null);
        Assert.Equal(bytes, session.Serialize().ToArray());
    }

    [Fact]
    public void The_first_trainer_opens_and_a_choice_opens_another()
    {
        var bytes = Build(null, "MAY", null, "RED");
        Assert.Equal([new SaveTrainer(2, "MAY"), new SaveTrainer(4, "RED")], Engine.TrainersIn(bytes));
        using var first = Engine.OpenSession(bytes, "Pokémon Battle Revolution");
        Assert.Equal(("MAY", 1001), (first.GetTrainer().Name, first.GetTrainer().TID));
        using var fourth = Engine.OpenSession(bytes, SaveIdentityRules.TrainerChoice(4).Label, SaveFormat.Standard);
        Assert.Equal(("RED", 1003), (fourth.GetTrainer().Name, fourth.GetTrainer().TID));

        var said = Engine.TryDescribe(bytes)!;
        Assert.Equal(("MAY, RED", ""), (said.TrainerName, said.PlayTime));
        Assert.Null(said.TrainerId);
        Assert.Null(said.Lead);
    }

    [Fact]
    public void A_place_without_a_trainer_never_opens()
    {
        var gone = Assert.Throws<InvalidDataException>(() => Engine.OpenSession(Build("ASH"), SaveIdentityRules.TrainerChoice(3).Label));
        Assert.Contains("Trainer 3", gone.Message, StringComparison.Ordinal);
        var none = Assert.Throws<InvalidDataException>(() => Engine.OpenSession(Build(), null));
        Assert.Contains("no trainer", none.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_edit_touches_its_own_trainer_only()
    {
        var bytes = Build("ASH", "MAY");
        using var session = Engine.OpenSession(bytes, SaveIdentityRules.TrainerChoice(2).Label);
        session.MoveSlot(0, 0, 5, 7);
        session.ApplyEdit(2, 5, new EntityEdit { Level = 100, Nickname = "Aura" });
        var written = session.Serialize();
        Assert.True(Engine.Validate(written));

        using var again = Engine.OpenSession(written, SaveIdentityRules.TrainerChoice(2).Label);
        Assert.Equal((int)Species.Garchomp, again.ReadEntity(5, 7).Species);
        Assert.Equal((100, "Aura"), (again.ReadEntity(2, 5).Level, again.ReadEntity(2, 5).Nickname));
        using var other = Engine.OpenSession(written, SaveIdentityRules.TrainerChoice(1).Label);
        using var before = Engine.OpenSession(bytes, SaveIdentityRules.TrainerChoice(1).Label);
        Assert.Equal(before.Snapshot.Slots, other.Snapshot.Slots);

        // The safety check looks at the second trainer's boxes, not at the first one's.
        Assert.Null(Engine.CheckWriteSafety(bytes, written, WriteScope.Only(new(0, 0), new(5, 7), new(2, 5))));
        Assert.Contains("would have changed too", Engine.CheckWriteSafety(bytes, written, WriteScope.Only(new(0, 0), new(5, 7))), StringComparison.Ordinal);
        Assert.Contains("more than one trainer", Engine.CheckWriteSafety(bytes, Build("ASHE", "MAYA"), WriteScope.Only(new SlotRef(0, 0))), StringComparison.Ordinal);
        Assert.Null(Engine.AssessLayoutRisk(bytes));
    }

    [Fact]
    public void Its_trainer_is_the_real_one_and_can_be_renamed()
    {
        using var session = Engine.OpenSession(Build("ASH"), null);
        var trainer = session.GetTrainer();
        Assert.Equal(("ASH", 1000, 2000, 500u), (trainer.Name, trainer.TID, trainer.SID, trainer.Money));
        Assert.Equal((uint)2000 << 16 | 1000, ((SaveEngineSession)session).SaveFile.ID32);
        session.SetTrainer(trainer with { Name = "MISTY", Money = 4321, TID = 77 });
        Assert.Equal(("MISTY", (uint)2000 << 16 | 77), (((SaveEngineSession)session).SaveFile.OT, ((SaveEngineSession)session).SaveFile.ID32));
        Assert.Throws<InvalidOperationException>(() => session.SetTrainer(trainer with { Name = "" }));
        session.SetTrainerStats(new TrainerStatsEdit { PlayTimeHours = 40 });
        using var again = Engine.OpenSession(session.Serialize(), null);
        Assert.Equal(("MISTY", 4321u), (again.GetTrainer().Name, again.GetTrainer().Money));
        var stats = again.GetTrainerStats();
        // Setting the hours alone keeps the minutes.
        Assert.Equal((40, 34), (stats.PlayTimeHours, stats.PlayTimeMinutes));
        Assert.False(stats.SupportsBP || stats.SupportsCoins || stats.SupportsWatts);
        Assert.False(TrainerCardService.Get(again).HasGender);
    }

    [Fact]
    public void What_the_game_has_not_is_absent()
    {
        using var session = Engine.OpenSession(Build("ASH"), null);
        Assert.Equal(["Battle Revolution"], session.GameNames);
        Assert.Equal(new SaveDataCoreSupport(true, false, false, false, false), SaveDataSupport.Of(session));
        Assert.Equal(new DexProgress(0, 0, 0), session.GetDexProgress());
        Assert.False(session.IsDexSpecies(25));
        Assert.True(SaveDataSupport.Holds(session, 25));
        Assert.False(SaveDataSupport.Holds(session, 494));
        Assert.Null(session.GetBadges());
        Assert.Empty(session.GetBag());
        Assert.Empty(session.GetDaycare().Facilities);
        Assert.False(EventFlagService.IsSupported(session));
        Assert.False(HallOfFameService.IsSupported(session));
        Assert.False(MysteryGiftSlotService.IsSupported(session));
        Assert.False(EggService.IsSupported(session));
        Assert.False(new LegalizerService().GenerateEggs(session, [25], new EggOptions(false, false)).Success);
        Assert.False(ItemBankService.IsSupported(session));
        Assert.False(PalParkService.IsSupported(session));
        Assert.False(RoamerService.IsSupported(session));
        Assert.False(HoneyTreeService.IsSupported(session));
        Assert.False(KeyItemEventService.IsSupported(session));
        Assert.False(SinnohUndergroundService.IsSupported(session));
        Assert.False(PokewalkerService.IsSupported(session));
        Assert.False(ClockRepairService.IsSupported(session));
        Assert.False(SaveBlockEditorService.IsSupported(session));
        Assert.False(EventResetService.IsSupported(session));
        var museum = MuseumService.Read(session);
        Assert.Null(museum.Fame);
    }

    [Fact]
    public void A_pokemon_goes_to_a_DS_game_and_comes_back()
    {
        using var wii = (SaveEngineSession)Engine.OpenSession(Build("ASH"), null);
        using var ds = new SaveEngineSession(BlankSaveFile.Get(GameVersion.HG, "MAY", LanguageID.English), null);
        var leaving = wii.ExportSlot(2, 5);
        Assert.Equal((int)Species.Lucario, Engine.TryDescribeEntity(leaving.Data, "Battle Revolution", leaving.Format)?.Species);

        Assert.NotNull(ds.ImportSlotWithReport(0, 0, leaving.Data, out _, leaving.Format));
        var there = Assert.IsType<PK4>(ds.SaveFile.GetBoxSlotAtIndex(0, 0));
        Assert.Equal(("ASH", GameVersion.Pt), (there.OriginalTrainerName, there.Version));

        var returning = ds.ExportSlot(0, 0);
        Assert.NotNull(wii.ImportSlotWithReport(9, 0, returning.Data, out _, returning.Format));
        var (first, back) = (wii.SaveFile.GetBoxSlotAtIndex(2, 5), wii.SaveFile.GetBoxSlotAtIndex(9, 0));
        Assert.IsType<BK4>(back);
        Assert.True(back.ChecksumValid);
        Assert.Equal((first.PID, first.EXP, first.IV_HP, first.Nickname, first.Move1), (back.PID, back.EXP, back.IV_HP, back.Nickname, back.Move1));
    }

    [Theory]
    [InlineData(GameVersion.W2, "PK5")]
    [InlineData(GameVersion.SW, "PK8")]
    [InlineData(GameVersion.VL, "PK9")]
    public void A_pokemon_goes_on_to_later_games(GameVersion game, string format)
    {
        using var wii = (SaveEngineSession)Engine.OpenSession(Build("ASH"), null);
        using var later = new SaveEngineSession(BlankSaveFile.Get(game, "MAY", LanguageID.English), null);
        var leaving = wii.ExportSlot(2, 5);
        Assert.NotNull(later.ImportSlotWithReport(0, 0, leaving.Data, out _, leaving.Format));
        var returning = later.ExportSlot(0, 0);
        Assert.Equal(format, returning.Format, ignoreCase: true);
        // Back down, the compromises are said, as they are for any DS game, and a DS game is written as its origin.
        Assert.NotEmpty(wii.ImportSlotWithReport(9, 0, returning.Data, out _, returning.Format)!.Warnings);
        var back = wii.SaveFile.GetBoxSlotAtIndex(9, 0);
        Assert.Equal(((ushort)Species.Lucario, true), (back.Species, back.ChecksumValid));
        Assert.NotEqual(GameVersion.BATREV, back.Version);
    }

    [Fact]
    public void The_box_markings_travel_both_ways()
    {
        const byte marks = 0b10101; // a circle, a square and a star
        using var wii = (SaveEngineSession)Engine.OpenSession(Build("ASH"), null);
        using var ds = new SaveEngineSession(BlankSaveFile.Get(GameVersion.HG, "MAY", LanguageID.English), null);
        using var unova = new SaveEngineSession(BlankSaveFile.Get(GameVersion.W2, "MAY", LanguageID.English), null);
        var marked = (BK4)wii.SaveFile.GetBoxSlotAtIndex(2, 5);
        marked.MarkingValue = marks;
        marked.RefreshChecksum();
        wii.SaveFile.SetBoxSlotAtIndex(marked, 2, 5, EntityImportSettings.None);

        var leaving = wii.ExportSlot(2, 5);
        Assert.NotNull(ds.ImportSlotWithReport(0, 0, leaving.Data, out _, leaving.Format));
        Assert.Equal(marks, ((PK4)ds.SaveFile.GetBoxSlotAtIndex(0, 0)).MarkingValue);
        Assert.NotNull(unova.ImportSlotWithReport(0, 0, leaving.Data, out _, leaving.Format));
        Assert.Equal(marks, ((PK5)unova.SaveFile.GetBoxSlotAtIndex(0, 0)).MarkingValue);

        foreach (var from in new[] { ds, unova })
        {
            var returning = from.ExportSlot(0, 0);
            Assert.NotNull(wii.ImportSlotWithReport(9, 0, returning.Data, out _, returning.Format));
            var back = (BK4)wii.SaveFile.GetBoxSlotAtIndex(9, 0);
            Assert.Equal((marks, true), (back.MarkingValue, back.ChecksumValid));
        }

        // The Bank's editor, PKSM's files and a repair read it as a DS Pokémon too.
        using var alone = (SaveEngineSession)Engine.OpenEntitySession(leaving.Data, null, leaving.Format)!;
        Assert.Equal(marks, ((PK4)alone.SaveFile.GetBoxSlotAtIndex(0, 0)).MarkingValue);
        Assert.Equal(marks, new PK4(PksmEntityConversion.Encode(leaving.Data, leaving.Format).Data!).MarkingValue);
    }

    [Fact]
    public void A_DS_pokemon_arrives_whole_or_what_is_left_behind_is_said()
    {
        using var wii = (SaveEngineSession)Engine.OpenSession(Build("ASH"), null);
        TransferConversion Bring(Species species, byte form, Action<PK4>? change = null)
        {
            var pk = Mon(species, "ASH", new PK4(), 50).ConvertToPK4();
            pk.Form = form;
            change?.Invoke(pk);
            pk.RefreshChecksum();
            return CrossFormatConverter.Convert(pk, wii.SaveFile, out _)!;
        }

        var wash = Bring(Species.Rotom, 2);
        Assert.Equal((0, false), (wash.Entity.Form, wash.Backwards));
        Assert.Equal(CrossingTopic.Form, CrossingNotes.Read(Assert.Single(wash.Warnings))!.Topic);
        var origin = Bring(Species.Giratina, 1);
        Assert.Contains("Form 1 of Giratina does not exist in Battle Revolution", Assert.Single(origin.Warnings), StringComparison.Ordinal);
        var pichu = Bring(Species.Pichu, 1);
        Assert.Equal(0, pichu.Entity.Form);
        Assert.Contains(pichu.Warnings, line => line.StartsWith("Form 1 of Pichu", StringComparison.Ordinal));

        // HeartGold's Fast Ball, and an item the game's list stops before.
        var ball = Bring(Species.Pikachu, 0, pk => { pk.Version = GameVersion.HG; pk.Ball = (byte)Ball.Fast; });
        Assert.Equal((byte)Ball.Poke, ball.Entity.Ball);
        Assert.Equal(CrossingTopic.Ball, CrossingNotes.Read(Assert.Single(ball.Warnings))!.Topic);
        var item = Bring(Species.Pikachu, 0, pk => pk.HeldItem = 468);
        Assert.Equal(0, item.Entity.HeldItem);
        Assert.Equal(CrossingTopic.Item, CrossingNotes.Read(Assert.Single(item.Warnings))!.Topic);

        // The forms Diamond and Pearl have, shown or not, stay without a word.
        foreach (var (species, form) in new[] { (Species.Shellos, 1), (Species.Wormadam, 2), (Species.Deoxys, 3), (Species.Mothim, 1), (Species.Unown, 5), (Species.Arceus, 4) })
        {
            var kept = Bring(species, (byte)form);
            Assert.Equal((species, form, 0), (species, (int)kept.Entity.Form, kept.Warnings.Count));
        }
    }

    [Theory]
    [InlineData((int)Species.Rotom, 1, "Rotom-Heat", "Rotom (Heat)")]
    [InlineData((int)Species.Rotom, 2, "Rotom-Wash", "Rotom (Wash)")]
    [InlineData((int)Species.Giratina, 1, "Giratina-Origin", "Giratina (Origin)")]
    [InlineData((int)Species.Shaymin, 1, "Shaymin-Sky", "Shaymin (Sky)")]
    public void A_form_the_game_lacks_is_refused_by_name(int species, int form, string showdown, string called)
    {
        var said = $"{called} isn't in Battle Revolution.";
        using var session = Engine.OpenSession(Build("ASH"), null);
        var before = session.Serialize().ToArray();
        var legalizer = new LegalizerService();
        var request = new GenerationRequest(species, 50, false, null, null, null, null, form);
        var set = $"{showdown}\nLevel: 50";

        Assert.Equal((false, said), Said(legalizer.Generate(session, 6, 0, request)));
        Assert.Equal((false, said), Said(legalizer.GenerateFromShowdown(session, 6, 0, set)));
        Assert.Null(legalizer.GenerateData(session, request, out var outcome));
        Assert.Equal((false, said), Said(outcome));
        var preview = Assert.Single(ShowdownTeamService.Preview(session, legalizer, set));
        Assert.Equal((false, said), (preview.Generated, preview.Verdict));
        Assert.Equal(before, session.Serialize().ToArray());

        static (bool, string) Said(GenerationOutcome outcome) => (outcome.Success, outcome.Message);
    }

    [Fact]
    public void An_encounter_in_a_form_the_game_lacks_is_refused()
    {
        using var session = Engine.OpenSession(Build("ASH"), null);
        var cards = session.GetEncounterCards((int)Species.Giratina, 1);
        var origin = cards.ToList().FindIndex(card => card.Location == "Distortion World");
        Assert.True(origin >= 0);
        var said = session.PlaceEncounter((int)Species.Giratina, 1, origin, 6, 0);
        Assert.Equal((false, "Giratina (Origin) isn't in Battle Revolution."), (said.Success, said.Message));
        Assert.True(session.ReadEntity(6, 0).IsEmpty);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_restore_point_is_compared_with_the_trainer_that_is_open(int trainer)
    {
        var save = Build("ASH", "MAY");
        var second = Engine.OpenSession(save, SaveIdentityRules.TrainerChoice(2).Label);
        second.ReleaseSlot(2, 5); // MAY lets her Lucario go: ASH still has his
        var hint = SaveIdentityRules.TrainerChoice(trainer).Label;
        using var open = Engine.OpenSession(second.Serialize(), hint);
        second.Dispose();
        var back = RestoreResurrection.Detect(Engine.Open(save, hint).Slots, open.Snapshot.Slots, []);
        Assert.Equal(trainer == 1 ? [] : [(int?)Species.Lucario], back.Reappearing.Select(slot => slot.Species));
    }

    [Theory]
    [InlineData((int)Species.Pikachu, 50, false)]
    [InlineData((int)Species.Garchomp, 78, true)]
    [InlineData((int)Species.Bulbasaur, 5, false)]
    public void A_pokemon_made_here_is_legal_and_the_trainers_own(int species, int level, bool shiny)
    {
        using var session = (SaveEngineSession)Engine.OpenSession(Build("ASH"), null);
        var said = new LegalizerService().Generate(session, 6, 0, new GenerationRequest(species, level, shiny, null, null, null, null));
        Assert.Equal((true, GenerationOutcome.MadeLegal), (said.Success, said.Message));
        using var again = (SaveEngineSession)Engine.OpenSession(session.Serialize(), null);
        var made = again.SaveFile.GetBoxSlotAtIndex(6, 0);
        Assert.Equal((typeof(BK4), species, level, shiny, "ASH", 1000), (made.GetType(), (int)made.Species, (int)made.CurrentLevel, made.IsShiny, made.OriginalTrainerName, (int)made.TID16));
        Assert.True(new LegalityAnalysis(made).Valid);
        Assert.NotEqual(GameVersion.BATREV, made.Version);
    }

    [Fact]
    public void Repairs_evolutions_moves_and_gifts_work_on_it()
    {
        using var session = (SaveEngineSession)Engine.OpenSession(Build("ASH"), null);
        var legalizer = new LegalizerService();
        Assert.True(legalizer.Generate(session, 6, 0, new GenerationRequest((int)Species.Gible, 23, false, null, null, null, null)).Success);

        // One field broken, then repaired.
        session.ApplyEdit(6, 0, new EntityEdit { Level = 1 });
        Assert.False(new LegalityAnalysis(session.SaveFile.GetBoxSlotAtIndex(6, 0)).Valid);
        var repair = legalizer.LegalizeSlot(session, 6, 0);
        Assert.True(repair.Success, repair.Message);
        Assert.Equal((typeof(BK4), true), (session.SaveFile.GetBoxSlotAtIndex(6, 0).GetType(), new LegalityAnalysis(session.SaveFile.GetBoxSlotAtIndex(6, 0)).Valid));

        // The moves offered are the DS games'.
        Assert.NotEmpty(MonInfoService.SpeciesLearnSources(session.SaveFile, (int)Species.Gible, 0));

        var gifts = new EventDatabaseService();
        var mon = gifts.GetGifts(session).First(gift => gift.Species != 0);
        Assert.True(gifts.Receive(session, mon.Id, 7, 0).Success);
        Assert.True(gifts.Receive(session, mon.Id, -1, 0).Success);
        Assert.Equal(mon.Species, session.ReadEntity(7, 0).Species);
        Assert.Equal(3, session.Snapshot.Slots.Count(slot => slot is { Box: -1, Species: not null }));
        var item = gifts.GetGifts(session).First(gift => gift.Species == 0);
        Assert.False(gifts.ReceiveItems(session, item.Id).Success);
        Assert.True(Engine.Validate(session.Serialize()));
    }

    [Fact]
    public void A_wii_export_is_refused_with_what_to_do()
    {
        var export = new byte[0x38F580];
        ((byte[])[0, 0, 0, 0x70, (byte)'B', (byte)'k', 0, 1]).CopyTo(export, 0xF0C0);
        Assert.False(Engine.Validate(export));
        var refused = Assert.Throws<InvalidDataException>(() => Engine.OpenSession(export, "data.bin"));
        Assert.Contains("Import Wii Save", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>A real file, when this machine has one: read whole, written back the same, and emptied and refilled without a trace.</summary>
    [Fact]
    public void A_real_save_round_trips()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !Directory.Exists(Path.Combine(folder.FullName, ".local-testdata"))) folder = folder.Parent;
        if (folder is null || Directory.EnumerateFiles(Path.Combine(folder.FullName, ".local-testdata"), "PbrSaveData", SearchOption.AllDirectories).FirstOrDefault() is not { } path) return;
        var bytes = File.ReadAllBytes(path);
        foreach (var trainer in Engine.TrainersIn(bytes))
        {
            using var session = Engine.OpenSession(bytes, SaveIdentityRules.TrainerChoice(trainer.Number).Label);
            Assert.Equal(bytes, session.Serialize().ToArray());
            if (session.Snapshot.Slots.FirstOrDefault(slot => slot is { Box: >= 0, Species: not null }) is not { } at) continue;
            var mon = session.ExportSlot(at.Box, at.Slot);
            session.ReleaseSlot(at.Box, at.Slot);
            Assert.True(session.ImportSlot(at.Box, at.Slot, mon.Data, mon.Format));
            Assert.Equal(Decrypted(bytes), Decrypted(session.Serialize()));
        }
    }

    // What a member may answer about a thing the game has not: a refusal in words.
    private static readonly string[] Refusals =
    [
        nameof(ISaveEngineSession.UnlockAllLegalFashion), nameof(ISaveEngineSession.SetStylePoints),
        nameof(ISaveEngineSession.SetItemCount), nameof(ISaveEngineSession.GetPouchLegalItems), nameof(ISaveEngineSession.WithdrawDaycareToFirstEmptyBox),
        nameof(ISaveEngineSession.SetPokeBeanCount), nameof(ISaveEngineSession.SetGrandUndergroundItemCount), nameof(ISaveEngineSession.SetAffixedRibbon),
        nameof(ISaveEngineSession.ApplyMoveShopEdit), nameof(ISaveEngineSession.SetCompassSetting),
    ];

    /// <summary>Every member of the session, called on one of this game's saves, box and party alike.</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(-1, 1)]
    public void Every_member_of_the_session_answers(int box, int slot)
    {
        var bundle = LivingDexBundles.Write(EntityContext.Gen4, [Mon(Species.Bulbasaur, "ASH", new PK4(), 5).ConvertToPK4()]);
        var failures = new List<string>();
        foreach (var member in typeof(ISaveEngineSession).GetMethods())
        {
            using var session = (SaveEngineSession)Engine.OpenSession(Build("ASH"), null);
            var arguments = member.GetParameters().Select(p => Argument(p, session, box, slot, bundle)).ToArray();
            try
            {
                member.Invoke(session, arguments);
                // Whatever it did, the file it leaves is still a save.
                if (!Engine.Validate(session.Serialize())) failures.Add($"{member.Name}: the save no longer opens");
            }
            catch (TargetInvocationException error) when (error.InnerException is { } inner)
            {
                if (!Refusals.Contains(member.Name) || inner is not (NotSupportedException or InvalidOperationException or ArgumentException))
                    failures.Add($"{member.Name}: {inner.GetType().Name}: {inner.Message}");
            }
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    private static object? Argument(ParameterInfo wanted, ISaveEngineSession session, int box, int slot, byte[] bundle) => wanted.Name switch
    {
        "box" or "fromBox" => box,
        "slot" or "fromSlot" when wanted.Member.Name != nameof(ISaveEngineSession.WithdrawDaycareToFirstEmptyBox) => slot,
        "toBox" or "targetBox" => 3,
        "toSlot" or "targetSlot" => 4,
        "a" => 0,
        "b" => 1,
        "species" or "nationalSpecies" => 25,
        "level" => 50,
        "nature" => 3,
        "move" => 33,
        "itemId" => 1,
        "count" or "value" or "choiceIndex" or "index" or "cardIndex" or "form" or "facility" or "slot" => 0,
        "ribbonIndex" => -1,
        "pouchName" => "Items",
        "id" => "RibbonChampionBattle",
        "status" => PokerusStatus.Cured,
        "criteria" => SortCriteria.LevelDesc,
        "compressedBundle" => bundle,
        "fileBytes" => session.ExportSlot(2, 5).Data,
        "format" => session.ExportSlot(2, 5).Format,
        "instructions" => new[] { "CurrentLevel=60" },
        "slots" => new (int, int)[] { (0, 0) },
        "boxes" or "profile" => null,
        "edit" when wanted.ParameterType == typeof(EntityEdit) => new EntityEdit { Level = 51, Nature = 4 },
        "edit" => Activator.CreateInstance(wanted.ParameterType, [.. wanted.ParameterType.GetConstructors().OrderBy(c => c.GetParameters().Length).First().GetParameters()
            .Select(p => p.HasDefaultValue ? p.DefaultValue : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null)]),
        "trainer" => session.GetTrainer(),
        _ when wanted.ParameterType == typeof(bool) => false,
        _ => throw new InvalidOperationException($"No argument for {wanted.Member.Name}({wanted.ParameterType.Name} {wanted.Name})."),
    };
}
