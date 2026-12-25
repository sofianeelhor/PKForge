using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>A gift chosen on Home, and the save it is to be received in.</summary>
internal sealed record GiftDelivery(WonderCardEntry Gift, DetectedSave Save);

/// <summary>Mystery Gift with no save open: every generation's gifts, sent to one of the games, to the Bank or to a file.</summary>
internal sealed partial class MysteryGiftPage
{
    private GiftDelivery? _delivery;
    private WonderCardEntry? _find;
    private bool FromHome => _door == GiftDoor.Home;

    /// <summary>Browses the gifts from Home; answers with the one to receive in a game, or null.</summary>
    public static async Task<GiftDelivery?> BrowseAsync(Grid host, BoxBrowserViewModel viewModel)
    {
        var services = IPlatformApplication.Current?.Services;
        if (services?.GetService<IEventDatabaseService>() is not { } service || services.GetService<ISaveEngine>() is not { } engine) return null;
        // Stands for a save where the page needs one; nothing is ever received in it.
        using var nobody = engine.OpenBlankSession(5);
        var loading = LoadingOverlay.Show(host, "Mystery Gift", "Unrolling the ribbon…");
        MysteryGiftPage page;
        try
        {
            page = new MysteryGiftPage(host, viewModel, nobody, service, services, null, () => { }, GiftDoor.Home);
            await Task.Run(page.LoadAsync);
        }
        finally { loading.Close(); }
        await page.RunAsync();
        // Its cards may still be being read with that stand-in.
        await page._rest;
        return page._delivery;
    }

    private static IReadOnlyList<DetectedSave> TakersOf(WonderCardEntry e) =>
        SaveTargets.LiveFirst((IPlatformApplication.Current?.Services.GetService<SavePickerViewModel>()?.Saves ?? [])
            .Where(s => GiftTargets.Takes(s, e.Gift.Details?.Format, e.Gift.Generation)));

    private static string TakersLine(WonderCardEntry e) => TakersOf(e).Count switch
    {
        0 => "None of your games takes it",
        1 => "One of your games takes it",
        var n => $"{n} of your games take it",
    };

    /// <summary>Asks which game receives the open gift; that save is then opened with the gift at hand.</summary>
    private async Task ToGameAsync()
    {
        if (_busy || _open is not { } gift) return;
        _busy = true;
        try
        {
            var saves = TakersOf(gift);
            var labels = SaveTargets.Labels(saves);
            var icons = await GameIcons.OfAllAsync(saves);
            var choice = await PadMenu.ShowAsync(_host, "Receive in which game?", null,
                [.. labels.Select((label, i) => new PadOption(label, IconPath: "game", Detail: SaveTargets.Detail(saves[i]), Game: icons[i]))]);
            if (choice is null || Array.IndexOf(labels, choice) is not (>= 0 and var at)) return;
            _delivery = new GiftDelivery(gift, saves[at]);
        }
        finally { _busy = false; }
        Close();
    }

    /// <summary>Puts the ribbon on the gift that was chosen on Home, whatever was asked of it before.</summary>
    private bool Find(WonderCardEntry gift)
    {
        var at = Of(_own.Spool.Page);
        if (at < 0)
        {
            _own.Query = _own.Defaults with { Missing = _missing, CompatibleOnly = false };
            Wind(_own);
            at = Of(_own.Spool.Page);
        }
        if (at < 0) return false;
        _shelf = _own;
        Aim(_own, at);
        _wanted = _column;
        return true;

        int Of(WonderCardPage page)
        {
            for (var i = 0; i < page.Items.Count; i++)
                if (page.Items[i].VariantKey == gift.VariantKey) return i;
            return -1;
        }
    }

    /// <summary>Its card, in the language that was chosen.</summary>
    private void OpenFound()
    {
        if (_find is not { } gift) return;
        _find = null;
        _seen = View.Card; // part of the page's arrival, not heard apart
        OpenCard(View.Database);
        _open = Current?.Variants.FirstOrDefault(v => v.LanguageTag == gift.LanguageTag && v.OriginalTitle == gift.OriginalTitle) ?? _open;
    }
}
