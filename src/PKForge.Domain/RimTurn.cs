namespace PKForge.Domain;

/// <summary>
/// Where a cursor stands on a ring of things of which only some show. Both are counted without going back
/// to nought at the end of the round, so a turn past the last one goes on the way it went.
/// </summary>
/// <param name="Top">The first one that shows.</param>
/// <param name="Place">The one under the cursor.</param>
public readonly record struct RimTurn(int Top, int Place)
{
    // How many stay in sight ahead of the cursor before the ring turns.
    private const int Ahead = 3;

    /// <summary>Which of them stands at a place.</summary>
    public static int IndexOf(int place, int count) => count <= 0 ? 0 : ((place % count) + count) % count;

    public int Index(int count) => IndexOf(Place, count);

    /// <summary>One further or one back. When they all show the cursor goes round them; else it goes near the end of what shows, then they turn.</summary>
    public RimTurn Step(int way, int count, int room)
    {
        if (count <= 0) return default;
        if (count <= room) return new(0, IndexOf(Place + way, count));
        var (top, at) = (Top, Place - Top + way);
        if ((way > 0 && at > room - 1 - Ahead) || (way < 0 && at < Ahead)) top += way;
        return new(top, Place + way);
    }

    /// <summary>The nearest place of one of them, with as little turning as brings it into sight.</summary>
    public RimTurn To(int index, int count, int room)
    {
        if (count <= 0) return default;
        index = IndexOf(index, count);
        if (count <= room) return new(0, index);
        var place = Place + IndexOf(index - Place, count);
        if (place - Place > count / 2) place -= count;
        // Already in sight: no turning at all.
        var seen = Top + IndexOf(index - Top, count);
        if (seen < Top + room) return new(Top, seen);
        return new(place > Place ? place - (room - 1 - Ahead) : place - Ahead, place);
    }

    /// <summary>The same place when more or fewer of them show.</summary>
    public RimTurn In(int count, int room)
    {
        if (count <= 0) return default;
        if (count <= room) return new(0, Index(count));
        return Place < Top ? new(Place, Place) : Place >= Top + room ? new(Place - room + 1, Place) : this;
    }

    /// <summary>What shows turned by so many places, the cursor going along when it would leave.</summary>
    public RimTurn Turned(int by, int count, int room)
    {
        if (count <= room) return this;
        var top = Top + by;
        return new(top, Math.Clamp(Place, top, top + room - 1));
    }
}
