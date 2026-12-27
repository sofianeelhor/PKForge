using Android.Content.PM;
using Android.Graphics;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Android;

namespace PKForge.App.Services;

/// <summary>
/// An emulator PKForge reads: its name, the consoles it is for, the folder to choose for it, and the
/// packages it is installed as (each one is also named in the manifest, or Android says it isn't there).
/// </summary>
/// <param name="Kind">Null when it is linked by one file.</param>
internal sealed record EmulatorEntry(string Name, string Consoles, EmulatorKind? Kind, string? Folder, params string[] Packages)
{
    /// <summary>What to choose for it, said by the setup's voice.</summary>
    public string Hint => (Folder, Packages.Length) switch
    {
        ({ } folder, _) => $"For {Name}, pick {folder}.",
        (null, > 0) => $"For {Name}, pick one save file.",
        _ => "Pick a save file of any game.",
    };
}

/// <summary>Every emulator PKForge reads, those on this device first.</summary>
internal static class InstalledEmulators
{
    private const int Side = 96;

    public static readonly EmulatorEntry File = new("One save file", "Any game", null, null);

    private static readonly EmulatorEntry[] Known =
    [
        new("RetroArch", "GB, GBC, GBA, DS", EmulatorKind.RetroArch, "its saves folder", "com.retroarch", "com.retroarch.aarch64", "com.retroarch.ra32"),
        new("melonDS", "DS", EmulatorKind.MelonDS, "your .sav folder", "me.magnum.melonds", "me.magnum.melonds.nightly"),
        new("DraStic", "DS", EmulatorKind.DraStic, "its backup folder", "com.dsemu.drastic"),
        new("Linkboy", "GB, GBC, GBA", EmulatorKind.Linkboy, "its saves folder"),
        new("Pizza Boy A", "GBA", EmulatorKind.PizzaBoyGba, "your .sav folder", "it.dbtecno.pizzaboygba", "it.dbtecno.pizzaboygbapro"),
        new("Pizza Boy C", "GB, GBC", EmulatorKind.PizzaBoyGbc, "your .sav folder", "it.dbtecno.pizzaboy", "it.dbtecno.pizzaboypro"),
        new("My Boy!", "GBA", EmulatorKind.MyBoy, "the MyBoy folder", "com.fastemulator.gba", "com.fastemulator.gbafree"),
        new("My OldBoy!", "GB, GBC", EmulatorKind.MyOldBoy, "the MyOldBoy folder", "com.fastemulator.gbc", "com.fastemulator.gbcfree"),
        new("Dolphin", "GameCube, Wii", EmulatorKind.Dolphin, "the folder with GC and Wii", "org.dolphinemu.dolphinemu"),
        new("Azahar", "3DS", EmulatorKind.Azahar, "its user folder", "org.azahar_emu.azahar", "io.github.lime3ds.android"),
        new("Citra MMJ", "3DS", EmulatorKind.CitraMmj, "the citra-emu folder", "org.citra.emu"),
        new("Eden", "Switch", EmulatorKind.Eden, "its files folder", "dev.eden.eden_emulator"),
        new("Peanuts Native", "Switch", EmulatorKind.PeanutsNative, "the saves folder you set in its Library", "dev.nxnative.android.peanuts"),
        new("PokeDaisy", "GB, GBC, GBA, DS", EmulatorKind.PokeDaisy, "its saves folder"),
        new("Afterplay", "GB, GBC, GBA, DS", null, null, "io.afterplay.app"),
    ];

    /// <summary>The emulators in the order to offer them, each with its launcher icon when it is installed; a single file comes last.</summary>
    public static IReadOnlyList<(EmulatorEntry Entry, SKImage? Icon)> Read()
    {
        var found = Known.Select(entry => (Entry: entry, Icon: entry.Packages.Select(IconOf).FirstOrDefault(icon => icon is not null))).ToList();
        return [.. found.Where(e => e.Icon is not null), .. found.Where(e => e.Icon is null), (File, null)];
    }

    /// <summary>The same, before the device was asked.</summary>
    public static IReadOnlyList<(EmulatorEntry Entry, SKImage? Icon)> Unasked => [.. Known.Append(File).Select(entry => (entry, (SKImage?)null))];

    private static SKImage? IconOf(string package)
    {
        try
        {
            if (Android.App.Application.Context.PackageManager?.GetApplicationIcon(package) is not { } icon) return null;
            using var bitmap = Bitmap.CreateBitmap(Side, Side, Bitmap.Config.Argb8888!);
            using var canvas = new Canvas(bitmap);
            icon.SetBounds(0, 0, Side, Side);
            icon.Draw(canvas);
            return bitmap.ToSKImage();
        }
        catch (PackageManager.NameNotFoundException) { return null; }
        catch (Java.Lang.Exception error)
        {
            AppLog.Warn("setup", $"The icon of {package} could not be read: {error.Message}");
            return null;
        }
    }
}
