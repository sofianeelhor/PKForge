using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>Add games, for the fingers: the console, its emulators, and what to do in the one chosen, on one page.</summary>
internal sealed class AddGamesPage : TouchOverlay
{
    // The first cut, and the second one right of the emulators.
    private const float Foot = 176, Second = 394;

    /// <param name="Icon">A catalog name, or an asset's.</param>
    /// <param name="Folder">Which folder to choose.</param>
    /// <param name="Note">What else is worth knowing about this one.</param>
    /// <param name="Ports">Its games run without an emulator: they have no save states.</param>
    internal sealed record Emulator(string Name, string Icon, string Folder, string Note = "", string Short = "", bool Ports = false);

    private const string Saves = "The one with your saves, not save states";

    private static readonly Emulator RetroArch = new("RetroArch", "retroarch", Saves);
    private static readonly Emulator Linkboy = new("Linkboy", "linkboy", Saves);
    private static readonly Emulator PokeDaisy = new("PokeDaisy", "storage", "The save folder you chose in its setup", "It can be RetroArch's or mGBA's folder, if PokeDaisy shares it. Its saves are .sav or .srm files.");
    private static readonly Emulator Afterplay = new("Afterplay", "file", "The game's own save, not a save state", "After editing, import the save back into Afterplay.");

    internal static readonly (string Icon, string Name, Emulator[] Emulators)[] Consoles =
    [
        ("platform-gb", "Game Boy / Game Boy Color",
        [
            RetroArch, Linkboy,
            new("Pizza Boy C (GB/GBC)", "pizzaboy", "The one with your .sav files, not save states", "If you link an exported save, import it back into Pizza Boy after editing.", "Pizza Boy"),
            new("My OldBoy!", "platform-gb", "MyOldBoy, or the save path set in My OldBoy!", "MyOldBoy is on the internal storage. Saves are .sav files; save states don't work."),
            PokeDaisy, Afterplay,
        ]),
        ("platform-gba", "Game Boy Advance",
        [
            RetroArch, Linkboy,
            new("Pizza Boy A (GBA)", "pizzaboy", "The one with your .sav files, not save states", "If you link an exported save, import it back into Pizza Boy after editing.", "Pizza Boy"),
            new("My Boy!", "platform-gba", "MyBoy, or the save path set in My Boy!", "MyBoy is on the internal storage. Saves are .sav files; save states (.sgm) don't work."),
            PokeDaisy, Afterplay,
        ]),
        ("platform-ds", "Nintendo DS",
        [
            new("melonDS", "melonds", "The one with your .sav files, not save states", "They're next to your games, unless you set a save folder in melonDS."),
            new("DraStic", "drastic", "Its backup folder, or the DraStic folder", "Saves are .dsv files; save states don't work."),
            RetroArch, PokeDaisy, Afterplay,
        ]),
        ("platform-gc", "GameCube / Wii",
        [
            new("Dolphin", "dolphin", "Dolphin's folder: GC and Wii are in it", "GC, Wii, a region or a card folder work too. For a .raw memory card, first export the game as GCI in Dolphin's Memory Card Manager. For a Wii's data.bin, use Import Wii Save first."),
        ]),
        ("azahar", "Nintendo 3DS",
        [
            new("Azahar / Lime3DS", "azahar", "The user folder you chose in its setup", "sdmc is in it. sdmc, Nintendo 3DS or a folder above work too.", "Azahar"),
            new("Citra MMJ", "azahar", "citra-emu", "Open the Citra MMJ entry in the file picker, or Android/data/org.citra.emu/files. On an older Android it is /citra-emu."),
        ]),
        ("eden", "Nintendo Switch",
        [
            new("Eden", "eden", "Its files root, with its storage in it"),
            new("Peanuts Native", "storage", "The saves folder you set in Peanuts", "No saves folder yet? In Peanuts, open Settings, Library, Add folder, Saves, and pick an empty folder. It copies every game's save there.", "Peanuts", Ports: true),
        ]),
    ];

    /// <summary>Which folder of an emulator to choose, to follow a colon, and what else is worth knowing about it.</summary>
    internal static string FolderOf(string name)
    {
        var (_, _, folder, note, _, _) = Consoles.SelectMany(c => c.Emulators).FirstOrDefault(e => e.Name == name) ?? RetroArch;
        if (folder.StartsWith("The ", StringComparison.Ordinal) || folder.StartsWith("Its ", StringComparison.Ordinal))
            folder = char.ToLowerInvariant(folder[0]) + folder[1..];
        return note.Length > 0 ? $"{folder}. {note}" : $"{folder}.";
    }

    internal static string FolderOf(EmulatorKind kind) => FolderOf(kind switch
    {
        EmulatorKind.Azahar => "Azahar / Lime3DS",
        EmulatorKind.PizzaBoyGba => "Pizza Boy A (GBA)",
        EmulatorKind.PizzaBoyGbc => "Pizza Boy C (GB/GBC)",
        _ => ViewModels.SaveDescriptions.EmulatorName(kind),
    });

    /// <summary>The icon an emulator goes by.</summary>
    internal static string IconOf(EmulatorKind kind) => kind switch
    {
        EmulatorKind.RetroArch => "retroarch",
        EmulatorKind.MelonDS => "melonds",
        EmulatorKind.Linkboy => "linkboy",
        EmulatorKind.Azahar or EmulatorKind.CitraMmj => "azahar",
        EmulatorKind.Eden => "eden",
        EmulatorKind.Dolphin => "dolphin",
        EmulatorKind.DraStic => "drastic",
        EmulatorKind.PizzaBoyGba or EmulatorKind.PizzaBoyGbc => "pizzaboy",
        EmulatorKind.LinkedFile => "file",
        EmulatorKind.MyBoy => "platform-gba",
        EmulatorKind.MyOldBoy => "platform-gb",
        _ => "storage",
    };

    /// <summary>A single file, not a folder.</summary>
    public const string File = "Single save file";

    private readonly Func<string, Task<bool>> _link;
    private readonly TaskCompletionSource<string?> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _console, _emulator;

    private AddGamesPage(Grid host, Func<string, Task<bool>> link) : base(host) => _link = link;

    /// <param name="link">Asks for an emulator's folder over the page; false when none was chosen.</param>
    /// <returns><see cref="File"/> when a file is to be chosen instead, an emulator's name once it is linked, null when the player left.</returns>
    public static Task<string?> ShowAsync(Grid host, Func<string, Task<bool>> link, int console = 0, int emulator = 0)
    {
        var page = new AddGamesPage(host, link) { _console = console, _emulator = emulator };
        page.Open();
        return page._done.Task;
    }

    protected override void Leave() => End(null);

    private void End(string? with)
    {
        if (Closed) return;
        _done.TrySetResult(with);
        Close();
    }

    protected override void Close()
    {
        base.Close();
        _done.TrySetResult(null);
    }

    private void Choose()
    {
        var emulator = Consoles[_console].Emulators[_emulator];
        if (emulator == Afterplay) { End(File); return; }
        _ = RunAsync(async () => { if (await _link(emulator.Name)) End(emulator.Name); });
    }

    protected override void Paint(TouchArt art)
    {
        art.Ground();
        art.Layer("page", (_console, _emulator), b =>
        {
            var s = new LeanSheet(b);
            var (a, t) = (s.A, DialTone.Current);
            s.Ground(Foot, PksmPaint.Mix(LeanSheet.Deep, t.Page, 0.5f));
            s.Ground(Second, LeanSheet.Deep);
            b.Title("Add games", 62, LeanSheet.Q(Foot, 24) - 78);
            s.Parts(Foot, [.. Consoles.Select(c => (c.Icon, c.Name))], _console, i => { (_console, _emulator) = (i, 0); Board.Redraw(); }, 12);

            var emulators = Consoles[_console].Emulators;
            for (var pass = 0; pass < 2; pass++)
                for (var i = 0; i < emulators.Length; i++)
                {
                    var (lit, to) = (i == _emulator, i);
                    if (lit != (pass == 1)) continue;
                    var y0 = MathF.Round(48 + i * 51.5f);
                    s.Shelf(Foot + 14, Second - 11 + (lit ? 17 : 0), y0, y0 + 48, emulators[i].Icon, emulators[i].Name, lit, () => { _emulator = to; Board.Redraw(); });
                }

            var chosen = emulators[_emulator];
            var file = chosen == Afterplay;
            s.Act(MathF.Max(522, s.Width - 278), s.Out, 1, 43, "px_file", File, () => End(File));
            const float x = Second + 20;
            float At(float y) => LeanSheet.Q(x, y);
            var side = MathF.Min(90, s.V(84) + 90 - 50);
            s.Emblem(chosen.Icon, s.Width - 78, 84, t.ColdInk, PksmIcons.IsNative(chosen.Icon) ? side : 64);
            var (name, size) = TouchArt.Sized(chosen.Name, s.Width - 78 - side / 2 - 10 - At(84));
            a.Text(name, At(84), s.V(84), t.Rim, size, shade: t.Shade);

            var close = chosen.Short.Length > 0 ? chosen.Short : chosen.Name;
            (string Word, float Y)[] steps = [("Save in the game", 128), (file ? "Export the save in Afterplay" : $"Close {close}", 170)];
            for (var i = 0; i < steps.Length; i++)
            {
                var y = steps[i].Y;
                a.Text($"{i + 1}", At(y) + 10, s.V(y), t.Edge, 36, SKTextAlign.Center, t.Shade);
                var (word, tall) = TouchArt.Sized(steps[i].Word, s.Width - 10 - At(y) - 34);
                a.Text(word, At(y) + 34, s.V(y) + 1, t.Rim, tall, shade: t.Shade);
            }
            var tell = chosen.Ports ? chosen.Note : (chosen.Note + (file ? "" : " If Android hides the folder, export the save and use Single save file.") + " After editing, start the game normally: a save state would undo it.").Trim();
            var top = s.V(201);
            var lines = TouchArt.Words(tell, s.Width - 12 - At(201) - 34, 5);
            for (var i = 0; i < lines.Count; i++) a.Text(lines[i], At(201) + 24, top + i * 14, TouchArt.Soft, shade: t.Shade);

            s.Plate(x - 6, s.Out, 268, 351, TouchLook.Lit, Choose);
            const float m = 309.5f;
            a.Text("3", At(m) + 16, s.V(m), t.Ink, 36, SKTextAlign.Center, SaveDial.Under);
            s.Emblem(file ? "px_file" : "art_folder", At(m) + 60, m, t.Ink);
            a.Text(file ? "Choose file" : "Choose folder", At(m) + 88, s.V(m) - 9, t.Ink, 24, shade: SaveDial.Under);
            a.Text(ChipArt.Fit(chosen.Folder, s.Width - 8 - At(m) - 88), At(m) + 88, s.V(m) + 17, t.Light ? t.Ink : t.ColdInk, shade: SaveDial.Under);
        });
        art.Back(Leave);
    }
}
