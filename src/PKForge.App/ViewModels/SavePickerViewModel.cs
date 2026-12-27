using PKForge.App.Services;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PKForge.Domain;
using PKForge.Infrastructure;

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
    public IReadOnlyList<DetectedSave> Saves { get; private set; } = saves;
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

    /// <summary>Everything the tile shows, but for a picture of the player's replaced by another one.</summary>
    private (string, string, string, string?, int, int, string?, string?) Shown =>
        (ShelfTitle, TrainerLine, DetailLine, ColorKey, Generation, SaveCount, Save.ArtLabel, Save.CustomArtKey);

    /// <summary>Whether the tile would show the same with <paramref name="other"/>'s saves.</summary>
    internal bool ShowsAs(SaveCard other) => Shown == other.Shown;

    /// <summary>The same files read again, when nothing the tile shows has changed.</summary>
    internal void Take(IReadOnlyList<DetectedSave> saves) => Saves = saves;

    [ObservableProperty] private bool _isSelected;
}

/// <summary>Shared one-line descriptions of a save for sheets and pickers.</summary>
public static class SaveDescriptions
{
    /// <summary>"Nov 12", with the year when it isn't this one.</summary>
    private static string Day(DateTimeOffset moment)
    {
        var local = moment.ToLocalTime();
        return local.ToString(local.Year == DateTimeOffset.Now.Year ? "MMM d" : "MMM d, yyyy");
    }

    public static string Detail(DetectedSave save)
    {
        var parts = new List<string> { EmulatorName(save.Emulator) };
        if (!string.IsNullOrEmpty(save.FolderHint)) parts.Add(save.FolderHint!);
        if (save.LastModified is { } modified) parts.Add(Day(modified));
        return string.Join(" · ", parts);
    }

    /// <summary>A tile: its emulators and the latest play date ("melonDS, DraStic · Sep 3").</summary>
    public static string GroupDetail(IReadOnlyList<DetectedSave> saves)
    {
        var emulators = saves.Select(s => EmulatorName(s.Emulator)).Distinct().ToArray();
        var parts = new List<string> { emulators.Length <= 2 ? string.Join(", ", emulators) : $"{emulators.Length} emulators" };
        if (saves.Max(s => s.LastModified) is { } latest) parts.Add(Day(latest));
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
        EmulatorKind.PeanutsNative => "Peanuts Native",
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
    public IReadOnlyList<DetectedSave> HiddenSaves => [.. _detected.Select(kept => Resolve(kept.Save)).Where(s => s.Identity?.IsHidden == true)];

    /// <summary>The shelf view: one card per game identity (see <see cref="SaveShelf"/>). Rebuilt on every scan.</summary>
    public ObservableCollection<SaveCard> Groups => _groups;
    private readonly Shelf _groups = [];

    /// <summary>
    /// The cartridges, changed all at once: added one by one, each made Home lay out the whole row
    /// again and count it again. When the same files stand in the same places, only the tiles that show
    /// something else are made again.
    /// </summary>
    private sealed class Shelf : ObservableCollection<SaveCard>
    {
        /// <param name="changed">A save whose tile is made again even when it reads the same: its picture may be another one.</param>
        public void Fill(IEnumerable<SaveCard> cards, string? changed = null)
        {
            var filled = cards.ToList();
            if (filled.Count == 0 && Count == 0) return;
            if (SaveShelf.SameTiles([.. Items.Select(card => card.Saves)], [.. filled.Select(card => card.Saves)]))
            {
                for (var i = 0; i < filled.Count; i++)
                {
                    var (old, card) = (Items[i], filled[i]);
                    if (old.ShowsAs(card) && card.Saves.All(save => save.DocumentId != changed))
                    {
                        old.Take(card.Saves);
                        continue;
                    }
                    card.IsSelected = old.IsSelected;
                    SetItem(i, card);
                }
                return;
            }
            Items.Clear();
            foreach (var card in filled) Items.Add(card);
            OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(Count)));
            OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
        }
    }

    public ISaveIdentityStore Identities => _identities;

    /// <summary>Scanner output as detected (no identity applied), in discovery order: the last scan's, whole.</summary>
    private readonly List<ShelvedSave> _detected = [];
    /// <summary>The saves PKForge wrote since the scan under way began; null when there is none.</summary>
    private Dictionary<string, DetectedSave>? _writtenMeanwhile;
    private int _scan;
    private bool _lastShelfAsked;
    private Task _lastShelfKept = Task.CompletedTask;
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

    private const string ScanWork = "a scan";

    /// <summary>The shelf is being read: what it shows is what the scan before found.</summary>
    public bool IsScanning => IsBusy && _busyWith == ScanWork;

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

    /// <summary>This player already used PKForge before the setup they are shown.</summary>
    public static bool Returning => Preferences.Default.Get(SetupDoneKey, false);

    /// <summary>First-run setup is done: from then on this is a returning player.</summary>
    public void CompleteSetup() => Preferences.Default.Set(SetupDoneKey, true);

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
    private Task AddPeanutsNativeAsync() => AddRootAndScanAsync(EmulatorKind.PeanutsNative);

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
        var first = !_lastShelfAsked;
        _lastShelfAsked = true;
        if (roots.Count == 0)
        {
            // The last link was just removed: the shelf must not keep its cartridges.
            Saves.Clear();
            Groups.Clear();
            _detected.Clear();
            Status = TouchMode.On ? "Nothing linked yet." : "Nothing linked yet. Add games with Y.";
            return;
        }

        var scanWatch = System.Diagnostics.Stopwatch.StartNew();
        var scan = ++_scan;
        var found = new List<ShelvedSave>();
        var written = _writtenMeanwhile = new(StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            _busyWith = ScanWork;
            IsBusy = true;
            // What is no longer linked leaves at once; the rest stays until it has been read again.
            if (_detected.Any(kept => !LastShelf.IsLinked(kept, roots))) ShowFound([.. _detected.Where(kept => LastShelf.IsLinked(kept, roots))]);
            // The setup brings the games in itself, once they are read.
            var last = first && !Views.SetupWizard.Wanted ? ShowLastShelfAsync(roots) : Task.CompletedTask;
            var filesSeen = 0;
            _rejectedCandidates.Clear();
            _savesPerRoot.Clear();
            _scanDiagnostics.Clear();
            _scanDiagnostics.Add($"PKForge scan report · {DateTimeOffset.Now:O}");
            _scanDiagnostics.Add($"Linked roots: {roots.Count}");
            // Off the screen's thread from one folder to the next: the tiles of the last shelf are being made on it.
            var told = new Progress<string>(text =>
            {
                if (scan != _scan || _writtenMeanwhile is null) return;
                Status = text;
                // A folder that never answers is named in the report too.
                _scanDiagnostics.Add(text);
            });
            var read = await Task.Run(() => ReadRootsAsync(roots, told));
            await last;
            // Given up on for taking too long, and another one has run since.
            if (scan != _scan) return;
            foreach (var (root, result, error) in read)
            {
                _scanDiagnostics.Add(string.Empty);
                _scanDiagnostics.Add($"ROOT kind={root.Kind} name={root.DisplayName}");
                _scanDiagnostics.Add($"TREE URI {root.TreeId}");
                if (result is null)
                {
                    _scanDiagnostics.Add($"ROOT FAILED {error}");
                    continue;
                }
                filesSeen += result.FilesSeen;
                if (result.Diagnostics is { } diagnostics)
                    _scanDiagnostics.AddRange(diagnostics);
                foreach (var rejected in result.RejectedCandidates)
                    _rejectedCandidates.Add($"{root.Kind}: {rejected}");
                _scanDiagnostics.Add($"RESULT files={result.FilesSeen} saves={result.Saves.Count} rejected={result.RejectedCandidates.Count}");
                foreach (var save in result.Saves)
                    AddSave(save, root.TreeId);
            }
            // A folder unlinked while it was read has nothing on the shelf either.
            var linked = _roots.GetRoots();
            found.RemoveAll(kept => !LastShelf.IsLinked(kept, linked));
            ShowFound(found);
            _lastShelfKept = _lastShelfKept.ContinueWith(_ => LastShelf.Save(LastShelfPath, AndroidEmulatorScanner.InstallEpoch, found),
                CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            AppLog.Info("scan", $"{roots.Count} linked folder(s): {Saves.Count} save(s), {filesSeen} file(s) scanned, {_rejectedCandidates.Count} rejected");
            // The National Pokédex takes in every game on the shelf: each dex was read by the scan
            // itself (and is cached with it), so this is a merge in the background, nothing reopened.
            IPlatformApplication.Current?.Services.GetService<NationalDexService>()?.ObserveScan([.. Saves]);
            AchievementService.Current?.ObserveShelf([.. Saves]);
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
                ? (filesSeen == 0 ? "No games found." : $"No games found in {Words.Count(filesSeen, "file")}.") + (_rejectedCandidates.Count == 0 ? ""
                    : $" {_rejectedCandidates.Count} looked like {(_rejectedCandidates.Count == 1 ? "a save" : "saves")} but couldn't be read.")
                : $"{Words.Count(Saves.Count, "save")} on the shelf, from {Words.Count(filesSeen, "file")}.") + aside;
        }
        finally
        {
            if (scan == _scan)
            {
                _writtenMeanwhile = null;
                IsBusy = false;
            }
        }

        void AddSave(DetectedSave save, string root)
        {
            if (!ids.Add(save.DocumentId))
                return;
            _savesPerRoot[root] = _savesPerRoot.GetValueOrDefault(root) + 1;
            // Written by PKForge while the folders were read: the scan may have seen the file as it was before.
            found.Add(new ShelvedSave(root, written.GetValueOrDefault(save.DocumentId, save)));
        }
    }

    /// <summary>Reads the linked folders one after the other; one that can't be read says so and the others go on.</summary>
    private async Task<List<(WatchedRoot Root, EmulatorScanResult? Result, Exception? Error)>> ReadRootsAsync(
        IReadOnlyList<WatchedRoot> roots, IProgress<string> told)
    {
        var read = new List<(WatchedRoot, EmulatorScanResult?, Exception?)>(roots.Count);
        foreach (var root in roots)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            told.Report($"Scanning {SaveDescriptions.EmulatorName(root.Kind)} · {root.DisplayName}…");
            try { read.Add((root, await _detection.ScanAsync(root.TreeId, root.Kind).ConfigureAwait(false), null)); }
            catch (Exception error)
            {
                read.Add((root, null, error));
                told.Report($"Scan of {SaveDescriptions.EmulatorName(root.Kind)} failed. {Domain.ErrorText.Plain(error)}");
            }
            PerfTrace.Log($"scan.root[{root.Kind}]", watch);
        }
        return read;
    }

    private static string LastShelfPath => Path.Combine(FileSystem.AppDataDirectory, "last-shelf.json");

    private static Task<IReadOnlyList<ShelvedSave>>? _lastShelfRead;

    /// <summary>Starts reading what the last scan kept, off the UI thread: at the launch, before Home asks for it.</summary>
    internal static void ReadLastShelf() =>
        _lastShelfRead ??= Task.Run(() => LastShelf.Read(LastShelfPath, AndroidEmulatorScanner.InstallEpoch));

    /// <summary>The shelf as it was found the last time, while this launch's scan reads it again.</summary>
    private async Task ShowLastShelfAsync(IReadOnlyList<WatchedRoot> roots)
    {
        try
        {
            ReadLastShelf();
            var last = LastShelf.StillLinked(await _lastShelfRead!, roots);
            _lastShelfRead = null;
            if (last.Count == 0) return;
            PerfTrace.SinceProcessStart("start.last-shelf-read");
            ShowFound(last);
            PerfTrace.SinceProcessStart("start.last-shelf");
        }
        catch (Exception error) when (error is not OutOfMemoryException) { AppLog.Warn("scan", $"The last shelf could not be shown: {error.Message}"); }
    }

    /// <summary>Puts what a scan found on the shelf, all at once, with the cursor where it was.</summary>
    private void ShowFound(IReadOnlyList<ShelvedSave> found)
    {
        var at = Groups.ToList().FindIndex(card => card.IsSelected);
        var selected = at < 0 ? null : Groups[at].Saves.Select(save => save.DocumentId).ToHashSet(StringComparer.Ordinal);
        _detected.Clear();
        _detected.AddRange(found);
        FillSaves();
        RebuildGroups();
        if (selected is null || Groups.Count == 0) return;
        // Its save is gone: the game that took its place.
        var target = Groups.FirstOrDefault(card => card.Saves.Any(save => selected.Contains(save.DocumentId))) ?? Groups[Math.Min(at, Groups.Count - 1)];
        foreach (var card in Groups) card.IsSelected = ReferenceEquals(card, target);
    }

    /// <summary>The visible saves in discovery order, so hiding and showing keep the shelf stable.</summary>
    private void FillSaves()
    {
        var visible = _detected.Select(kept => Resolve(kept.Save)).Where(s => s.Identity?.IsHidden != true).ToList();
        Saves.Clear();
        foreach (var save in visible) Saves.Add(save);
        OnPropertyChanged(nameof(HiddenSaves));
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

    /// <summary>The save as detected, before the player's identity (for its card).</summary>
    public DetectedSave? DetectedFor(string documentId) => _detected.FirstOrDefault(kept => kept.Save.DocumentId == documentId)?.Save;

    /// <summary>
    /// One save as it is now that PKForge wrote it: the scan's date, team lead and play time would be
    /// those of before, and a whole new scan takes far longer.
    /// </summary>
    public void Refresh(string documentId, SaveDescription read, DateTimeOffset written)
    {
        ArgumentNullException.ThrowIfNull(read);
        var index = _detected.FindIndex(kept => kept.Save.DocumentId == documentId);
        if (index < 0) return;
        var old = _detected[index].Save;
        var guess = SaveIdentityRules.Guess(read.GameName, read.Generation, old.FileName, old.RomFileName, old.GameLabel);
        var now = old with
        {
            GameLabel = guess.Label, Guess = guess, LastModified = written, Generation = read.Generation, TrainerName = read.TrainerName,
            PlayTime = read.PlayTime, Language = read.Language, TrainerId = read.TrainerId, Dex = read.Dex, Lead = read.Lead,
        };
        _detected[index] = _detected[index] with { Save = now };
        if (_writtenMeanwhile is { } meanwhile) meanwhile[documentId] = now;
        OnIdentityChanged(documentId);
    }

    private void OnIdentityChanged(string documentId)
    {
        void Apply()
        {
            if (!_detected.Any(kept => kept.Save.DocumentId == documentId)) return;
            FillSaves();
            // Keep the highlight on the tile that now holds the edited save (it may have
            // moved to its own tile after a rename), else on whatever was selected.
            var selected = Groups.FirstOrDefault(g => g.IsSelected)?.Saves.Select(s => s.DocumentId).ToHashSet();
            RebuildGroups(documentId);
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

    private void RebuildGroups(string? changed = null)
    {
        IEnumerable<SaveCard> groups = SaveShelf.Group(Saves).Select(saves => new SaveCard(saves));

        groups = _filterKey switch
        {
            "release" => groups.OrderBy(group => GameOrder.RankOf(group.GameLabel, group.Generation)).ThenBy(g => g.DisplayName, StringComparer.OrdinalIgnoreCase),
            "az" => groups.OrderBy(g => g.DisplayName, StringComparer.OrdinalIgnoreCase),
            _ => groups.Where(g => ShelfFilter.Matches(_filterKey, g.Generation, g.GameLabel,
                ShelfFilter.IsRomHack(g.Save.Identity, g.Save.Guess))),
        };
        _groups.Fill(groups, changed);
    }

    /// <summary>Direct link to a single save file (the escape hatch when detection can't find it).</summary>
    /// <param name="whichTrainer">Asks whose boxes to open in a file several trainers share (Battle Revolution), by its
    /// document id: no trainer when there is nothing to choose, no go when the player backed out.</param>
    [RelayCommand]
    private async Task LinkFileAsync(Func<string, Task<(bool Go, int? Trainer)>> whichTrainer)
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
            if (document is null) { Status = "Canceled."; return; }
            var (go, trainer) = await whichTrainer(document.DocumentId);
            if (!go) { Status = "Canceled."; return; }
            Status = $"Linking {document.DisplayName}…";
            await WritesDoneAsync();
            var chosen = trainer is { } number ? document with { DisplayName = SaveIdentityRules.TrainerChoice(number).Label } : document;
            await Task.Run(async () => await _sessions.OpenAsync(chosen));
            _boxBrowser.RefreshFromCurrentSession();
            OpenedSave = true;
            // The picker took a persistable grant: keep the file on the shelf across launches,
            // like a linked folder (#37). Unlink it from Manage linked storage.
            _roots.AddRoot(new WatchedRoot(EmulatorKind.LinkedFile, document.DocumentId, document.DisplayName));
            Status = "Linked.";
        }
        catch (Exception error)
        {
            // Release builds shorten framework messages to resource keys; the full error goes
            // to the copyable scan report so a player can send it.
            _scanDiagnostics.Add($"OPEN FAILED (single file) {error}");
            AppLog.Error("open", "Linking a single save file failed", error);
            Status = $"Could not link this save. {Domain.ErrorText.Plain(error)}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private readonly Dictionary<string, int> _savesPerRoot = new(StringComparer.Ordinal);

    /// <summary>Raised after a folder is linked: a title and what the scan found there, for the UI to show.</summary>
    public event Action<string, string>? LinkReported;

    /// <summary>Raised with something the player should see once, as a notice on Home.</summary>
    public event Action<string>? NoticeRaised;

    private const string CopiesNoticedKey = "backup_copies_noticed";

    /// <summary>Whether something is linked, a folder or a file.</summary>
    public bool HasLinks => _roots.GetRoots().Count > 0;

    /// <summary>What an emulator's links hold: its games on the shelf, or how many saves were found when they are all set aside.</summary>
    public (bool Linked, int Games, IReadOnlyList<SaveCard> Cards) LinkedTo(EmulatorKind kind)
    {
        var roots = _roots.GetRoots().Where(root => root.Kind == kind).ToList();
        if (roots.Count == 0) return (false, 0, []);
        var cards = Groups.Where(card => card.Saves.Any(save => save.Emulator == kind)).ToList();
        return (true, cards.Count > 0 ? cards.Count : roots.Sum(root => _savesPerRoot.GetValueOrDefault(root.TreeId)), cards);
    }

    /// <summary>Asks for an emulator's folder and reads it, for a screen that says itself what was found. False when none was chosen.</summary>
    public async Task<bool> LinkQuietlyAsync(EmulatorKind kind)
    {
        await FreeAsync();
        if (await PickRootAsync(kind) is null) return false;
        await RescanAsync();
        return true;
    }

    /// <summary>Asks for one save file and puts it on the shelf without opening it. Null when none was chosen; false when it is no save.</summary>
    public async Task<bool?> LinkFileQuietlyAsync()
    {
        await FreeAsync();
        if (await _filePicker.PickSaveAsync() is not { } document) return null;
        var root = new WatchedRoot(EmulatorKind.LinkedFile, document.DocumentId, document.DisplayName);
        var known = _roots.GetRoots().Any(r => r.TreeId == root.TreeId);
        _roots.AddRoot(root);
        await RescanAsync();
        if (_savesPerRoot.GetValueOrDefault(root.TreeId) > 0) return true;
        // Nothing readable in it: it doesn't stay among the links.
        if (!known) _roots.RemoveRoot(root);
        return false;
    }

    /// <summary>The first scan of a launch may still run: a link waits for it instead of being lost.</summary>
    private async Task FreeAsync()
    {
        while (IsBusy && !ReleaseIfStuck()) await Task.Delay(50);
    }

    private async Task<PickedFolder?> PickRootAsync(EmulatorKind kind)
    {
        var folder = await _folderPicker.PickFolderAsync();
        if (folder is not null) _roots.AddRoot(new WatchedRoot(kind, folder.TreeId, folder.DisplayName));
        return folder;
    }

    private async Task AddRootAndScanAsync(EmulatorKind kind)
    {
        if (IsBusy) return;
        PickedFolder? folder;
        try { folder = await PickRootAsync(kind); }
        catch (InvalidOperationException error)
        {
            AppLog.Error("link", $"The folder of {kind} could not be asked for", error);
            NoticeRaised?.Invoke(Domain.ErrorText.Plain(error));
            return;
        }
        if (folder is null) return;
        await RescanAsync();

        // Always say what the link found: "linked" with an empty shelf reads as broken.
        var found = _savesPerRoot.GetValueOrDefault(folder.TreeId);
        var emulator = SaveDescriptions.EmulatorName(kind);
        if (found > 0)
        {
            // Copies among them are said here too: the shelf shows fewer cartridges than "found".
            var copies = _detected.Count(kept => kept.Save.IsCopy && kept.Save.DocumentId.StartsWith(folder.TreeId, StringComparison.Ordinal));
            // How many of those the shelf set aside, said as a number: the shelf shows fewer cartridges than "found".
            var aside = HiddenSaves.Count(save => save.IsCopy && save.DocumentId.StartsWith(folder.TreeId, StringComparison.Ordinal));
            LinkReported?.Invoke($"{emulator} linked",
                $"Found {found} Pokémon save{(found == 1 ? "" : "s")} in {folder.DisplayName}."
                + (aside == 0 ? ""
                    : $" {aside} backup {(aside == 1 ? "copy is" : "copies are")} not on Home"
                        + ": find them in Saves."));
            return;
        }
        var rejected = _rejectedCandidates.Count(r => r.StartsWith($"{kind}:", StringComparison.Ordinal));
        LinkReported?.Invoke($"No saves found in {folder.DisplayName}",
            (rejected > 0 ? $"{Words.Count(rejected, "file")} looked like {(rejected == 1 ? "a save" : "saves")} but couldn't be read. " : "")
            + WhereToPoint(kind));
    }

    /// <summary>Which folder to pick, per emulator, for the "nothing found" message.</summary>
    private static string WhereToPoint(EmulatorKind kind) => $"Folder to choose: {Views.AddGamesPage.FolderOf(kind)}";

    /// <summary>
    /// The last edit of the open save is written before its file is read again or another save takes its place.
    /// One that takes too long doesn't keep the player out: the box screen notices a save opened under its write.
    /// </summary>
    private Task WritesDoneAsync() => Task.WhenAny(_boxBrowser.SettledAsync(), Task.Delay(TimeSpan.FromSeconds(10)));

    public async Task OpenAsync(DetectedSave save)
    {
        // Reset before the busy check: a call that opens nothing never reports the last save as opened.
        OpenedSave = false;
        if (IsBusy) return;
        try
        {
            _busyWith = $"opening {save.GameLabel}";
            IsBusy = true;
            Status = $"Opening {save.GameLabel}…";
            // EngineHint carries the chosen game (FireRed vs LeafGreen), never the custom
            // name; the session service reads the chosen engine route from the store.
            await WritesDoneAsync();
            var syncWatch = System.Diagnostics.Stopwatch.StartNew();
            // Off the screen's thread from the start: Android opens the file before the first await,
            // which held back the page Home shows meanwhile.
            var opening = Task.Run(async () => await _sessions.OpenAsync(new PickedDocument(save.DocumentId, save.EngineHint)));
            PerfTrace.Log("open.ui-thread-blocked", syncWatch);
            await opening;
            syncWatch.Restart();
            _boxBrowser.RefreshFromCurrentSession();
            PerfTrace.Log("open.refresh-snapshot", syncWatch);
            OpenedSave = true;
            AppLog.Info("open", $"Opened {save.GameLabel} ({save.Emulator}, gen {save.Generation})");
            Status = "Opened.";
        }
        catch (Exception error)
        {
            _scanDiagnostics.Add($"OPEN FAILED {save.FileName} {error}");
            AppLog.Error("open", $"Opening {save.GameLabel} ({save.Emulator}, {save.FileName}) failed", error);
            Status = $"Could not open this save. {Domain.ErrorText.Plain(error)}";
        }
        finally
        {
            IsBusy = false;
        }
    }

}
