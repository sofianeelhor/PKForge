using System.Globalization;

namespace PKForge.Domain;

/// <summary>A Pokémon followed from victory to victory: its species, and which one of them when a team has several.</summary>
public readonly record struct HallRunner(int Species, int Twin);

/// <summary>
/// The victories a save keeps, from the first one on: what each is called, which Pokémon came back and at what
/// level, and the victories the game threw away in between.
/// </summary>
public sealed class HallHistory
{
    private readonly List<HallRunner> _runners = [];
    private readonly Dictionary<HallRunner, int?[]> _levels = [];
    private readonly Dictionary<HallRunner, bool[]> _present = [];

    public HallHistory(IReadOnlyList<HallOfFameTeam> teams)
    {
        Teams = teams;
        for (var at = 0; at < teams.Count; at++)
            for (var member = 0; member < teams[at].Members.Count; member++)
            {
                var runner = RunnerOf(at, member);
                if (!_levels.TryGetValue(runner, out var levels))
                {
                    _runners.Add(runner);
                    _levels[runner] = levels = new int?[teams.Count];
                    _present[runner] = new bool[teams.Count];
                }
                levels[at] = teams[at].Members[member].Level;
                _present[runner][at] = true;
            }
    }

    /// <summary>First to latest.</summary>
    public IReadOnlyList<HallOfFameTeam> Teams { get; }
    public int Count => Teams.Count;

    /// <summary>Everyone who ever stood there, the founders first.</summary>
    public IReadOnlyList<HallRunner> Runners => _runners;

    public HallRunner RunnerOf(int at, int member)
    {
        var members = Teams[at].Members;
        var twin = 0;
        for (var i = 0; i < member; i++)
            if (members[i].Species == members[member].Species) twin++;
        return new HallRunner(members[member].Species, twin);
    }

    /// <summary>Where the same Pokémon stands in another team, or -1.</summary>
    public int MemberOf(int at, HallRunner runner)
    {
        for (var i = 0; i < Teams[at].Members.Count; i++)
            if (RunnerOf(at, i) == runner) return i;
        return -1;
    }

    public bool Took(HallRunner runner, int at) => _present.TryGetValue(runner, out var there) && there[at];
    /// <summary>Its level at a victory: null when it was not there, or when the game keeps no levels.</summary>
    public int? LevelOf(HallRunner runner, int at) => _levels.TryGetValue(runner, out var levels) ? levels[at] : null;
    public int TimesOf(HallRunner runner) => _present.TryGetValue(runner, out var there) ? there.Count(t => t) : 0;
    public int FirstOf(HallRunner runner) => _present.TryGetValue(runner, out var there) ? Array.IndexOf(there, true) : -1;
    public int LastOf(HallRunner runner) => _present.TryGetValue(runner, out var there) ? Array.LastIndexOf(there, true) : -1;

    /// <summary>The next victory of the same Pokémon that way, or the same one when there is none.</summary>
    public int Another(HallRunner runner, int at, int step)
    {
        for (var i = at + step; i >= 0 && i < Count; i += step)
            if (Took(runner, i)) return i;
        return at;
    }

    public string TitleOf(int at) => Teams[at].Label.Replace("#", "", StringComparison.Ordinal);
    public string DayOf(int at) => Teams[at].Date is { } day ? day.ToString("d MMM yyyy", CultureInfo.InvariantCulture) : "";

    /// <summary>The victories the game no longer has, between its first and the oldest of the latest ones; empty when it kept them all.</summary>
    public string Lost
    {
        get
        {
            if (Count < 2 || Teams[0].ClearNumber is not { } first || Teams[1].ClearNumber is not { } second || second - first < 2) return "";
            return second - first == 2 ? $"{first + 1} not kept" : $"{first + 1} to {second - 1} not kept";
        }
    }

    /// <summary>What the party would enter as, and what the game gives up for it.</summary>
    public static (string Title, string Detail) Entering(HallOfFameInfo info)
    {
        var teams = info.Teams;
        var full = teams.Count >= info.Capabilities.TeamSlots;
        if (info.Capabilities.StoresClearNumber)
        {
            var next = teams.Count == 0 ? 1 : teams.Max(t => t.ClearNumber ?? 0) + 1;
            return (teams.Count == 0 ? "First clear" : $"Clear {next}", "dated today" + (full ? $"; {(teams.Count > 1 ? teams[1].Label.Replace("#", "", StringComparison.Ordinal) : "the oldest one")} makes room" : ""));
        }
        return ($"Team {Math.Min(teams.Count + 1, info.Capabilities.TeamSlots)}", full ? "the oldest team makes room" : "");
    }
}
