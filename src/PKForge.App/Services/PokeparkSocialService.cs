using System.Text.Json;
using PKForge.Domain;

namespace PKForge.App.Services;

/// <summary>Persists Poképark relationships and produces bounded offline social history.
/// Relationships are kept by each Pokémon's identity (<see cref="ParkIdentity"/>), not by its
/// visit, so a resident that leaves and comes back finds its friends again.</summary>
public sealed class PokeparkSocialService
{
    private IReadOnlyDictionary<string, string> _souls = new Dictionary<string, string>();

    /// <summary>Today's residents: their id in the park to who they are. The park sets it on every reload.</summary>
    public IReadOnlyDictionary<string, string> Souls { set => _souls = value ?? new Dictionary<string, string>(); }

    private string SoulOf(string id) => _souls.GetValueOrDefault(id, id);

    private const string StateKey = "pkforge.pokepark.social.v1";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // The history as last read or written, with its text: it is read again only when the text changed.
    // The widget asks from its own thread.
    private readonly Lock _gate = new();
    private string? _keptJson;
    private ParkSocialState? _kept;

    public ParkSocialState Load(DateTimeOffset? now = null)
    {
        var current = now ?? DateTimeOffset.Now;
        try
        {
            return Normalize(Read() ?? ParkSocialState.Empty(current), current);
        }
        catch (JsonException)
        {
            return ParkSocialState.Empty(current);
        }
    }

    private ParkSocialState? Read()
    {
        lock (_gate)
        {
            var json = Preferences.Default.Get(StateKey, "");
            if (string.IsNullOrWhiteSpace(json)) return null;
            if (json != _keptJson) (_kept, _keptJson) = (JsonSerializer.Deserialize<ParkSocialState>(json, JsonOptions), json);
            return _kept;
        }
    }

    /// <summary>Records a moment seen live: the journal gains a line and the pair's relationship moves.</summary>
    public void Witness(ParkMoment moment, string first, string second, DateTimeOffset? now = null)
    {
        var current = now ?? DateTimeOffset.Now;
        var known = moment with { FirstId = SoulOf(moment.FirstId), SecondId = SoulOf(moment.SecondId) };
        Save(ParkSocialSimulation.Witness(Load(current), known, first, second, current).State);
    }

    /// <summary>How every pair gets on, for the park's life to pick friends and rivals.</summary>
    public IReadOnlyDictionary<string, (int Friendship, int Rivalry)> Relations(DateTimeOffset? now = null) =>
        ParkIdentity.Relations(Load(now).Relationships, _souls);

    public IReadOnlyList<ParkSocialEvent> Journal(int count = 30, DateTimeOffset? now = null) =>
        // Lines saved before the journal stopped repeating itself show once.
        Load(now).Journal.OrderByDescending(e => e.OccurredAt).DistinctBy(e => e.Text).Take(Math.Clamp(count, 0, 100)).ToArray();

    // Relationships saved by visit id move onto the identity of today's residents.
    private ParkSocialState Normalize(ParkSocialState state, DateTimeOffset now)
    {
        var last = state.LastSimulatedAt == default || state.LastSimulatedAt > now ? now : state.LastSimulatedAt;
        return state with
        {
            Relationships = ParkIdentity.Rekey((state.Relationships ?? []).Where(r => !string.IsNullOrWhiteSpace(r.FirstId) &&
                !string.IsNullOrWhiteSpace(r.SecondId) && r.FirstId != r.SecondId)
                .GroupBy(r => r.Key).Select(g => g.Last().Normalize()), SoulOf),
            Journal = (state.Journal ?? []).Where(e => !string.IsNullOrWhiteSpace(e.Text))
                .OrderBy(e => e.OccurredAt).TakeLast(100).ToArray(),
            LastSimulatedAt = last
        };
    }

    private void Save(ParkSocialState state)
    {
        var json = JsonSerializer.Serialize(state, JsonOptions);
        lock (_gate)
        {
            Preferences.Default.Set(StateKey, json);
            (_kept, _keptJson) = (state, json);
        }
    }
}
