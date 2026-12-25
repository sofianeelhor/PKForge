using System.Buffers.Binary;
using System.Reflection;
using PKForge.Engine;
using PKHeX.Core;

namespace PKForge.Engine.Tests;

/// <summary>A Legends: Z-A save built for a test: a blank one lists no names, and isn't the size of a real file.</summary>
internal static class LegendsZaSave
{
    public const string ProjectM = "flag_Fushigina_Okurimono_sub_0120", Distortion = "flag_Fushigina_Okurimono_dim_MgabuZ";

    /// <summary>PKHeX's blank save, which can be written and read back: its blocks have no type until something sets one.</summary>
    public static SAV9ZA Blank(LanguageID language = LanguageID.English)
    {
        var save = (SAV9ZA)BlankSaveFile.Get(GameVersion.ZA, "PKForge", language);
        var blocks = save.AllBlocks.Select(b => b.Type != SCTypeCode.None ? b : (SCBlock)Activator.CreateInstance(typeof(SCBlock),
            BindingFlags.Instance | BindingFlags.NonPublic, null, [b.Key, SCTypeCode.Object, b.Raw], null)!).ToList();
        return new SAV9ZA(SwishCrypto.Encrypt(blocks));
    }

    public static SaveEngineSession Open(byte[] bytes) => new(new SAV9ZA(bytes), null);

    /// <summary>Lists <paramref name="names"/> in a table, all off or at 0.</summary>
    public static void Name(EventWorkStorage64<bool> table, params string[] names) => Write(table.Data, names);
    public static void Name(EventWorkStorage64<ulong> table, params string[] names) => Write(table.Data, names);

    private static void Write(Span<byte> table, string[] names)
    {
        for (var i = 0; i < names.Length; i++)
            BinaryPrimitives.WriteUInt64LittleEndian(table[(i * 16)..], FnvHash.HashFnv1a_64(names[i]));
    }
}
