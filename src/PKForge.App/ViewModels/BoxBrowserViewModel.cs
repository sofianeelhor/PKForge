using CommunityToolkit.Mvvm.ComponentModel;
using PKForge.App.Services;
using PKForge.Domain;

namespace PKForge.App.ViewModels;

public partial class BoxBrowserViewModel : ObservableObject, IBoxPager
{
    private readonly ISaveSessionService _sessions;
    private readonly ILegalityService _legality;
    private readonly ISafeSaveWriter _writer;
    private readonly Theme.ThemeService _theme;
    private readonly ILegalizerService? _legalizer;

    private SlotSummary[] _slots = [];
    /// <summary>One legality sweep's verdicts; reused until the save is written again.</summary>
    private readonly LegalitySweepCache _sweep = new();

    /// <summary>How many safe writes have been committed on the open save. Legality
    /// verdicts are only valid within one generation: every write bumps this, so the
    /// sweep cache goes stale the moment the save changes underneath it.</summary>
    public long MutationGeneration { get; private set; } = 1;
    private (string DocumentId, DateTimeOffset At)? _written;

    /// <summary>When PKForge last wrote the open save; null when it only read it. The shelf's own date is from its last scan.</summary>
    public DateTimeOffset? WrittenAt => _written is { } last && last.DocumentId == _sessions.Current?.Document.DocumentId ? last.At : null;

    /// <summary>Invalidates the legality sweep: the cached verdicts drop until the next scan.</summary>
    private void BumpMutationGeneration()
    {
        MutationGeneration++;
        OnPropertyChanged(nameof(LegalitySweep));
    }

    public BoxBrowserViewModel(ISaveSessionService sessions, ILegalityService legality, ISafeSaveWriter writer, Theme.ThemeService theme, ILegalizerService? legalizer = null)
    {
        _sessions = sessions;
        _legality = legality;
        _writer = writer;
        _theme = theme;
        _legalizer = legalizer;
    }

    [ObservableProperty] private SaveSnapshot? _save;
    [ObservableProperty] private int _boxIndex;
    [ObservableProperty] private int _selectedSlot = -1;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _isBusy;

    // The last status that reported a write which happened ("Saved.", "Copied 2 Pokémon to the
    // Bank."): such a line is good news without having to name its restore point.
    private string? _wroteStatus;

    /// <summary>How the box screen's notice shows <see cref="Status"/>.</summary>
    public NoticeTone StatusTone => StatusNotice.ToneOf(Status, wrote: _wroteStatus is not null && Status == _wroteStatus);

    /// <summary>
    /// Reports a write that happened. The restore point it made is never named: it is in
    /// Restore points for whoever needs it. Said again even when the words are the same as the
    /// last notice, so a second "Saved." is not silent.
    /// </summary>
    public void ReportWrite(string message)
    {
        _wroteStatus = message;
        if (Status == message) OnPropertyChanged(nameof(Status));
        else Status = message;
    }

    // Structured connection facts for the blueprint chips (never merged into one status blob).
    [ObservableProperty] private string _connectedName = "";
    [ObservableProperty] private int _connectedGeneration;
    [ObservableProperty] private bool _isConnected;

    [ObservableProperty] private EntityDetail? _selected;
    [ObservableProperty] private string _legalityBadge = string.Empty;
    /// <summary>The selected slot's legality checks by topic; null until a verdict arrives.</summary>
    [ObservableProperty] private IReadOnlyList<LegalityCheck>? _legalityChecks;
    [ObservableProperty] private string _legalityText = string.Empty;


    // The open page and the number of boxes, asked several times a frame. _slots is replaced, never written
    // into, so the array they were read from says whether they still hold.
    private sealed record PageRows(SlotSummary[] Of, int Box, SlotSummary[] Rows);
    private sealed record BoxTotal(SlotSummary[] Of, int Count);
    private PageRows? _page;
    private BoxTotal? _boxes;

    public IReadOnlyList<SlotSummary> VisibleSlots
    {
        get
        {
            if (_page is { } page && ReferenceEquals(page.Of, _slots) && page.Box == BoxIndex) return page.Rows;
            var (slots, box) = (_slots, BoxIndex);
            var rows = box == -1
                ? Enumerable.Range(0, 6).Select(i =>
                    slots.FirstOrDefault(x => x.Box == -1 && x.Slot == i) is { Box: -1 } found
                        ? found
                        : new SlotSummary(-1, i, null, null, false, true)).ToArray()
                : slots.Where(x => x.Box == box).OrderBy(x => x.Slot).ToArray();
            _page = new PageRows(slots, box, rows);
            return rows;
        }
    }

    public int BoxCount
    {
        get
        {
            if (_boxes is { } kept && ReferenceEquals(kept.Of, _slots)) return kept.Count;
            var slots = _slots;
            var count = slots.Length == 0 ? 0 : slots.Max(x => x.Box) + 1;
            _boxes = new BoxTotal(slots, count);
            return count;
        }
    }

    // One check at a time: a slot already left is not judged, and quick steps don't pile checks up.
    private readonly SemaphoreSlim _oneCheck = new(1, 1);
    private CancellationTokenSource? _check;

    partial void OnSelectedChanged(EntityDetail? value) => _check?.Cancel();

    public void SelectSlot(int slot)
    {
        if (Save is null) return;
        var engineSession = _sessions.CurrentSession;
        if (engineSession is null) return;
        var count = BoxIndex == -1 ? 6 : _slots.Count(x => x.Box == BoxIndex);
        if (slot < 0 || slot >= count) return;

        SelectedSlot = slot;
        var detail = engineSession.ReadEntity(BoxIndex, slot);
        Selected = detail;
        _theme.ApplyTypes(detail.Types);
        LegalityChecks = null;
        if (detail.IsEmpty)
        {
            LegalityBadge = string.Empty;
            LegalityText = "Empty slot.";
            return;
        }

        // A fresh sweep already holds this verdict and its full report text, so the
        // cursor info answers instantly; otherwise analyze just this slot off-thread.
        var documentId = _sessions.Current?.Document.DocumentId;
        if (documentId is not null &&
            _sweep.TryGetVerdict(documentId, MutationGeneration, BoxIndex, slot, out var cached) &&
            cached is not null)
        {
            LegalityChecks = cached.Checks;
            LegalityBadge = cached.Valid ? "✓" : "✗";
            LegalityText = string.Join('\n', cached.Report);
            return;
        }

        // No transient "analyzing" flash: stay blank until the verdict is ready.
        LegalityBadge = string.Empty;
        LegalityText = string.Empty;
        // Romhacks PKHeX cannot judge (Luminescent Platinum's own species and forms) get no
        // verdict at all rather than a false "illegal".
        if (!engineSession.SupportsLegalityAnalysis) return;
        _check?.Cancel();
        _check = new CancellationTokenSource();
        var (box, wanted) = (BoxIndex, _check.Token);
        Task.Run(async () =>
        {
            LegalityReport report;
            await _oneCheck.WaitAsync(wanted);
            try
            {
                if (wanted.IsCancellationRequested) return;
                report = _legality.Analyze(engineSession, box, slot);
            }
            finally { _oneCheck.Release(); }
            MainThread.BeginInvokeOnMainThread(() =>
            {
                // Same slot is not enough: a move reselects it with new contents meanwhile.
                if (SelectedSlot != slot || !ReferenceEquals(Selected, detail)) return;
                LegalityChecks = report.Checks;
                LegalityBadge = report.Valid ? "✓" : "✗";
                LegalityText = string.Join('\n', report.Lines);
            });
        }, wanted);
    }

    /// <summary>The save was closed underneath the browser (it changed on disk and could not be
    /// reopened): the grid empties and every write path sees "No save is open".</summary>
    public void Disconnect()
    {
        if (CarrySource is not null) CancelCarry();
        _slots = [];
        Save = null;
        SelectedSlot = -1;
        Selected = null;
        IsConnected = false;
        ConnectedName = "";
        OnPropertyChanged(nameof(VisibleSlots));
        OnPropertyChanged(nameof(BoxCount));
        BumpMutationGeneration();
    }

    /// <summary>
    /// The open save's slots as they are now. <see cref="Save"/> is the picture taken when the
    /// save was opened and is stale from the first write on, so whatever looks for an empty
    /// slot asks here: a second arrival must not be given the room the first one took.
    /// </summary>
    public IReadOnlyList<SlotSummary> LiveSlots => _sessions.CurrentSession?.Snapshot.Slots ?? Save?.Slots ?? [];

    /// <summary>How many slots one box of the open save holds: 30, or 20 in the Game Boy games.</summary>
    public int BoxCapacity => Save?.Slots.Count(s => s.Box == 0) is > 0 and var capacity ? capacity : 30;

    /// <summary>Re-reads the grid from the session service's current save (after a restore or detected-save open).</summary>
    public void RefreshFromCurrentSession()
    {
        var session = _sessions.Current;
        if (session is null) return;
        // The slot the hand took from may hold another Pokémon now, or be another save's.
        if (CarrySource is not null) CancelCarry();
        _marks.Know(_slots = session.Snapshot.Slots.ToArray());
        Save = session.Snapshot;
        BoxIndex = Math.Min(BoxIndex, Math.Max(0, BoxCount - 1));
        SelectedSlot = -1;
        Selected = null;
        OnPropertyChanged(nameof(VisibleSlots));
        OnPropertyChanged(nameof(BoxCount));
        ConnectedName = session.Document.DisplayName;
        ConnectedGeneration = session.Snapshot.Generation;
        IsConnected = true;
        BumpMutationGeneration();
        Status = "READY";
    }

    // ── Legality sweep: cached verdicts for the whole save ──

    /// <summary>The last sweep's verdicts while they still match the save's write
    /// generation; null once anything has been written (rescanned on the next check).</summary>
    public IReadOnlyList<SlotLegality>? LegalitySweep =>
        _sweep.IsFresh(_sessions.Current?.Document.DocumentId ?? string.Empty, MutationGeneration)
            ? _sweep.Results
            : null;

    /// <summary>Verdicts for every occupied slot. A fresh cache returns immediately;
    /// otherwise the whole save is rescanned off-thread (onRescan fires first so the
    /// caller can show progress). The result is cached for the current write generation.</summary>
    public async Task<IReadOnlyList<SlotLegality>> GetLegalitySweepAsync(
        Action? onRescan = null, Action<int, int>? onProgress = null, CancellationToken cancellation = default)
    {
        var engineSession = _sessions.CurrentSession;
        var documentId = _sessions.Current?.Document.DocumentId ?? string.Empty;
        if (engineSession is null || documentId.Length == 0)
            return [];
        if (_sweep.IsFresh(documentId, MutationGeneration) && _sweep.Results is not null)
            return _sweep.Results;

        onRescan?.Invoke();
        // A write meanwhile makes these the verdicts of the slots before it: they are not kept.
        var generation = MutationGeneration;
        var results = await Task.Run(() => _legality.Sweep(engineSession, onProgress, cancellation), cancellation);
        if (generation == MutationGeneration) _sweep.Store(documentId, generation, results);
        OnPropertyChanged(nameof(LegalitySweep));
        return results;
    }

    /// <summary>
    /// True when the open save refuses ordinary writes (read-only identity, unconfirmed
    /// layout risk); <see cref="Status"/> then carries why. A move to another game asks
    /// this before writing the destination, so a source that cannot release the Pokémon
    /// never ends up with a clone in both games.
    /// </summary>
    public bool OpenSaveRefusesWrites()
    {
        if (_sessions.Current is not { } session) return false;
        if (_writer.WhyWritesAreRefused(session.Document.DocumentId, session.Snapshot) is not { } reason) return false;
        Status = reason;
        return true;
    }

    /// <summary>
    /// The open save's layout verdict (<see cref="LayoutRiskKind"/>), analysed off-thread: the
    /// first call re-parses and round-trips the whole file, later calls and every write hit
    /// the writer's per-document cache. Null when no save is open or the engine is confident.
    /// </summary>
    public async Task<LayoutRisk?> AssessOpenSaveLayoutAsync()
    {
        if (_sessions.Current is not { } session) return null;
        return await Task.Run(() => _writer.LayoutRiskOf(session.Document.DocumentId, session.Snapshot));
    }

    /// <summary>
    /// Asks the player whether to edit a suspected ROM hack at their own risk when a write is
    /// refused for it (set by the page that can show the question). True = go ahead.
    /// </summary>
    public Func<string, Task<bool>>? ConfirmHackRisk { get; set; }

    /// <summary>"Edit at my own risk" for a suspected ROM hack: persisted per document by the writer.</summary>
    public void AcceptHackRisk()
    {
        if (_sessions.Current is { } session) _writer.ConfirmLayoutRisk(session.Document.DocumentId);
    }

    /// <summary>
    /// Asks about a suspected ROM hack before anything is written, for an edit that writes elsewhere too: left
    /// on that question, the app may be closed with only the other half done. False, with why, when the save stays read-only.
    /// </summary>
    public async Task<bool> SettleHackRiskAsync()
    {
        if (_sessions.Current is not { } session) return true; // the edit itself says that none is open
        var id = session.Document.DocumentId;
        string? Refused() => _writer.WhyWritesAreRefused(id, session.Snapshot);
        if (await Task.Run(Refused) is not { } why) return true;
        if (ConfirmHackRisk is { } confirm && await Task.Run(() => _writer.AwaitsHackRisk(id, session.Snapshot)) && await confirm(why)
            && _sessions.Current?.Document.DocumentId == id)
        {
            AcceptHackRisk();
            if (await Task.Run(Refused) is null) return true;
        }
        Status = why;
        return false;
    }

    /// <summary>True when ordinary writes of the open save are refused, without touching <see cref="Status"/>.</summary>
    public bool OpenSaveIsReadOnly =>
        _sessions.Current is { } session && _writer.WhyWritesAreRefused(session.Document.DocumentId, session.Snapshot) is not null;

    /// <summary>Whether an edit that was not written may be another time: nothing the player set keeps the save closed to it.</summary>
    public bool MayWriteLater => !HardcoreMode.Blocks(SaveAction.EditMon, out _) && !OpenSaveIsReadOnly;

    /// <summary>Why the last edit was not written, for a sentence that already says that it was not.</summary>
    public string WhyNotSaved => Status == GameSavedSince ? "The game saved since you opened it."
        : Status.StartsWith("Not saved. ", StringComparison.Ordinal) ? Status["Not saved. ".Length..]
        : Status.StartsWith("Not saved: ", StringComparison.Ordinal) ? char.ToUpperInvariant(Status["Not saved: ".Length]) + Status["Not saved: x".Length..]
        : Status;

    private const string GameSavedSince = "Not saved: the game saved meanwhile. Do it again.";

    /// <summary>Runs a legalizer mutation (generate/legalize) then commits it through the safe write path.</summary>
    public Task<bool> RunLegalizerAsync(Func<ILegalizerService, ISaveEngineSession, GenerationOutcome> operation, int slot,
        SaveAction action = SaveAction.CreateMon)
    {
        var legalizer = _legalizer;
        if (legalizer is null)
        {
            Status = "Legalizer unavailable.";
            return Task.FromResult(false);
        }
        var description = Selected is { IsEmpty: false } detail
            ? $"Legalize {EditorSubject(detail)} ({SlotLabel(BoxIndex, slot)})"
            : null;
        return RunMutationAsync(session => operation(legalizer, session), slot, changeDescription: description, action: action);
    }

    /// <summary>Runs any slot mutation then commits it through the safe write path (validate → backup → atomic write).
    /// Hardcore mode is enforced here, at the one funnel every save write passes through:
    /// a refused <paramref name="action"/> skips the operation entirely - so nothing is
    /// even staged in the live session - and shows the reason instead of writing.</summary>
    /// <param name="scope">The slots that may differ, for an edit of known reach: the writer refuses anything else.</param>
    /// <param name="lands">The place a newcomer is put at, when it may not be in the open box: the page opens there.</param>
    public async Task<bool> RunMutationAsync(Func<ISaveEngineSession, GenerationOutcome> operation, int slot,
        bool refreshSlot = true, string? changeDescription = null, SaveAction action = SaveAction.EditMon, WriteScope? scope = null, SlotRef? lands = null)
    {
        if (HardcoreMode.Blocks(action, out var hardcoreStatus))
        {
            Status = hardcoreStatus;
            return false;
        }

        var asked = _sessions.CurrentSession;
        if (asked is null || _sessions.Current is null)
        {
            Status = "No save is open.";
            return false;
        }

        var held = false;
        (string To, string Said)? written = null;
        var (box, cursor, places) = (BoxIndex, SelectedSlot, _places);
        try
        {
            IsBusy = true;
            _edits++;
            // The moves already dropped are written first, and none is made before this is written: until
            // the end, the session is this edit's alone, on whichever thread it is.
            await _writes.WaitAsync();
            held = true;
            var engineSession = _sessions.CurrentSession;
            var session = _sessions.Current;
            if (engineSession is null || session is null || !ReferenceEquals(engineSession, asked))
            {
                // The save was read again meanwhile (a move that could not be written): the slot asked for may hold another Pokémon.
                Status = "Not saved: the save was loaded again. Try again.";
                return false;
            }
            if (places != _places && action is not (SaveAction.EditInventory or SaveAction.EditTrainer or SaveAction.EditDex or SaveAction.EditWorld or SaveAction.RepairRtc))
            {
                // The edit before this one made others change places: what was chosen may stand elsewhere, or a free slot be taken.
                Status = "Not saved: the Pokémon changed places. Try again.";
                return false;
            }
            var documentId = session.Document.DocumentId;
            // In Let's Go one edit can move everybody: the marks go with their Pokémon.
            var list = OneList;
            var marked = list && _marks.Count > 0 ? _marks.Staying([]) : null;
            var packing = ListPacking.None;
            var landing = lands ?? new SlotRef(box, slot);
            ReadOnlyMemory<byte> candidate = default;
            var outcome = await Task.Run(() =>
            {
                var result = operation(engineSession);
                if (!result.Success) return result;
                // The first two generations and Let's Go keep their boxes as lists: what was put further down moves up.
                packing = engineSession.PackListBoxes();
                if (landing.Box >= 0) landing = packing.Of(landing);
                // The party closes up too.
                else if (refreshSlot && landing.Slot < 6 && action is SaveAction.CreateMon or SaveAction.InjectEvent or SaveAction.Duplicate)
                    while (landing.Slot > 0 && engineSession.ReadEntity(-1, landing.Slot).IsEmpty) landing = landing with { Slot = landing.Slot - 1 };
                candidate = engineSession.Serialize();
                return result;
            });
            (_packing, slot) = (packing, landing.Slot);
            var packed = packing.Moved;
            if (!outcome.Success)
            {
                // A refused edit (Make mine on an event gift, say) leaves the player on the same
                // Pokémon with the reason, not on an empty editor with nothing selected.
                var (keepBox, keepSlot) = (BoxIndex, SelectedSlot);
                DiscardPartialEdits();
                if (_sessions.Current is not null && keepSlot >= 0)
                {
                    BoxIndex = keepBox;
                    SelectSlot(keepSlot);
                }
                Status = outcome.Message;
                return false;
            }

            // Packing a list of boxes moves the Pokémon after it too.
            var described = changeDescription ?? outcome.Message;
            Task<SaveWriteReceipt> WriteAsync() => Task.Run(() => (scope is null || (packed && !list)
                ? _writer.WriteAsync(documentId, session.Snapshot, candidate, described)
                : _writer.WriteScopedAsync(documentId, session.Snapshot, candidate, scope, described)).AsTask());
            SaveWriteReceipt receipt;
            try
            {
                receipt = await WriteAsync();
            }
            catch (UnsafeSaveWriteException refused) when (refused.RequiresConfirmation && ConfirmHackRisk is { } confirm)
            {
                // A suspected ROM hack: ask right here, at the edit, and keep the edit if the
                // player takes the risk. The restore point is still made before writing.
                if (!await confirm(refused.Message)) throw;
                AcceptHackRisk();
                receipt = await WriteAsync();
            }
            // From here on the edit is made, whatever goes wrong after it: a caller told otherwise would take the
            // Pokémon or the items back from where they went too.
            if (receipt.Changed)
            {
                written = (documentId, outcome.Message);
                Written(documentId);
            }
            var now = await Task.Run(() =>
            {
                if (receipt.Changed)
                {
                    _sessions.MarkWritten(documentId, candidate); // the National Pokédex and the achievements read the session here
                    engineSession.CommitHistory(); // the trips happened: the save holding them is written
                }
                // Another save may be open by now, and this one closed.
                return ReferenceEquals(_sessions.CurrentSession, engineSession) ? engineSession.Snapshot.Slots : [];
            });
            if (LoadedMeanwhile(engineSession, documentId))
            {
                if (receipt.Changed) ReportWrite(outcome.Message);
                return true;
            }

            if (_edits > 1 && !SlotPlanning.SamePlaces(_slots, now, landing)) _places++;
            // Whoever leaves the party, the others close up behind: every place is read again.
            var party = refreshSlot && (box == -1 || landing.Box == -1);
            // Let's Go shows its party in its boxes too: both are read again.
            if (packed || party || list) ShowSlots(now, includeEmptyPartySlots: party);
            if (packed && marked is not null) _marks.Resume(marked, packing);
            // Another one may have slid to where the one in the hand was picked up.
            if (CarrySource is { } hand && (party && hand.Box == -1 || packing.Of(new SlotRef(hand.Box, hand.Slot)) != new SlotRef(hand.Box, hand.Slot))) CancelCarry();
            if (refreshSlot)
            {
                if (landing.Box != box && BoxIndex == box) BoxIndex = landing.Box;
                if (!packed && !party && !list) ShowSlot(now, landing);
                OnPropertyChanged(nameof(VisibleSlots));
                // Someone who went to another box or slot while this was written is left there.
                if (BoxIndex == landing.Box && SelectedSlot == cursor) SelectSlot(slot);
                else if (SelectedSlot >= 0) SelectSlot(SelectedSlot);
            }
            if (receipt.Changed) ReportWrite(outcome.Message);
            // "Already legal." says it all; anything else gets the plain answer that nothing moved.
            else Status = outcome.Message.StartsWith("Already", StringComparison.OrdinalIgnoreCase) ? outcome.Message : "Nothing changed.";
            return true;
        }
        catch (SaveChangedOutsideException)
        {
            AppLog.Warn("edit", $"Not written: the file changed since it was opened ({action})");
            await LoadChangedAsync(asked);
            return false;
        }
        catch (Exception error) when (written is not null)
        {
            AppLog.Error("edit", $"Written, but the page could not follow ({action})", error);
            if (_sessions.Current?.Document.DocumentId == written.Value.To) DiscardPartialEdits();
            ReportWrite(written.Value.Said);
            return true;
        }
        catch (Exception error)
        {
            // Another save opened meanwhile holds nothing of this edit.
            if (_sessions.CurrentSession is not { } open || ReferenceEquals(open, asked)) DiscardPartialEdits();
            AppLog.Error("edit", $"Edit aborted ({action})", error);
            Status = $"Not saved. {ErrorText.Plain(error)}";
            return false;
        }
        finally
        {
            _edits--;
            if (held) _writes.Release();
            IsBusy = _edits + _movesInFlight > 0;
        }
    }

    /// <summary>
    /// The game wrote the open save's file since it was read: what was asked is dropped and the file is read again,
    /// or the next write would undo what was played. The marks go too, others may stand there now.
    /// </summary>
    /// <param name="asked">The session it was asked of.</param>
    public async Task LoadChangedAsync(ISaveEngineSession asked)
    {
        if (!ReferenceEquals(_sessions.CurrentSession, asked) || _sessions.Current is not { } session)
        {
            Status = "Not saved: the save was loaded again. Try again.";
            return;
        }
        var (box, slot) = (BoxIndex, SelectedSlot);
        string said;
        try
        {
            await Task.Run(async () => await _sessions.OpenAsync(session.Document));
            RefreshFromCurrentSession();
            said = GameSavedSince;
        }
        catch (Exception error)
        {
            AppLog.Error("edit", "The save changed and could not be read again", error);
            DiscardPartialEdits();
            said = error is InvalidDataException ? "Not saved: the save file may be damaged. Put it back from Restore points."
                : $"Not saved: the file changed since you opened it. {ErrorText.Plain(error)}";
        }
        ClearMarksQuietly();
        if (_sessions.Current is not null)
        {
            BoxIndex = Math.Min(box, Math.Max(0, BoxCount - 1));
            if (slot >= 0) SelectSlot(slot);
        }
        Status = said;
    }

    private void Written(string documentId)
    {
        _written = (documentId, DateTimeOffset.Now);
        BumpMutationGeneration();
    }

    /// <summary>
    /// True when the open session is no longer the one just written: the grid isn't its own any more. The same
    /// save opened again (or taken back to its file) while it was being written is older than the file, and its
    /// next write would undo the edit: it is read again.
    /// </summary>
    private bool LoadedMeanwhile(ISaveEngineSession written, string documentId)
    {
        if (ReferenceEquals(_sessions.CurrentSession, written)) return false;
        if (_sessions.Current?.Document.DocumentId == documentId) DiscardPartialEdits();
        return true;
    }

    /// <summary>Edits made on the live session and not kept: the save goes back to its last written bytes,
    /// the cursor stays on the same Pokémon.</summary>
    public void DropUnsavedEdits(int box, int slot)
    {
        DiscardPartialEdits();
        if (_sessions.Current is null) return;
        BoxIndex = box;
        SelectSlot(slot);
    }

    /// <summary>A failed mutation may have half-applied its edits to the live session; they are
    /// dropped by reopening from the last written bytes, so the next write cannot carry them.</summary>
    private void DiscardPartialEdits()
    {
        try
        {
            _sessions.RevertToBaseline();
            RefreshFromCurrentSession();
        }
        catch (Exception)
        {
            // The baseline would not reopen: the session was closed rather than kept stale.
        }
        if (_sessions.Current is null) Disconnect();
    }

    // A box of 20 or 25 stands in five columns, any other in six; the party in one.
    private int GridColumns => _slots.Count(x => x.Box == BoxIndex) is 20 or 25 ? 5 : 6;

    // ── Organizer: the PC's multi-select cursor ──
    // Marks live in StorageMarks (pure, unit-tested) and survive L/R box changes; the
    // grid reads IsMarked/PendingRectangle, the page drives the gestures.

    [ObservableProperty] private bool _selectMode;
    private readonly StorageMarks _marks = new();

    public int MarkedCount => _marks.Count;
    public IReadOnlyList<(int Box, int Slot)> MarkedSlots => _marks.Ordered;
    /// <summary>Every place a marked Pokémon is shown at: Let's Go shows a team member in the party and in the boxes.</summary>
    public IReadOnlyList<(int Box, int Slot)> MarkedPlaces => _marks.Shown;
    public bool IsMarked(int box, int slot) => _marks.Contains(box, slot);
    public bool CurrentBoxFullyMarked => _marks.IsPageFullyMarked(_slots, BoxIndex);
    private int PageColumns => BoxIndex == -1 ? 1 : GridColumns;

    /// <summary>The rectangle a held Y / drag gesture is spanning on the open page, and
    /// whether releasing it marks or unmarks; null while no gesture is in flight.</summary>
    public (int From, int To, bool Mark)? PendingRectangle { get; private set; }

    public bool InPendingRectangle(int slot) =>
        PendingRectangle is { } r && StorageRectangle.Contains(r.From, r.To, slot, PageColumns);

    public void EnterSelectMode()
    {
        CancelCarry();
        SelectMode = true;
        Status = "MULTI-SELECT";
        OnPropertyChanged(nameof(MarkedCount));
    }

    public void ExitSelectMode()
    {
        SelectMode = false;
        PendingRectangle = null;
        _marks.Clear();
        Status = "READY";
        OnPropertyChanged(nameof(MarkedCount));
    }

    /// <summary>Leaves the marking once nothing is marked, without a word: a write's own message stays.</summary>
    public void EndSelectMode()
    {
        SelectMode = false;
        PendingRectangle = null;
        OnPropertyChanged(nameof(MarkedCount));
    }

    /// <summary>"Select all in this box" on one button: marks the page, or clears it when
    /// every Pokémon on it is already marked. Works on the party page too.</summary>
    public bool ToggleBoxMarks()
    {
        var marked = _marks.TogglePage(_slots, BoxIndex);
        AnnounceMarks(marked ? $"{PageName} MARKED" : $"{PageName} CLEARED");
        return marked;
    }

    /// <summary>Marks every Pokémon stored in the boxes (the party stays out: it cannot be emptied).</summary>
    public int MarkAllBoxes()
    {
        _marks.MarkAllBoxes(_slots);
        AnnounceMarks("ALL BOXES MARKED");
        return _marks.Count;
    }

    /// <summary>Marks every Pokémon in the given boxes (hand-off from the box manager).</summary>
    public int MarkBoxes(IReadOnlyCollection<int> boxes)
    {
        _marks.MarkBoxes(_slots, boxes);
        AnnounceMarks("BOXES MARKED");
        return _marks.Count;
    }

    /// <summary>Every slot of the open save (boxes, then the party when the save has one).</summary>
    public IReadOnlyList<SlotSummary> AllSlots => _slots;

    /// <summary>Marks the given slots (the held-item finder's hand-off); returns the mark count.</summary>
    public int MarkSlots(IReadOnlyCollection<(int Box, int Slot)> targets)
    {
        _marks.MarkSlots(_slots, targets);
        AnnounceMarks($"{targets.Count} MARKED");
        return _marks.Count;
    }

    /// <summary>Flips the marks of the open box: marked become unmarked and the rest marked.</summary>
    public void InvertBoxMarks()
    {
        _marks.InvertPage(_slots, BoxIndex);
        AnnounceMarks($"{PageName} INVERTED");
    }

    public void ClearMarks()
    {
        _marks.Clear();
        AnnounceMarks("MARKS CLEARED");
    }

    /// <summary>Clears the marks after a write without overwriting the write's own status line.</summary>
    public void ClearMarksQuietly()
    {
        _marks.Clear();
        PendingRectangle = null;
        OnPropertyChanged(nameof(MarkedCount));
    }

    /// <summary>Clears the marks of some of them, the same way.</summary>
    public void UnmarkQuietly(IEnumerable<(int Box, int Slot)> places)
    {
        foreach (var (box, slot) in places)
            if (_marks.Contains(box, slot)) _marks.Toggle(_slots, box, slot);
        OnPropertyChanged(nameof(MarkedCount));
    }

    /// <summary>Marks/unmarks an occupied slot; false when the slot is empty.</summary>
    public bool ToggleMark(int slot)
    {
        if (!_marks.Toggle(_slots, BoxIndex, slot)) return false;
        AnnounceMarks(null);
        return true;
    }

    /// <summary>Starts a rectangle gesture on a slot: the anchor flips like a tap, and the
    /// rectangle then paints the anchor's new state (mark, or erase when it was unmarked).</summary>
    public void BeginRectangle(int slot)
    {
        var toggled = _marks.Toggle(_slots, BoxIndex, slot);
        PendingRectangle = (slot, slot, !toggled || _marks.Contains(BoxIndex, slot));
        AnnounceMarks(null);
    }

    /// <summary>
    /// A held still on a slot closes the hand on the whole selection: the press that began
    /// there is taken back as a mark or unmark, and the Pokémon under the cursor joins the
    /// group. Returns how many Pokémon the hand now holds.
    /// </summary>
    public int GatherMarks()
    {
        if (PendingRectangle is { } pressed)
        {
            PendingRectangle = null;
            if (!_marks.Contains(BoxIndex, pressed.From)) _marks.Toggle(_slots, BoxIndex, pressed.From);
        }
        OnPropertyChanged(nameof(MarkedCount));
        return _marks.Count;
    }

    /// <summary>The first <paramref name="max"/> marked Pokémon, in mark order: what the hand shows of a carried group.</summary>
    public IReadOnlyList<SlotSummary> MarkedSummaries(int max) =>
    [
        .. _marks.Ordered.Take(max)
            .Select(mark => _slots.FirstOrDefault(s => s.Box == mark.Box && s.Slot == mark.Slot))
            .OfType<SlotSummary>()
            .Where(s => s.Species is not null),
    ];

    public void ExtendRectangle(int slot)
    {
        if (PendingRectangle is not { } r || slot < 0) return;
        PendingRectangle = r with { To = slot };
        var span = VisibleSlots.Count(s => s.Species is not null && InPendingRectangle(s.Slot));
        Status = $"MULTI-SELECT - {(r.Mark ? "MARKING" : "UNMARKING")} {span} · RELEASE TO APPLY";
    }

    /// <summary>Applies the rectangle; false when it never grew past its anchor (a plain tap).</summary>
    public bool CommitRectangle()
    {
        if (PendingRectangle is not { } r) return false;
        PendingRectangle = null;
        if (r.From == r.To) { AnnounceMarks(null); return false; }
        _marks.SetRectangle(_slots, BoxIndex, r.From, r.To, PageColumns, r.Mark);
        AnnounceMarks(null);
        return true;
    }

    /// <summary>Forgets a rectangle still being swept, and the flip its first slot got: nothing was marked.</summary>
    public void DropRectangle()
    {
        if (PendingRectangle is not { } r) return;
        PendingRectangle = null;
        _marks.Toggle(_slots, BoxIndex, r.From);
        AnnounceMarks(null);
    }

    private string PageName => BoxIndex == -1 ? "PARTY" : $"BOX {BoxIndex + 1:00}";

    private void AnnounceMarks(string? what)
    {
        Status = what is null
            ? $"MULTI-SELECT - {_marks.Count} MARKED"
            : $"MULTI-SELECT - {what} · {_marks.Count} MARKED";
        OnPropertyChanged(nameof(MarkedCount));
    }

    /// <summary>
    /// Moves every marked mon into the empty box slots from <paramref name="start"/> on (the
    /// following boxes too when that box fills up). Taken slots are skipped, never replaced.
    /// One backup, one write.
    /// </summary>
    public async Task<bool> BulkMoveAsync(SlotRef start)
    {
        var marked = _marks.Ordered;
        var done = await RunMutationAsync(session =>
        {
            var targets = new Queue<SlotRef>(SlotPlanning.FreeSlotsFrom(_slots, start));
            var moved = 0;
            var leftParty = 0;
            foreach (var (box, slot) in marked)
            {
                if (!targets.TryDequeue(out var target)) break;
                // The party closes up behind each Pokémon that leaves it (marks run in slot order).
                session.MoveSlot(box, box == -1 ? slot - leftParty++ : slot, target.Box, target.Slot);
                moved++;
            }
            var leftBehind = marked.Count - moved;
            return new GenerationOutcome(moved > 0,
                moved == 0 ? $"No free slot from box {start.Box + 1} slot {start.Slot + 1} onward."
                    : $"Moved {moved} Pokémon." + (leftBehind > 0 ? $" {leftBehind} stayed (no room)." : ""));
        }, Math.Max(0, SelectedSlot), action: SaveAction.Move);
        RefreshAllSlots();
        if (done) ClearMarksQuietly();
        return done;
    }

    /// <summary>Where the carried group would land from the cursor on, and who would make room for it.</summary>
    public GroupDrop PlanDrop()
    {
        if (BoxIndex < 0 || _marks.Count == 0) return GroupDrop.None;
        // Let's Go's party stands in its boxes: the group is taken from there.
        var taken = _slots.Where(s => s.Species is not null).Select(s => new SlotRef(s.Box, s.Slot)).ToHashSet();
        return GroupDrop.Plan([.. _marks.Ordered.Select(_marks.Stored)], BoxIndex,
            _slots.Count(s => s.Box == BoxIndex), Math.Max(0, SelectedSlot), taken.Contains);
    }

    /// <summary>
    /// Sets the carried group down in the open box, from the cursor on; whoever stands there goes
    /// where the group came from. One backup, one write.
    /// </summary>
    public async Task<bool> DropGroupAsync()
    {
        var box = BoxIndex;
        // More than a box holds: they run on into the next boxes' free slots.
        if (_marks.Count > _slots.Count(s => s.Box == box)) return await BulkMoveAsync(OneList ? new SlotRef(0, 0) : new SlotRef(box, Math.Max(0, SelectedSlot)));
        var drop = PlanDrop();
        // Taken from Let's Go's party, they leave it; its last ones go first, since it closes up behind them.
        var leaving = OneList ? _marks.Ordered.Where(m => m.Box < 0).OrderByDescending(m => m.Slot).Select(m => (m.Slot, To: _marks.Stored(m))).ToList() : [];
        if (drop.Steps.Count == 0 && leaving.Count == 0)
        {
            ClearMarksQuietly();
            Status = "READY";
            return true;
        }
        var (count, trades) = (_marks.Count, drop.Trades.Count);
        var done = await RunMutationAsync(session =>
        {
            foreach (var (place, to) in leaving) session.MoveSlot(-1, place, to.Box, to.Slot);
            foreach (var (from, to) in drop.Steps) session.MoveSlot(from.Box, from.Slot, to.Box, to.Slot);
            return new GenerationOutcome(true, trades == 0 ? $"Moved {count} Pokémon." : $"Swapped {count} Pokémon with {trades}.");
        }, Math.Max(0, SelectedSlot), action: SaveAction.Move);
        RefreshAllSlots();
        if (done) ClearMarksQuietly();
        return done;
    }

    /// <summary>Releases every marked mon. One backup, one write.</summary>
    public Task<bool> BulkReleaseAsync() => BulkReleaseAsync(null);

    /// <summary>Releases only the given slots (or every marked mon when null). One backup, one write.</summary>
    /// <param name="moved">What to say of Pokémon that went to another game instead of being let go.</param>
    public async Task<bool> BulkReleaseAsync(IReadOnlyList<(int Box, int Slot)>? only, string? moved = null)
    {
        var targets = only ?? _marks.Ordered;
        var staying = OneList ? _marks.Staying(targets) : null;
        var done = await RunMutationAsync(session =>
        {
            SlotReleases.ReleaseAll(session, targets);
            return new GenerationOutcome(true, moved ?? $"Released {targets.Count} Pokémon. Bye-bye!");
        }, Math.Max(0, SelectedSlot), action: moved is null ? SaveAction.Release : SaveAction.Move);
        try
        {
            // The party and a Game Boy box close up behind whoever left: the marks follow
            // their own Pokémon, never the one that slid into a freed slot.
            if (done && staying is null) _marks.Released(targets, ListBoxes);
            RefreshAllSlots();
            if (done && staying is not null) _marks.Resume(staying, _packing);
            // Marks that no longer point at a Pokémon go; the ones that stayed (a partial
            // transfer) stay marked so the player can see what did not make it.
            _marks.Prune(_slots);
            OnPropertyChanged(nameof(MarkedCount));
        }
        catch (Exception error) when (done && error is not OutOfMemoryException)
        {
            // They are gone from the save: a failure told here would take them back from where they went too.
            AppLog.Error("edit", "The page could not follow a release that was written", error);
        }
        return done;
    }

    /// <summary>The Game Boy games keep a box as a list: whatever leaves it, the rest close up.</summary>
    private bool ListBoxes => _sessions.CurrentSession?.Storage == StorageShape.ListPerBox;

    /// <summary>Let's Go keeps all of its boxes as one list without gaps, its party among them.</summary>
    public bool OneList => _sessions.CurrentSession?.Storage == StorageShape.OneList;

    // Who changed places when the last edit closed the gaps.
    private ListPacking _packing = ListPacking.None;

    /// <summary>Where a place of the last edit is now that the boxes have closed up behind it.</summary>
    public SlotRef Now(SlotRef place) => _packing.Of(place);

    /// <summary>True when the marks would take every Pokémon out of the party.</summary>
    /// <param name="moving">Only moved, not sent away: in Let's Go the ones marked in the boxes then stay in the party.</param>
    public bool MarksEmptyTheParty(bool moving = false)
    {
        var party = _slots.Where(s => s.Box == -1 && s.Species is not null).ToList();
        return party.Count > 0 && party.All(s => moving && OneList ? _marks.Ordered.Contains((-1, s.Slot)) : _marks.Contains(-1, s.Slot));
    }

    /// <summary>Why one of the marked ones can't leave this save; null when they all can.</summary>
    public string? WhyMarksStay() => _sessions.CurrentSession is { } session
        ? _marks.Ordered.Select(m => session.WhyStays(m.Box, m.Slot)).FirstOrDefault(why => why is not null) : null;

    /// <summary>The empty slot a newcomer takes from the open box: its first one, or in Let's Go, whose boxes fill one after the other, the save's.</summary>
    public SlotRef? FreeSlot()
    {
        // The party closes up: a newcomer joins at its end.
        if (BoxIndex < 0) return _slots.Count(s => s.Box == -1 && s.Species is not null) is < 6 and var members ? new SlotRef(-1, members) : null;
        return (OneList ? SlotPlanning.FreeSlotsFrom(_slots, null) : VisibleSlots.Where(s => s.Species is null).Select(s => new SlotRef(s.Box, s.Slot)))
            .Select(at => (SlotRef?)at).FirstOrDefault();
    }

    /// <summary>Exports every marked mon; returns the written file paths for sharing.</summary>
    public IReadOnlyList<string> BulkExport(string directory)
    {
        var session = _sessions.CurrentSession;
        if (session is null) return [];
        var paths = new List<string>();
        foreach (var (box, slot) in _marks.Ordered)
        {
            var export = session.ExportSlot(box, slot);
            var path = System.IO.Path.Combine(directory, export.FileName);
            File.WriteAllBytes(path, export.Data);
            paths.Add(path);
        }
        return paths;
    }

    /// <summary>Re-reads every slot of the save into the grid model, and the selected one into the panel (after bulk mutations).</summary>
    public void RefreshAllSlots(bool includeEmptyPartySlots = false)
    {
        var session = _sessions.CurrentSession;
        if (session is null) return;
        ShowSlots(session.Snapshot.Slots, includeEmptyPartySlots);
    }

    private void ShowSlots(IReadOnlyList<SlotSummary> now, bool includeEmptyPartySlots)
    {
        // A successful party append can extend past the construction-time snapshot.
        // Only request party placeholders for that flow; box-only saves have no party.
        _slots = includeEmptyPartySlots || _slots.Any(s => s.Box == -1)
            ? [.. now.Where(s => s.Box >= 0), .. Enumerable.Range(0, 6).Select(i => now.FirstOrDefault(s => s.Box == -1 && s.Slot == i) ?? new SlotSummary(-1, i, null, null, false, true))]
            : [.. now];
        _marks.Know(_slots);
        OnPropertyChanged(nameof(VisibleSlots));
        // Another Pokémon may stand under the cursor now, or the same one changed: the panel reads it again.
        if (SelectedSlot >= 0) SelectSlot(SelectedSlot);
    }

    /// <summary>One slot of the grid as the save has it now.</summary>
    private void ShowSlot(IReadOnlyList<SlotSummary> now, SlotRef place)
    {
        var index = Array.FindIndex(_slots, x => x.Box == place.Box && x.Slot == place.Slot);
        if (index < 0 || now.FirstOrDefault(x => x.Box == place.Box && x.Slot == place.Slot) is not { } row) return;
        var slots = _slots.ToArray();
        slots[index] = row;
        _slots = slots;
    }

    /// <summary>Origin of a mon currently being carried by the cursor; null when nothing is held.</summary>
    [ObservableProperty] private (int Box, int Slot)? _carrySource;

    /// <summary>Grid summary of the carried mon (for drawing it on the cursor).</summary>
    public SlotSummary? CarriedSummary { get; private set; }

    /// <summary>Picks up the mon under the cursor. False if the slot is empty or nothing is open.</summary>
    public bool BeginCarry()
    {
        if (Save is null || SelectedSlot < 0) return false;
        var slots = VisibleSlots;
        if (SelectedSlot >= slots.Count || slots[SelectedSlot].Species is null) return false;
        CarriedSummary = slots[SelectedSlot];
        CarrySource = (BoxIndex, SelectedSlot);
        _carry++;
        Status = "";
        return true;
    }

    public void CancelCarry()
    {
        CarrySource = null;
        CarriedSummary = null;
        Status = "READY";
    }

    // Edits and moves write in the order they were made, each against the bytes the previous one wrote.
    private readonly SemaphoreSlim _writes = new(1, 1);
    // The session being read off the UI thread for a move, to be written or once it is: it must not change meanwhile.
    private Task _reading = Task.CompletedTask;
    private int _movesInFlight;
    // Edits asked for and not over yet, the one running among them.
    private int _edits;
    // Goes up when an edit moved others than its own Pokémon while another one waited behind it.
    private int _places;
    // Each time one is picked up; and the one whose drop waits for a write, 0 when none does.
    private int _carry, _dropWaits;

    /// <summary>
    /// Waits until every edit and move asked for is written. For whoever changes the open session itself (an
    /// editor about to open) or replaces it (opening a save): on the UI thread, and never from inside an edit.
    /// </summary>
    public async Task SettledAsync()
    {
        while (_edits + _movesInFlight > 0 || !_reading.IsCompleted)
        {
            await _writes.WaitAsync(); // behind whoever writes or waits to
            _writes.Release();
            await _reading;
        }
    }

    // The nickname is left out: a row read slot by slot has the species name where the save's own list has none.
    private static bool Alike(SlotSummary a, SlotSummary b) =>
        (a.Species, a.Form, a.IsShiny, a.IsEgg, a.Traits) == (b.Species, b.Form, b.IsShiny, b.IsEgg, b.Traits);

    /// <summary>
    /// Drops the carried mon on the cursor slot (move or swap), writing safely at once. The grid
    /// and the selection show the move before anything slow runs: serializing, checking and
    /// writing the save (most of a second for a Scarlet/Violet save) run off the UI thread.
    /// </summary>
    public async Task DropAsync()
    {
        if (CarrySource is not { } source || _dropWaits == _carry) return;
        var (carried, carry) = (CarriedSummary, _carry);
        // Where it was let go: the cursor may go on while the Pokémon waits below.
        var target = (Box: BoxIndex, Slot: SelectedSlot < 0 ? 0 : SelectedSlot);
        if (!_reading.IsCompleted || _edits > 0)
        {
            // The Pokémon stays in hand until the move before has its bytes taken, and an edit is written.
            _dropWaits = carry;
            try
            {
                while (!_reading.IsCompleted || _edits > 0)
                {
                    await _reading;
                    if (_edits == 0) continue;
                    await _writes.WaitAsync();
                    _writes.Release();
                }
            }
            finally { if (_dropWaits == carry) _dropWaits = 0; }
            // Put back (and maybe picked up again), or taken away by an edit that could not be written, while it waited.
            if (_carry != carry || CarrySource != source || !ReferenceEquals(CarriedSummary, carried)) return;
        }
        if (carried is not null && !Array.Exists(_slots, x => (x.Box, x.Slot) == source && Alike(x, carried)))
        {
            // Picked up while an edit of that very slot was being written.
            CancelCarry();
            Status = "Not moved: that slot changed. Try again.";
            return;
        }
        var engineSession = _sessions.CurrentSession;
        var session = _sessions.Current;
        if (engineSession is null || session is null) return;
        CarrySource = null;
        CarriedSummary = null;
        if (source.Box == target.Box && source.Slot == target.Slot)
        {
            Status = "READY";
            return;
        }
        if (source.Box == -1 && target.Box >= 0 && _slots.Count(x => x.Box == -1 && x.Species is not null) == 1
            && _slots.All(x => (x.Box, x.Slot) != target || x.Species is null || x.Also == new SlotRef(source.Box, source.Slot)))
        {
            Status = "Your party needs at least one Pokémon.";
            return;
        }

        var documentId = session.Document.DocumentId;
        var writing = false;
        try
        {
            IsBusy = true;
            _movesInFlight++;
            engineSession.MoveSlot(source.Box, source.Slot, target.Box, target.Slot);
            // A Game Boy box closes the gap the move left, and Let's Go all of its boxes: the Pokémon
            // dropped on a far empty slot lands at the end of the list, as it would in the game.
            var packing = engineSession.PackListBoxes();
            var (packed, list, asked) = (packing.Moved, OneList, target);
            // The verdicts already swept describe the slots before the move.
            BumpMutationGeneration();
            var party = source.Box == -1 || target.Box == -1;
            if (packed || party || list)
            {
                RefreshAllSlots(includeEmptyPartySlots: party);
                // The party stays packed: who joins it may stand before the place pointed at.
                if (target.Box == -1 && engineSession.ReadEntity(-1, target.Slot).IsEmpty)
                    target = (-1, Math.Max(0, _slots.Count(x => x.Box == -1 && x.Species is not null) - 1));
                if (target.Box >= 0 && packing.Of(new SlotRef(target.Box, target.Slot)) is var now) target = (now.Box, now.Slot);
            }
            // Show the move at once: the grid would otherwise keep the old slots until the
            // write below returns, the Pokémon drawn in both places and then gone from one.
            // What each of the two held goes to the other: an Egg stays one, with its own art.
            var before = _slots.Where(x => (x.Box, x.Slot) == source || (x.Box, x.Slot) == target).ToArray();
            var slots = _slots.ToArray();
            foreach (var (box, slot) in packed || party || list ? [] : new[] { source, target })
            {
                var updated = engineSession.ReadEntity(box, slot);
                var moved = updated.IsEmpty ? null : before.FirstOrDefault(x => (x.Box, x.Slot) != (box, slot) && x.Species == updated.Species);
                var index = Array.FindIndex(slots, x => x.Box == box && x.Slot == slot);
                if (index >= 0)
                    slots[index] = slots[index] with
                    {
                        Species = updated.IsEmpty ? null : updated.Species,
                        Nickname = updated.IsEmpty ? null : updated.Nickname,
                        IsShiny = updated.IsShiny,
                        Form = updated.Form,
                        HeldItem = updated.IsEmpty ? 0 : updated.HeldItem,
                        Traits = moved?.Traits ?? updated.Traits,
                        IsEgg = moved?.IsEgg ?? false,
                    };
            }
            _slots = slots;
            OnPropertyChanged(nameof(VisibleSlots));
            if (target.Box != asked.Box && BoxIndex == asked.Box) BoxIndex = target.Box;
            // Someone who turned to another box while the Pokémon waited is left there.
            if (BoxIndex == target.Box) SelectSlot(target.Slot);
            var serialize = Task.Run(engineSession.Serialize);
            _reading = serialize.ContinueWith(static _ => { }, TaskScheduler.Default);
            await _writes.WaitAsync();
            writing = true;
            var candidate = await serialize;
            // Read again meanwhile, the save holds other bytes than those this move was made on: written, it would undo them.
            if (!ReferenceEquals(_sessions.CurrentSession, engineSession))
                throw new InvalidOperationException("The save was loaded again. Try again.");
            // The previous move's write is this one's original.
            var original = _sessions.Current is { } current && current.Document.DocumentId == documentId
                ? current.Snapshot
                : throw new InvalidOperationException("The save was closed before the move was written.");
            var receipt = await Task.Run(() => _writer.WriteScopedAsync(documentId, original, candidate,
                WriteScope.Only(new SlotRef(source.Box, source.Slot), new SlotRef(asked.Box, asked.Slot)),
                $"Move {(carried is { } summary ? summary.Nickname ?? $"#{summary.Species}" : "Pokémon")}: {SlotLabel(source.Box, source.Slot)} -> {SlotLabel(target.Box, target.Slot)}").AsTask());
            if (receipt.Changed)
            {
                // The National Pokédex and the achievements read the session: the next move waits for them too.
                var noted = _reading.ContinueWith(_ => _sessions.MarkWritten(documentId, candidate), TaskScheduler.Default);
                _reading = noted.ContinueWith(static _ => { }, TaskScheduler.Default);
                await noted;
                _written = (documentId, DateTimeOffset.Now);
                LoadedMeanwhile(engineSession, documentId);
            }
            Status = !receipt.Changed ? "No changes to save."
                : list && target != asked ? "Moved to the end: Let's Go leaves no empty spaces." : "Moved.";
        }
        catch (SaveChangedOutsideException)
        {
            AppLog.Warn("edit", "Move not written: the file changed since it was opened");
            await LoadChangedAsync(engineSession);
        }
        catch (Exception error) when (_sessions.Current is { } other && other.Document.DocumentId != documentId)
        {
            // Another save opened meanwhile holds nothing of this move.
            AppLog.Error("edit", "Move aborted", error);
            Status = $"Not moved. {ErrorText.Plain(error)}";
        }
        catch (Exception error)
        {
            AppLog.Error("edit", "Move aborted", error);
            // Nothing was written, so the grid goes back to what the file holds. Left as it is,
            // it would keep showing the move, and the next edit of any kind would write it.
            var (keepBox, keepSlot) = (BoxIndex, SelectedSlot);
            DiscardPartialEdits();
            if (_sessions.Current is not null)
            {
                BoxIndex = Math.Min(keepBox, Math.Max(0, BoxCount - 1));
                if (keepSlot >= 0) SelectSlot(keepSlot);
            }
            Status = $"Not moved. {ErrorText.Plain(error)}";
        }
        finally
        {
            _movesInFlight--;
            if (writing) _writes.Release();
            IsBusy = _edits + _movesInFlight > 0;
        }
    }

    /// <summary>Deterministic grid cursor: the selection IS the cursor, so it can never desync.</summary>
    public bool MoveCursor(FocusDirection direction)
    {
        if (Save is null) return false;
        var cols = PageColumns;
        var rows = BoxIndex == -1 ? 6 : Math.Max(1, (_slots.Count(x => x.Box == BoxIndex) + cols - 1) / cols);
        var slot = SelectedSlot < 0 ? 0 : SelectedSlot;
        var col = slot % cols;
        var row = slot / cols;
        (col, row) = direction switch
        {
            FocusDirection.Left => (Math.Max(0, col - 1), row),
            FocusDirection.Right => (Math.Min(cols - 1, col + 1), row),
            FocusDirection.Up => (col, Math.Max(0, row - 1)),
            FocusDirection.Down => (col, Math.Min(rows - 1, row + 1)),
            _ => (col, row),
        };
        var next = row * cols + col;
        if (next == SelectedSlot) return true; // edge of the grid still consumes the input
        SelectSlot(next);
        return true;
    }

    /// <summary>Opens a box (or the party, -1) with the cursor on one slot: the finder's jump.</summary>
    public void JumpTo(int box, int slot)
    {
        if (Save is null || box < -1 || box >= BoxCount) return;
        PendingRectangle = null;
        BoxIndex = box;
        SelectedSlot = -1;
        Selected = null;
        OnPropertyChanged(nameof(VisibleSlots));
        SelectSlot(slot);
        if (SelectMode) AnnounceMarks(null);
    }

    public void ChangeBox(int delta)
    {
        if (Save is null || BoxCount == 0) return;
        // The party wraps around the boxes: last box, then PARTY, then box 1 again.
        var next = BoxIndex + delta;
        if (next > BoxCount - 1) next = -1;
        else if (next < -1) next = BoxCount - 1;
        PendingRectangle = null; // a rectangle belongs to one page
        PerfTrace.Mark("box");
        PerfTrace.Mark("box.settle");
        BoxIndex = next;
        SelectedSlot = -1;
        Selected = null;
        OnPropertyChanged(nameof(VisibleSlots));
        if (SelectMode) AnnounceMarks(null);
    }

    internal static string SlotLabel(int box, int slot) => box == -1 ? $"Party {slot + 1}" : $"Box {box + 1}, Slot {slot + 1}";

    private static string EditorSubject(Domain.EntityDetail detail) =>
        string.IsNullOrWhiteSpace(detail.Nickname) ? "Pokémon" : detail.Nickname;

}
