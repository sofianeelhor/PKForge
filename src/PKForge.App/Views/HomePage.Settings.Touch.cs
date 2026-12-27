using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Chrome;
using PKForge.Domain;

namespace PKForge.App.Views;

// Settings and Add games for the fingers: the pages, and what they ask of Home.
public sealed partial class HomePage
{
    // The part the settings open on: the one a new color scheme was chosen in.
    private static SettingsPart _settingsPart = SettingsPart.Games;

    /// <returns>True when the player went back to buttons: their settings take over.</returns>
    private async Task<bool> ShowSettingsTouchAsync()
    {
        var home = new SettingsHome(this);
        var part = _settingsPart;
        _settingsPart = SettingsPart.Games;
        if (await SettingsPage.ShowAsync(_hostGrid, home, part) is not { } then) return false;
        switch (then.Deed)
        {
            case SettingsDeed.OpenFile: LinkFileAsync().Observe("home", ReportError); break;
            case SettingsDeed.Rescan: RescanFromSettingsAsync().Observe("home", ReportError); break;
            case SettingsDeed.RestorePoints: PushRestorePointsAsync().Observe("home", ReportError); break;
            case SettingsDeed.Theme when then.About is ColorTheme theme: await WearAsync(theme); break;
            case SettingsDeed.Handheld:
                AppLog.Info("touch", $"Player set how they play to {PlayStyle.Handheld}");
                TouchMode.Choose(PlayStyle.Handheld);
                return true;
        }
        return false;
    }

    /// <summary>A new color scheme builds another Home: the settings open there again, where the player was.</summary>
    private static async Task WearAsync(ColorTheme theme)
    {
        ColorThemeSetting.Set(theme);
        AppLog.Info("theme", $"Player picked the {theme.Id} color scheme");
        if (Microsoft.Maui.Controls.Application.Current is not App app) return;
        await app.ReloadForThemeAsync();
        if (app.Windows.FirstOrDefault()?.Page is not NavigationPage { RootPage: HomePage home }) return;
        for (var waited = 0; !home._isAppearing && waited < 3000; waited += 50) await Task.Delay(50);
        // Anything opened over the new Home meanwhile comes first.
        if (!home._isAppearing || IPlatformApplication.Current?.Services.GetService<GamepadRouter>()?.IsTop(home) != true) return;
        _settingsPart = SettingsPart.Look;
        await home.ShowSettingsAsync();
    }

    /// <summary>Add games; true once something was linked, or a file is being opened.</summary>
    private async Task<bool> ShowLinkTouchAsync()
    {
        switch (await AddGamesPage.ShowAsync(_hostGrid, LinkEmulatorAsync))
        {
            case null: return false;
            case AddGamesPage.File: LinkFileAsync().Observe("home", ReportError); return true;
            default: return true;
        }
    }

    /// <summary>Asks for the emulator's folder. True as soon as one is linked: its games are read behind it.</summary>
    private async Task<bool> LinkEmulatorAsync(string emulator)
    {
        if (SaidBusy()) return false;
        var link = (emulator switch
        {
            "RetroArch" => _viewModel.AddRetroArchCommand,
            "melonDS" => _viewModel.AddMelonDsCommand,
            "Linkboy" => _viewModel.AddLinkboyCommand,
            "Azahar / Lime3DS" => _viewModel.AddAzaharCommand,
            "Citra MMJ" => _viewModel.AddCitraMmjCommand,
            "Eden" => _viewModel.AddEdenCommand,
            "Peanuts Native" => _viewModel.AddPeanutsNativeCommand,
            "Dolphin" => _viewModel.AddDolphinCommand,
            "DraStic" => _viewModel.AddDraSticCommand,
            "Pizza Boy A (GBA)" => _viewModel.AddPizzaBoyGbaCommand,
            "Pizza Boy C (GB/GBC)" => _viewModel.AddPizzaBoyGbcCommand,
            "My Boy!" => _viewModel.AddMyBoyCommand,
            "My OldBoy!" => _viewModel.AddMyOldBoyCommand,
            "PokeDaisy" => _viewModel.AddPokeDaisyCommand,
            _ => throw new ArgumentOutOfRangeException(nameof(emulator)),
        }).ExecuteAsync(null);
        while (!link.IsCompleted)
        {
            if (_viewModel.IsBusy) return true;
            await Task.WhenAny(link, Task.Delay(100));
        }
        await link;
        return false;
    }

    /// <summary>What the settings see and ask of this page.</summary>
    private sealed class SettingsHome(HomePage page) : ISettingsHome
    {
        private static IServiceProvider Services => IPlatformApplication.Current!.Services;

        public IReadOnlyList<WatchedRoot> Roots => Services.GetRequiredService<IWatchedRootStore>().GetRoots();
        public int Hidden => page._viewModel.HiddenSaves.Count;
        public int ToRelink => AppDataTransfer.ToRelink.Count;
        public (string Name, string Line)? Folder => Mirror?.Folder is { } folder ? (folder.DisplayName, LastSyncLine()) : null;
        public bool HasSecondScreen => SecondScreenMode.UserOff || Services.GetService<ISecondaryDisplayHost>()?.IsAvailable == true;
        public string Version => AboutCard.Version;
        public IMusicPlayer? Music => Services.GetService<IMusicPlayer>();
        public CryService? Cries => Services.GetService<CryService>();
        public TrainerProfileStore Trainers => Services.GetRequiredService<TrainerProfileStore>();

        public async Task<IReadOnlyList<SpritePackDownloader.PackStatus>> PacksAsync() =>
            Services.GetService<SpritePackDownloader>() is { } packs ? await Task.Run(packs.Packs) : [];

        // The same words twice are still said twice: the status only tells when it changes.
        public void Say(string text) => page._toast.Show(text);

        public async Task<bool> DoAsync(SettingsDeed deed, object? about)
        {
            switch (deed)
            {
                case SettingsDeed.Link: return !await page.ShowLinkTouchAsync();
                case SettingsDeed.Relink:
                    var waiting = AppDataTransfer.ToRelink;
                    var choice = await PadMenu.ShowAsync(page._hostGrid, "Folders to link again",
                        $"An Android folder permission stays on the device that gave it. Link these again here:\n{string.Join("\n", waiting.Select(r => $"• {SaveDescriptions.EmulatorName(r.Kind)} · {r.DisplayName}"))}",
                        "Link an emulator", "Forget the list", "Close");
                    if (choice == "Link an emulator") return !await page.ShowLinkTouchAsync();
                    if (choice == "Forget the list") AppDataTransfer.SetToRelink([]);
                    return true;
                case SettingsDeed.Unlink when about is WatchedRoot root: await page.UnlinkAsync([root]); return true;
                case SettingsDeed.UnlinkAll: await page.UnlinkAsync(Roots); return true;
                case SettingsDeed.Folder: return Mirror?.Folder is null ? await Stay(page.ChoosePkforgeFolderAsync)() : await page.ShowPkforgeFolderAsync() || true;
                case SettingsDeed.Hidden: await page.ShowHiddenSavesAsync(); return true;
                case SettingsDeed.Report: await page.ShowScanReportAsync(); return true;
                case SettingsDeed.SecondScreen: await page.ToggleSecondScreenAsync(); return true;
                case SettingsDeed.SpritePacks: await page.ShowSpritePacksAsync(); return true;
                case SettingsDeed.MusicPlace when Music is { } music && about is MusicPlace place: await MusicMenu.PickAsync(page._hostGrid, music, place, Say); return true;
                case SettingsDeed.MusicFiles when Music is { } music: await MusicMenu.FilesAsync(page._hostGrid, music, Say); return true;
                case SettingsDeed.CryDownloads when Cries is { } cries: await CryMenu.DownloadsAsync(page._hostGrid, cries, Say); return true;
                case SettingsDeed.Hardcore: await page.ToggleHardcoreAsync(); return true;
                case SettingsDeed.HaX: await page.ToggleHaXAsync(); return true;
                case SettingsDeed.History: await page.TogglePokemonHistoryAsync(); return true;
                case SettingsDeed.ExportData: await page.ExportAllDataAsync(); return true;
                case SettingsDeed.ImportData: await page.ImportDataAsync(); return true;
                case SettingsDeed.Logs: await page.ShareLogsAsync(); return true;
                case SettingsDeed.Update: await page.CheckForUpdateAsync(automatic: false); return true;
                case SettingsDeed.Quit: await page.QuitAsync(); return true;
                default: return true;
            }
        }
    }

    /// <summary>Unlinks folders and files, once asked; what stood there leaves the shelf.</summary>
    private async Task UnlinkAsync(IReadOnlyList<WatchedRoot> roots)
    {
        if (roots.Count == 0) return;
        var one = roots.Count == 1 ? roots[0] : null;
        var file = one?.Kind == EmulatorKind.LinkedFile;
        var name = one is null ? "" : file ? one.DisplayName : $"{SaveDescriptions.EmulatorName(one.Kind)} · {one.DisplayName}";
        if (!await PadMenu.ConfirmAsync(_hostGrid, one is null ? "Unlink all folders?" : file ? "Forget this file?" : "Unlink this folder?",
            one is null ? "Your files stay on the device." : $"{name}. Your files stay on the device.", one is null ? "Unlink all" : file ? "Forget" : "Unlink")) return;
        var store = IPlatformApplication.Current!.Services.GetRequiredService<IWatchedRootStore>();
        foreach (var root in roots) store.RemoveRoot(root);
        _toast.Show(one is null ? "All folders unlinked." : $"{SaveDescriptions.EmulatorName(one.Kind)} unlinked.");
        // The shelf is read again behind the settings: they wait for nothing.
        _ = _viewModel.RescanCommand.ExecuteAsync(null);
    }
}
