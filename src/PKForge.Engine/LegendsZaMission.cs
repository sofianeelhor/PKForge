using System.Buffers.Binary;
using System.Text;
using PKHeX.Core;

namespace PKForge.Engine;

/// <summary>
/// A Legends: Z-A gift that opens something in the game instead of only handing goods over: the missions
/// that lead to Mewtwo and Diancie, whose Mega Stones it brings, and the Mega Garchomp Z distortion.
/// PKHeX reads such a card as neither a Pokémon nor an item; the card itself spells the name of the
/// switch the game turns on (<see cref="EventWorkFlagStorage"/> keeps it under that name's hash).
/// </summary>
/// <param name="Title">The mission as the game calls it.</param>
/// <param name="Opens">What it leads to.</param>
/// <param name="Where">Where it starts, once it can.</param>
/// <param name="Flag">The switch, as the card spells it.</param>
/// <param name="NeedsMegaDimension">It only exists with the Mega Dimension DLC. A save doesn't say whether its player has it, so the card does.</param>
internal sealed record LegendsZaMission(string Title, string Opens, string Where, string Flag, IReadOnlyList<(int Item, int Quantity)> Items, bool NeedsMegaDimension)
{
    // The card's body, for the two kinds PKHeX has no name for (it calls the first one BP).
    private const byte MissionCard = 3, SwitchCard = 6;
    private const int Body = 0x18, MissionIdLength = 0x10, FlagLength = 0x40, MostItems = 6;

    /// <summary>What the card opens, or null for a card that is none of these.</summary>
    public static LegendsZaMission? Of(MysteryGift gift)
    {
        if (gift is not WA9 card) return null;
        var kind = (byte)card.CardType;
        if (kind is not (MissionCard or SwitchCard)) return null;
        ReadOnlySpan<byte> data = card.Write();
        // A mission's card starts with the mission's own id ("sub_0120").
        var at = Body + (kind == MissionCard ? MissionIdLength : 0);
        var name = data.Slice(at, FlagLength);
        var end = name.IndexOf((byte)0);
        if (end <= 0 || !name.StartsWith("flag_"u8)) return null;
        var items = new List<(int, int)>();
        if (kind == MissionCard)
        {
            // After the name, the state it is given (4 bytes), then the goods.
            var goods = data[(at + FlagLength + 4)..];
            for (var i = 0; i < MostItems; i++)
            {
                var item = BinaryPrimitives.ReadUInt16LittleEndian(goods[(i * 4)..]);
                if (item == 0) break;
                items.Add((item, BinaryPrimitives.ReadUInt16LittleEndian(goods[(i * 4 + 2)..])));
            }
        }
        var (title, opens, where) = card.CardID switch
        {
            2002 => ("Shine Bright like a Gemstone", "Diancie's mission", "after the story"),
            2003 => ("Project M", "Mewtwo's mission", "at Lysandre Café, after the story"),
            2004 => ("Special Distortion", "Mega Garchomp Z (DLC only)", "in hyperspace, which needs the Mega Dimension DLC"),
            _ => ("Event mission", "a mission", "in the game"),
        };
        return new LegendsZaMission(title, opens, where, Encoding.ASCII.GetString(name[..end]), items, kind == SwitchCard);
    }

    /// <summary>
    /// The switch's place in the save, null when the save doesn't list it: the tables are the game's to
    /// fill, PKForge never adds a name.
    /// </summary>
    public (EventWorkFlagStorage Table, int Index)? Find(SAV9ZA save)
    {
        var key = FnvHash.HashFnv1a_64(Flag);
        foreach (var table in new[] { save.Blocks.Flags, save.Blocks.Event })
            if (table.GetIndex(key) is >= 0 and var index) return (table, index);
        return null;
    }
}
