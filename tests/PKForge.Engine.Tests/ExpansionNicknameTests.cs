using PKForge.Engine.Expansion;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>Reading an expansion record's nickname field (<see cref="ExpansionMon.Nickname"/>).</summary>
public sealed class ExpansionNicknameTests
{
    [Fact]
    public void ASpaceDoesNotEndTheName()
    {
        // Gen 3 text: 0x00 is a space, only 0xFF ends the string.
        Assert.Equal("PIRANHA P.", Read(field => StringConverter3.SetString(field, "PIRANHA P.", 10, jp: false)));
        Assert.Equal("Shy Guy", Read(field => StringConverter3.SetString(field, "Shy Guy", 10, jp: false)));
    }

    [Fact]
    public void ZeroPaddingIsNotPartOfTheName()
    {
        // A field padded with zeros instead of a terminator: no trailing spaces, no stale 11th/12th characters.
        Assert.Equal("Gofu", Read(field =>
        {
            field.Clear();
            StringConverter3.SetString(field[..4], "Gofu", 4, jp: false, StringConverterOption.None);
        }));
    }

    [Fact]
    public void AFullTenCharacterNameStaysWhole()
    {
        Assert.Equal("KINGBOBOMB", Read(field => StringConverter3.SetString(field, "KINGBOBOMB", 10, jp: false)));
    }

    /// <summary>An encrypted boxed record whose 10-byte nickname field <paramref name="write"/> fills, read back as a nickname.</summary>
    private static string Read(SpanAction write)
    {
        var pk = new PK3 { PID = 0x1234_5678, ID32 = 0x0BAD_F00D, Language = 2 };
        write(pk.Data.Slice(0x08, 10));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(pk.Data[0x20..], 512); // an expansion species id
        pk.RefreshChecksum();
        var record = new byte[80];
        pk.WriteEncryptedDataStored(record);
        return new ExpansionMon(record, 0, false, ExpansionData.Instance).Nickname;
    }

    private delegate void SpanAction(Span<byte> field);
}
