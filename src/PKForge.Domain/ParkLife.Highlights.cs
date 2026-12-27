namespace PKForge.Domain;

/// <summary>Something worth watching that has just started somewhere in the park: Snorlax asleep
/// across the bridge, Lapras ferrying someone, a Magneton forming… The page tells the player
/// (and takes the camera there in spectator mode). Priority 1 is a nice moment, 2 a good one, 3 a
/// rare one not to miss. A named <paramref name="Event"/> is one of the park's events: the page
/// stops everything to announce it, a secret one even more so.</summary>
public sealed record ParkHighlight(string ActorId, string Text, int Priority, long Start, long Until, string? Event = null, bool Secret = false)
{
    /// <summary>Who is in it: the Pokémon, then whoever it is with (its partner, its scene), at most three.</summary>
    public IReadOnlyList<string> Cast { get; init; } = [ActorId];
    /// <summary>The page of the notebook it belongs to (<see cref="ParkNotebook"/>), if any.</summary>
    public string? Scene { get; init; }
    /// <summary>An evolution: the species it is evolving into (0: not one).</summary>
    public int EvolvesInto { get; init; }
    /// <summary>The name of what it evolves into.</summary>
    public string? EvolvesIntoName { get; init; }
    /// <summary>A resident: it stops before the end, as when B is pressed in the games.</summary>
    public bool StopsEvolving { get; init; }
    /// <summary>What the announcement says before it shows how it ends ("What? Eevee is evolving!").</summary>
    public string? Before { get; init; }
}

public sealed partial class ParkLife
{
    /// <summary>Puts the park's eye on this one, for that long.</summary>
    internal sealed record Spotlight(string Text, int Priority, int Milliseconds, string? Event = null, bool Secret = false, string? Scene = null) : Step;

    private readonly List<ParkHighlight> _highlights = new();
    private readonly Queue<ParkHighlight> _newHighlights = new();

    /// <summary>What is worth watching right now, the most worth it first.</summary>
    public IReadOnlyList<ParkHighlight> Highlights { get { lock (_gate) return HighlightsNow(); } }

    private ParkHighlight[] HighlightsNow() =>
        _highlights.Where(h => h.Until > Now && _actors.ContainsKey(h.ActorId)).OrderByDescending(h => h.Priority).ThenByDescending(h => h.Start).ToArray();

    /// <summary>The highlights that started since the last call.</summary>
    public IReadOnlyList<ParkHighlight> TakeHighlights() { lock (_gate) return TakeHighlightsCore(); }

    private IReadOnlyList<ParkHighlight> TakeHighlightsCore()
    {
        var fresh = _newHighlights.Where(h => h.Until > Now).ToArray();
        _newHighlights.Clear();
        return fresh;
    }

    private void Highlight(ParkActor actor, string text, int priority, int milliseconds, string? name = null, bool secret = false, string? scene = null)
    {
        var cast = new[] { actor.Resident.Id }.Concat(actor.Troupe?.Ids ?? []).Append(actor.PartnerId)
            .OfType<string>().Distinct().Where(_actors.ContainsKey).Take(3).ToArray();
        var highlight = new ParkHighlight(actor.Resident.Id, text, priority, Now, Now + milliseconds, name, secret) { Cast = cast, Scene = scene };
        _highlights.RemoveAll(h => h.Until <= Now || h.ActorId == actor.Resident.Id);
        _highlights.Add(highlight);
        _newHighlights.Enqueue(highlight);
        while (_newHighlights.Count > 8) _newHighlights.Dequeue();
    }

    /// <summary>Whether something is happening in it this very moment: someone moving, singing or asleep in it, or an emote just up.</summary>
    public bool InTheMoment(ParkHighlight what)
    {
        lock (_gate)
            return what.Cast.Any(id => _actors.TryGetValue(id, out var a) &&
                (a.Pose is not (ParkPose.Idle or ParkPose.Walk) || a.InShadow || a.Camouflaged || a.OpacityAt(Now) < 0.6f || a.Emote != ParkEmote.None && Now - a.EmoteSince < 1600));
    }

    /// <summary>The nearest residents come and stand round a place of the park, and cheer.</summary>
    public void CheerAt(float x, float y)
    {
        lock (_gate)
        {
            var places = Enumerable.Range(0, 16).Select(i => (Angle: i * MathF.PI * 2 / 8 + (i >= 8 ? MathF.PI / 8 : 0), Far: i >= 8))
                .Select(r => new ParkPoint(x + MathF.Cos(r.Angle) * (r.Far ? 58 : 42), y + MathF.Sin(r.Angle) * (r.Far ? 40 : 30))).ToList();
            foreach (var guest in _actors.Values.Where(a => !a.IsAsleep && !a.Indoors && !a.Busy && !IsVisitor(a.Resident.Id)).OrderBy(a => Distance(a.X, a.Y, x, y)).Take(8))
            {
                var index = places.FindIndex(p => guest.Navigator.CanStand(p.X, p.Y) && guest.Navigator.Connected(new(guest.X, guest.Y), p));
                if (index < 0) continue;
                var spot = places[index];
                places.RemoveAt(index);
                Interrupt(guest);
                Add(guest, new Label("Admiring the new statue", "Joyful"), new GoTo(spot, 2.2f), new Act(ParkPose.Hop, 2600, ParkMotion.Facing(x - spot.X, y - spot.Y), ParkEmote.Note),
                    new Act(ParkPose.Dance, 3000), new Gain(ParkNeed.Fun, 12), new Gain(ParkNeed.Social, 10));
            }
        }
    }

    private bool RunHighlightStep(ParkActor actor, Step step)
    {
        if (step is not Spotlight spotlight) return false;
        Highlight(actor, spotlight.Text, spotlight.Priority, spotlight.Milliseconds, spotlight.Event, spotlight.Secret, spotlight.Scene);
        return true;
    }
}
