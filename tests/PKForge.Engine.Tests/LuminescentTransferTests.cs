using PKForge.Domain;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// A Pokémon from any format but Brilliant Diamond's arrived in Luminescent Platinum as an empty
/// record: the transfer said it joined the game, and a moved one was gone. PKHeX's property table
/// did not list the hack's format, so nothing was copied into it.
/// </summary>
public sealed class LuminescentTransferTests
{
    private static SaveEngineSession Luminescent() =>
        new(new SAV8BSLuminescent { Version = GameVersion.BD, OT = "Sof", Language = (int)LanguageID.English }, null);

    private static PKM Mon(EntityContext context, Species species)
    {
        var pk = EntityBlank.GetBlank(context);
        pk.Species = (ushort)species;
        pk.CurrentLevel = 36;
        if (pk.Format >= 3)
        {
            pk.Version = context.GetSingleGameVersion();
            pk.PID = pk.EncryptionConstant = 0x1234_5678;
            pk.Ball = (int)Ball.Great;
            pk.Language = (int)LanguageID.English;
            pk.RefreshAbility(0);
        }
        pk.OriginalTrainerName = "Sof";
        pk.TID16 = 12345;
        pk.SetMoves([(ushort)Move.Confusion, (ushort)Move.Growl]);
        pk.IsNicknamed = true;
        pk.Nickname = "Lulu";
        pk.ResetPartyStats();
        pk.RefreshChecksum();
        return pk;
    }

    private static byte[] Bytes(PKM pk)
    {
        if (pk is PK1 one) return PokeList1.WrapSingle(one);
        if (pk is PK2 two) return PokeList2.WrapSingle(two);
        var data = new byte[pk.SIZE_PARTY];
        pk.WriteDecryptedDataParty(data);
        return data;
    }

    public static TheoryData<EntityContext> Formats => [EntityContext.Gen1, EntityContext.Gen2, EntityContext.Gen3, EntityContext.Gen4, EntityContext.Gen5,
        EntityContext.Gen6, EntityContext.Gen7, EntityContext.Gen8, EntityContext.Gen9];

    [Theory]
    [MemberData(nameof(Formats))]
    public void EveryGenerationArrivesWhole(EntityContext context)
    {
        var sent = Mon(context, Species.Alakazam);
        using var game = Luminescent();
        Assert.True(game.ImportSlotWithReport(0, 0, Bytes(sent), out var refusal, EntityBytes.FormatOf(sent)) is not null, refusal);
        var pk = Assert.IsType<PB8LUMI>(game.GetEntity(0, 0));
        Assert.Equal((ushort)Species.Alakazam, pk.Species);
        Assert.Equal(36, pk.CurrentLevel);
        Assert.Equal((ushort)Move.Confusion, pk.Move1);
        Assert.Equal("LULU", pk.Nickname.ToUpperInvariant());
        Assert.Equal("SOF", pk.OriginalTrainerName.ToUpperInvariant());
        Assert.NotEqual(0, pk.Ability);
        Assert.Equal((ushort)Move.Growl, pk.Move2);
        if (sent.Format >= 3) Assert.Equal((sent.Nature, sent.Gender, sent.IsShiny, sent.Ball), (pk.Nature, pk.Gender, pk.IsShiny, pk.Ball));
        Assert.True(pk.ChecksumValid && pk.Valid);
        Assert.Equal((int)Species.Alakazam, game.Snapshot.Slots.First(s => s.Box == 0 && s.Slot == 0).Species);
    }

    /// <summary>"No egg" is 65535 there and 0 everywhere else: that was told as an egg location being erased.</summary>
    [Theory]
    [MemberData(nameof(Formats))]
    public void ThePreviewTellsOfNoEggWhenThereWasNone(EntityContext context)
    {
        var sent = Mon(context, Species.Alakazam);
        using var game = Luminescent();
        var preview = new TransferPreviewService().Preview(game, 0, 0, Bytes(sent), EntityBytes.FormatOf(sent))!;
        Assert.DoesNotContain(preview.Changes.Concat(preview.Warnings), line => line.Contains("Egg location", StringComparison.Ordinal));
    }

    /// <summary>HOME takes no Spinda or Nincada to Brilliant Diamond, so they have no route to follow.</summary>
    [Theory]
    [InlineData(Species.Spinda, 0x1234_5678u), InlineData(Species.Nincada, 0x1234_7051u)]
    public void ASpeciesHomeRefusesKeepsWhatItsPidSays(Species species, uint pid)
    {
        var sent = Mon(EntityContext.Gen3, species);
        sent.PID = pid;
        sent.TID16 = (ushort)(pid >> 16 ^ pid & 0xFFFF ^ 9); // not Shiny in Generation 3, Shiny by today's odds
        sent.RefreshChecksum();
        Assert.False(sent.IsShiny);
        using var game = Luminescent();
        Assert.True(game.ImportSlotWithReport(0, 0, Bytes(sent), out var refusal, nameof(PK3)) is not null, refusal);
        var pk = game.GetEntity(0, 0);
        Assert.Equal((sent.Species, sent.Nature, sent.Gender, false, 36), (pk.Species, pk.Nature, pk.Gender, pk.IsShiny, pk.CurrentLevel));
    }

    [Fact]
    public void SpeciesBrilliantDiamondLacksArriveWholeToo()
    {
        var sent = Mon(EntityContext.Gen9, Species.Sylveon);
        using var game = Luminescent();
        Assert.True(game.ImportSlotWithReport(0, 0, Bytes(sent), out var refusal, nameof(PK9)) is not null, refusal);
        var pk = game.GetEntity(0, 0);
        Assert.Equal((ushort)Species.Sylveon, pk.Species);
        Assert.Equal(36, pk.CurrentLevel);
        Assert.Equal("Lulu", pk.Nickname);
    }

    [Theory]
    [InlineData(GameVersion.E), InlineData(GameVersion.Pt), InlineData(GameVersion.B2), InlineData(GameVersion.X), InlineData(GameVersion.US)]
    [InlineData(GameVersion.SW), InlineData(GameVersion.BD), InlineData(GameVersion.PLA), InlineData(GameVersion.SL)]
    public void ALuminescentPokemonLeavesWhole(GameVersion version)
    {
        var sent = new PB8LUMI
        {
            Species = (ushort)Species.Gallade, PID = 0x1234_5678, EncryptionConstant = 0x1234_5678, Version = GameVersion.BD, Ball = (int)Ball.Great,
            Language = (int)LanguageID.English, OriginalTrainerName = "Sof", TID16 = 12345, Move1 = (ushort)Move.Confusion, Nickname = "Lulu", IsNicknamed = true,
        };
        if (version == GameVersion.E) sent.Species = (ushort)Species.Gardevoir;
        sent.CurrentLevel = 36;
        sent.RefreshAbility(0);
        sent.ResetPartyStats();
        sent.RefreshChecksum();
        using var game = new SaveEngineSession(BlankSaveFile.Get(version, "Ana", LanguageID.English), null);
        Assert.True(game.ImportSlotWithReport(0, 0, Bytes(sent), out var refusal, nameof(PB8LUMI)) is not null, refusal);
        var pk = game.GetEntity(0, 0);
        Assert.Equal(sent.Species, pk.Species);
        Assert.Equal(36, pk.CurrentLevel);
        Assert.Equal("Lulu", pk.Nickname);
        Assert.Equal("Sof", pk.OriginalTrainerName);
    }
}
