using PKForge.App.ViewModels;
using PKForge.App.Views;
using PKForge.Domain;

namespace PKForge.App.Services;

/// <summary>
/// Releases those a comparison did not keep, from the open save and the Bank: with the same locks,
/// the same restore point and the same single write as a release of marked Pokémon.
/// </summary>
internal sealed class CompareReleases(BoxBrowserViewModel save, IBankService bank)
{
    private static IServiceProvider Services => IPlatformApplication.Current!.Services;
    private static ProtectionStore Protection => Services.GetRequiredService<ProtectionStore>();
    private static ISaveSessionService Sessions => Services.GetRequiredService<ISaveSessionService>();

    /// <summary>Who could go now. Also asked for one that changed since it was read: it stays.</summary>
    public OthersPlan Plan(IReadOnlyList<CompareEntry> all, IReadOnlyCollection<int> kept)
    {
        var (session, document) = (Sessions.CurrentSession, Sessions.Current?.Document.DocumentId);
        var party = save.AllSlots.Count(s => s.Box == -1 && s.Species is not null);
        return CompareOthers.For([.. all.Select(e => e.Place)], kept, session is null ? null : document,
            (box, slot) => WhyStays(session!, document!, all, box, slot), bank.LockedBoxes, party);
    }

    private string? WhyStays(ISaveEngineSession session, string document, IReadOnlyList<CompareEntry> all, int box, int slot)
    {
        if (save.OpenSaveIsReadOnly) return "its save is read-only";
        var entry = all.First(e => e.Place is { Home: CompareHome.Save } p && p.DocumentId == document && (p.Box, p.Slot) == (box, slot));
        if (CompareReader.Place(session, document, entry.Place.Game ?? "", box, slot)?.Place.Fingerprint != entry.Place.Fingerprint) return "it has changed";
        if (!Protection.CanRelease(document, box, slot, session.GetRngInfo(box, slot).Pid, save.OneList)) return "it's locked";
        if (box >= 0 && Protection.IsBoxLocked(document, box)) return "its box is locked";
        return session.WhyStays(box, slot) is null ? null : "your party needs it";
    }

    /// <summary>
    /// Asks for each place, the save first, then releases there. What a restore point can bring back
    /// and what it can't are never one question, and the Bank is left alone when the save wasn't written.
    /// Null when nobody was released.
    /// </summary>
    public async Task<string?> RunAsync(Grid host, OthersPlan plan, string game)
    {
        var released = 0;
        if (plan.FromSave.Count > 0)
        {
            if (!await PadMenu.ConfirmAsync(host, $"Release {plan.FromSave.Count} from {game}?", "Restore points can undo it.", "Release")) return null;
            if (!await save.BulkReleaseAsync(plan.FromSave)) return save.Status;
            released = plan.FromSave.Count;
        }
        if (plan.FromBank.Count > 0)
        {
            if (!await PadMenu.ConfirmAsync(host, $"Release {plan.FromBank.Count} from the Bank?", "That can't be undone.", "Release"))
                return released == 0 ? null : $"Released {released} Pokémon from {game}.";
            released += bank.RemoveMany(plan.FromBank);
        }
        return released == 0 ? null : CompareOthers.Told(released, plan);
    }
}
