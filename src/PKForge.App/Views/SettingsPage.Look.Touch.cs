using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

// Settings › Look and Settings › Sound: every value in sight, one touch takes one.
internal sealed partial class SettingsPage
{
    private IReadOnlyList<SpritePackDownloader.PackStatus> _packs = [];

    private async Task CountPacksAsync()
    {
        _packs = await _home.PacksAsync();
        if (!Closed) Refresh();
    }

    private static readonly StoragePaint.WallpaperStyle[] Backgrounds =
        [StoragePaint.WallpaperStyle.Original, StoragePaint.WallpaperStyle.Duotone, StoragePaint.WallpaperStyle.Horizon, StoragePaint.WallpaperStyle.Veiled, StoragePaint.WallpaperStyle.Blue];

    private void Look(LeanSheet s)
    {
        var (a, t) = (s.A, DialTone.Current);
        const float v = X + 158, tall = 44;
        s.Row(X, 6, 68, "How do you play?", "emu_linkboy");
        s.Values(v - 20, s.Out, 7, 67, ["Handheld", "Phone or tablet"], 1, _ => End((SettingsDeed.Handheld, null)), 24);

        s.Row(X, 72, 72 + tall, "Color scheme", "px_palette", ColorTheme.Current.Name);
        Schemes(s, v, 73, 71 + tall);

        float Y(int i) => 72 + i * 48;
        s.Row(X, Y(1), Y(1) + tall, "Box background", "art_boxes");
        s.Values(v, s.Out, Y(1) + 1, Y(1) + tall - 1, [.. Backgrounds.Select(b => b == StoragePaint.WallpaperStyle.Blue ? "Same as colors" : BoxBackground.Name(b))],
            Array.IndexOf(Backgrounds, BoxBackground.Style), i => Set(() => BoxBackground.Set(Backgrounds[i])));

        s.Row(X, Y(2), Y(2) + tall, "Style", "px_fashion");
        var second = _home.HasSecondScreen;
        s.Values(v, second ? v + 176 : s.Out, Y(2) + 1, Y(2) + tall - 1, ["Pixel", "Smooth"], PixelLookSetting.On ? 0 : 1, i => Set(() => Style(i == 0)));
        if (second)
            s.Act(v + 179, s.Out, Y(2) + 1, Y(2) + tall - 1, "px_compact", "Second screen", Do(SettingsDeed.SecondScreen), "Off frees it for apps", on: !SecondScreenMode.UserOff);

        s.Row(X, Y(3), Y(3) + tall, "Animations", "gi_play");
        MotionLevel[] levels = [MotionLevel.Full, MotionLevel.Reduced, MotionLevel.Off];
        s.Values(v, s.Out, Y(3) + 1, Y(3) + tall - 1, [.. levels.Select(MotionSetting.Name)], Array.IndexOf(levels, MotionSetting.Level), i => Set(() =>
        {
            MotionSetting.Level = levels[i];
            AppLog.Info("motion", $"Player set animations to {MotionSetting.Name(levels[i])}");
        }));

        s.Row(X, Y(4), Y(4) + tall, "UI scale", "px_compact");
        var scales = UiScaleSetting.Choices;
        s.Values(v, s.Out, Y(4) + 1, Y(4) + tall - 1, [.. scales.Select(UiScaleSetting.Name)], Array.IndexOf(scales, UiScaleSetting.Percent), i => Set(() => Scale(scales[i])));

        s.Row(X, Y(5), Y(5) + tall, "Sprite packs", "px_download");
        if (_packs.Count == 0) return;
        var wide = (s.End(Y(5) + tall / 2) - v) / _packs.Count;
        for (var i = 0; i < _packs.Count; i++)
        {
            var pack = _packs[i];
            s.Act(v + i * wide, i == _packs.Count - 1 ? s.Out : v + (i + 1) * wide - 3, Y(5) + 1, Y(5) + tall - 1, pack.Installed ? "art_legal" : "px_download",
                pack.Name, Do(SettingsDeed.SpritePacks, pack.Name),
                pack.Installed ? "Downloaded" : $"~{Math.Max(1, pack.Bytes >> 20)} MB");
        }
    }

    /// <summary>The color schemes themselves, in their three tones; today's first, then as many as fit, then all of them.</summary>
    private void Schemes(LeanSheet s, float x, float y0, float y1)
    {
        var (a, t) = (s.A, DialTone.Current);
        const float wide = 43;
        var room = (int)((s.End((y0 + y1) / 2) - 74 - x) / (wide + 3));
        var open = ColorThemes.All.Where(RewardGate.IsUnlocked).ToList();
        var shown = open.Take(room).ToList();
        if (shown.All(c => c.Id != ColorTheme.Current.Id)) shown = [.. open.Take(room - 1), ColorTheme.Current];
        foreach (var scheme in shown)
        {
            SKColor[] tones = [scheme.Deck, scheme.Blue, scheme.Cyan];
            for (var k = 0; k < 3; k++) a.Plate(s.Para(x + wide * k / 3, x + wide * (k + 1) / 3 + (k < 2 ? 0.4f : 0), y0, y1), DialPlate.Flat(tones[k]));
            var now = scheme.Id == ColorTheme.Current.Id;
            var shape = s.Para(x, x + wide, y0, y1);
            using (var edge = DialArt.Path(shape)) a.Outline(edge, now ? t.Rim : t.Line, now ? 2.5f : 1);
            s.Art.Hit(shape, now ? null : Then(SettingsDeed.Theme, scheme));
            x += wide + 3;
        }
        s.Plate(x, s.Out, y0, y1, TouchLook.Cold, () => _ = RunAsync(async () =>
        {
            if (await ThemePicker.ShowAsync(Host) is { } theme && theme.Id != ColorTheme.Current.Id && RewardGate.IsUnlocked(theme)) End((SettingsDeed.Theme, theme));
        }));
        var (left, right) = s.Seen(x, s.Out, (y0 + y1) / 2);
        a.Text("All", (left + right) / 2, s.V((y0 + y1) / 2) + 1, t.ColdInk, align: SKTextAlign.Center, shade: t.Shade);
    }

    private void Style(bool pixel)
    {
        PixelLookSetting.On = pixel;
        AppLog.Info("look", $"Player set the style to {(pixel ? "pixel" : "smooth")}");
        _home.Say("Menus change when PKForge starts again.");
        Board.Free();
    }

    private void Scale(int percent)
    {
        UiScaleSetting.Percent = percent;
        if (Host.Window is { } window) UiScaleSetting.ApplyToPainters(window.Width, window.Height);
        AppLog.Info("scale", $"Player set the UI scale to {UiScaleSetting.Name(percent)}");
        if (UiScaleSetting.LayoutFactor != UiScaleSetting.AppliedLayoutFactor) _home.Say("Menus change size when PKForge starts again.");
        Board.Free();
    }

    // ── Sound ──────────────────────────────────────────────────────────────

    private const float SoundTall = 45;

    private void Sound(LeanSheet s)
    {
        void Head(string word, float y) => s.A.Text(word, LeanSheet.Q(X, y + SoundTall / 2) + 8, s.V(y + SoundTall / 2) + 1, DialTone.Current.Rim, 24, shade: DialTone.Current.Shade);
        float Third(float y) => (s.End(y + SoundTall / 2) - X) / 3;

        if (_home.Music is { } music)
        {
            Head("Music", 6);
            s.Act(X + 82, X + 169, 6, 6 + SoundTall, music.IsOn ? "gi_pause" : "gi_play", music.IsOn ? "Pause" : "Play", () => Set(() =>
            {
                if (music.IsOn) music.Pause(); else music.Play();
                if (_home.Music is Platforms.Android.MusicPlayer { LastError: { } error }) _home.Say(error);
            }));
            s.Act(X + 172, X + 247, 6, 6 + SoundTall, "gi_skip", "Skip", music.CanSkip ? () => Set(music.Skip) : null);
            for (var i = 0; i < MusicMenu.Places.Length; i++)
            {
                var (place, name, _) = MusicMenu.Places[i];
                var (y, column) = (54 + i / 3 * 48, i % 3);
                var w = Third(y);
                s.Act(X + column * w, column < 2 ? X + (column + 1) * w - 3 : s.Out, y, y + SoundTall, place switch
                {
                    MusicPlace.ParkDay or MusicPlace.ParkNight => "art_park", MusicPlace.Boxes => "art_boxes", MusicPlace.Bank => "art_bank", _ => "art_music",
                }, name, Do(SettingsDeed.MusicPlace, place), MusicPlaces.Describe(place, music.SourceFor(place), music.Library));
            }
            var third = Third(150);
            s.Values(X, X + third - 3, 150, 150 + SoundTall, ["In order", "Shuffle"], (int)music.Order, i => Set(() => music.SetOrder((MusicOrder)i)));
            s.Act(X + third, X + 2 * third - 3, 150, 150 + SoundTall, null, "Autostart", () => Set(() => music.SetAutostart(!music.Autostart)), "When PKForge opens", on: music.Autostart);
            var files = music.Library.Count;
            s.Act(X + 2 * third, s.Out, 150, 150 + SoundTall, "art_folder", files > 0 ? $"Music files ({files})" : "Add music files", Do(SettingsDeed.MusicFiles));
        }

        if (_home.Cries is { } cries)
        {
            Head("Cries", 206);
            var y = 206f;
            s.Plate(X + 82, X + 140, y, y + SoundTall, TouchLook.Cold, () => Set(() =>
            {
                cries.Enabled = !cries.Enabled;
                if (!cries.Enabled) cries.Stop();
            }));
            s.Art.Chip(LeanSheet.Q(X + 111, y + SoundTall / 2) + 21, s.V(y + SoundTall / 2), cries.Enabled);
            s.Act(X + 143, X + 256, y, y + SoundTall, "gi_play", "Hear a cry", cries.Enabled ? () => cries.Play(Random.Shared.Next(1, PokemonCries.LatestSpecies + 1), 0, 0) : null);
            var w = Third(254);
            CryStyle[] styles = [CryStyle.Auto, CryStyle.Latest, CryStyle.Legacy];
            s.Values(X, X + w * 1.12f - 3, 254, 254 + SoundTall, ["By game", "Latest", "Legacy"], Array.IndexOf(styles, cries.Style), i => Set(() => cries.Style = styles[i]));
            s.Act(X + w * 1.12f, X + 2.24f * w - 3, 254, 254 + SoundTall, null, "While browsing", () => Set(() => cries.WhileBrowsing = !cries.WhileBrowsing), "When you touch one", on: cries.WhileBrowsing);
            s.Act(X + 2.24f * w, s.Out, 254, 254 + SoundTall, "px_download", "Downloads", Do(SettingsDeed.CryDownloads), "Latest, legacy");
        }

        var last = Third(309);
        s.Act(X, X + last - 3, 309, 309 + SoundTall, null, "Menu sounds", () => Set(() => MenuSounds.IsOn = !MenuSounds.IsOn), on: MenuSounds.IsOn);
        s.Act(X + last, X + 2 * last - 3, 309, 309 + SoundTall, null, "Achievement sound", () => Heard(GameSound.Achievement), on: GameSound.Achievement.IsOn);
        s.Act(X + 2 * last, s.Out, 309, 309 + SoundTall, null, "Evolution sound", () => Heard(GameSound.Evolution), on: GameSound.Evolution.IsOn);
    }

    /// <summary>Turning it on plays it once: the player hears what they chose.</summary>
    private void Heard(GameSound sound) => Set(() =>
    {
        sound.IsOn = !sound.IsOn;
        _ = sound.PlayAsync();
    });

    private StepsGrip? _musicGrip, _cryGrip;

    /// <summary>How loud the music and the cries are: the finger slides over the steps, and hears them.</summary>
    private void Volumes(TouchArt a)
    {
        if (_home.Music is { } music)
            Loud(a, 6, music.Volume, false, _musicGrip ??= new(() => MusicPlaces.StepVolume(music.Volume, 0), step => { music.SetVolume(step); Board.Redraw(); }));
        if (_home.Cries is { } cries)
            Loud(a, 206, cries.Volume, !cries.Enabled, _cryGrip ??= new(() => MusicPlaces.StepVolume(cries.Volume, 0), step =>
            {
                cries.Volume = step;
                if (cries.Enabled) cries.PlaySettled(25, 0, 0);
                Board.Redraw();
            }));
    }

    private static void Loud(TouchArt a, float y, int volume, bool rest, StepsGrip grip)
    {
        var s = new LeanSheet(a);
        var (x0, x1, y1) = (X + 276, s.End(y + SoundTall / 2) - 48, y + SoundTall);
        s.Steps(x0, x1, y, y1, MusicPlaces.StepVolume(volume, 0), rest);
        a.A.Text($"{volume}", s.Width - 10, s.V(y + SoundTall / 2) + 1, rest ? DialTone.Current.Faint : DialTone.Current.Rim, 24, SKTextAlign.Right, DialTone.Current.Shade);
        var spread = a.P.Height / 360;
        grip.Room = v => (LeanSheet.Q(x0, v / spread), LeanSheet.Q(x1, v / spread));
        // A touch sets it where it falls: past the first step's left, silence.
        a.Grip([.. s.Para(x0 - 18, s.Out, y - 2, y1 + 2)], grip);
        for (var i = 0; i <= 10; i++)
        {
            var step = i * 10;
            var pitch = (x1 - x0) / 10;
            a.Hit(s.Para(i == 0 ? x0 - 18 : x0 + (i - 1) * pitch, i == 0 ? x0 : i == 10 ? s.Width : x0 + i * pitch, y - 2, y1 + 2), () => grip.Set(step));
        }
    }
}
