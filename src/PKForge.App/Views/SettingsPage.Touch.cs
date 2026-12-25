using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>What the settings ask of Home: whatever needs its games, its folders or its place under them.</summary>
internal enum SettingsDeed
{
    Link, OpenFile, Relink, Unlink, UnlinkAll, Folder, Rescan, Hidden, Report,
    Handheld, Theme, SecondScreen, SpritePacks,
    MusicPlace, MusicFiles, CryDownloads,
    RestorePoints, Hardcore, HaX, History, ExportData, ImportData,
    Quit, Logs, Update,
}

/// <summary>Home, as its settings see it.</summary>
internal interface ISettingsHome
{
    IReadOnlyList<WatchedRoot> Roots { get; }
    int Hidden { get; }
    int ToRelink { get; }
    /// <summary>The folder that mirrors PKForge's data, and how its last sync went; null when none is chosen.</summary>
    (string Name, string Line)? Folder { get; }
    bool HasSecondScreen { get; }
    string Version { get; }
    IMusicPlayer? Music { get; }
    CryService? Cries { get; }
    TrainerProfileStore Trainers { get; }
    Task<IReadOnlyList<SpritePackDownloader.PackStatus>> PacksAsync();
    void Say(string text);
    /// <summary>Does it over the settings. False: they close behind it.</summary>
    Task<bool> DoAsync(SettingsDeed deed, object? about);
}

internal enum SettingsPart { Games, Look, Sound, Editing, Widgets, Help }

/// <summary>Settings for the fingers: six parts at the left of the cut, all a part holds at its right.</summary>
internal sealed partial class SettingsPage : TouchOverlay
{
    // Where the cut is, and where a part's plates begin beside it.
    private const float Foot = 146, X = Foot + 14;

    private static readonly (string Icon, string Name)[] Parts =
        [("px_game", "Games"), ("px_palette", "Look"), ("art_music", "Sound"), ("art_edit", "Editing"), ("art_park", "Widgets"), ("art_info", "Help")];

    private readonly ISettingsHome _home;
    private readonly TaskCompletionSource<(SettingsDeed Deed, object? About)?> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private SettingsPart _part;
    private WidgetSheet? _widgets;
    private int _version;

    private SettingsPage(Grid host, ISettingsHome home, SettingsPart part) : base(host)
    {
        (_home, _part) = (home, part);
        Board.Swiped = way => Turn((int)_part + way);
    }

    /// <returns>What is left to do once the settings are gone; null when they were only left.</returns>
    public static Task<(SettingsDeed Deed, object? About)?> ShowAsync(Grid host, ISettingsHome home, SettingsPart part)
    {
        var page = new SettingsPage(host, home, part);
        page.Open();
        page.Entered();
        return page._done.Task;
    }

    private void Turn(int part)
    {
        if (part < 0 || part >= Parts.Length || part == (int)_part) return;
        _part = (SettingsPart)part;
        _version++;
        MenuSounds.Play(MenuSound.Cursor);
        Entered();
        Board.Redraw();
    }

    private void Entered()
    {
        if (_part == SettingsPart.Look) _ = CountPacksAsync();
        if (_part == SettingsPart.Widgets) (_widgets ??= new WidgetSheet(Host, HomeWidgetTab.Pokepark, Board.Redraw, RunAsync, Leaves)).Wake();
        else _widgets?.Rest();
    }

    protected override void Leave() => End(null);

    protected override void Close()
    {
        if (Closed) return;
        base.Close();
        _widgets?.Free();
        _done.TrySetResult(null);
    }

    private void End((SettingsDeed, object?)? then)
    {
        if (Closed) return;
        // Told before the page goes, which answers for whoever only left.
        _done.TrySetResult(then);
        Close();
    }

    // A widget's own page was asked for: the settings are in its way.
    private void Leaves() => End(null);

    protected override void Refresh()
    {
        _version++;
        base.Refresh();
    }

    /// <summary>A setting changed under the finger: what shows it is painted again.</summary>
    private void Set(Action change)
    {
        change();
        Refresh();
    }

    /// <summary>Done over the settings, which stay unless it led elsewhere.</summary>
    private Action Do(SettingsDeed deed, object? about = null) => () => _ = RunAsync(async () =>
    {
        if (!await _home.DoAsync(deed, about)) End(null);
    });

    /// <summary>Done once the settings are gone.</summary>
    private Action Then(SettingsDeed deed, object? about = null) => () => End((deed, about));

    // Up, up, down, down, left, right, left, right, B, A on this page, or the drawing touched seven times.
    private static readonly PadButton[] Code = [PadButton.Up, PadButton.Up, PadButton.Down, PadButton.Down,
        PadButton.Left, PadButton.Right, PadButton.Left, PadButton.Right, PadButton.B, PadButton.A];
    private int _entered, _touched;

    private bool Coded(PadButton button)
    {
        _entered = button == Code[_entered] ? _entered + 1 : button != PadButton.Up ? 0 : _entered == 2 ? 2 : 1;
        if (_entered < Code.Length) return _entered >= Code.Length - 1;
        _entered = 0;
        _ = BadAppleEgg.PlayAsync(Host);
        return true;
    }

    protected override bool Pressed(PadButton button)
    {
        if (_part == SettingsPart.Help && Coded(button)) return true;
        if (button is not (PadButton.L or PadButton.R)) return false;
        Turn((int)_part + (button == PadButton.L ? -1 : 1));
        return true;
    }

    // ── The page ───────────────────────────────────────────────────────────

    protected override void Paint(TouchArt a)
    {
        a.Ground();
        a.Layer("side", _part, b =>
        {
            var s = new LeanSheet(b);
            s.Ground(Foot, LeanSheet.Deep);
            b.Title("Settings", 62, LeanSheet.Q(Foot, 24) - 78);
            s.Parts(Foot, Parts, (int)_part, Turn);
        });
        if (_part == SettingsPart.Widgets) _widgets?.Paint(a, X, true);
        else a.Layer("body", (_part, _version), b =>
        {
            var s = new LeanSheet(b);
            switch (_part)
            {
                case SettingsPart.Games: Games(s); break;
                case SettingsPart.Look: Look(s); break;
                case SettingsPart.Sound: Sound(s); break;
                case SettingsPart.Editing: Editing(s); break;
                case SettingsPart.Help: Help(s); break;
            }
        });
        if (_part == SettingsPart.Sound) Volumes(a);
        if (_part == SettingsPart.Games) Linked(a);
        a.Back(Leave);
    }

    // ── Editing ────────────────────────────────────────────────────────────

    private void Editing(LeanSheet s)
    {
        var (a, art, t) = (s.A, s.Art, DialTone.Current);
        s.Act(X, s.Out, 4, 47, "art_reset", "Restore points", Then(SettingsDeed.RestorePoints), large: true);
        TouchArt.Chevron(a, s.Width - 20, s.V(25.5f), 1, t.ColdInk, single: true);
        var tell = "Undo a change to a save.";
        a.Text(tell, s.Width - 34, s.V(25.5f) + 1, t.ColdInk, align: SKTextAlign.Right, shade: t.Shade);

        (string Icon, string One, string Two, bool On, string Why, SettingsDeed Deed)[] modes =
        [
            ("px_hardcore", "Hardcore", "mode", HardcoreMode.IsOn, "No edits, new Pokémon or copies.", SettingsDeed.Hardcore),
            ("px_hax", "HaX", "mode", HaXMode.IsOn, "Allows illegal options.", SettingsDeed.HaX),
            ("px_generation", "Pokémon", "History", PokemonHistorySetting.IsOn, "A Pokémon back from an older game regains what it lost there.", SettingsDeed.History),
        ];
        const float y0 = 50, y1 = 172;
        var wide = (s.End((y0 + y1) / 2) - X) / 3;
        for (var i = 0; i < 3; i++)
        {
            var m = modes[i];
            var (x0, x1) = (X + i * wide, i < 2 ? X + (i + 1) * wide - 3 : s.Out);
            s.Plate(x0, x1, y0, y1, TouchLook.Cold, Do(m.Deed));
            s.Emblem(m.Icon, LeanSheet.Q(x0, y0 + 29) + 28, y0 + 31, t.ColdInk);
            foreach (var (word, y) in ((string, float)[])[(m.One, y0 + 18), (m.Two, y0 + 42)])
                a.Text(word, LeanSheet.Q(x0, y0 + 29) + 55, s.V(y) + 1, t.ColdInk, 24, shade: t.Shade);
            var (left, right) = s.Seen(x0, x1, y0 + 78);
            var lines = TouchArt.Words(m.Why, right - left - 30, 4);
            for (var j = 0; j < lines.Count; j++)
            {
                var y = s.V(y0 + 66) + j * 14;
                a.Text(lines[j], LeanSheet.Q(x0, y0 + 66) - j * 14 / 3f + 14, y, TouchArt.Soft, shade: t.Shade);
            }
            art.Chip(s.Seen(x0, x1, y1 - 15).Right - 8, s.V(y1 - 15), m.On);
        }

        a.Text("New Pokémon", LeanSheet.Q(X, 189) + 8, s.V(188), t.Rim, 24, shade: t.Shade);
        var trainers = _home.Trainers;
        var half = X + (s.End(225) - X) / 2;
        s.Act(X, half - 3, 204, 246, "art_card", "Obey trainer", () => Set(() => trainers.SetUseCurrentTrainerForGeneration(!trainers.UseCurrentTrainerForGeneration)),
            "Owned by the save's trainer.", on: trainers.UseCurrentTrainerForGeneration);
        s.Act(half, s.Out, 204, 246, "art_achievements", "Get ribbons", () => Set(() => trainers.SetAddRibbonsToGenerated(!trainers.AddRibbonsToGenerated)),
            "Event Pokémon keep their own.", on: trainers.AddRibbonsToGenerated);
        s.Row(X, 249, 293, "IVs", "art_stats");
        GeneratedIvMode[] ivs = [GeneratedIvMode.Perfect, GeneratedIvMode.Random, GeneratedIvMode.LegalMinimum];
        s.Values(X + 86, s.Out, 250, 292, [.. ivs.Select(TrainerProfileStore.IvLabel)], Array.IndexOf(ivs, trainers.GeneratedIvs), i => Set(() => trainers.SetGeneratedIvs(ivs[i])));

        half = X + (s.End(328) - X) / 2;
        s.Act(X, half - 3, 304, 352, "art_export", "Export all PKForge data", Do(SettingsDeed.ExportData), "One .zip, for another device.", iconScale: 2);
        s.Act(half, s.Out, 304, 352, "px_import", "Import PKForge data", Do(SettingsDeed.ImportData), "Added to what is here.", iconScale: 2);
    }

    // ── Help ───────────────────────────────────────────────────────────────

    private void Help(LeanSheet s)
    {
        var (a, t) = (s.A, DialTone.Current);
        a.Plate(s.Para(X - 6, X + 210, -4, 234), DialPlate.Flat(t.Light ? t.ColdTop : PksmPaint.Mix(t.Panel, t.ColdTop, 0.6f)));
        if (AboutCard.Drawing() is { } logo)
        {
            var u = a.Page.Unit;
            var side = MathF.Max(1, MathF.Floor(MathF.Min(180, s.V(190)) * u / logo.Height)) * logo.Height / u;
            var wide = side * logo.Width / logo.Height;
            a.Canvas.DrawImage(logo, SKRect.Create(MathF.Round((LeanSheet.Q(X - 6, 104) + 108 - wide / 2) * u) / u, MathF.Round((s.V(104) - side / 2) * u) / u, wide, side), ChipArt.Nearest);
        }
        s.Art.Hit(s.Para(X, X + 210, 4, 200), () =>
        {
            if (++_touched < 7) return;
            _touched = 0;
            _ = BadAppleEgg.PlayAsync(Host);
        });
        a.Text(AboutCard.Site, LeanSheet.Q(X - 6, 214) + 11, s.V(214), t.ColdInk, shade: t.Shade);

        float At(float y) => LeanSheet.Q(X + 226, y);
        a.Text("PKForge", At(36), s.V(36), t.Rim, 48, shade: t.Shade);
        var version = _home.Version;
        var room = s.Width - 10 - At(36) - ChipArt.Measure("PKForge", 48) - 12;
        var (told, size) = TouchArt.Sized(version, room);
        a.Text(told, s.Width - 10, s.V(42), t.ColdInk, size, SKTextAlign.Right, t.Shade);
        a.Text(AboutCard.Tagline, At(72), s.V(73), t.ColdInk, shade: t.Shade);
        for (var i = 0; i < AboutCard.People.Count; i++)
        {
            var (what, who) = AboutCard.People[i];
            var y = 90 + i * 26;
            s.Plate(X + 218, s.Out, y, y + 24, TouchLook.Read, null, LeanSheet.Bed with { Line = null, Width = 0 });
            a.Text(what, LeanSheet.Q(X + 218, y + 12) + 16, s.V(y + 12) + 1, TouchArt.Soft, shade: t.Shade);
            a.Text(who, LeanSheet.Q(X + 218, y + 12) + 92, s.V(y + 12) + 1, t.Rim, shade: t.Shade);
        }
        for (var i = 0; i < AboutCard.Credits.Count; i++) a.Text(AboutCard.Credits[i], At(206 + i * 17), s.V(206 + i * 17), t.ColdInk, shade: t.Shade);

        (string Icon, string Word, string Small, Action Act)[] ends =
        [
            ("art_quit", "Quit PKForge", "", Do(SettingsDeed.Quit)),
            ("art_export", "Share logs", "To send us after a problem.", Do(SettingsDeed.Logs)),
            ("px_update", "Check for update", "", Do(SettingsDeed.Update)),
        ];
        var spare = MathF.Max(0, s.Width - 800) / 3;
        float[] xs = [X, X + 190 + spare, X + 386 + spare * 2, s.Out];
        for (var i = 0; i < 3; i++)
        {
            var look = i == 2 ? TouchLook.Lit : TouchLook.Cold;
            var x1 = xs[i + 1] - (i < 2 ? 3 : 0);
            var x0 = xs[i];
            s.Plate(x0, x1, 244, 346, look, ends[i].Act);
            float Middle(float y) { var (l, r) = s.Seen(x0, x1, y); return (l + r) / 2; }
            var ink = TouchArt.InkOf(look);
            s.Emblem(ends[i].Icon, Middle(274), 274, ink);
            a.Text(ends[i].Word, Middle(307), s.V(307), ink, 24, SKTextAlign.Center, LeanSheet.Shade(look));
            a.Text(ends[i].Small, Middle(331), s.V(331), ink, align: SKTextAlign.Center, shade: LeanSheet.Shade(look));
        }
    }
}
