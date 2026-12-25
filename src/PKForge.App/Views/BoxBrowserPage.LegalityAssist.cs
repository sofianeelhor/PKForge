using PKForge.App.Services;
using PKForge.App.Theme;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Views;

/// <summary>
/// The box page's legality tools, kept out of the main page file: the previewed
/// Showdown team import, the multi-select bulk actions and the legality fix report. Every
/// write goes through the view model's RunMutationAsync: Hardcore-guarded,
/// validated, backed up (restore point) and written once.
/// </summary>
public sealed partial class BoxBrowserPage
{
    // ── Bulk actions (multi-select) ──

    private const string BulkLegalize = "Legalize the marked";
    private const string BulkShiny = "Make shiny";
    private const string BulkUnshiny = "Remove shiny";
    private const string BulkHandler = "Set me as handler";
    private const string BulkHeal = "Heal the marked";
    private const string BulkMarks = "Set markings";
    private const string BulkClones = "Delete clones";

    /// <summary>The bulk entries for the organizer menu, without the ones Hardcore refuses.</summary>
    private IEnumerable<PadOption> BulkOptions()
    {
        var session = _sessionsFor();
        var stock = session is SaveEngineSession && session.SupportsLegalityAnalysis;
        // A ROM hack that runs batch lines itself has no legality: shiny and heal only.
        var ownBatch = BulkBoxActions.OwnBatch(session);
        return Menu(
            stock ? Allowed(SaveAction.BatchEdit, new(BulkLegalize, IconPath: "fix", Detail: "PID, nature or IVs may change.")) : null,
            stock ? Allowed(SaveAction.BatchEdit, new(BulkShiny, IconPath: "shiny", Detail: "Skips shiny-locked ones unless HaX mode is on.")) : null,
            ownBatch ? Allowed(SaveAction.BatchEdit, new(BulkShiny, IconPath: "shiny")) : null,
            stock || ownBatch ? Allowed(SaveAction.BatchEdit, new(BulkUnshiny, IconPath: "shiny")) : null,
            stock && session!.Generation >= 6 ? Allowed(SaveAction.BatchEdit, new(BulkHandler, IconPath: "trainer")) : null,
            session is SaveEngineSession || ownBatch ? Allowed(SaveAction.BatchEdit, new(BulkHeal, IconPath: "heal", Detail: "HP, status and PP.")) : null,
            MarkingsOf(session).Count > 0 ? Allowed(SaveAction.BatchEdit, new(BulkMarks, IconPath: "palette")) : null,
            Allowed(SaveAction.Release, new(BulkClones, IconPath: "release", Detail: "Keeps one of each.")));
    }

    /// <summary>Runs a bulk entry; false when <paramref name="choice"/> is not one.</summary>
    private async Task<bool> TryRunBulkAsync(string? choice)
    {
        switch (choice)
        {
            case BulkLegalize:
            {
                var legalizer = IPlatformApplication.Current?.Services.GetService<ILegalizerService>();
                if (legalizer is null) return true;
                await RunBulkAsync(BulkLegalize, "Illegal ones become their closest legal version. PID, nature or IVs may change.",
                    "Legalizing…", (s, slots, report) => legalizer.LegalizeSlots(s, slots, report));
                return true;
            }
            case BulkShiny or BulkUnshiny:
            {
                var shiny = choice == BulkShiny;
                var hax = HaXMode.IsOn;
                // A ROM hack's Pokémon are never judged: nothing is skipped there, nothing to add to the title.
                await RunBulkAsync(choice, BulkBoxActions.OwnBatch(_sessionsFor()) ? "" : (shiny
                        ? "Marked Pokémon become shiny. "
                        : "") +
                    (hax ? "HaX mode is on: some may become illegal."
                        : "Shiny-locked ones are skipped."),
                    shiny ? "Making shiny…" : "Removing shiny…",
                    (s, slots, report) => BulkBoxActions.SetShiny(s, slots, shiny, keepLegal: !hax, report)
                        .ToOutcome(shiny ? "Made shiny:" : "Removed shiny from"));
                return true;
            }
            case BulkHandler:
                await RunBulkAsync(BulkHandler, "You become the current trainer of the marked Gen 6+ Pokémon. Those it would make illegal are skipped.",
                    null, (s, slots, _) => BulkBoxActions.SetCurrentTrainerAsHandler(s, slots).ToOutcome("Handed over"));
                return true;
            case BulkHeal:
                await RunBulkAsync(BulkHeal, "",
                    null, (s, slots, _) => BulkBoxActions.Heal(s, slots).ToOutcome("Healed"));
                return true;
            case BulkMarks:
                await StampMarkingsAsync();
                return true;
            case BulkClones:
                await DeleteClonesAsync();
                return true;
            default:
                return false;
        }
    }

    /// <summary>The markings the first marked Pokémon can carry; none where the format has no markings.</summary>
    private IReadOnlyList<CosmeticMarking> MarkingsOf(ISaveEngineSession? session)
    {
        if (session is null || _viewModel.MarkedSlots.Select(m => ((int Box, int Slot)?)m).FirstOrDefault() is not { } first) return [];
        try { return session.GetCosmetics(first.Box, first.Slot).Markings; }
        catch (Exception error) when (error is NotSupportedException or InvalidOperationException or ArgumentException) { return []; }
    }

    /// <summary>One marking, put on or taken off every marked Pokémon in one write; the others stay as they are.</summary>
    private async Task StampMarkingsAsync()
    {
        if (Denied(SaveAction.BatchEdit)) return;
        var markings = MarkingsOf(_sessionsFor());
        var marked = _viewModel.MarkedSlots.ToList();
        if (markings.Count == 0) return;
        var choice = await PadMenu.ShowAsync(_hostGrid, BulkMarks, $"On {marked.Count} Pokémon.", [.. markings.Select(m => new PadOption(m.Name))]);
        var index = markings.ToList().FindIndex(m => m.Name == choice);
        if (index < 0 || await CosmeticsEditor.PickMarkingValueAsync(_hostGrid, markings[index]) is not { } value) return;
        await _viewModel.RunMutationAsync(session =>
            {
                var changed = 0;
                foreach (var (box, slot) in marked)
                {
                    var values = session.GetCosmetics(box, slot).Markings.Select(m => m.Value).ToArray();
                    if (index >= values.Length || values[index] == value) continue;
                    values[index] = value;
                    session.ApplyCosmeticEdit(box, slot, new CosmeticEdit(Markings: values));
                    changed++;
                }
                return new GenerationOutcome(changed > 0, changed > 0 ? $"{choice} set on {changed} Pokémon." : "They already have it that way.");
            },
            Math.Max(0, _viewModel.SelectedSlot), refreshSlot: false, changeDescription: $"{BulkMarks} ({marked.Count} marked)", action: SaveAction.BatchEdit);
        _viewModel.RefreshAllSlots();
        _canvas.InvalidateSurface();
    }

    private async Task RunBulkAsync(string verb, string explanation, string? overlayTitle,
        Func<ISaveEngineSession, IReadOnlyList<(int Box, int Slot)>, Action<int, int>, GenerationOutcome> operation)
    {
        if (Denied(SaveAction.BatchEdit)) return;
        var marked = _viewModel.MarkedSlots.ToList();
        if (marked.Count == 0) return;
        var confirmed = await PadMenu.ConfirmAsync(_hostGrid, $"{verb}?",
            $"{marked.Count} marked. {explanation}", verb);
        if (!confirmed) return;

        var overlay = overlayTitle is null ? null : LoadingOverlay.Show(_hostGrid, overlayTitle, $"{marked.Count} Pokémon");
        try
        {
            var ok = await _viewModel.RunMutationAsync(s => operation(s, marked, (done, total) => overlay?.Report(done, total)),
                Math.Max(0, _viewModel.SelectedSlot), refreshSlot: false,
                changeDescription: $"{verb.Replace(" the marked", "", StringComparison.Ordinal)} ({marked.Count} marked)", action: SaveAction.BatchEdit);
            _viewModel.RefreshAllSlots();
            _canvas.InvalidateSurface();
            if (!ok) await PadMenu.ShowAsync(_hostGrid, verb, _viewModel.Status, "OK");
        }
        finally
        {
            overlay?.Close();
        }
    }

    /// <summary>Clone groups inside the selection (CollectionAudit keys): one of each stays,
    /// the rest are released in one backed-up write. Locked and party slots are never touched.</summary>
    private async Task DeleteClonesAsync()
    {
        if (Denied(SaveAction.Release)) return;
        var session = _sessionsFor();
        var docId = DocumentId;
        if (session is null) return;
        var extras = BulkBoxActions.FindCloneExtras(session, _viewModel.MarkedSlots.ToList());
        var locked = docId is null ? [] : extras
            .Where(e => !Protection.CanRelease(docId, e.Box, e.Slot, session.GetRngInfo(e.Box, e.Slot).Pid, _viewModel.OneList)).ToList();
        var targets = extras.Except(locked).ToList();
        if (targets.Count == 0)
        {
            _viewModel.Status = extras.Count == 0 ? "No clones among the marked Pokémon." : "Every extra clone is locked against release.";
            return;
        }
        var lockedNote = locked.Count switch { 0 => "", 1 => " 1 locked clone stays.", _ => $" {locked.Count} locked clones stay." };
        var confirmed = await PadMenu.ConfirmAsync(_hostGrid, "Delete clones?",
            $"{Words.Count(targets.Count, "duplicate")} released, one of each kept.{lockedNote} Restore points can undo it.",
            "Delete clones");
        if (!confirmed) return;
        await _viewModel.BulkReleaseAsync(targets);
        _canvas.InvalidateSurface();
    }

    // ── Showdown team / box import ──

    private const string ImportThisBox = "This box";
    private const string ImportOnward = "This box and the next ones";
    private const string ImportPickBox = "Choose a box…";
    private const string ImportParty = "The party";

    /// <summary>
    /// Paste many sets, see each one's legality after an offline dry run, choose which to
    /// keep and where they go, then place them all in one backed-up write.
    /// </summary>
    /// <param name="prepared">Sets already written (the battle helper's "Make this set"): no paste asked.</param>
    private async Task ImportShowdownPreviewedAsync(string title, string? prepared = null)
    {
        if (Denied(SaveAction.CreateMon)) return;
        var session = _sessionsFor();
        var legalizer = IPlatformApplication.Current?.Services.GetService<ILegalizerService>();
        if (session is null || legalizer is null) return;
        var text = prepared ?? await TextPopup.ShowAsync(_hostGrid, title,
            "Leave a blank line between sets.", confirm: "Use these sets", example: TextPopup.ShowdownExample);
        if (string.IsNullOrWhiteSpace(text)) return;

        var hax = HaXMode.IsOn;
        if (await ReadSetsAsync(title, session, legalizer, text, hax) is not { } previews) return;
        if (TouchMode.On)
        {
            // By touch the sets, their places and the box they land in are one page: what it shows is what is asked.
            var choice = await ImportWindow.ShowAsync(_hostGrid, session, title.StartsWith("Import ", StringComparison.Ordinal) ? title["Import ".Length..] : title, previews, _viewModel.BoxIndex, _viewModel.BoxCount, box => WallOf(session, box),
                prepared is not null ? null : async () => await TextPopup.ShowAsync(_hostGrid, title, "Leave a blank line between sets.", confirm: "Use these sets", example: TextPopup.ShowdownExample) is { } other && !string.IsNullOrWhiteSpace(other)
                    ? await ReadSetsAsync(title, session, legalizer, other, hax) : null);
            if (choice is not null) await PlaceSetsAsync(legalizer, choice.Sets, choice.Targets, hax);
            return;
        }

        var stock = session is SaveEngineSession;
        var chosen = previews.Select(p => p.Generated || !stock).ToArray();
        while (true)
        {
            var count = chosen.Count(c => c);
            var importLabel = $"Import {Words.Count(count, "set")}…";
            var options = new List<PadOption>();
            if (count > 0) options.Add(new PadOption(importLabel, Glyph: "●", Accent: UiTokens.Green));
            for (var i = 0; i < previews.Count; i++)
                options.Add(SetRow(previews[i], chosen[i]));
            var choice = await PadMenu.ShowAsync(_hostGrid, $"{title} · {Words.Count(previews.Count, "set")}",
                Note("A leaves a set out."), options.ToArray());
            if (choice is null) return;
            if (choice == importLabel) break;
            var index = options.FindIndex(o => o.Label == choice) - (count > 0 ? 1 : 0);
            if ((uint)index >= (uint)previews.Count) continue;
            if (stock && !previews[index].Generated)
            {
                await PadMenu.ShowAsync(_hostGrid, previews[index].Title, $"{previews[index].Verdict}. This set can't be imported.", "OK");
                continue;
            }
            chosen[index] = !chosen[index];
        }

        var picked = previews.Where((_, i) => chosen[i]).ToList();
        var targets = await PickImportTargetsAsync(session, picked.Count);
        if (targets is null) return;
        if (targets.Count == 0)
        {
            await PadMenu.ShowAsync(_hostGrid, title, "There is no empty slot there.", "OK");
            return;
        }
        var fits = Math.Min(picked.Count, targets.Count);
        var confirmed = await PadMenu.ConfirmAsync(_hostGrid, "Import sets?",
            $"{fits} Pokémon go into empty slots" + (picked.Count > targets.Count ? $"; {picked.Count - targets.Count} don't fit and are skipped" : "") +
            ".", "Import");
        if (!confirmed) return;
        await PlaceSetsAsync(legalizer, picked, targets, hax);
    }

    /// <summary>The sets in a text, each tried in this game; null when there are none, or the player left.</summary>
    private async Task<IReadOnlyList<ShowdownSetPreview>?> ReadSetsAsync(string title, ISaveEngineSession session, ILegalizerService legalizer, string text, bool hax)
    {
        IReadOnlyList<ShowdownSetPreview> previews;
        var overlay = LoadingOverlay.Show(_hostGrid, "Reading the sets…");
        try
        {
            previews = await Task.Run(() => ShowdownTeamService.Preview(session, legalizer, text, hax,
                (done, total) => overlay.Report(done, total), overlay.Cancellation.Token));
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            _viewModel.Status = Domain.ErrorText.Plain(error);
            return null;
        }
        finally { overlay.Close(); }
        if (previews.Count > 0) return previews;
        await PadMenu.ShowAsync(_hostGrid, title, "No Showdown set was found in that text.", "OK");
        return null;
    }

    private async Task PlaceSetsAsync(ILegalizerService legalizer, IReadOnlyList<ShowdownSetPreview> picked, IReadOnlyList<SlotRef> targets, bool hax)
    {
        var fits = Math.Min(picked.Count, targets.Count);
        var place = LoadingOverlay.Show(_hostGrid, "Placing the sets…");
        try
        {
            await _viewModel.RunMutationAsync(s => ShowdownTeamService.Place(s, legalizer, picked, targets, hax),
                Math.Max(0, _viewModel.SelectedSlot), refreshSlot: false,
                changeDescription: $"Import {Words.Count(fits, "Showdown set")}", action: SaveAction.CreateMon);
            _viewModel.RefreshAllSlots(includeEmptyPartySlots: targets.Any(t => t.Box == -1));
            _canvas.InvalidateSurface();
        }
        finally { place.Close(); }
    }

    private static PadOption SetRow(ShowdownSetPreview set, bool included)
    {
        var accent = !set.Generated ? set.Candidate.IsEmpty && set.Verdict.StartsWith("Checked", StringComparison.Ordinal) ? UiTokens.Blueprint : UiTokens.Bad
            : set.Legal ? UiTokens.Green : UiTokens.Warn;
        var problems = set.ParseProblems.Count > 0 ? $" · {Words.Count(set.ParseProblems.Count, "unread line")}: {set.ParseProblems[0]}" : "";
        return new PadOption($"{set.Index + 1}. {set.Title}", Glyph: included ? "●" : "○", Accent: accent,
            Detail: (included ? "" : "Left out · ") + set.Verdict + problems);
    }

    private async Task<IReadOnlyList<SlotRef>?> PickImportTargetsAsync(ISaveEngineSession session, int needed)
    {
        var box = _viewModel.BoxIndex;
        if (box == -1)
        {
            var party = ShowdownTeamService.EmptySlots(session, -1, onlyThisBox: true);
            var partyChoice = await PadMenu.ShowAsync(_hostGrid, "Import where?", null,
                new PadOption($"{ImportParty} · {party.Count} free", IconPath: "party"),
                new PadOption($"{ImportPickBox}", IconPath: "box"));
            if (partyChoice is null) return null;
            if (partyChoice.StartsWith(ImportParty, StringComparison.Ordinal)) return party;
            return await PickBoxAsync(session);
        }

        var here = ShowdownTeamService.EmptySlots(session, box, onlyThisBox: true);
        var onward = ShowdownTeamService.EmptySlots(session, box, onlyThisBox: false);
        var choice = await PadMenu.ShowAsync(_hostGrid, "Import where?", $"{Words.Count(needed, "set")} to place into empty slots.",
            new PadOption($"{ImportThisBox} · {here.Count} empty", IconPath: "box", Detail: $"Box {box + 1:00} only"),
            new PadOption($"{ImportOnward} · {onward.Count} empty", IconPath: "all", Detail: $"From box {box + 1:00} onward"),
            new PadOption(ImportPickBox, IconPath: "move"));
        if (choice is null) return null;
        if (choice.StartsWith(ImportOnward, StringComparison.Ordinal)) return onward;
        if (choice.StartsWith(ImportThisBox, StringComparison.Ordinal)) return here;
        return await PickBoxAsync(session);
    }

    private async Task<IReadOnlyList<SlotRef>?> PickBoxAsync(ISaveEngineSession session)
    {
        var boxes = Enumerable.Range(0, _viewModel.BoxCount)
            .Select(b => new PadOption($"Box {b + 1:00}", Detail: $"{ShowdownTeamService.EmptySlots(session, b, onlyThisBox: true).Count} empty"))
            .ToArray();
        var target = await PadMenu.ShowAsync(_hostGrid, "Import into which box?", null, boxes);
        if (target is null) return null;
        var index = Array.FindIndex(boxes, b => b.Label == target);
        return index < 0 ? null : ShowdownTeamService.EmptySlots(session, index, onlyThisBox: true);
    }

    // ── Legality report with fixes ──

    /// <summary>The grouped report with per-check fixes; Hardcore mode (or a game without
    /// legality tables) keeps the read-only text report instead.</summary>
    private async Task<bool> TryShowLegalityFixesAsync()
    {
        var session = _sessionsFor();
        if (HardcoreMode.IsOn || session is null || !session.SupportsLegalityAnalysis) return false;
        await RunSubEditorAsync(LegalityReportEditor.ShowAsync, "Legality fixes applied");
        _canvas.InvalidateSurface();
        return true;
    }
}
