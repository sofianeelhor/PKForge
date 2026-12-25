using PKForge.App.ViewModels;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Services;

/// <summary>What the autopilot read from the shelf: planner input plus the files behind it.</summary>
public sealed record LivingDexShelf(
    LivingDexCatalog Catalog,
    IReadOnlyList<LivingDexSource> Sources,
    IReadOnlyDictionary<string, DetectedSave> Saves,
    IReadOnlyDictionary<string, string?> ColorKeys)
{
}

/// <summary>
/// App side of the Living Dex Autopilot: reads every detected save and the Bank off the UI
/// thread into planner sources (deciding which saves are off limits and why), and builds the
/// engine executor over the app's own safe writer, backups, Bank and session service.
/// </summary>
public static class LivingDexAutopilot
{
    private const string BankStartKey = "livingdex_bank_start_box";

    /// <summary>The Bank's living dex region, once a run created it (kept so later runs fill the same boxes).</summary>
    public static int? BankStartBox
    {
        get => Preferences.Default.Get(BankStartKey, -1) is var box and >= 0 ? box : null;
        set
        {
            if (value is { } box) Preferences.Default.Set(BankStartKey, box);
            else Preferences.Default.Remove(BankStartKey);
        }
    }

    public static async Task<LivingDexShelf> ReadShelfAsync(IProgress<string>? progress, CancellationToken cancellationToken)
    {
        var services = IPlatformApplication.Current?.Services ?? throw new InvalidOperationException(ErrorText.Unexpected);
        var picker = services.GetRequiredService<SavePickerViewModel>();
        var access = services.GetRequiredService<ISaveFileAccess>();
        var engine = services.GetRequiredService<ISaveEngine>();
        var writer = services.GetRequiredService<ISafeSaveWriter>();
        var bank = services.GetService<IBankService>();
        var sessions = services.GetService<ISaveSessionService>();

        // Snapshot the shelf on the caller's (UI) thread; everything else runs on the pool.
        var visible = picker.Saves.ToList();
        var hidden = picker.HiddenSaves.ToList();
        var catalog = await Task.Run(LivingDexCatalogBuilder.Build, cancellationToken).ConfigureAwait(false);
        var sources = new List<LivingDexSource>();
        var saves = new Dictionary<string, DetectedSave>(StringComparer.Ordinal);
        var colors = new Dictionary<string, string?>(StringComparer.Ordinal);
        var hardcore = HardcoreMode.IsOn;
        var openId = sessions?.Current?.Document.DocumentId;
        // The live session is UI-owned: take its bytes here, never from the pool thread.
        var openBytes = openId is null ? (ReadOnlyMemory<byte>?)null : sessions?.CurrentSession?.Serialize();

        await Task.Run(async () =>
        {
            foreach (var save in visible.Concat(hidden))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!saves.TryAdd(save.DocumentId, save)) continue;
                colors[save.DocumentId] = save.Identity?.ColorKey;
                // "HeartGold", not "Pokémon HeartGold": every label on the plan and the map is a cartridge name.
                var label = CartridgeName(save.Identity?.DisplayName ?? save.GameLabel);
                progress?.Report($"Reading {label}…");
                if (save.Identity?.IsHidden == true)
                {
                    sources.Add(Excluded(save, label, LivingDexExclusion.Hidden));
                    continue;
                }
                // A backup copy put back on Home is listed, named as a copy, and never touched:
                // gathering from it or into it would split the dex across a file no game plays.
                if (save.IsCopy)
                {
                    sources.Add(Excluded(save, $"{label} (backup)", LivingDexExclusion.Hidden,
                        $"A backup copy ({SaveTargets.Where(save)})."));
                    continue;
                }
                try
                {
                    var bytes = await access.ReadAsync(save.DocumentId, cancellationToken).ConfigureAwait(false);
                    using var session = engine.OpenSession(bytes, save.EngineHint, save.Format);
                    var (exclusion, reason) = Judge(save, session, bytes, writer, hardcore, openId, openBytes);
                    sources.Add(LivingDexSources.FromSession(save.DocumentId, label, session, bytes.Span, exclusion, reason, Caution(save)));
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception error)
                {
                    sources.Add(Excluded(save, label, LivingDexExclusion.Unreadable, $"PKForge couldn't read it. {Domain.ErrorText.Plain(error)}"));
                }
            }
            if (bank is not null) sources.Add(LivingDexSources.FromBank(bank));
        }, cancellationToken).ConfigureAwait(false);
        return new LivingDexShelf(catalog, sources, saves, colors);
    }

    /// <summary>"Pokémon HeartGold" → "HeartGold" (any spelling of the é, composed or not).</summary>
    public static string CartridgeName(string label)
    {
        var trimmed = System.Text.RegularExpressions.Regex.Replace(label.Normalize(System.Text.NormalizationForm.FormC), @"(?i)^pok[eé]mon\s+", "").Trim();
        return trimmed.Length > 0 ? trimmed : label;
    }

    private static LivingDexSource Excluded(DetectedSave save, string label, LivingDexExclusion exclusion, string? reason = null) =>
        new(save.DocumentId, label, LivingDexSourceKind.Save, save.Generation, 0, [], exclusion, reason ?? LivingDexPlanner.Describe(exclusion));

    /// <summary>The save-identity rules, in the order the player would want to hear them.</summary>
    private static (LivingDexExclusion, string?) Judge(DetectedSave save, ISaveEngineSession session, ReadOnlyMemory<byte> bytes,
        ISafeSaveWriter writer, bool hardcore, string? openId, ReadOnlyMemory<byte>? openBytes)
    {
        if (hardcore) return (LivingDexExclusion.Hardcore, null);
        var hack = save.Format is SaveFormat.Unbound or SaveFormat.RadicalRed or SaveFormat.GsChronicles
            or SaveFormat.RechargedYellow or SaveFormat.Quetzal or SaveFormat.SoulGold or SaveFormat.Expansion or SaveFormat.OriginHeartGold or SaveFormat.EliteRedux
            or SaveFormat.FireRedExtended or SaveFormat.CrystalAdvanceRedux or SaveFormat.BoundlessBlack2
            || save.Identity?.GameChoiceId?.StartsWith("hack", StringComparison.Ordinal) == true
            || session is not SaveEngineSession
            || writer.LayoutRiskOf(save.DocumentId, session.Snapshot) is not null
            || session.GameNames.Any(n => n.Contains("Luminescent", StringComparison.OrdinalIgnoreCase) || n.Contains("Compass", StringComparison.OrdinalIgnoreCase));
        if (hack) return (LivingDexExclusion.RomHack, null);
        if (writer.WhyWritesAreRefused(save.DocumentId, session.Snapshot) is { } refusal) return (LivingDexExclusion.ReadOnly, refusal);
        if (!session.SupportsBoxTools) return (LivingDexExclusion.Unsupported, null);
        // The open save may hold edits PKForge has not written: the file is not the truth then.
        // The live session is compared with this file written the same way, not with the raw
        // file: a Game Boy cartridge leaves stale bytes after its lists that a write tidies,
        // so an untouched Red, Blue or Yellow never equals its own file byte for byte.
        if (save.DocumentId == openId && openBytes is { } live && !live.Span.SequenceEqual(bytes.Span)
            && !live.Span.SequenceEqual(session.Serialize().Span))
            return (LivingDexExclusion.UnsavedChanges, null);
        return (LivingDexExclusion.None, null);
    }

    private static string? Caution(DetectedSave save) =>
        SaveCautions.Of(save, ViewModels.SaveDescriptions.EmulatorName(save.Emulator), DateTimeOffset.UtcNow) is { } caution ? caution + "." : null;

    public static LivingDexExecutor CreateExecutor()
    {
        var services = IPlatformApplication.Current?.Services ?? throw new InvalidOperationException(ErrorText.Unexpected);
        return new LivingDexExecutor(
            services.GetRequiredService<ISaveEngine>(),
            services.GetRequiredService<ISafeSaveWriter>(),
            services.GetRequiredService<ISaveFileAccess>(),
            services.GetService<IBankService>(),
            services.GetRequiredService<IEvolutionService>(),
            services.GetService<ILegalityService>(),
            services.GetService<ISaveSessionService>());
    }
}
