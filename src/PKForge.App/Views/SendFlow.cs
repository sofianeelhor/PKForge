using System.Text;
using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Views;

/// <summary>What the boxes and the Bank share around <see cref="SendScreen"/>: which saves can be sent to, and the words around it.</summary>
internal static class SendFlow
{
    private const string LastSentTo = "send_last_document";

    // Past this many, reading who leaves takes long enough to say so.
    private const int Many = 40;

    /// <summary>A name as the shelf has it: the word Pokémon left out, unless the player typed it.</summary>
    public static string NameOf(DetectedSave save)
    {
        var label = save.GameLabel.Normalize(NormalizationForm.FormC);
        return save.Identity is { } identity && identity.DisplayName != identity.GameLabel ? label : BoxBrowserPage.Plain(label);
    }

    /// <summary>The save in a sentence; a backup never passes for the live one.</summary>
    public static string Label(SendPlace place) => $"{place.Name}{(place.Backup ? " (backup)" : "")}";

    /// <summary>The open save as a place of the wheel or as the one they leave: its name even when it is not on the shelf.</summary>
    public static string OpenName() => BoxBrowserPage.OpenGame() is { } game ? NameOf(game)
        : BoxBrowserPage.Plain((IPlatformApplication.Current?.Services.GetService<ISaveSessionService>()?.Current?.Document.DisplayName ?? "this game").Normalize(NormalizationForm.FormC));

    /// <summary>Every save the shelf knows, in the wheel's order; the open one only when <paramref name="open"/> is wanted.</summary>
    public static IReadOnlyList<SendPlace> Places(TransferService transfer, bool open)
    {
        var services = IPlatformApplication.Current!.Services;
        var current = services.GetService<ISaveSessionService>()?.Current?.Document.DocumentId;
        var saves = GameOrder.ToSendTo(services.GetService<SavePickerViewModel>()?.Saves ?? []);
        var places = new List<SendPlace>();
        foreach (var save in saves)
        {
            var here = save.DocumentId == current;
            if (here && !open) continue;
            places.Add(Place(transfer, save, NameOf(save), here));
        }
        if (open && current is not null && !places.Exists(place => place.Open)) places.Insert(0, new(null, OpenName(), "", true));
        // Hacks of one game read as that game: their files say which is which, before the player's name.
        var known = Enumerable.Range(0, places.Count).Where(i => places[i].Save is not null).ToArray();
        var files = SaveTargets.FilesApart([.. known.Select(i => (places[i].Name, places[i].Save!))]);
        for (var k = 0; k < known.Length; k++)
            if (files[k] is { } file)
            {
                var place = places[known[k]];
                var who = string.IsNullOrEmpty(place.Save!.TrainerName) ? file : $"{file}, {WhoOf(place.Save)}";
                places[known[k]] = place with { Who = place.Backup ? $"Backup, {who}" : who };
            }
        // Twins, one player at one moment: their files tell them apart.
        return [.. places.Select(place => place.Save is { } save && places.Count(other => (other.Name, other.Who) == (place.Name, place.Who)) > 1
            ? place with { Who = save.IsCopy ? $"Backup, {save.FileName}" : save.FileName } : place)];
    }

    /// <summary>Its player and time; which of a Battle Revolution file's trainers receives.</summary>
    private static string WhoOf(DetectedSave save)
    {
        var who = string.IsNullOrEmpty(save.TrainerName) ? save.FileName
            : string.IsNullOrEmpty(save.PlayTime) ? save.TrainerName : $"{save.TrainerName}, {save.PlayTime}";
        if (save.Guess?.Family != SaveLayoutFamily.BattleRevolution || save.TrainerId is not null) return who;
        return SaveIdentityRules.TrainerNumberOf(save.EngineHint) is { } number ? $"To trainer {number} of {who}" : $"To the first of {who}";
    }

    /// <param name="here">It is the save open in PKForge.</param>
    public static SendPlace Place(TransferService transfer, DetectedSave save, string name, bool here)
    {
        var who = WhoOf(save);
        return new(save, name, save.IsCopy ? $"Backup, {who}" : who, here, SaveTargets.Detail(save),
            here ? null : SaveCautions.Of(save, SaveDescriptions.EmulatorName(save.Emulator), DateTimeOffset.UtcNow, transfer.WrittenAt(save.DocumentId)));
    }

    /// <summary>Which of them the wheel opens on.</summary>
    /// <param name="from">The save they leave; null from the Bank.</param>
    public static int First(IReadOnlyList<SendPlace> places, DetectedSave? from, bool bank)
    {
        var last = Preferences.Default.Get(LastSentTo, "");
        var open = bank ? places.ToList().FindIndex(place => place.Open) : -1;
        var saves = places.Where(place => place.Save is not null).Select(place => place.Save!).ToList();
        if (saves.Count == 0 || (open >= 0 && places[open].Save is null && !saves.Exists(save => save.DocumentId == last))) return Math.Max(0, open);
        var first = saves[GameOrder.First(saves, last, open >= 0 ? places[open].Save!.DocumentId : null, from is null ? null : GameOrder.RankOf(from.EngineHint, from.Generation))];
        return places.ToList().FindIndex(place => ReferenceEquals(place.Save, first));
    }

    /// <summary>Reads who would travel, off the page's thread.</summary>
    public static async Task<IReadOnlyList<Traveller>> ReadAsync(Grid host, int count, Func<Task<IReadOnlyList<Traveller>>> read)
    {
        if (count <= Many) return await Task.Run(read);
        var overlay = LoadingOverlay.Show(host, "Reading…");
        try { return await Task.Run(read); }
        finally { overlay.Close(); }
    }

    public static async Task<SendAnswer?> AskAsync(Grid host, ISpriteService sprites, SendRequest request)
    {
        var answer = await SendScreen.AskAsync(host, sprites, request);
        if (answer?.To.Save is { } save) Preferences.Default.Set(LastSentTo, save.DocumentId);
        return answer;
    }

    public static Func<SendPlace, SlotRef?, bool, CancellationToken, Task<TransferCheck>> Checks(TransferService transfer, IReadOnlyList<Traveller> group) =>
        (place, start, judge, token) => transfer.CheckAsync(group, place.Open ? null : place.Save, place.Save?.GameLabel ?? place.Name, start, judge, token);

    public static bool OneScreen => IPlatformApplication.Current?.Services.GetService<ISecondaryDisplayHost>()?.IsAvailable != true;

    /// <summary>What is said once some were sent and others stayed: " Greninja stayed."</summary>
    public static string Left(IReadOnlyList<string> names) => names.Count switch { 0 => "", 1 => $" {names[0]} stayed.", _ => $" {names.Count} stayed." };

    /// <summary>A refused send is said in a box that waits: a notice would be gone before it is read.</summary>
    public static Task RefusedAsync(Grid host, BatchTransferOutcome outcome)
    {
        const string title = "Nothing was sent";
        var why = outcome.Message;
        // The title says that much already.
        if (why.StartsWith(title + ": ", StringComparison.Ordinal)) why = why[(title.Length + 2)..];
        return PadMenu.ShowAsync(host, outcome.Duplicated ? "In both places" : title, why.Length > 0 ? char.ToUpperInvariant(why[0]) + why[1..] : why, "OK");
    }

    /// <summary>A menu that fails must say so: nobody waits for it, so its errors would go unheard.</summary>
    public static async Task GuardAsync(Func<Task> send, Action<string> say)
    {
        try { await send(); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Error("transfer", "A send could not be made", error);
            say(ErrorText.Plain(error));
        }
    }
}
