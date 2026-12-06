using PKForge.Domain;
using PKForge.Engine.BoundlessBlack2;
using PKHeX.Core;
using Xunit;
using static PKForge.Engine.BoundlessBlack2.BoundlessBlack2Format;

namespace PKForge.Engine.Tests;

/// <summary>
/// Pokémon made for a Boundless Black 2 save: Auto-Legality makes them in a blank Black 2 that has
/// the save's trainer, and they come in as a trade does (fitted to the hack, every change told).
/// </summary>
public sealed class BoundlessBlack2CreationTests
{
    private static BoundlessBlack2Data Data => BoundlessBlack2Data.Instance;

    private static BoundlessBlack2EngineSession Blank() => new(BlankImage(), "Boundless Black 2");

    private static void AssertOpensWritable(BoundlessBlack2EngineSession session)
    {
        var layout = Read(Image(session.Serialize().Span));
        Assert.NotNull(layout);
        Assert.Null(layout!.ReadOnly);
    }

    private static string RepoPath(params string[] parts)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PKForge.sln")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        return Path.Combine([directory!.FullName, .. parts]);
    }

    [Fact]
    public void ACreatedPokemonIsTheTrainersAndToldWhatTheHackChanges()
    {
        using var session = Blank();
        var trainer = session.GetTrainer();
        var legalizer = new LegalizerService();

        var lucario = legalizer.Generate(session, 0, 3, new GenerationRequest(448, 50, false, null, null, null, null));
        Assert.True(lucario.Success, lucario.Message);
        var made = session.ReadEntity(0, 3);
        Assert.Equal((448, 50), (made.Species, made.Level));
        Assert.Equal(trainer.Name.Length > 0 ? trainer.Name : "PKForge", made.OriginalTrainer);
        var met = session.GetMetInfo(0, 3);
        Assert.Equal((trainer.TID, trainer.SID), (met.TID, met.SID));

        // Gengar levitates in Black 2; the hack gives it Cursed Body, as the newest games do.
        var gengar = legalizer.Generate(session, 0, 4, new GenerationRequest(94, 40, false, null, null, null, null));
        Assert.True(gengar.Success, gengar.Message);
        Assert.Contains("becomes Cursed Body", gengar.Message);
        Assert.Equal((int)Ability.CursedBody, session.ReadEntity(0, 4).Ability);

        // A slot that holds a Pokémon is never written over.
        var refused = legalizer.Generate(session, 0, 3, new GenerationRequest(25, 5, false, null, null, null, null));
        Assert.False(refused.Success);
        Assert.Equal(448, session.ReadEntity(0, 3).Species);
        AssertOpensWritable(session);
    }

    [Fact]
    public void WhatBlack2LacksIsMadeInTheNewestGameThatHasIt()
    {
        using var session = Blank();
        var legalizer = new LegalizerService();

        var corviknight = legalizer.Generate(session, 0, 0, new GenerationRequest(823, 40, false, null, null, null, null));
        Assert.True(corviknight.Success, corviknight.Message);
        Assert.StartsWith("Generated: legal in Scarlet.", corviknight.Message);
        Assert.Equal((823, 40), (session.ReadEntity(0, 0).Species, session.ReadEntity(0, 0).Level));

        // The hack's form 1 of Raichu is its Alolan form.
        Assert.Equal("Alolan Form", session.GetFormChoices(26)[1]);
        var raichu = legalizer.Generate(session, 0, 1, new GenerationRequest(26, 30, false, null, null, null, null, Form: 1));
        Assert.True(raichu.Success, raichu.Message);
        Assert.Equal((26, 1), (session.ReadEntity(0, 1).Species, session.ReadEntity(0, 1).Form));

        // A Gigantamax form is the hack's own: no game makes one.
        const int gmax = 2; // forms.json "3-2": Venusaur's Gmax
        Assert.False(legalizer.Generate(session, 0, 2, new GenerationRequest(3, 50, false, null, null, null, null, Form: gmax)).Success);

        // A move the hack does not have is forgotten, and said.
        var hawlucha = legalizer.GenerateFromShowdown(session, 0, 3, "Hawlucha\nLevel: 50\n- Flying Press\n- Close Combat\n- Swords Dance\n- Roost");
        Assert.True(hawlucha.Success, hawlucha.Message);
        Assert.Contains("Hawlucha does not know Flying Press: Boundless Black 2 does not have it.", hawlucha.Message);
        var moves = session.ReadEntity(0, 3);
        Assert.Equal([370, 14, 355, 0], new[] { moves.Move1, moves.Move2, moves.Move3, moves.Move4 });
        AssertOpensWritable(session);
    }

    [Fact]
    public void AShowdownSetJoinsThePartyWithItsItem()
    {
        using var session = Blank();
        var outcome = new LegalizerService().GenerateFromShowdown(session, -1, 0,
            "Garchomp @ Choice Scarf\nLevel: 50\nJolly Nature\n- Outrage\n- Earthquake\n- Stone Edge\n- Fire Fang");
        Assert.True(outcome.Success, outcome.Message);
        var garchomp = session.ReadEntity(-1, 0);
        Assert.Equal((445, 50, (int)Nature.Jolly), (garchomp.Species, garchomp.Level, garchomp.Nature));
        Assert.Equal(Data.ItemFromNational(287), garchomp.HeldItem); // Choice Scarf
        Assert.Equal([200, 89, 444, 424], new[] { garchomp.Move1, garchomp.Move2, garchomp.Move3, garchomp.Move4 });
        Assert.Equal(garchomp.Stats![0], garchomp.CurrentHp);
        AssertOpensWritable(session);
    }

    [Fact]
    public void TheRandomTeamsBytesComeInThroughTheImport()
    {
        using var session = Blank();
        var generated = new LegalizerService().GenerateData(session, new GenerationRequest(258, 5, false, null, null, null, null));
        Assert.NotNull(generated);
        Assert.Equal("PK5", generated!.Info.Format);
        Assert.True(session.ImportSlot(-1, 0, generated.Data, generated.Info.Format));
        Assert.Equal(258, session.ReadEntity(-1, 0).Species);
    }

    [Fact]
    public void EggsAndMissingSpeciesFillTheFirstEmptySlots()
    {
        using var session = Blank();
        var legalizer = new LegalizerService();
        Assert.True(legalizer.Generate(session, 0, 0, new GenerationRequest(448, 50, false, null, null, null, null)).Success);

        // One per line, the first stage, the newer species too (Froakie, Rockruff); Mewtwo never hatches.
        var eggs = legalizer.GenerateEggs(session, [1, 4, 7, 6, 658, 745, 150], new EggOptions(MaxIv: true, Shiny: true));
        Assert.True(eggs.Success, eggs.Message);
        Assert.StartsWith("Generated 5 eggs", eggs.Message);
        var slots = session.Snapshot.Slots.Where(s => s.Box == 0 && s.Slot is >= 1 and <= 5).OrderBy(s => s.Slot).ToList();
        Assert.Equal([1, 4, 7, 656, 744], slots.Select(s => s.Species ?? 0));
        Assert.All(slots, s => Assert.True(s.IsEgg && s.IsShiny));
        Assert.All(slots, s => Assert.Equal([31, 31, 31, 31, 31, 31], session.ReadEntity(s.Box, s.Slot).IVs));
        Assert.All(slots, s => Assert.Equal((1, (int)Ball.Poke), (session.ReadEntity(s.Box, s.Slot).Level, session.ReadEntity(s.Box, s.Slot).Ball)));

        var filled = legalizer.FillSpecies(session, [25, 133]);
        Assert.True(filled.Success, filled.Message);
        Assert.Equal([25, 133], new[] { session.ReadEntity(0, 6).Species, session.ReadEntity(0, 7).Species });
        AssertOpensWritable(session);
    }

    /// <summary>Black 2's living dex, then the hack's newer species (national 650-1025) in national order
    /// in the slots after it, over what they held: one of each species the hack has.</summary>
    [Fact]
    public void TheLivingDexHasEverySpeciesTheHackHas()
    {
        using var session = Blank();
        Assert.Equal("dex-g5.bin.gz", session.LivingDexBundle);
        Assert.True(new LegalizerService().Generate(session, 32, 0, new GenerationRequest(448, 50, false, null, null, null, null)).Success);
        var bundle = File.ReadAllBytes(RepoPath("src", "PKForge.App", "Resources", "UI", "dex", "dex-g5.bin.gz"));
        var outcome = new LegalizerService().FillLivingDex(session, bundle);
        Assert.True(outcome.Success, outcome.Message);
        var species = session.Snapshot.Slots.Where(s => s.Box >= 0 && s.Species is not null)
            .OrderBy(s => s.Box).ThenBy(s => s.Slot).Select(s => s.Species!.Value).ToList();
        Assert.Equal(Enumerable.Range(1, 1025), species);
        Assert.Equal("Living dex: 1025 Pokémon placed.", outcome.Message);
        Assert.Equal((1, 649, 650, 1025), (session.ReadEntity(0, 0).Species, session.ReadEntity(21, 18).Species,
            session.ReadEntity(21, 19).Species, session.ReadEntity(34, 4).Species));
        AssertOpensWritable(session);

        // A bundle of another game is refused whole.
        var wrong = new LegalizerService().FillLivingDex(Blank(), File.ReadAllBytes(RepoPath("src", "PKForge.App", "Resources", "UI", "dex", "dex-g4.bin.gz")));
        Assert.False(wrong.Success);
    }
}
