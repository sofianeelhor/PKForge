using PKForge.App.Services;
using PKForge.Chrome;
using SkiaSharp;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>Asks which save is meant when several are of the same game.</summary>
public static class SavePickerSheet
{
    /// <summary>
    /// The chooser behind a shared cartridge: one row per save of that game, newest first.
    /// A single save is returned without asking unless <paramref name="allowSingle"/>.
    /// The row leads with who is playing (trainer, playtime, language), the quiet line
    /// says where it lives (file, emulator, folder, date). Returns null on cancel.
    /// </summary>
    public static async Task<DetectedSave?> ChooseFromTileAsync(
        Grid host, IReadOnlyList<DetectedSave> saves, string title, string? message, bool allowSingle = false)
    {
        if (saves.Count == 0) return null;
        if (saves.Count == 1 && !allowSingle) return saves[0];
        var labels = saves.Select(RowLabel).ToArray();
        for (var i = 0; i < labels.Length; i++)
        {
            // The menu answers with the label, so twins need a number.
            if (labels.Count(label => label == labels[i]) <= 1) continue;
            var ordinal = Enumerable.Range(0, i + 1).Count(j => labels[j] == labels[i]);
            labels[i] += $" (#{ordinal})";
        }
        // Saves of several games show their game's picture. Those of one game would all show the
        // same: they show their party's lead instead, where it was read.
        var games = await GameIcons.OfAllAsync(saves);
        var sprites = saves.Select(s => s.GameLabel).Distinct().Count() == 1 ? await IconsReadyAsync(saves) : null;
        var options = saves.Select((s, i) => LeadIcon(sprites, s) is { } lead
            ? new PadOption(labels[i], Detail: RowDetail(s), Mon: lead)
            : new PadOption(labels[i], IconPath: "game", Detail: RowDetail(s), Game: games[i])).ToArray();
        var choice = await PadMenu.ShowAsync(host, title, message, options);
        var index = choice is null ? -1 : Array.FindIndex(options, o => o.Label == choice);
        return index < 0 ? null : saves[index];
    }

    // On Home nothing has drawn a box icon yet: the sheet loads once, the menu waits for it a moment.
    private static async Task<ISpriteService?> IconsReadyAsync(IReadOnlyList<DetectedSave> saves)
    {
        var sprites = IPlatformApplication.Current?.Services.GetService<ISpriteService>();
        if (sprites is null || saves.FirstOrDefault(s => s.Lead is not null)?.Lead is not { } first) return sprites;
        var loaded = new TaskCompletionSource();
        if (!sprites.TryGetShowdownIcon(first, () => loaded.TrySetResult(), out _, out _))
            await Task.WhenAny(loaded.Task, Task.Delay(800));
        return sprites;
    }

    private static readonly Dictionary<string, SKImage> LeadIcons = [];

    /// <summary>The lead's box icon cut to its pixels, or null when the save has none or the icon sheet is not loaded yet.</summary>
    private static SKImage? LeadIcon(ISpriteService? sprites, DetectedSave save)
    {
        if (sprites is null || save.Lead is not { } look) return null;
        lock (LeadIcons)
        {
            if (LeadIcons.TryGetValue(look.CacheKey, out var cached)) return cached;
            if (!sprites.TryGetShowdownIcon(look, () => { }, out var sheet, out var cell) || sheet is null) return null;
            var bounds = StoragePaint.OpaqueBounds(sheet, cell);
            using var whole = SKImage.FromBitmap(sheet);
            var icon = Kit.SubsetOf(whole, bounds.IsEmpty ? cell : bounds);
            LeadIcons[look.CacheKey] = icon;
            return icon;
        }
    }

    private static string RowLabel(DetectedSave save)
    {
        var who = string.IsNullOrEmpty(save.TrainerName) ? save.FileName : save.TrainerName!;
        if (!string.IsNullOrEmpty(save.TrainerName) && !string.IsNullOrEmpty(save.PlayTime)) who += $" · {save.PlayTime}";
        if (save.Language is { } language) who += $" · {language}";
        // A backup copy put back on Home says so first, so it never passes for the live save.
        return save.IsCopy ? $"Backup · {who}" : who;
    }

    private static string RowDetail(DetectedSave save)
    {
        var detail = ViewModels.SaveDescriptions.Detail(save);
        detail = string.IsNullOrEmpty(save.TrainerName) ? detail : $"{save.FileName} · {detail}";
        return save.IsCopy ? $"Backup copy · {detail}" : detail;
    }
}
