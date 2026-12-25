using System.Text.Json;

namespace PKForge.App.Services;

/// <summary>
/// The park memories PKForge 2.2 to 3.1.0 wrote while the app was closed. The journal still shows
/// them; nothing writes there any more.
/// </summary>
internal static class ParkOldJournal
{
    private const string Key = "pkforge.pokepark.offline-journal.v1";
    private const int Most = 80;

    internal enum Kind { Activity, Discovery, Friendship, Conflict, Reconciliation, Affection }

    internal sealed record Memory(DateTimeOffset Timestamp, Kind Kind, string Text, string Habitat, IReadOnlyList<string> ResidentIds);

    private sealed record Book(DateTimeOffset LastSimulationTime, IReadOnlyList<Memory>? Journal);

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>Read once: the book never changes.</summary>
    internal static IReadOnlyList<Memory> Memories { get; } = Read();

    private static IReadOnlyList<Memory> Read()
    {
        try
        {
            return Preferences.Default.Get<string?>(Key, null) is { Length: > 0 } json
                ? [.. (JsonSerializer.Deserialize<Book>(json, Web)?.Journal ?? []).TakeLast(Most)]
                : [];
        }
        catch (JsonException) { return []; }
    }
}
