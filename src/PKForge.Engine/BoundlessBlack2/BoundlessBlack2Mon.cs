using System.Buffers.Binary;
using PKHeX.Core;

namespace PKForge.Engine.BoundlessBlack2;

/// <summary>
/// One Boundless Black 2 Pokémon: Black 2's PK5 record (136 bytes stored, 220 in the party), with
/// Gen 5's crypto, checksum and fields. What the hack changes: species are its internal ids (see
/// <see cref="BoundlessBlack2Data"/>), and an ability past 255 keeps its low byte at 0x15 and its high
/// byte at 0x43, marked by "B2A" and 1 at 0x44-0x47 (read from the game's code, checked in the game).
/// The record is decrypted into a private copy; <see cref="Encrypted"/> gives it back as stored.
/// </summary>
internal sealed class BoundlessBlack2Mon
{
    public const int StoredSize = 136;
    public const int PartySize = 220;

    private readonly byte[] _plain;

    public BoundlessBlack2Mon(ReadOnlySpan<byte> encrypted)
    {
        if (encrypted.Length is not (StoredSize or PartySize))
            throw new ArgumentException("A PK5 record is 136 or 220 bytes.", nameof(encrypted));
        _plain = encrypted.ToArray();
        PokeCrypto.Decrypt45(_plain);
    }

    private BoundlessBlack2Mon(byte[] plain, bool _) => _plain = plain;

    /// <summary>A record kept decrypted (the Bank's form), as a stored or party record.</summary>
    public static BoundlessBlack2Mon FromPlain(ReadOnlySpan<byte> plain) => new(plain.ToArray(), true);

    public bool Party => _plain.Length == PartySize;

    /// <summary>The empty slot the game writes: everything zero before encryption.</summary>
    public bool IsEmpty => _plain.AsSpan(0, StoredSize).IndexOfAnyExcept((byte)0) < 0;

    public bool ChecksumValid => Checksums.Add16(_plain.AsSpan(8, StoredSize - 8)) == U16(0x06);

    public bool LooksValid => ChecksumValid && BoundlessBlack2Data.Instance.IsKnownSpecies(Species);

    private ushort U16(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(_plain.AsSpan(offset));
    private uint U32(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(_plain.AsSpan(offset));
    private void U16(int offset, int value) => BinaryPrimitives.WriteUInt16LittleEndian(_plain.AsSpan(offset), (ushort)value);
    private void U32(int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(_plain.AsSpan(offset), value);

    public uint Pid { get => U32(0x00); set => U32(0x00, value); }
    public int Species { get => U16(0x08); set => U16(0x08, value); }
    public int HeldItem { get => U16(0x0A); set => U16(0x0A, value); }
    public int TrainerId { get => U16(0x0C); set => U16(0x0C, value); }
    public int SecretId { get => U16(0x0E); set => U16(0x0E, value); }
    public uint Experience { get => U32(0x10); set => U32(0x10, value); }
    public int Friendship { get => _plain[0x14]; set => _plain[0x14] = (byte)Math.Clamp(value, 0, 255); }

    private static ReadOnlySpan<byte> HighAbilityMark => "B2A\u0001"u8;

    /// <summary>The hack's ability id: 0x15, plus the high byte at 0x43 when 0x44-0x47 read "B2A", 1.</summary>
    public int Ability
    {
        get => _plain.AsSpan(0x44, 4).SequenceEqual(HighAbilityMark) ? _plain[0x43] << 8 | _plain[0x15] : _plain[0x15];
        set
        {
            _plain[0x15] = (byte)value;
            if (value > byte.MaxValue)
            {
                _plain[0x43] = (byte)(value >> 8);
                HighAbilityMark.CopyTo(_plain.AsSpan(0x44));
            }
            else
            {
                _plain.AsSpan(0x43, 5).Clear();
            }
        }
    }

    public int Markings => _plain[0x16];
    public int Language => _plain[0x17];

    /// <summary>EVs in the app's order HP, Atk, Def, SpA, SpD, Spe (stored HP, Atk, Def, Spe, SpA, SpD).</summary>
    public int[] Evs
    {
        get => [_plain[0x18], _plain[0x19], _plain[0x1A], _plain[0x1C], _plain[0x1D], _plain[0x1B]];
        set
        {
            _plain[0x18] = (byte)value[0];
            _plain[0x19] = (byte)value[1];
            _plain[0x1A] = (byte)value[2];
            _plain[0x1C] = (byte)value[3];
            _plain[0x1D] = (byte)value[4];
            _plain[0x1B] = (byte)value[5];
        }
    }

    public int[] Moves
    {
        get => [U16(0x28), U16(0x2A), U16(0x2C), U16(0x2E)];
        set { for (var i = 0; i < 4; i++) U16(0x28 + 2 * i, value[i]); }
    }

    public int[] Pp
    {
        get => [_plain[0x30], _plain[0x31], _plain[0x32], _plain[0x33]];
        set { for (var i = 0; i < 4; i++) _plain[0x30 + i] = (byte)value[i]; }
    }

    public int[] PpUps
    {
        get => [_plain[0x34], _plain[0x35], _plain[0x36], _plain[0x37]];
        set { for (var i = 0; i < 4; i++) _plain[0x34 + i] = (byte)value[i]; }
    }

    private uint Iv32 { get => U32(0x38); set => U32(0x38, value); }

    /// <summary>IVs in the app's order HP, Atk, Def, SpA, SpD, Spe (stored HP, Atk, Def, Spe, SpA, SpD).</summary>
    public int[] Ivs
    {
        get
        {
            var iv = Iv32;
            int Get(int index) => (int)(iv >> (index * 5)) & 31;
            return [Get(0), Get(1), Get(2), Get(4), Get(5), Get(3)];
        }
        set
        {
            var stored = new[] { value[0], value[1], value[2], value[5], value[3], value[4] };
            var iv = Iv32 & 0xC000_0000; // the egg and nickname flags stay
            for (var i = 0; i < 6; i++)
                iv |= (uint)(stored[i] & 31) << (i * 5);
            Iv32 = iv;
        }
    }

    public bool IsEgg => (Iv32 >> 30 & 1) != 0;

    public bool IsNicknamed
    {
        get => Iv32 >> 31 != 0;
        set => Iv32 = value ? Iv32 | 0x8000_0000 : Iv32 & 0x7FFF_FFFF;
    }

    public bool FatefulEncounter => (_plain[0x40] & 1) != 0;

    /// <summary>0 male, 1 female, 2 genderless: the stored flags.</summary>
    public int Gender
    {
        get => (_plain[0x40] & 4) != 0 ? 2 : (_plain[0x40] & 2) != 0 ? 1 : 0;
        set => _plain[0x40] = (byte)(_plain[0x40] & ~6 | (value == 2 ? 4 : value == 1 ? 2 : 0));
    }

    /// <summary>The game's own form number.</summary>
    public int Form
    {
        get => _plain[0x40] >> 3;
        set => _plain[0x40] = (byte)(_plain[0x40] & 7 | value << 3);
    }

    public int Nature { get => _plain[0x41]; set => _plain[0x41] = (byte)value; }

    public bool HiddenAbility
    {
        get => (_plain[0x42] & 1) != 0;
        set => _plain[0x42] = (byte)(value ? _plain[0x42] | 1 : _plain[0x42] & ~1);
    }

    public string Nickname => StringConverter5.GetString(_plain.AsSpan(0x48, 22));

    public void SetNickname(string value) =>
        StringConverter5.SetString(_plain.AsSpan(0x48, 22), value, 10, Language, StringConverterOption.ClearZero);

    public int Version => _plain[0x5F];

    public string OriginalTrainerName => StringConverter5.GetString(_plain.AsSpan(0x68, 16));

    public void SetOriginalTrainerName(string value) =>
        StringConverter5.SetString(_plain.AsSpan(0x68, 16), value, 7, Language, StringConverterOption.ClearZero);

    public (int Year, int Month, int Day) EggDate => (_plain[0x78], _plain[0x79], _plain[0x7A]);
    public (int Year, int Month, int Day) MetDate => (_plain[0x7B], _plain[0x7C], _plain[0x7D]);
    public int EggLocation => U16(0x7E);
    public int MetLocation => U16(0x80);
    public int Pokerus => _plain[0x82];
    public int Ball { get => _plain[0x83]; set => _plain[0x83] = (byte)value; }
    public int MetLevel => _plain[0x84] & 0x7F;

    public int OriginalTrainerGender
    {
        get => _plain[0x84] >> 7;
        set => _plain[0x84] = (byte)(_plain[0x84] & 0x7F | (value & 1) << 7);
    }

    public bool IsShiny => ShinyXor < 8;
    public int ShinyXor => TrainerId ^ SecretId ^ (int)(Pid >> 16) ^ (int)(Pid & 0xFFFF);

    /// <summary>A new PID high half that makes the Pokémon shiny (or not), keeping bit 16 (the ability
    /// slot) and the low half.</summary>
    public void SetShiny(bool shiny)
    {
        var xor = ShinyXor;
        var wanted = shiny ? xor & 1 : xor | 0x8000;
        var lo16 = Pid & 0xFFFF;
        var hi16 = (uint)(TrainerId ^ SecretId ^ wanted) ^ lo16;
        Pid = (hi16 & 0xFFFF) << 16 | lo16;
    }

    /// <summary>A new PID low byte on the gender's side of the ratio (0 or 1 is under every ratio, 254
    /// or 255 over it), with the same lowest bit, and the high half moved to match: the shiny value, PID
    /// bit 16 (the ability slot) and the nature (its own byte in Gen 5) stay as they were. The stored
    /// gender then follows the PID, as the game reads it.</summary>
    public void SetGender(int gender, int ratio)
    {
        var low = (int)(Pid & 0xFF);
        var wanted = gender == 1 ? low & 1 : 0xFE | low & 1;
        var lo16 = (uint)((int)(Pid & 0xFF00) | wanted);
        var hi16 = (uint)(TrainerId ^ SecretId) ^ lo16 ^ (uint)ShinyXor;
        Pid = hi16 << 16 | lo16;
        Gender = BoundlessBlack2EngineSession.GenderFromPid(Pid, ratio);
    }

    public void RefreshChecksum() => U16(0x06, Checksums.Add16(_plain.AsSpan(8, StoredSize - 8)));

    // ── Party tail: the game computes it; PKForge recomputes it from the tables the way the game does ──

    public int StatusCondition
    {
        get => Party ? (int)U32(0x88) : 0;
        set { if (Party) U32(0x88, (uint)value); }
    }

    public int Level
    {
        get => Party ? _plain[0x8C] : 0;
        set { if (Party) _plain[0x8C] = (byte)value; }
    }

    public int CurrentHp
    {
        get => Party ? U16(0x8E) : 0;
        set { if (Party) U16(0x8E, value); }
    }

    /// <summary>Stored party stats in the app's order HP, Atk, Def, SpA, SpD, Spe (stored max HP, Atk,
    /// Def, Spe, SpA, SpD).</summary>
    public int[] PartyStats
    {
        get => Party ? [U16(0x90), U16(0x92), U16(0x94), U16(0x98), U16(0x9A), U16(0x96)] : [];
        set
        {
            if (!Party) return;
            U16(0x90, value[0]);
            U16(0x92, value[1]);
            U16(0x94, value[2]);
            U16(0x98, value[3]);
            U16(0x9A, value[4]);
            U16(0x96, value[5]);
        }
    }

    /// <summary>The decrypted record (a copy), stored part only.</summary>
    public byte[] Plain() => _plain[..StoredSize];

    /// <summary>Takes back the stored part of a copy edited elsewhere; a party record keeps its tail.</summary>
    public void TakeStored(ReadOnlySpan<byte> plain) => plain[..StoredSize].CopyTo(_plain);

    /// <summary>The record as stored: checksum refreshed, encrypted.</summary>
    public byte[] Encrypted()
    {
        var bytes = _plain.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6), Checksums.Add16(bytes.AsSpan(8, StoredSize - 8)));
        PokeCrypto.Encrypt45(bytes);
        return bytes;
    }

    /// <summary>This Pokémon as a party record: the stored part, and a blank tail to compute.</summary>
    public BoundlessBlack2Mon AsParty()
    {
        var party = new byte[PartySize];
        _plain.AsSpan(0, StoredSize).CopyTo(party);
        return new BoundlessBlack2Mon(party, true);
    }

    /// <summary>The bytes the game writes into an empty box slot.</summary>
    public static byte[] EmptyRecord()
    {
        var bytes = new byte[StoredSize];
        PokeCrypto.Encrypt45(bytes);
        return bytes;
    }
}
