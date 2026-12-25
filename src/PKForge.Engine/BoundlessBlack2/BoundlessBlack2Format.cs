using System.Buffers.Binary;
using System.Security.Cryptography;
using PKHeX.Core;

namespace PKForge.Engine.BoundlessBlack2;

/// <summary>
/// The Pokémon Boundless Black 2 save (v1.0.9), checked on a real save and in the game itself.
///
/// A 1 MB flash image holding Black 2's save twice: copy A at 0 and copy B at 0xC5000. Each copy
/// has 90 blocks: Black 2's 73 at their usual offsets (its checksum block excepted), then boxes
/// 25-40 (0x25F00 + i×0x1000) and their names (0x35F00). Every block ends with [u16 counter]
/// [u16 CRC16-CCITT], and the CRCs are listed again at 0x36200, followed by the save counter,
/// the table's size, a magic word and the table's own CRC.
///
/// The hack seals the save: of the two B2DEXEXT slots (0x80000, 0xA0000), the one whose counter
/// is the save counter holds a SHA-256 of every block and the table (salted
/// "B2DEX-native-v2"), and a SHA-256 of itself. The game checks both at boot and erases a save
/// whose seal fails. Its payload holds the Pokédex past Black 2's 649 species and a copy of
/// block 54 (Black 2's Pokédex).
///
/// PKForge writes a save only when everything above holds as the game left it: both copies
/// valid and identical, one live slot, its seal intact. A write then changes both copies the
/// same way, keeps every block and save counter, and seals the live slot again: the game reads
/// it as the save it wrote last.
/// </summary>
internal static class BoundlessBlack2Format
{
    public const int FileSize = 0x10_0000;
    public const int MirrorOffset = 0xC_5000;

    public const int TableOffset = 0x3_6200;
    public const int CounterOffset = 0x3_62B4;
    private const int TableSizeOffset = 0x3_62B8;
    private const int MagicOffset = 0x3_62BC;
    private const int TableCrcOffset = 0x3_62C2;
    /// <summary>The end of what each copy holds and the seal covers (the table and its footer).</summary>
    public const int CopyEnd = 0x3_62C4;
    private const uint Magic = 0x3105_3527;

    private static readonly int[] ExtSlots = [0x8_0000, 0xA_0000];
    private const int ExtSlotSize = 0x2_0000;
    public const int ExtHeaderSize = 0x80;
    private const int ExtLengthOffset = 0x0C;
    private const int ExtCounterOffset = 0x14;
    private const int BindingOffset = 0x34;
    private const int SelfHashOffset = 0x54;
    private const int HashSize = 0x20;
    private static ReadOnlySpan<byte> ExtMagic => "B2DEXEXT"u8;
    private static ReadOnlySpan<byte> Salt => "B2DEX-native-v2\0"u8;
    private static ReadOnlySpan<byte> CommitMarker => "B2DEX-COMMIT-v1!"u8;

    private const int DeSmuMEFooterSize = 0x7A;
    private static ReadOnlySpan<byte> DeSmuMEEnd => "|-DESMUME SAVE-|"u8;

    // ── Blocks ──

    public const int BoxNamesBlock = 0;
    public const int BagBlock = 25;
    public const int PartyBlock = 26;
    public const int TrainerBlock = 27;
    public const int DaycareBlock = 50;
    public const int MiscBlock = 52;
    public const int DexBlock = 54;
    public const int SubwayBlock = 57;
    public const int FirstNewBoxBlock = 73;
    public const int NewBoxNamesBlock = 89;
    public const int BlockCount = 90;

    /// <summary>Offset and length (the footer excluded) of every block, in copy A.</summary>
    public static readonly (int Offset, int Length)[] Blocks =
    [
        (0x00000, 0x03E0), // 0 box names, wallpapers, current box, boxes unlocked
        (0x00400, 0x0FF0), (0x01400, 0x0FF0), (0x02400, 0x0FF0), (0x03400, 0x0FF0), (0x04400, 0x0FF0),
        (0x05400, 0x0FF0), (0x06400, 0x0FF0), (0x07400, 0x0FF0), (0x08400, 0x0FF0), (0x09400, 0x0FF0),
        (0x0A400, 0x0FF0), (0x0B400, 0x0FF0), (0x0C400, 0x0FF0), (0x0D400, 0x0FF0), (0x0E400, 0x0FF0),
        (0x0F400, 0x0FF0), (0x10400, 0x0FF0), (0x11400, 0x0FF0), (0x12400, 0x0FF0), (0x13400, 0x0FF0),
        (0x14400, 0x0FF0), (0x15400, 0x0FF0), (0x16400, 0x0FF0), (0x17400, 0x0FF0), // 1-24 boxes 1-24
        (0x18400, 0x09EC), // 25 bag
        (0x18E00, 0x0534), // 26 party
        (0x19400, 0x00B0), // 27 trainer
        (0x19500, 0x00A8), (0x19600, 0x1338), (0x1AA00, 0x07C4), (0x1B200, 0x0D54), (0x1C000, 0x0094),
        (0x1C100, 0x0658), (0x1C800, 0x0A94), (0x1D300, 0x01AC), (0x1D500, 0x03EC), (0x1D900, 0x005C),
        (0x1DA00, 0x01E0), (0x1DC00, 0x00A8), (0x1DD00, 0x0460), (0x1E200, 0x1400), (0x1F700, 0x02A4),
        (0x1FA00, 0x00E0), (0x1FB00, 0x034C), (0x1FF00, 0x04E0), (0x20400, 0x00F8), (0x20500, 0x02FC),
        (0x20800, 0x0094), (0x20900, 0x035C), (0x20D00, 0x01D4), (0x20F00, 0x01E0), // 28-51
        (0x21100, 0x00F0), // 52 money, badges
        (0x21200, 0x01B4), // 53
        (0x21400, 0x04DC), // 54 Pokédex (species 1-649)
        (0x21900, 0x0034), (0x21A00, 0x003C), // 55-56
        (0x21B00, 0x01AC), // 57 Battle Subway (BP)
        (0x21D00, 0x0B90), (0x22900, 0x00AC), (0x22A00, 0x0850), (0x23300, 0x0284), (0x23600, 0x0010),
        (0x23700, 0x00A8), (0x23800, 0x016C), (0x23A00, 0x0080), (0x23B00, 0x00FC), (0x23C00, 0x16A8),
        (0x25300, 0x0498), (0x25800, 0x0060), (0x25900, 0x00FC), (0x25A00, 0x03E4), (0x25E00, 0x00F0), // 58-72
        (0x25F00, 0x0FF0), (0x26F00, 0x0FF0), (0x27F00, 0x0FF0), (0x28F00, 0x0FF0), (0x29F00, 0x0FF0),
        (0x2AF00, 0x0FF0), (0x2BF00, 0x0FF0), (0x2CF00, 0x0FF0), (0x2DF00, 0x0FF0), (0x2EF00, 0x0FF0),
        (0x2FF00, 0x0FF0), (0x30F00, 0x0FF0), (0x31F00, 0x0FF0), (0x32F00, 0x0FF0), (0x33F00, 0x0FF0),
        (0x34F00, 0x0FF0), // 73-88 boxes 25-40
        (0x35F00, 0x0290), // 89 names of boxes 25-40, then their wallpapers
    ];

    /// <summary>The block box <paramref name="box"/> (0-39) lives in.</summary>
    public static int BoxBlock(int box) => box < 24 ? 1 + box : FirstNewBoxBlock + box - 24;

    /// <summary>The block holding <paramref name="offset"/>, or -1.</summary>
    public static int BlockAt(int offset)
    {
        for (var k = 0; k < BlockCount; k++)
            if (offset >= Blocks[k].Offset && offset < Blocks[k].Offset + Blocks[k].Length)
                return k;
        return -1;
    }

    // ── The file around the image ──

    /// <summary>The 1 MB flash image inside a decoded file (a DeSmuME footer set aside), or null.</summary>
    public static ReadOnlySpan<byte> Image(ReadOnlySpan<byte> decoded) =>
        decoded.Length == FileSize ? decoded
        : decoded.Length == FileSize + DeSmuMEFooterSize && decoded.EndsWith(DeSmuMEEnd) ? decoded[..FileSize]
        : [];

    // ── Reading the layout ──

    /// <summary>What a flash image holds, as PKForge reads it.</summary>
    /// <param name="Copy">The copy read (0 or <see cref="MirrorOffset"/>).</param>
    /// <param name="LiveSlot">The B2DEXEXT slot sealing that copy, or -1.</param>
    /// <param name="ReadOnly">Why writing it is refused, or null.</param>
    internal sealed record Layout(int Copy, int LiveSlot, string? ReadOnly);

    /// <summary>The Boundless Black 2 layout of a flash image, or null when it is not one PKForge can read:
    /// the hack's table (magic, size, CRC) and every block CRC in one copy, and a B2DEXEXT slot whose
    /// own hash holds. No other save has the table at 0x36200 or a B2DEXEXT slot.</summary>
    public static Layout? Read(ReadOnlySpan<byte> image)
    {
        if (image.Length != FileSize || !HasTable(image, 0) && !HasTable(image, MirrorOffset))
            return null;
        var a = CopyValid(image, 0);
        var b = CopyValid(image, MirrorOffset);
        if (!a && !b)
            return null;
        // Both copies valid: the game wrote both, the newer counter is its last save.
        var copy = a && (!b || Counter(image, 0) >= Counter(image, MirrorOffset)) ? 0 : MirrorOffset;
        var live = LiveSlots(image, Counter(image, copy));
        if (!SlotIntact(image, ExtSlots[0]) && !SlotIntact(image, ExtSlots[1]))
            return null;

        string? readOnly = null;
        if (!a || !b || !SameData(image))
            readOnly = "its two copies of the save differ, as when a save in the game was cut off. Save once in the game, then open it again";
        else if (live.Count != 1)
            readOnly = "no hack data matches its last save, so PKForge cannot seal a change the way the game expects";
        else if (!Binding(image, copy).AsSpan().SequenceEqual(image.Slice(live[0] + BindingOffset, HashSize))
                 || PayloadLength(image, live[0]) < ExtDexCopy + Blocks[DexBlock].Length
                 || !image.Slice(Payload(live[0]) + ExtDexCopy, Blocks[DexBlock].Length).SequenceEqual(image.Slice(copy + Blocks[DexBlock].Offset, Blocks[DexBlock].Length)))
            readOnly = "its seal is not the one this version of the hack writes (a newer version, or a save another tool changed). The game would erase a save PKForge resealed";
        return new Layout(copy, live.Count == 1 ? live[0] : -1, readOnly);
    }

    /// <summary>Whether the two copies hold the same save: every block with its
    /// footer, and the table. The bytes between the blocks don't count: the game never writes them, so they
    /// stay as the emulator made the file, which can be 0xFF in one copy and 0 in the other.</summary>
    private static bool SameData(ReadOnlySpan<byte> image)
    {
        foreach (var (offset, length) in Blocks)
            if (!image.Slice(offset, length + 4).SequenceEqual(image.Slice(MirrorOffset + offset, length + 4)))
                return false;
        return image[TableOffset..CopyEnd].SequenceEqual(image[(MirrorOffset + TableOffset)..(MirrorOffset + CopyEnd)]);
    }

    public static bool LooksLike(ReadOnlySpan<byte> decoded) => Read(Image(decoded)) is not null;

    /// <summary>True when the bytes carry the hack's table in either copy, intact or not (for naming a
    /// save PKForge cannot read).</summary>
    public static bool CarriesTable(ReadOnlySpan<byte> decoded)
    {
        var image = Image(decoded);
        return image.Length == FileSize && (HasTable(image, 0) || HasTable(image, MirrorOffset));
    }

    private static bool HasTable(ReadOnlySpan<byte> image, int copy) =>
        BinaryPrimitives.ReadUInt32LittleEndian(image[(copy + MagicOffset)..]) == Magic
        && BinaryPrimitives.ReadUInt32LittleEndian(image[(copy + TableSizeOffset)..]) == CopyEnd;

    public static uint Counter(ReadOnlySpan<byte> image, int copy) =>
        BinaryPrimitives.ReadUInt32LittleEndian(image[(copy + CounterOffset)..]);

    /// <summary>The table (magic, size, CRC) and every block's CRC, in its footer and in the table.</summary>
    private static bool CopyValid(ReadOnlySpan<byte> image, int copy)
    {
        if (!HasTable(image, copy) || TableCrc(image, copy) != BinaryPrimitives.ReadUInt16LittleEndian(image[(copy + TableCrcOffset)..]))
            return false;
        for (var k = 0; k < BlockCount; k++)
        {
            var (offset, length) = Blocks[k];
            var crc = Checksums.CRC16_CCITT(image.Slice(copy + offset, length));
            if (BinaryPrimitives.ReadUInt16LittleEndian(image[(copy + offset + length + 2)..]) != crc
                || BinaryPrimitives.ReadUInt16LittleEndian(image[(copy + TableOffset + 2 * k)..]) != crc)
                return false;
        }
        return true;
    }

    private static ushort TableCrc(ReadOnlySpan<byte> image, int copy) =>
        Checksums.CRC16_CCITT(image.Slice(copy + TableOffset, CounterOffset - TableOffset));

    private static List<int> LiveSlots(ReadOnlySpan<byte> image, uint counter)
    {
        var live = new List<int>(1);
        foreach (var slot in ExtSlots)
            if (SlotIntact(image, slot) && BinaryPrimitives.ReadUInt32LittleEndian(image[(slot + ExtCounterOffset)..]) == counter)
                live.Add(slot);
        return live;
    }

    /// <summary>A B2DEXEXT slot as the game commits it: its magic, a payload that fits, its commit
    /// marker at the end, and its own hash.</summary>
    private static bool SlotIntact(ReadOnlySpan<byte> image, int slot)
    {
        if (!image[slot..].StartsWith(ExtMagic) || !image.Slice(slot + ExtSlotSize - CommitMarker.Length, CommitMarker.Length).SequenceEqual(CommitMarker))
            return false;
        var length = BinaryPrimitives.ReadUInt32LittleEndian(image[(slot + ExtLengthOffset)..]);
        return length <= ExtSlotSize - ExtHeaderSize - CommitMarker.Length
               && SelfHash(image, slot).AsSpan().SequenceEqual(image.Slice(slot + SelfHashOffset, HashSize));
    }

    /// <summary>Where the live slot's payload starts.</summary>
    public static int Payload(int slot) => slot + ExtHeaderSize;

    public static int PayloadLength(ReadOnlySpan<byte> image, int slot) =>
        (int)BinaryPrimitives.ReadUInt32LittleEndian(image[(slot + ExtLengthOffset)..]);

    // ── The seal ──

    /// <summary>SHA-256 of the salt, each block (le32 index, le32 length, its bytes) and the table.</summary>
    private static byte[] Binding(ReadOnlySpan<byte> image, int copy)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Salt);
        Span<byte> head = stackalloc byte[8];
        for (var k = 0; k < BlockCount; k++)
        {
            var (offset, length) = Blocks[k];
            BinaryPrimitives.WriteInt32LittleEndian(head, k);
            BinaryPrimitives.WriteInt32LittleEndian(head[4..], length);
            hash.AppendData(head);
            hash.AppendData(image.Slice(copy + offset, length));
        }
        hash.AppendData(image[(copy + TableOffset)..(copy + CopyEnd)]);
        return hash.GetHashAndReset();
    }

    /// <summary>SHA-256 of the slot's header (its own hash zeroed) and its payload.</summary>
    private static byte[] SelfHash(ReadOnlySpan<byte> image, int slot)
    {
        Span<byte> header = stackalloc byte[ExtHeaderSize];
        image.Slice(slot, ExtHeaderSize).CopyTo(header);
        header.Slice(SelfHashOffset, HashSize).Clear();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(header);
        hash.AppendData(image.Slice(Payload(slot), PayloadLength(image, slot)));
        return hash.GetHashAndReset();
    }

    // ── Writing ──

    /// <summary>
    /// Puts the changed blocks of <paramref name="main"/> (copy A's bytes, 0..<see cref="CopyEnd"/>)
    /// into both copies of <paramref name="image"/>: block data, footer CRC (its counter kept), table
    /// entry and table CRC. Then the live slot's copy of block 54 when it changed, its binding and its
    /// own hash. Counters stay as they are.
    /// </summary>
    public static void Write(Span<byte> image, ReadOnlySpan<byte> main, IEnumerable<int> changedBlocks, int liveSlot, ReadOnlySpan<byte> payload)
    {
        foreach (var copy in new[] { 0, MirrorOffset })
        {
            foreach (var k in changedBlocks)
            {
                var (offset, length) = Blocks[k];
                main.Slice(offset, length).CopyTo(image[(copy + offset)..]);
                var crc = Checksums.CRC16_CCITT(main.Slice(offset, length));
                BinaryPrimitives.WriteUInt16LittleEndian(image[(copy + offset + length + 2)..], crc);
                BinaryPrimitives.WriteUInt16LittleEndian(image[(copy + TableOffset + 2 * k)..], crc);
            }
            BinaryPrimitives.WriteUInt16LittleEndian(image[(copy + TableCrcOffset)..], TableCrc(image, copy));
        }
        payload.CopyTo(image[Payload(liveSlot)..]);
        image.Slice(Blocks[DexBlock].Offset, Blocks[DexBlock].Length).CopyTo(image[(Payload(liveSlot) + ExtDexCopy)..]);
        Binding(image, 0).CopyTo(image[(liveSlot + BindingOffset)..]);
        SelfHash(image, liveSlot).CopyTo(image[(liveSlot + SelfHashOffset)..]);
    }

    /// <summary>Where the payload keeps its copy of block 54.</summary>
    public const int ExtDexCopy = 0x4000;

    private const int BlankPayloadLength = 0x471C;

    /// <summary>A sealed save with nothing in it (empty party and boxes, a blank Pokédex), for opening one
    /// Pokémon of the Bank in a session of its own game.</summary>
    public static byte[] BlankImage()
    {
        var image = new byte[FileSize];
        var main = image.AsSpan(0, CopyEnd);
        var emptyBox = BoundlessBlack2Mon.EmptyRecord();
        var emptyParty = new byte[BoundlessBlack2Mon.PartySize];
        PokeCrypto.Encrypt45(emptyParty);
        for (var box = 0; box < 40; box++)
        for (var slot = 0; slot < 30; slot++)
            emptyBox.CopyTo(main[(Blocks[BoxBlock(box)].Offset + slot * BoundlessBlack2Mon.StoredSize)..]);
        for (var slot = 0; slot < 6; slot++)
            emptyParty.CopyTo(main[(Blocks[PartyBlock].Offset + 8 + slot * BoundlessBlack2Mon.PartySize)..]);
        main[Blocks[BoxNamesBlock].Offset + 0x3DD] = 8;
        for (var box = 0; box < 40; box++) // the wallpapers a new game gives: Forest to Simple, then again
            main[box < 24 ? Blocks[BoxNamesBlock].Offset + 0x3C4 + box : Blocks[NewBoxNamesBlock].Offset + 0x280 + box - 24] = (byte)(box % 16);
        var trainer = main[Blocks[TrainerBlock].Offset..];
        StringConverter5.SetString(trainer.Slice(4, 0x10), "PKForge", 7, (int)LanguageID.English, StringConverterOption.ClearZero);
        trainer[0x1E] = (byte)LanguageID.English;
        trainer[0x1F] = (byte)GameVersion.B2;
        BinaryPrimitives.WriteUInt32LittleEndian(main[CounterOffset..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(main[TableSizeOffset..], CopyEnd);
        BinaryPrimitives.WriteUInt32LittleEndian(main[MagicOffset..], Magic);
        main.CopyTo(image.AsSpan(MirrorOffset));

        var slotStart = ExtSlots[0];
        var header = image.AsSpan(slotStart, ExtHeaderSize);
        ExtMagic.CopyTo(header);
        BinaryPrimitives.WriteUInt16LittleEndian(header[8..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(header[0x0A..], ExtHeaderSize);
        BinaryPrimitives.WriteUInt32LittleEndian(header[ExtLengthOffset..], BlankPayloadLength);
        BinaryPrimitives.WriteUInt32LittleEndian(header[0x10..], 0x1000);
        BinaryPrimitives.WriteUInt32LittleEndian(header[ExtCounterOffset..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(header[0x1C..], 1);
        CommitMarker.CopyTo(image.AsSpan(slotStart + ExtSlotSize - CommitMarker.Length));
        var payload = new byte[BlankPayloadLength];
        payload.AsSpan(0x2000, 0x2000).Fill(0xFF); // no form shown for any species
        Write(image, image.AsSpan(0, CopyEnd).ToArray(), Enumerable.Range(0, BlockCount), slotStart, payload);
        return image;
    }
}
