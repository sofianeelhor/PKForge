using PKForge.Domain;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>Every form a game offers is one it has, under its own name, and comes out as asked.</summary>
public sealed class PokemonFormsTests
{
    private static readonly GameVersion[] Games =
    [
        GameVersion.C, GameVersion.E, GameVersion.Pt, GameVersion.HG, GameVersion.B, GameVersion.B2, GameVersion.X, GameVersion.OR,
        GameVersion.SN, GameVersion.US, GameVersion.GP, GameVersion.SW, GameVersion.BD, GameVersion.PLA, GameVersion.SL, GameVersion.ZA,
    ];

    public static TheoryData<GameVersion> AllGames => [.. Games];

    private static SaveEngineSession Open(GameVersion game) => (SaveEngineSession)new SaveEngine().OpenBlankSession(game);

    [Theory]
    [MemberData(nameof(AllGames))]
    public void Offered_AreInTheGame_NamedApart_AndNeverBattleLooks(GameVersion game)
    {
        using var session = Open(game);
        var save = session.SaveFile;
        for (ushort species = 1; species <= save.MaxSpeciesID; species++)
        {
            var offered = PokemonForms.Offered(session, species);
            if (!save.Personal.IsSpeciesInGame(species)) { Assert.Empty(offered); continue; }
            Assert.True(offered.Count > 0, $"{(Species)species} has no form in {game}");
            Assert.Equal(offered.Count, offered.Select(f => f.Name).Distinct().Count());
            foreach (var form in offered)
            {
                Assert.False(FormInfo.IsBattleOnlyForm(species, (byte)form.Form, save.Generation), $"{(Species)species} {form.Name} in {game}");
                Assert.DoesNotContain("*", form.Name);
                Assert.False(form.Name.StartsWith("Form ", StringComparison.Ordinal), $"{(Species)species} {form.Name} in {game}");
            }
        }
    }

    [Theory]
    // The spelling loses these.
    [InlineData(GameVersion.X, Species.Meowstic, 1)]
    [InlineData(GameVersion.OR, Species.Pumpkaboo, 3)]
    [InlineData(GameVersion.SW, Species.Gourgeist, 3)]
    [InlineData(GameVersion.SW, Species.Indeedee, 1)]
    [InlineData(GameVersion.PLA, Species.Basculegion, 1)]
    [InlineData(GameVersion.SL, Species.Oinkologne, 1)]
    // These are told by an ability...
    [InlineData(GameVersion.US, Species.Greninja, 1)]
    [InlineData(GameVersion.US, Species.Rockruff, 1)]
    [InlineData(GameVersion.US, Species.Zygarde, 2)]
    [InlineData(GameVersion.SW, Species.Zygarde, 3)]
    // ...and these by what they hold.
    [InlineData(GameVersion.HG, Species.Arceus, 10)]
    [InlineData(GameVersion.US, Species.Arceus, 17)]
    [InlineData(GameVersion.SL, Species.Arceus, 1)]
    [InlineData(GameVersion.SW, Species.Silvally, 9)]
    [InlineData(GameVersion.B2, Species.Genesect, 4)]
    [InlineData(GameVersion.BD, Species.Giratina, 1)]
    // Regional forms and costumes.
    [InlineData(GameVersion.PLA, Species.Typhlosion, 1)]
    [InlineData(GameVersion.SL, Species.Tauros, 3)]
    [InlineData(GameVersion.OR, Species.Pikachu, 5)]
    public void Generate_MakesTheFormAsked(GameVersion game, Species species, int form)
    {
        using var session = Open(game);
        Assert.Contains(PokemonForms.Offered(session, (int)species), f => f.Form == form);

        var outcome = new LegalizerService().Generate(session, 0, 0, new GenerationRequest((int)species, null, false, null, null, null, null, form));

        Assert.True(outcome.Success, outcome.Message);
        Assert.Equal(((int)species, form), (session.ReadEntity(0, 0).Species, session.ReadEntity(0, 0).Form));
        Assert.True(new LegalityAnalysis(session.SaveFile.GetBoxSlotAtIndex(0, 0)).Valid);
    }

    [Theory]
    [InlineData("Ogerpon-Hearthflame-Mask", Species.Ogerpon, 2)]
    [InlineData("Tauros-Paldea-Aqua-Breed", Species.Tauros, 3)]
    [InlineData("Darmanitan-Zen-Mode-Galar", Species.Darmanitan, 3)]
    [InlineData("Zygarde-50-Power-Construct", Species.Zygarde, 3)]
    [InlineData("Minior-Core-Violet", Species.Minior, 13)]
    [InlineData("Minior-Red", Species.Minior, 7)]
    [InlineData("Unown-Emark", Species.Unown, 26)]
    [InlineData("Genesect-Douse", Species.Genesect, 1)]
    [InlineData("Pumpkaboo-Xl", Species.Pumpkaboo, 3)]
    [InlineData("Necrozma-Dusk-Mane", Species.Necrozma, 1)]
    [InlineData("Pikachu-World-Cap", Species.Pikachu, 9)]
    [InlineData("Pichu-Spiky-Eared", Species.Pichu, 1)]
    [InlineData("Greninja-Battle-Bond", Species.Greninja, 1)]
    [InlineData("Urshifu-Rapid-Strike-Style", Species.Urshifu, 1)]
    [InlineData("Wormadam-Trash-Cloak", Species.Wormadam, 2)]
    public void Hacks_SpellFormsTheirOwnWay(string name, Species species, int form)
    {
        var (found, traits) = RadicalRed.RomhackForms.Resolve((int)species, name);
        Assert.Equal(form, found);
        Assert.Null(RadicalRed.RomhackForms.Word((int)species, found, traits, RadicalRed.RomhackForms.LabelOf((int)species, name)));
    }

    [Theory]
    [InlineData("Noibat-Sevii", Species.Noibat, "Sevii")]
    [InlineData("Clefable-Redux-Mega", Species.Clefable, "Redux Mega")]
    [InlineData("Squawkabilly-Green-Plumage", Species.Squawkabilly, null)]
    [InlineData("Minior-Meteor", Species.Minior, null)]
    [InlineData("Unfezant-F", Species.Unfezant, null)]
    public void Hacks_NameTheFormsNobodyElseHas(string name, Species species, string? word)
    {
        var (form, traits) = RadicalRed.RomhackForms.Resolve((int)species, name);
        Assert.Equal(0, form);
        Assert.Equal(word, RadicalRed.RomhackForms.Word((int)species, form, traits, RadicalRed.RomhackForms.LabelOf((int)species, name)));
    }

    /// <summary>What each hack still leaves unnamed: its species ids that say a form nobody resolved nor named.</summary>
    [Fact]
    public void RadicalRed_ReadsTheFormsItsOwnTableLeavesOut()
    {
        foreach (var (id, species, form) in new[] { (707, Species.Burmy, 1), (711, Species.Shellos, 1), (738, Species.Deerling, 1), (853, Species.Pumpkaboo, 3) })
        {
            Assert.Equal((int)species, RadicalRed.RadicalRedData.NationalIdOf(id));
            Assert.Equal(form, RadicalRed.CfruForms.Of(RadicalRed.CfruHack.RadicalRed, id).Form);
        }
        Assert.True(RadicalRed.CfruForms.Of(RadicalRed.CfruHack.RadicalRed, 703).Traits.Female);
        Assert.Equal((26, 1), (Unbound.UnboundData.NationalIdOf(1022), RadicalRed.CfruForms.Of(RadicalRed.CfruHack.Unbound, 1022).Form));
    }

    [Theory]
    [InlineData(GameVersion.Pt, Species.Arceus, 10, "Fire")]
    [InlineData(GameVersion.OR, Species.Pikachu, 1, "Rock Star")]
    [InlineData(GameVersion.US, Species.Pikachu, 1, "Original Cap")]
    [InlineData(GameVersion.HG, Species.Pichu, 1, "Spiky-eared")]
    [InlineData(GameVersion.SW, Species.Meowth, 2, "Galarian")]
    [InlineData(GameVersion.US, Species.Greninja, 1, "Battle Bond")]
    [InlineData(GameVersion.US, Species.Minior, 7, "Red Core")]
    [InlineData(GameVersion.Pt, Species.Wormadam, 0, "Plant Cloak")]
    [InlineData(GameVersion.E, Species.Unown, 0, "A")]
    [InlineData(GameVersion.X, Species.Charizard, 0, "")]
    [InlineData(GameVersion.X, Species.Aegislash, 0, "")]
    public void Name_IsTheOneOfTheGame(GameVersion game, Species species, int form, string expected) =>
        Assert.Equal(expected, PokemonForms.Name((int)species, form, game.Context));

    [Theory]
    [InlineData(9, Species.Floette, 5, GameVersion.ZA)]
    [InlineData(9, Species.Absol, 0, GameVersion.ZA)]
    [InlineData(7, Species.Eevee, 1, GameVersion.GP)]
    [InlineData(8, Species.Typhlosion, 1, GameVersion.PLA)]
    public void ABlankGeneration_ReachesEachOfItsGames(int generation, Species species, int form, GameVersion made)
    {
        using var session = (SaveEngineSession)new SaveEngine().OpenBlankSession(generation);
        Assert.Contains(PokemonForms.Offered(session, (int)species), f => f.Form == form);
        Assert.Equal(made, SaveEngine.BlankGameFor(generation, (ushort)species, (byte)form));

        var entity = new LegalizerService().GenerateData(session, new GenerationRequest((int)species, null, false, null, null, null, null, form));

        Assert.NotNull(entity);
        Assert.Equal(((int)species, form), (entity.Info.Species, entity.Info.Form));
    }

    [Theory]
    [MemberData(nameof(AllGames))]
    public void Generate_EveryOfferedForm(GameVersion game)
    {
        using var session = Open(game);
        var service = new LegalizerService();
        var lost = new List<string>();
        for (ushort species = 1; species <= session.SaveFile.MaxSpeciesID; species++)
        {
            var offered = PokemonForms.Offered(session, species);
            if (offered.Count < 2) continue;
            foreach (var form in offered)
            {
                var outcome = service.Generate(session, 0, 0, new GenerationRequest(species, null, false, null, null, null, null, form.Form));
                var got = session.ReadEntity(0, 0);
                if (!outcome.Success || got.Species != species || got.Form != form.Form) lost.Add($"{(Species)species}-{form.Form} {form.Name}: {outcome.Message} ({got.Species}-{got.Form})");
            }
        }
        Assert.Empty(lost);
    }

    [Theory]
    [InlineData(GameVersion.Y, Species.Charizard, "Mega X", 660)]
    [InlineData(GameVersion.Y, Species.Charizard, "Mega Y", 678)]
    [InlineData(GameVersion.OR, Species.Groudon, "Primal", 534)]
    [InlineData(GameVersion.US, Species.Necrozma, "Ultra", 923)]
    [InlineData(GameVersion.ZA, Species.Raichu, "Mega Y", 2636)]
    [InlineData(GameVersion.ZA, Species.Latios, "Mega", 685)]
    [InlineData(GameVersion.SW, Species.Zacian, "Crowned Sword", 1103)]
    public void Creatable_BringsWhatABattleLookNeeds(GameVersion game, Species species, string name, int item)
    {
        using var session = Open(game);
        Assert.Equal(item, PokemonForms.Creatable(session, (int)species).Single(f => f.Name == name).Item);
    }

    [Fact]
    public void Creatable_EveryMegaHasItsOwnStone()
    {
        using var session = Open(GameVersion.ZA);
        var stones = Enumerable.Range(1, session.SaveFile.MaxSpeciesID)
            .SelectMany(s => PokemonForms.Creatable(session, s).Where(f => f.Name.StartsWith("Mega", StringComparison.Ordinal)).Select(f => (Species: s, f.Item))).ToList();
        Assert.Equal(97, stones.Count);
        Assert.Equal([(int)Species.Rayquaza], stones.Where(s => s.Item == 0).Select(s => s.Species));
        Assert.All(stones.Where(s => s.Item > 0).GroupBy(s => s.Item), g => Assert.Single(g.Select(s => s.Species).Distinct()));
    }

    public static TheoryData<GameVersion> BattleGames => [GameVersion.X, GameVersion.OR, GameVersion.US, GameVersion.GP, GameVersion.SW, GameVersion.BD, GameVersion.SL, GameVersion.ZA];

    [Theory]
    [MemberData(nameof(BattleGames))]
    public void Generate_EveryBattleLook_LegalWithWhatItNeeds(GameVersion game)
    {
        using var session = Open(game);
        var service = new LegalizerService();
        var lost = new List<string>();
        for (ushort species = 1; species <= session.SaveFile.MaxSpeciesID; species++)
            foreach (var look in PokemonForms.Creatable(session, species).Where(f => f.Note.Length > 0))
            {
                var outcome = service.Generate(session, 0, 0, new GenerationRequest(species, null, false, null, null, null, null, look.Stored, Look: look));
                var got = session.SaveFile.GetBoxSlotAtIndex(0, 0);
                if (!outcome.Success || got.Species != species || got.Form != look.Stored || !new LegalityAnalysis(got).Valid
                    || look.Item > 0 && got.HeldItem != look.Item || look.Ability > 0 && got.Ability != look.Ability
                    || look.Move > 0 && !got.HasMove((ushort)look.Move) || look.Gigantamax && got is not IGigantamax { CanGigantamax: true })
                    lost.Add($"{(Species)species} {look.Name}: {outcome.Message} (item {got.HeldItem}, ability {got.Ability}, {got.Species}-{got.Form})");
            }
        Assert.Empty(lost);
    }

    [Fact]
    public void AcrossGames_HasEveryFormOfASpeciesOnce()
    {
        string[] Of(Species species) => [.. PokemonForms.AcrossGames((int)species).Select(s => s[0].Form.Name)];
        Assert.Equal(["Standard", "Gigantamax", "Mega X", "Mega Y"], Of(Species.Charizard).Order().OrderBy(n => n != "Standard"));
        Assert.Contains("Spiky-eared", Of(Species.Pichu));
        Assert.Contains("Rock Star", Of(Species.Pikachu));
        Assert.Contains("World Cap", Of(Species.Pikachu));
        Assert.Equal(["Standard", "Alolan", "Galarian", "Gigantamax"], Of(Species.Meowth));
        for (var species = 1; species <= (int)Species.Pecharunt; species++)
            Assert.NotEmpty(PokemonForms.AcrossGames(species));
    }
}
