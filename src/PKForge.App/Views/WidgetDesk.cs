using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// What the widgets menu shows and does, whoever paints it: which widget, its choices, its live picture, and how
/// it gets to the home screen. Nothing here writes a save.
/// </summary>
/// <param name="host">The page its questions open over.</param>
/// <param name="redraw">A new picture is ready.</param>
/// <param name="paced">How often the picture flips to its next frame.</param>
internal sealed class WidgetDesk(Grid host, Action redraw, Action<TimeSpan> paced)
{
    private WidgetPicture? _picture;
    private SKImage?[] _frames = [];
    private int _frame, _version;
    private bool _freed;

    public HomeWidgetSettings Settings { get; private set; } = HomeWidgetStore.Settings;
    /// <summary>The Poképark tab shows (and adds) the living park; the still picture is one row away.</summary>
    public bool ParkLiving { get; set; } = true;
    public HomeWidgetTab Tab { get; set; }
    public string Note { get; set; } = "";

    /// <summary>The picture as the launcher shows it now; null until it is ready.</summary>
    public SKImage? Frame => _frames.Length == 0 ? null : _frames[_frame % _frames.Length];

    public void Flip()
    {
        if (_frames.Length < 2) return;
        _frame = (_frame + 1) % _frames.Length;
        redraw();
    }

    public void SetSize(HomeWidgetSizeHint? size)
    {
        Note = "";
        Save(Settings.WithLayout(Slot, size));
    }

    public void Free()
    {
        _freed = true;
        var (frames, picture) = (_frames, _picture);
        (_frames, _picture) = ([], null);
        MainThread.BeginInvokeOnMainThread(() =>
        {
            foreach (var image in frames) image?.Dispose();
            picture?.Dispose();
        });
    }

    public HomeWidgetKind? Kind => Tab switch
    {
        HomeWidgetTab.Walker => HomeWidgetKind.Walker,
        HomeWidgetTab.Partner => HomeWidgetKind.Partner,
        HomeWidgetTab.Egg => HomeWidgetKind.Egg,
        _ => null,
    };

    /// <summary>The widget this tab shows: its own size choice and its own provider.</summary>
    public WidgetSlot Slot => Kind is { } kind ? HomeWidgetSettings.SlotOf(kind) : ParkLiving ? WidgetSlot.LivePark : WidgetSlot.Park;

    /// <summary>The size chosen for this tab's widget; null is Auto (fit the launcher's tile).</summary>
    public HomeWidgetSizeHint? Choice => Settings.LayoutOf(Slot);

    /// <summary>
    /// The layout the preview shows: the one chosen, or with Auto the one the widget on the home screen
    /// has now, else the size it starts at.
    /// </summary>
    public HomeWidgetSizeHint Size => Choice ?? _placed ?? (Kind is null ? HomeWidgetSizeHint.Wide : HomeWidgetSizeHint.Small);

    private HomeWidgetSizeHint? _placed;

    public string SizeValue => Choice is { } chosen ? HomeWidgetSizes.Label(chosen) : $"Auto · {HomeWidgetSizes.Label(Size)}";

    public string Name => Tab switch
    {
        HomeWidgetTab.Pokepark => ParkLiving ? "Living Poképark" : "Poképark",
        HomeWidgetTab.Walker => "Pocket Pokéwalker",
        HomeWidgetTab.Partner => "Partner Pokémon",
        _ => "Day Care egg",
    };

    public bool Placed => Kind is { } kind ? HomeWidgets.HasAny(kind)
        : PokeparkWidgetPublisher.HasActive(ParkLiving ? typeof(LiveParkWidgetProvider) : typeof(PokeparkWidgetProvider));

    public string Blurb => Tab switch
    {
        HomeWidgetTab.Pokepark => "Tap it to open the Poképark.",
        HomeWidgetTab.Walker => "Tap it to open the Pokéwalker.",
        HomeWidgetTab.Partner => "Tap it to open its summary.",
        _ => "Tap it to open the Day Care.",
    };

    // ── Preview ──────────────────────────────────────────────────────────────────────────────

    public async Task RebuildAsync()
    {
        var version = ++_version;
        var kind = Kind;
        _placed = Choice is null ? HomeWidgets.PlacedLayout(Slot) : null;
        var size = Size;
        var settings = Settings;
        // At a step of two: the scene's pixels stay whole and its pixel-font words stay legible.
        var (w, h) = HomeWidgetPaint.NaturalSize(kind, size);
        if (kind is null && ParkLiving)
        {
            // The living park's own scene, so its step is two as well (its words stay legible at 2x2).
            var (dpW, dpH) = HomeWidgetSizes.Dp(size);
            (w, h) = LivePark.SceneSize(WidgetLayout.ParkSize(size), (double)dpW / dpH);
        }
        (w, h) = (w * 2, h * 2);
        WidgetPicture? picture = null;
        try
        {
            await PixelFont.WarmAsync();
            var context = Android.App.Application.Context;
            var living = ParkLiving;
            // With no park widget placed yet, nothing has written the park's snapshot: the preview
            // writes it (the app's own files, never a save) so it shows the real residents.
            if (kind is null && (PokeparkWidgetPublisher.Read(context) is not { } known || DateTimeOffset.Now - known.WrittenAt > TimeSpan.FromMinutes(25)))
                await PokeparkWidgetPublisher.RefreshAsync(TimeSpan.FromSeconds(4), always: true);
            picture = kind is { } k
                ? await Task.Run(() => HomeWidgets.RenderAsync(context, k, size, w, h, settings, live: false))
                : living
                    ? await Task.Run(() => LiveParkWidget.Render(context, WidgetLayout.ParkSize(size), w, h, 64L << 20, DateTime.Now))
                    : await Task.Run(() => HomeWidgets.RenderPark(context, size, w, h));
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException)
        {
            AppLog.Warn("widgets", $"Preview failed: {ex.Message}");
        }
        if (version != _version || _freed)
        {
            picture?.Dispose();
            return;
        }
        var old = (_picture, _frames);
        _picture = picture;
        _frames = picture is null ? [] : [.. picture.Frames.Select(SKImage.FromBitmap)];
        _frame = 0;
        paced(TimeSpan.FromMilliseconds(Math.Max(150, picture?.IntervalMs ?? 800)));
        redraw();
        // The old frames go once nothing draws them any more.
        MainThread.BeginInvokeOnMainThread(() =>
        {
            foreach (var image in old._frames) image?.Dispose();
            old._picture?.Dispose();
        });
    }

    /// <summary>Keeps the choices and repaints this tab's widgets on the home screen at once.</summary>
    public void Save(HomeWidgetSettings settings)
    {
        Settings = settings;
        try { HomeWidgetStore.Save(settings); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn("widgets", $"Settings not saved: {ex.Message}");
            Note = "That choice couldn't be kept. Try again.";
        }
        HomeWidgets.Refresh(Slot);
    }

    public async Task PinAsync()
    {
        if (HomeWidgets.RequestPin(Slot, Choice))
        {
            Note = "Your launcher will ask where to put it.";
            return;
        }
        var name = Name;
        await PadMenu.ShowAsync(host, "Add it from your launcher",
            $"PKForge can't place widgets on this launcher. Add {name} yourself. " +
            $"Cocoon: Start › New › Add Widget, then PKForge › {name}. " +
            $"iiSU: add a widget on Home, then PKForge › {name}. " +
            "Most launchers: hold the home screen › Widgets › PKForge.", "OK");
    }

    public async Task ChoosePartnerAsync()
    {
        var services = IPlatformApplication.Current!.Services;
        var session = services.GetService<ISaveSessionService>();
        var options = new List<PadOption> { new("From the Poképark", IconPath: "park") };
        if (session?.CurrentSession is not null)
            options.Add(new("From the open save's party", IconPath: "game"));
        options.Add(new("From the Bank", IconPath: "bank"));
        if (Settings.Partner is not null) options.Add(new("No partner", IconPath: "close"));
        var choice = await PadMenu.ShowAsync(host, "Choose a partner", null, [.. options]);
        switch (choice)
        {
            case "From the Poképark":
            {
                var park = services.GetRequiredService<PokeparkService>();
                var roster = await Task.Run(park.LoadRoster);
                if (roster.Count == 0)
                {
                    await PadMenu.ShowAsync(host, "Poképark", "Nobody lives in the park yet.", "OK");
                    return;
                }
                var pick = await PadMenu.ShowAsync(host, "From the Poképark", null,
                    [.. roster.Select(r => new PadOption(r.Name, Detail: string.IsNullOrEmpty(r.Origin) ? r.Source : r.Origin))]);
                if (roster.FirstOrDefault(r => r.Name == pick) is not { } mon) return;
                var source = await Task.Run(() => park.SourceOf(mon));
                var partner = source is null ? null
                    : HomeWidgets.PartnerFrom(source.Data, source.Format, source.BankId is null ? source.SourceName : "Bank", source.BankId, null);
                partner ??= new PartnerChoice(mon.Name, mon.Species, mon.Form, mon.Shiny, 0, mon.Source);
                await SetPartnerAsync(partner);
                break;
            }
            case "From the open save's party":
            {
                if (session?.CurrentSession is not { } open || session.Current is not { } current) return;
                var party = open.Snapshot.Slots.Where(s => s.Box == -1 && s.Species is > 0 && !s.IsEgg).ToList();
                if (party.Count == 0)
                {
                    await PadMenu.ShowAsync(host, "Party", "The open save's party has no Pokémon.", "OK");
                    return;
                }
                var labels = party.Select((s, i) => $"{i + 1}. {s.Nickname ?? open.ReadEntity(-1, s.Slot).SpeciesName}").ToArray();
                var pick = await PadMenu.ShowAsync(host, "From the party", null, labels);
                var at = Array.IndexOf(labels, pick);
                if (at < 0) return;
                var origin = HomeWidgetStore.Last is { } last && last.DocumentId == current.Document.DocumentId ? last.Name : current.Document.DisplayName;
                var export = await Task.Run(() => open.ExportSlot(-1, party[at].Slot));
                if (HomeWidgets.PartnerFrom(export.Data, export.Format, origin, null, current.Document.DocumentId) is { } partner)
                    await SetPartnerAsync(partner);
                break;
            }
            case "From the Bank":
                await PadMenu.ShowAsync(host, "From the Bank", TouchMode.On
                    ? "In the Bank, open a Pokémon's menu, then Widget."
                    : "In the Bank, press X on a Pokémon, then Widget.", "OK");
                break;
            case "No partner":
                await HomeWidgets.SetPartnerAsync(null);
                Settings = HomeWidgetStore.Settings;
                break;
        }
    }

    private async Task SetPartnerAsync(PartnerChoice partner)
    {
        var overlay = LoadingOverlay.Show(host, "Partner", $"Getting {partner.Name} ready…");
        try { await HomeWidgets.SetPartnerAsync(partner); }
        finally { overlay.Close(); }
        Settings = HomeWidgetStore.Settings;
        Note = $"{partner.Name} is your partner.";
        if (IPlatformApplication.Current?.Services.GetService<ISpriteService>() is { } sprites)
            await PartnerOverlay.PlayAsync(host, partner, sprites);
    }

    public async Task ChooseSaveAsync()
    {
        var eggs = HomeWidgetStore.Eggs.Values.OrderByDescending(s => s.WrittenAt).ToList();
        var options = new List<PadOption> { new("Last save opened", IconPath: "history") };
        var shelf = IPlatformApplication.Current?.Services.GetService<ViewModels.SavePickerViewModel>()?.Saves;
        var games = await Services.GameIcons.OfAllAsync(eggs.Select(s => shelf?.FirstOrDefault(d => d.DocumentId == s.DocumentId)));
        options.AddRange(eggs.Select((s, i) => new PadOption(s.SaveName, IconPath: "game", Game: games[i],
            Detail: s.Eggs.Length > 0 ? $"{s.Eggs.Length} egg{(s.Eggs.Length == 1 ? "" : "s")} in the party" : s.EggWaiting ? "An egg is waiting at the Day Care" : "No egg yet")));
        if (eggs.Count == 0)
            options.Add(new("Open a save first", IconPath: "info"));
        var pick = await PadMenu.ShowAsync(host, "Which save?", null, [.. options]);
        if (pick is null || pick == "Open a save first") return;
        var chosen = eggs.FirstOrDefault(s => s.SaveName == pick);
        Save(Settings with { EggSave = pick == "Last save opened" ? null : chosen?.DocumentId });
    }
}
