using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class PartyStatusAndGameBoyIdentityTests
{
    [Theory]
    // Gen 1-4: a bitfield, sleep turns in bits 0-2.
    [InlineData(1, 0x00, PartyStatus.None)]
    [InlineData(1, 0x07, PartyStatus.Sleep)]
    [InlineData(2, 0x08, PartyStatus.Poison)]
    [InlineData(2, 0x10, PartyStatus.Burn)]
    [InlineData(3, 0x20, PartyStatus.Freeze)]
    [InlineData(3, 0x40, PartyStatus.Paralysis)]
    [InlineData(4, 0x80, PartyStatus.Toxic)]
    [InlineData(4, 0x04, PartyStatus.Sleep)]
    // Gen 5+: one id. 4 is a burn there, not four turns of sleep.
    [InlineData(5, 0, PartyStatus.None)]
    [InlineData(5, 1, PartyStatus.Paralysis)]
    [InlineData(5, 2, PartyStatus.Sleep)]
    [InlineData(5, 3, PartyStatus.Freeze)]
    [InlineData(5, 4, PartyStatus.Burn)]
    [InlineData(5, 5, PartyStatus.Poison)]
    [InlineData(6, 4, PartyStatus.Burn)]
    [InlineData(7, 1, PartyStatus.Paralysis)]
    [InlineData(8, 4, PartyStatus.Burn)]
    [InlineData(9, 5, PartyStatus.Poison)]
    public void DecodesPerFormat(int format, int raw, PartyStatus expected) =>
        Assert.Equal(expected, PartyStatusCodec.Decode(raw, format));

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    [InlineData(5)] [InlineData(6)] [InlineData(7)] [InlineData(8)] [InlineData(9)]
    public void EncodeRoundTripsEveryStatus(int format)
    {
        foreach (var status in Enum.GetValues<PartyStatus>())
        {
            var decoded = PartyStatusCodec.Decode(PartyStatusCodec.Encode(status, format), format);
            // Toxic is stored only by Gen 3/4; elsewhere it is plain poison.
            var expected = status == PartyStatus.Toxic && format is not (3 or 4) ? PartyStatus.Poison : status;
            Assert.Equal(expected, decoded);
        }
    }

    [Fact]
    public void EncodeKeepsTheBitsAboveTheStatusByteAndTheSleepTurns()
    {
        Assert.Equal(0x1204, PartyStatusCodec.Encode(PartyStatus.Burn, 5, previous: 0x1202));
        Assert.Equal(0x1205, PartyStatusCodec.Encode(PartyStatus.Sleep, 4, previous: 0x1240, sleepTurns: 5));
        Assert.Equal(PartyStatus.Burn, new EntityDetail(-1, 0, false, 1, "", 0, "", 5, 0, 0, 0, 0, 0, 0, 0, [], [], false, 4, "",
            StatusCondition: 4, StatusFormat: 5).Status);
        // ROM hack engines leave the format at its Gen 3 default: a bitfield.
        Assert.Equal(PartyStatus.Sleep, new EntityDetail(-1, 0, false, 1, "", 0, "", 5, 0, 0, 0, 0, 0, 0, 0, [], [], false, 4, "",
            StatusCondition: 4).Status);
    }

    [Fact]
    public void GameBoyPokemonOfOneTrainerAreNotClonesUnlessTheyMatch()
    {
        var a = new MonFingerprint(0, null, "GOLD", 12345, "B1-1", "PIDGEY", MonFingerprint.GameBoy(16, 10, [1, 2, 3, 4, 4, 5], "PIDGEY"));
        var b = new MonFingerprint(0, null, "GOLD", 12345, "B1-2", "PIDGEY", MonFingerprint.GameBoy(16, 10, [9, 8, 7, 6, 6, 5], "PIDGEY"));
        var copy = a with { SlotLabel = "B1-3" };

        var groups = CollectionAudit.GroupClones([a, b, copy]);

        var group = Assert.Single(groups);
        Assert.Equal("DVs + OT + TID", group.KeyKind);
        Assert.Equal(["B1-1", "B1-3"], group.Members.Select(m => m.SlotLabel));
    }

    [Fact]
    public void GameBoySoulsDifferByDvsAndTheLegacySharedSoulIsRecognised()
    {
        Assert.NotEqual(ParkIdentity.GameBoySoul(0x1234, 0, "GOLD", 1), ParkIdentity.GameBoySoul(0x4321, 0, "GOLD", 1));
        Assert.NotEqual(ParkIdentity.GameBoySoul(0x1234, 0x0101, "GOLD", 1), ParkIdentity.GameBoySoul(0x1234, 0x0202, "GOLD", 1));
        Assert.True(ParkIdentity.IsSharedGameBoyLegacy(ParkIdentity.Soul(0, null, "GOLD", 1)));
        Assert.False(ParkIdentity.IsSharedGameBoyLegacy(ParkIdentity.Soul(0x1234, null, "GOLD", 1)));
        Assert.False(ParkIdentity.IsSharedGameBoyLegacy(ParkIdentity.GameBoySoul(0, 0, "GOLD", 1)));
    }
}
