using PKForge.App.Services;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PKForge.Domain;

namespace PKForge.App.ViewModels;

/// <summary>
/// One cartridge on the shelf: every save of one game identity (see <see cref="SaveShelf"/>).
/// The same game in another language, region or emulator shares the tile; a save the
/// player renamed, recolored or re-identified gets its own, so hacks never hide under a
/// retail label.
/// </summary>
public sealed partial class SaveCard(IReadOnlyList<DetectedSave> saves) : ObservableObject
{
    public SaveCard(DetectedSave save) : this([save]) { }

    /// <summary>The tile's saves, most recently played first.</summary>
    public IReadOnlyList<DetectedSave> Saves { get; } = saves;
    /// <summary>The representative save: art, color and name come from it (all saves share them).</summary>
    public DetectedSave Save => Saves[0];
    public int SaveCount => Saves.Count;
    public bool HasSeveralSaves => Saves.Count > 1;
    /// <summary>Three or more saves: the shelf draws a second cart behind the first.</summary>
    public bool HasManySaves => Saves.Count > 2;
    public string CountBadge => Saves.Count > 1 ? "×" + Saves.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
    public string DisplayName => Save.GameLabel;

    /// <summary>The shelf title: the cartridge art already says Pokémon, so a retail
    /// label drops the prefix ("HeartGold"); a name the user typed is shown as typed.</summary>
    public string ShelfTitle
    {
        get
        {
            // Labels arrive both precomposed and decomposed ("é" vs "e" + accent).
            var label = DisplayName.Normalize(System.Text.NormalizationForm.FormC);
            var typedName = Save.Identity is { } identity && identity.DisplayName != identity.GameLabel;
            return !typedName && label.StartsWith("Pokémon ", StringComparison.Ordinal)
                ? label["Pokémon ".Length..]
                : label;
        }
    }
    /// <summary>The game (chosen or detected), for filters and release order - never the custom name.</summary>
    public string GameLabel => Save.Identity?.GameLabel ?? Save.GameLabel;
    public int Generation => Save.Generation;
    public string? TrainerName => Save.TrainerName;
    public string? PlayTime => Save.PlayTime;
    public string FileName => Save.FileName;

    /// <summary>"Ash · 12:34", the file name when the trainer block is unreadable, or the trainers of a shared tile.</summary>
    public string TrainerLine
    {
        get
        {
            if (Saves.Count > 1)
            {
                var trainers = Saves.Select(s => s.TrainerName).Where(t => !string.IsNullOrEmpty(t)).Distinct().ToArray();
                return trainers.Length switch
                {
                    0 => $"{Saves.Count} saves",
                    1 => $"{trainers[0]} · {Saves.Count} saves",
                    2 => $"{trainers[0]}, {trainers[1]}",
                    _ => $"{trainers[0]}, {trainers[1]} +{trainers.Length - 2}",
                };
            }
            return string.IsNullOrEmpty(Save.TrainerName)
                ? Save.FileName
                : string.IsNullOrEmpty(Save.PlayTime) ? Save.TrainerName! : $"{Save.TrainerName} · {Save.PlayTime}";
        }
    }

    /// <summary>The tile's last line: emulator and date only; folders live in the chooser and the save menu.</summary>
    public string DetailLine => SaveDescriptions.GroupDetail(Saves.Count > 0 ? Saves : [Save]);

    public string? ColorKey => Save.Identity?.ColorKey;

    [ObservableProperty] private bool _isSelected;
}

/// <summary>Shared one-line descriptions of a save for sheets and pickers.</summary>
public static class SaveDescriptions
{
    public static string Detail(DetectedSave save)
    {
        var parts = new List<string> { EmulatorName(save.Emulator) };
        if (!string.IsNullOrEmpty(save.FolderHint)) parts.Add(save.FolderHint!);
        if (save.LastModified is { } modified) parts.Add(modified.ToLocalTime().ToString("MMM d, yyyy"));
        return string.Join(" · ", parts);
    }

    /// <summary>A tile: its emulators and the latest play date ("melonDS, DraStic · Sep 3, 2026").</summary>
    public static string GroupDetail(IReadOnlyList<DetectedSave> saves)
    {
        var emulators = saves.Select(s => EmulatorName(s.Emulator)).Distinct().ToArray();
        var parts = new List<string> { emulators.Length <= 2 ? string.Join(", ", emulators) : $"{emulators.Length} emulators" };
        if (saves.Max(s => s.LastModified) is { } latest) parts.Add(latest.ToLocalTime().ToString("MMM d, yyyy"));
        return string.Join(" · ", parts);
    }

    public static string EmulatorName(EmulatorKind kind) => kind switch
    {
        EmulatorKind.MelonDS => "melonDS",
        EmulatorKind.DraStic => "DraStic",
        EmulatorKind.PizzaBoyGba => "Pizza Boy GBA",
        EmulatorKind.PizzaBoyGbc => "Pizza Boy GBC",
        EmulatorKind.CitraMmj => "Citra MMJ",
        EmulatorKind.MyBoy => "My Boy!",
        EmulatorKind.MyOldBoy => "My OldBoy!",
        EmulatorKind.LinkedFile => "Linked file",
        _ => kind.ToString(),
    };
}

public partial class SavePickerViewModel : ObservableObject
{
    private readonly IFolderPicker _folderPicker;
    private readonly IDocumentPicker _filePicker;
    private readonly IEmulatorDetectionService _detection;
    private readonly IWatchedRootStore _roots;
    private readonly ISaveSessionService _sessions;
    private readonly BoxBrowserViewModel _boxBrowser;
    private readonly ISaveIdentityStore _identities;

    public SavePickerViewModel(
        IFolderPicker folderPicker,
        IDocumentPicker filePicker,
        IEmulatorDetectionService detection,
        IWatchedRootStore roots,
        ISaveSessionService sessions,
        BoxBrowserViewModel boxBrowser,
        ISaveIdentityStore identities)
    {
        _identities = identities;
        _identities.Changed += OnIdentityChanged;
        _folderPicker = folderPicker;
        _filePicker = filePicker;
        _detection = detection;
        _roots = roots;
        _sessions = sessions;
        _boxBrowser = boxBrowser;
    }

    private const string SetupDoneKey = "setup_complete";
    private static bool _shelfReadyLogged;

    /// <summary>
    /// Every visible detected save, with the player's identity applied: <see cref="DetectedSave.GameLabel"/>
    /// is the display name, <see cref="DetectedSave.Identity"/> carries color, game and route.
    /// Hidden saves are left out here, so Home and every picker skip them.
    /// </summary>
    public ObservableCollection<DetectedSave> Saves { get; } = [];

    /// <summary>Saves the player hid, for "Show hidden saves".</summary>
    public IReadOnlyList<DetectedSave> HiddenSaves => [.. _detected.Select(Resolve).Where(s => s.Identity?.IsHidden == true)];

    /// <summary>The shelf view: one card per game identity (see <see cref="SaveShelf"/>). Rebuilt on every scan.</summary>
    public ObservableCollection<SaveCard> Groups { get; } = [];

    public ISaveIdentityStore Identities => _identities;

    private readonly HashSet<string> _saveIds = new(StringComparer.Ordinal);
    /// <summary>Scanner output as detected (no identity applied), in discovery order.</summary>
    private readonly List<DetectedSave> _detected = [];
    private readonly List<string> _rejectedCandidates = [];
    private readonly List<string> _scanDiagnostics = [];

    /// <summary>Copyable evidence for folder grants, traversal, candidate bytes and parser outcomes.</summary>
    public string ScanReport => _scanDiagnostics.Count == 0
        ? "No diagnostic scan has run yet. Use Rescan games, then open Scan report again."
        : string.Join("\n", _scanDiagnostics);

    [ObservableProperty] private string _status = "Link an emulator's storage to begin.";
    [ObservableProperty] private bool _isBusy;

    private DateTimeOffset _busySince;
    private string _busyWith = "";

    partial void OnIsBusyChanged(bool value)
    {
        if (value) _busySince = DateTimeOffset.Now;
    }

    /// <summary>What is running while <see cref="IsBusy"/>, for "still busy" messages.</summary>
    public string BusyWith => _busyWith;

    /// <summary>No scan or open takes this long; past it, the busy flag is a leftover.</summary>
    private static readonly TimeSpan StuckAfter = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Clears a busy flag left behind by an operation that never finished (an Android picker
    /// that never answered, say), so the shelf is never locked for good. True when it did.
    /// </summary>
    public bool ReleaseIfStuck()
    {
        if (!IsBusy || DateTimeOffset.Now - _busySince < StuckAfter) return false;
        _scanDiagnostics.Add($"RELEASED a busy state left by {_busyWith} since {_busySince:O}");
        IsBusy = false;
        return true;
    }
    [ObservableProperty] private bool _showWizard = !Preferences.Default.Get(SetupDoneKey, false);

    /// <summary>First-run setup is done once the user links anything (or skips).</summary>
    [RelayCommand]
    public void CompleteSetup()
    {
        Preferences.Default.Set(SetupDoneKey, true);
        ShowWizard = false;
    }

    /// <summary>Set true by the page when a save was opened, so it can pop back.</summary>
    public bool OpenedSave { get; private set; }

    [RelayCommand]
    private Task AddRetroArchAsync() => AddRootAndScanAsync(EmulatorKind.RetroArch);

    [RelayCommand]
    private Task AddMelonDsAsync() => AddRootAndScanAsync(EmulatorKind.MelonDS);

    [RelayCommand]
    private Task AddAzaharAsync() => AddRootAndScanAsync(EmulatorKind.Azahar);

    [RelayCommand]
    private Task AddCitraMmjAsync() => AddRootAndScanAsync(EmulatorKind.CitraMmj);

    [RelayCommand]
    private Task AddEdenAsync() => AddRootAndScanAsync(EmulatorKind.Eden);

    [RelayCommand]
    private Task AddLinkboyAsync() => AddRootAndScanAsync(EmulatorKind.Linkboy);

    [RelayCommand]
    private Task AddDolphinAsync() => AddRootAndScanAsync(EmulatorKind.Dolphin);

    [RelayCommand]
    private Task AddDraSticAsync() => AddRootAndScanAsync(EmulatorKind.DraStic);

    [RelayCommand]
    private Task AddPizzaBoyGbaAsync() => AddRootAndScanAsync(EmulatorKind.PizzaBoyGba);

    [RelayCommand]
    private Task AddPizzaBoyGbcAsync() => AddRootAndScanAsync(EmulatorKind.PizzaBoyGbc);

    [RelayCommand]
    private Task AddMyBoyAsync() => AddRootAndScanAsync(EmulatorKind.MyBoy);

    [RelayCommand]
    private Task AddMyOldBoyAsync() => AddRootAndScanAsync(EmulatorKind.MyOldBoy);

    [RelayCommand]
    private Task AddPokeDaisyAsync() => AddRootAndScanAsync(EmulatorKind.PokeDaisy);

    [RelayCommand]
    public async Task RescanAsync()
    {
        if (IsBusy && !ReleaseIfStuck()) return;
        var roots = _roots.GetRoots();
        if (roots.Count == 0)
        {
            // The last link was just removed: the shelf must not keep its cartridges.
            Saves.Clear();
            Groups.Clear();
            _saveIds.Clear();
            _detected.Clear();
            Status = "Nothing linked yet. Link your emulator with Y.";
            return;
        }

        var scanWatch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            _busyWith = "a scan";
            IsBusy = true;
            Saves.Clear();
            Groups.Clear();
            _saveIds.Clear();
            _detected.Clear();
            var filesSeen = 0;
            _rejectedCandidates.Clear();
            _savesPerRoot.Clear();
            _scanDiagnostics.Clear();
            _scanDiagnostics.Add($"PKForge scan report · {DateTimeOffset.Now:O}");
            _scanDiagnostics.Add($"Linked roots: {roots.Count}");
            foreach (var root in roots)
            {
                _scanDiagnostics.Add(string.Empty);
                _scanDiagnostics.Add($"ROOT kind={root.Kind} name={root.DisplayName}");
                _scanDiagnostics.Add($"TREE URI {root.TreeId}");
                _scanningRoot = root.TreeId;
                var rootWatch = System.Diagnostics.Stopwatch.StartNew();
                Status = $"Scanning {SaveDescriptions.EmulatorName(root.Kind)} unit · {root.DisplayName}…";
                try
                {
                    if (_detection is IIncrementalEmulatorDetectionService incremental)
                    {
                        await foreach (var update in incremental.ScanIncrementalAsync(root.TreeId, root.Kind))
                        {
                            if (!update.IsComplete)
                            {
                                if (update.Save is { } save)
                                    AddSave(save);
                                continue;
                            }

                            filesSeen += update.FilesSeen;
                            if (update.Diagnostics is { } diagnostics)
                                _scanDiagnostics.AddRange(diagnostics);
                            if (update.RejectedCandidates is { } rejectedCandidates)
                            {
                                foreach (var rejected in rejectedCandidates)
                                    _rejectedCandidates.Add($"{root.Kind}: {rejected}");
                            }
                            _scanDiagnostics.Add($"RESULT files={update.FilesSeen} saves={update.SavesFound} rejected={update.RejectedCandidates?.Count ?? 0}");
                        }
                    }
                    else
                    {
                        var result = await _detection.ScanAsync(root.TreeId, root.Kind);
                        filesSeen += result.FilesSeen;
                        if (result.Diagnostics is { } diagnostics)
                            _scanDiagnostics.AddRange(diagnostics);
                        foreach (var rejected in result.RejectedCandidates)
                            _rejectedCandidates.Add($"{root.Kind}: {rejected}");
                        _scanDiagnostics.Add($"RESULT files={result.FilesSeen} saves={result.Saves.Count} rejected={result.RejectedCandidates.Count}");
                        foreach (var save in result.Saves)
                            AddSave(save);
                    }
                }
                catch (Exception error)
                {
                    _scanDiagnostics.Add($"ROOT FAILED {error}");
                    Status = $"Scan of {SaveDescriptions.EmulatorName(root.Kind)} failed. {Domain.ErrorText.Plain(error)}";
                }
                PerfTrace.Log($"scan.root[{root.Kind}]", rootWatch);
            }
            _scanningRoot = null;
            AppLog.Info("scan", $"{roots.Count} linked folder(s): {Saves.Count} save(s), {filesSeen} file(s) scanned, {_rejectedCandidates.Count} rejected");
            RebuildGroups();
            // Copies set aside are said every time, with where they went: nothing found is ever silently dropped.
            var copies = HiddenSaves.Count(save => save.IsCopy);
            var aside = copies == 0 ? "" : $" {copies} backup {(copies == 1 ? "copy is" : "copies are")} set aside in Saves.";
            // Said as a notice only when the number changed: at every launch it would be noise.
            if (copies != Preferences.Default.Get(CopiesNoticedKey, 0))
            {
                Preferences.Default.Set(CopiesNoticedKey, copies);
                if (copies > 0) NoticeRaised?.Invoke($"{copies} backup {(copies == 1 ? "copy" : "copies")} set aside in Saves.");
            }
            PerfTrace.Log("scan.total", scanWatch);
            if (!_shelfReadyLogged) { _shelfReadyLogged = true; PerfTrace.SinceProcessStart("start.shelf-ready"); }
            Status = (Saves.Count == 0
                ? $"No games found. Scanned {filesSeen} file(s), {_rejectedCandidates.Count} looked like saves but did not parse."
                : $"{Saves.Count} save(s) on the shelf. Scanned {filesSeen} file(s).") + aside;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void AddSave(DetectedSave save)
    {
        if (!_saveIds.Add(save.DocumentId))
            return;
        if (_scanningRoot is { } scanning)
            _savesPerRoot[scanning] = _savesPerRoot.GetValueOrDefault(scanning) + 1;

        _detected.Add(save);
        var resolved = Resolve(save);
        if (resolved.Identity?.IsHidden != true) Saves.Add(resolved);
    }

    /// <summary>Saves cached by an older build carry no guess: rebuild one from the label.</summary>
    private static SaveIdentityGuess GuessOf(DetectedSave save) => save.Guess ?? SaveIdentityRules.Guess(
        save.GameLabel.StartsWith("Pokémon ", StringComparison.Ordinal) ? save.GameLabel["Pokémon ".Length..] : null,
        save.Generation, save.FileName, save.RomFileName, save.GameLabel);

    private DetectedSave Resolve(DetectedSave detected)
    {
        var guess = GuessOf(detected);
        var identity = SaveIdentityResolver.Resolve(guess, _identities.Get(detected.DocumentId), detected.IsCopy);
        return detected with { GameLabel = identity.DisplayName, Guess = guess, Identity = identity };
    }

    /// <summary>Every save found with its identity, hidden ones and backup copies included (the Bank links its old entries' origins by them).</summary>
    public IReadOnlyList<DetectedSave> AllDetected => [.. _detected.Select(Resolve)];

    /// <summary>The save as detected, before the player's identity (for the identity sheet).</summary>
    public DetectedSave? DetectedFor(string documentId) => _detected.FirstOrDefault(s => s.DocumentId == documentId);

    private void OnIdentityChanged(string documentId)
    {
        void Apply()
        {
            var index = _detected.FindIndex(s => s.DocumentId == documentId);
            if (index < 0) return;
            // Rebuild the visible list in discovery order so hiding and showing keep the shelf stable.
            var visible = _detected.Select(Resolve).Where(s => s.Identity?.IsHidden != true).ToList();
            Saves.Clear();
            foreach (var save in visible) Saves.Add(save);
            OnPropertyChanged(nameof(HiddenSaves));
            // Keep the highlight on the tile that now holds the edited save (it may have
            // moved to its own tile after a rename), else on whatever was selected.
            var selected = Groups.FirstOrDefault(g => g.IsSelected)?.Saves.Select(s => s.DocumentId).ToHashSet();
            RebuildGroups();
            var target = Groups.FirstOrDefault(g => selected?.Contains(documentId) == true && g.Saves.Any(s => s.DocumentId == documentId))
                ?? Groups.FirstOrDefault(g => selected is not null && g.Saves.Any(s => selected.Contains(s.DocumentId)));
            foreach (var card in Groups) card.IsSelected = ReferenceEquals(card, target);
        }
        if (MainThread.IsMainThread) Apply();
        else MainThread.BeginInvokeOnMainThread(Apply);
    }

    /// <summary>Caption of the active shelf filter, for the home screen chip.</summary>
    public partial class FilterState : ObservableObject
    {
        [ObservableProperty] private string _caption = "All";
    }

    public FilterState Filter { get; } = new() { Caption = ShelfFilter.CaptionOf(StoredFilter()) };
    private string _filterKey = StoredFilter();

    private const string FilterPreferenceKey = "home.shelfFilter";

    /// <summary>The shelf filter the player last picked, so Home opens the way they left it.</summary>
    private static string StoredFilter()
    {
        try { return ShelfFilter.Normalize(Preferences.Default.Get<string?>(FilterPreferenceKey, null)); }
        catch (Exception) { return ShelfFilter.Default; } // no preferences store: start unfiltered
    }

    /// <summary>
    /// Applies and remembers a shelf filter (see <see cref="ShelfFilter"/> for the keys).
    /// The unfiltered list is always kept in Saves; only the shelf view narrows.
    /// </summary>
    public void ApplyFilter(string key)
    {
        _filterKey = ShelfFilter.Normalize(key);
        Filter.Caption = ShelfFilter.CaptionOf(_filterKey);
        try { Preferences.Default.Set(FilterPreferenceKey, _filterKey); }
        catch (Exception) { /* not persisted: the filter still applies for this run */ }
        RebuildGroups();
    }

    private void RebuildGroups()
    {
        Groups.Clear();
        IEnumerable<SaveCard> groups = SaveShelf.Group(Saves).Select(saves => new SaveCard(saves));

        groups = _filterKey switch
        {
            "release" => groups.OrderBy(ReleaseRank).ThenBy(g => g.DisplayName, StringComparer.OrdinalIgnoreCase),
            "az" => groups.OrderBy(g => g.DisplayName, StringComparer.OrdinalIgnoreCase),
            _ => groups.Where(g => ShelfFilter.Matches(_filterKey, g.Generation, g.GameLabel,
                ShelfFilter.IsRomHack(g.Save.Identity, g.Save.Guess))),
        };
        foreach (var group in groups)
            Groups.Add(group);
    }

    /// <summary>
    /// Chronological shelf order: Red/Blue (1996) through Legends: Z-A, with the
    /// GameCube side games and romhacks slotted next to the era they belong to.
    /// Unknown labels fall back to generation order.
    /// </summary>
    private static int ReleaseRank(SaveCard group)
    {
        var label = group.GameLabel;
        return label switch
        {
            // Substring traps first: FireRed contains "Red", HeartGold contains "Gold",
            // Omega Ruby contains "Ruby", Brilliant Diamond contains "Diamond"...
            _ when label.Contains("FireRed", StringComparison.Ordinal) || label.Contains("LeafGreen", StringComparison.Ordinal) ||
                    label.Contains("Unbound", StringComparison.Ordinal) || label.Contains("Radical Red", StringComparison.Ordinal) ||
                    label.Contains("GS Chronicles", StringComparison.Ordinal) || label.Contains("Fire Red Extended", StringComparison.Ordinal) ||
                    label.Contains("Crystal Advance", StringComparison.Ordinal) => 2004,
            // Emerald-engine hacks without a retail name in their label sit with Emerald.
            _ when label.Contains("Quetzal", StringComparison.Ordinal) || label.Contains("Heart and Soul", StringComparison.Ordinal) ||
                    label.Contains("pokeemerald-expansion", StringComparison.Ordinal) || label.Contains("Team Rocket Edition", StringComparison.Ordinal) ||
                    label.Contains("R.O.W.E.", StringComparison.Ordinal) || label.Contains("Elite Redux", StringComparison.Ordinal) ||
                    label.Contains("Lazarus", StringComparison.Ordinal) || label.Contains("Lucid", StringComparison.Ordinal) => 2004,
            _ when label.Contains("HeartGold", StringComparison.Ordinal) || label.Contains("SoulSilver", StringComparison.Ordinal) => 2009,
            _ when label.Contains("Black 2", StringComparison.Ordinal) || label.Contains("White 2", StringComparison.Ordinal) => 2012,
            _ when label.Contains("Omega", StringComparison.Ordinal) || label.Contains("Alpha", StringComparison.Ordinal) => 2014,
            _ when label.Contains("Ultra", StringComparison.Ordinal) => 2017,
            _ when label.Contains("Let's Go", StringComparison.Ordinal) => 2018,
            _ when label.Contains("Brilliant", StringComparison.Ordinal) || label.Contains("Shining", StringComparison.Ordinal) ||
                    label.Contains("Luminescent", StringComparison.Ordinal) => 2021,
            _ when label.Contains("Legends: Arceus", StringComparison.Ordinal) => 2022,
            _ when label.Contains("Legends: Z-A", StringComparison.Ordinal) => 2025,
            _ when label.Contains("Colosseum", StringComparison.Ordinal) => 2003,
            _ when label.Contains("XD", StringComparison.Ordinal) => 2005,
            _ when label.Contains("Box", StringComparison.Ordinal) => 2002,
            _ when label.Contains("Red", StringComparison.Ordinal) || label.Contains("Blue", StringComparison.Ordinal) ||
                    label.Contains("Green", StringComparison.Ordinal) => 1996,
            _ when label.Contains("Yellow", StringComparison.Ordinal) => 1998,
            _ when label.Contains("Gold", StringComparison.Ordinal) || label.Contains("Silver", StringComparison.Ordinal) => 1999,
            _ when label.Contains("Crystal", StringComparison.Ordinal) => 2000,
            _ when label.Contains("Ruby", StringComparison.Ordinal) || label.Contains("Sapphire", StringComparison.Ordinal) => 2002,
            _ when label.Contains("Emerald", StringComparison.Ordinal) => 2004,
            _ when label.Contains("Diamond", StringComparison.Ordinal) || label.Contains("Pearl", StringComparison.Ordinal) => 2006,
            _ when label.Contains("Platinum", StringComparison.Ordinal) => 2008,
            _ when label.Contains("Black", StringComparison.Ordinal) || label.Contains("White", StringComparison.Ordinal) => 2010,
            _ when label.Contains("X", StringComparison.Ordinal) || label.Contains("Y", StringComparison.Ordinal) => 2013,
            _ when label.Contains("Sun", StringComparison.Ordinal) || label.Contains("Moon", StringComparison.Ordinal) => 2016,
            _ when label.Contains("Scarlet", StringComparison.Ordinal) || label.Contains("Violet", StringComparison.Ordinal) ||
                    label.Contains("Compass", StringComparison.Ordinal) => 2022,
            _ => group.Generation * 1000,
        };
    }


    /// <summary>Direct link to a single save file (the escape hatch when detection can't find it).</summary>
    [RelayCommand]
    private async Task LinkFileAsync()
    {
        // Reset before the busy check: a call that opens nothing never reports the last save as opened.
        OpenedSave = false;
        if (IsBusy) return;
        try
        {
            _busyWith = "opening a save file";
            IsBusy = true;
            Status = "Select the save file to link…";
            var document = await _filePicker.PickSaveAsync();
            if (document is null) { Status = "Cancelled."; return; }
            Status = $"Linking {document.DisplayName}…";
            await _sessions.OpenAsync(document);
            _boxBrowser.RefreshFromCurrentSession();
            OpenedSave = true;
            // The picker took a persistable grant: keep the file on the shelf across launches,
            // like a linked folder (#37). Unlink it from Manage linked storage.
            _roots.AddRoot(new WatchedRoot(EmulatorKind.LinkedFile, document.DocumentId, document.DisplayName));
            CompleteSetup();
            Status = "Linked.";
        }
        catch (Exception error)
        {
            // Release builds shorten framework messages to resource keys; the full error goes
            // to the copyable scan report so a player can send it.
            _scanDiagnostics.Add($"OPEN FAILED (single file) {error}");
            AppLog.Error("open", "Linking a single save file failed", error);
            Status = $"Could not link save. {Domain.ErrorText.Plain(error)}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private string? _scanningRoot;
    private readonly Dictionary<string, int> _savesPerRoot = new(StringComparer.Ordinal);

    /// <summary>Raised after a folder is linked: a title and what the scan found there, for the UI to show.</summary>
    public event Action<string, string>? LinkReported;

    /// <summary>Raised with something the player should see once, as a notice on Home.</summary>
    public event Action<string>? NoticeRaised;

    private const string CopiesNoticedKey = "backup_copies_noticed";

    private async Task AddRootAndScanAsync(EmulatorKind kind)
    {
        if (IsBusy) return;
        var folder = await _folderPicker.PickFolderAsync();
        if (folder is null) return;
        _roots.AddRoot(new WatchedRoot(kind, folder.TreeId, folder.DisplayName));
        CompleteSetup();
        await RescanAsync();

        // Always say what the link found: "linked" with an empty shelf reads as broken.
        var found = _savesPerRoot.GetValueOrDefault(folder.TreeId);
        var emulator = SaveDescriptions.EmulatorName(kind);
        if (found > 0)
        {
            // Copies among them are said here too: the shelf shows fewer cartridges than "found".
            var copies = _detected.Count(save => save.IsCopy && save.DocumentId.StartsWith(folder.TreeId, StringComparison.Ordinal));
            // How many of those the shelf set aside, said as a number: the shelf shows fewer cartridges than "found".
            var aside = HiddenSaves.Count(save => save.IsCopy && save.DocumentId.StartsWith(folder.TreeId, StringComparison.Ordinal));
            var shown = copies - aside;
            LinkReported?.Invoke($"{emulator} linked",
                $"Found {found} Pokémon save{(found == 1 ? "" : "s")} in {folder.DisplayName}."
                + (copies == 0 ? " No backup copies among them: every save is on the Home shelf."
                    : $" {copies} {(copies == 1 ? "is a backup copy" : "are backup copies")}: {aside} set aside off the Home shelf"
                        + (shown > 0 ? $", {shown} kept on it as you asked" : "")
                        + ". Find them in Saves, or in Settings › Games and folders › Hidden saves."));
            return;
        }
        var rejected = _rejectedCandidates.Count(r => r.StartsWith($"{kind}:", StringComparison.Ordinal));
        LinkReported?.Invoke($"No saves found in {folder.DisplayName}",
            (rejected > 0 ? $"{rejected} file(s) looked like saves but could not be read. " : "")
            + WhereToPoint(kind) + " The folder stays linked; unlink it from Manage linked storage.");
    }

    /// <summary>Which folder to pick, per emulator, for the "nothing found" message.</summary>
    private static string WhereToPoint(EmulatorKind kind) => kind switch
    {
        EmulatorKind.Azahar or EmulatorKind.CitraMmj =>
            "Pick the emulator's user folder, the one that contains sdmc (sdmc or Nintendo 3DS work too). Saves live in sdmc/Nintendo 3DS/…/title/00040000/<game>/data/00000001/main.",
        EmulatorKind.MelonDS =>
            "Pick the folder that holds your .sav files: next to your ROMs by default, or the save folder set in melonDS's settings.",
        EmulatorKind.DraStic => "Pick DraStic's backup folder (its .dsv battery saves) or the DraStic data folder.",
        EmulatorKind.Eden => "Pick Eden's files root, the folder that contains its emulated storage.",
        _ => "Pick the folder that holds your save files.",
    };

    public async Task OpenAsync(DetectedSave save)
    {
        // Reset before the busy check: a call that opens nothing never reports the last save as opened.
        OpenedSave = false;
        if (IsBusy) return;
        try
        {
            _busyWith = $"opening {save.GameLabel}";
            IsBusy = true;
            Status = $"Connecting to {save.GameLabel}…";
            // EngineHint carries the chosen game (FireRed vs LeafGreen), never the custom
            // name; the session service reads the chosen engine route from the store.
            var syncWatch = System.Diagnostics.Stopwatch.StartNew();
            var opening = _sessions.OpenAsync(new PickedDocument(save.DocumentId, save.EngineHint));
            PerfTrace.Log("open.ui-thread-blocked", syncWatch);
            await opening;
            // A ROM found beside the save becomes its ROM, for the Bank's in-game names.
            IPlatformApplication.Current?.Services.GetService<Services.RomNames>()?.RememberFound(save.DocumentId, save.RomDocumentId, save.RomFileName);
            syncWatch.Restart();
            _boxBrowser.RefreshFromCurrentSession();
            PerfTrace.Log("open.refresh-snapshot", syncWatch);
            OpenedSave = true;
            AppLog.Info("open", $"Opened {save.GameLabel} ({save.Emulator}, gen {save.Generation})");
            Status = "Connected.";
        }
        catch (Exception error)
        {
            _scanDiagnostics.Add($"OPEN FAILED {save.FileName} {error}");
            AppLog.Error("open", $"Opening {save.GameLabel} ({save.Emulator}, {save.FileName}) failed", error);
            Status = $"Could not connect. {Domain.ErrorText.Plain(error)}";
        }
        finally
        {
            IsBusy = false;
        }
    }

}
