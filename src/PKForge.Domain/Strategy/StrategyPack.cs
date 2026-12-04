using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace PKForge.Domain.Strategy;

/// <summary>A species and form in PKHeX's numbering.</summary>
public readonly record struct SpeciesForm(int Species, int Form)
{
    public override string ToString() => $"{Species}-{Form}";
}

/// <summary>
/// A move in a set. Hidden Power carries the type the set wants (it depends on the IVs);
/// every other move has <see cref="Type"/> null and takes its own.
/// </summary>
public readonly record struct SetMove(int Move, int? Type = null)
{
    public const int HiddenPower = 237;
}

/// <summary>One value with how often it was picked, 0 to 1.</summary>
public readonly record struct Share<T>(T Value, double Part);

/// <summary>A nature and an EV spread (display order HP, Atk, Def, SpA, SpD, Spe).</summary>
public sealed record Spread(int Nature, IReadOnlyList<int> EVs);

/// <summary>A competitive format the pack carries usage numbers for.</summary>
/// <param name="Key">Showdown's id, e.g. gen9ou.</param>
/// <param name="Label">What the app shows, e.g. "Gen 9 OU".</param>
/// <param name="Doubles">A doubles format (VGC).</param>
/// <param name="Level">The level battles are fought at: 100 in Smogon singles, 50 in VGC.</param>
public sealed record StrategyFormat(string Key, int Generation, string Label, bool Doubles, int Level, int Battles);

/// <summary>How one species is played in a format, trimmed to what the app uses.</summary>
public sealed record UsageEntry(
    SpeciesForm Mon,
    int Rank,
    double Usage,
    IReadOnlyList<Share<int>> Abilities,
    IReadOnlyList<Share<string>> Items,
    IReadOnlyList<Share<SetMove>> Moves,
    IReadOnlyList<Share<Spread>> Spreads,
    IReadOnlyList<Share<int>> TeraTypes);

/// <summary>One role of a Pokémon Showdown random battle set (MIT): a pool to pick from.</summary>
public sealed record RandomRole(
    SpeciesForm Mon,
    int Level,
    string Role,
    IReadOnlyList<int> Abilities,
    IReadOnlyList<string> Items,
    IReadOnlyList<SetMove> Moves,
    IReadOnlyList<int> TeraTypes,
    IReadOnlyList<int> EVs,
    IReadOnlyList<int> IVs);

/// <summary>
/// The offline strategy pack: Smogon usage numbers per format, Pokémon Showdown's tiers and
/// random battle sets, embedded as strategy.tsv.gz (sources: Resources/ATTRIBUTION.md). Pure data:
/// nothing here knows a save. Rows that do not parse are skipped, so an old app never breaks on
/// a newer pack.
/// </summary>
public sealed class StrategyPack
{
    private readonly Dictionary<string, StrategyFormat> _formats;
    private readonly Dictionary<string, List<UsageEntry>> _usage;
    private readonly Dictionary<(string Game, SpeciesForm Mon), string> _tiers;
    private readonly Dictionary<(string Game, SpeciesForm Mon), List<RandomRole>> _random;

    private StrategyPack(string month, IReadOnlyList<string> sources, Dictionary<string, StrategyFormat> formats,
        Dictionary<string, List<UsageEntry>> usage, Dictionary<(string, SpeciesForm), string> tiers,
        Dictionary<(string, SpeciesForm), List<RandomRole>> random)
    {
        Month = month;
        Sources = sources;
        _formats = formats;
        _usage = usage;
        _tiers = tiers;
        _random = random;
    }

    /// <summary>The month of the usage numbers, "2026-10".</summary>
    public string Month { get; }

    /// <summary>Where each part came from (pinned commits, the stats site).</summary>
    public IReadOnlyList<string> Sources { get; }

    /// <summary>"October 2026", for the panels' stamp.</summary>
    public string MonthLabel => DateTime.TryParseExact(Month, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
        ? date.ToString("MMMM yyyy", CultureInfo.InvariantCulture) : Month;

    public IReadOnlyCollection<StrategyFormat> Formats => _formats.Values;

    public StrategyFormat? Format(string key) => _formats.GetValueOrDefault(key);

    /// <summary>The format's species, most used first.</summary>
    public IReadOnlyList<UsageEntry> Usage(string format) => _usage.TryGetValue(format, out var list) ? list : [];

    public UsageEntry? Usage(string format, SpeciesForm mon) =>
        _usage.TryGetValue(format, out var list) ? list.FirstOrDefault(e => e.Mon == mon) : null;

    /// <summary>The Showdown tier of a species in a game ("9", "8b"...), or null.</summary>
    public string? Tier(string game, SpeciesForm mon) => _tiers.GetValueOrDefault((game, mon));

    /// <summary>The random battle roles of a species in a game ("9", "7b"...), or none.</summary>
    public IReadOnlyList<RandomRole> RandomRoles(string game, SpeciesForm mon) =>
        _random.TryGetValue((game, mon), out var list) ? list : [];

    /// <summary>Reads the gzip'd pack.</summary>
    public static StrategyPack Parse(Stream gzip)
    {
        using var inflate = new GZipStream(gzip, CompressionMode.Decompress);
        using var reader = new StreamReader(inflate, Encoding.UTF8);
        return Parse(reader);
    }

    /// <summary>Reads the pack's text.</summary>
    public static StrategyPack Parse(TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var month = "";
        var sources = new List<string>();
        var formats = new Dictionary<string, StrategyFormat>(StringComparer.Ordinal);
        var usage = new Dictionary<string, List<UsageEntry>>(StringComparer.Ordinal);
        var tiers = new Dictionary<(string, SpeciesForm), string>();
        var random = new Dictionary<(string, SpeciesForm), List<RandomRole>>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var f = line.Split('\t');
            try
            {
                switch (f[0])
                {
                    case "V" when f.Length >= 2:
                        month = f[1];
                        sources.AddRange(f.Skip(2));
                        break;
                    case "F" when f.Length >= 7:
                        formats[f[1]] = new StrategyFormat(f[1], Int(f[2]), f[3], f[4] == "d", Int(f[5]), Int(f[6]));
                        break;
                    case "U" when f.Length >= 11:
                        if (!usage.TryGetValue(f[1], out var list)) usage[f[1]] = list = [];
                        list.Add(new UsageEntry(new SpeciesForm(Int(f[3]), Int(f[4])), Int(f[2]), Int(f[5]) / 10000.0,
                            Shares(f[6], Int), Shares(f[7], s => s), Shares(f[8], Move), Shares(f[9], SpreadOf), Shares(f[10], Int)));
                        break;
                    case "T" when f.Length >= 5:
                        tiers[(f[1], new SpeciesForm(Int(f[2]), Int(f[3])))] = f[4];
                        break;
                    case "R" when f.Length >= 12:
                        var mon = new SpeciesForm(Int(f[2]), Int(f[3]));
                        if (!random.TryGetValue((f[1], mon), out var roles)) random[(f[1], mon)] = roles = [];
                        roles.Add(new RandomRole(mon, Int(f[4]), f[5], List(f[6], Int), List(f[7], s => s), List(f[8], Move),
                            List(f[9], Int), Six(f[10]), Six(f[11])));
                        break;
                }
            }
            catch (FormatException) { }
            catch (OverflowException) { }
        }
        foreach (var list in usage.Values) list.Sort((a, b) => a.Rank.CompareTo(b.Rank));
        return new StrategyPack(month, sources, formats, usage, tiers, random);
    }

    private static int Int(string s) => int.Parse(s, NumberStyles.Integer, CultureInfo.InvariantCulture);

    /// <summary>"237/1" is Hidden Power Fighting; "89" is Earthquake.</summary>
    public static SetMove Move(string token)
    {
        var slash = token.IndexOf('/');
        return slash < 0 ? new SetMove(Int(token)) : new SetMove(Int(token[..slash]), Int(token[(slash + 1)..]));
    }

    /// <summary>The pack's token for a move (the generator writes it).</summary>
    public static string Token(SetMove move) => move.Type is { } type
        ? string.Create(CultureInfo.InvariantCulture, $"{move.Move}/{type}")
        : move.Move.ToString(CultureInfo.InvariantCulture);

    /// <summary>"3/252.0.4.0.0.252" is Jolly with 252 HP, 4 Def, 252 Spe.</summary>
    public static Spread SpreadOf(string token)
    {
        var slash = token.IndexOf('/');
        if (slash < 0) throw new FormatException("spread without nature");
        return new Spread(Int(token[..slash]), Six(token[(slash + 1)..]));
    }

    private static IReadOnlyList<int> Six(string token)
    {
        var parts = token.Split('.');
        if (parts.Length != 6) throw new FormatException("six stats expected");
        return [.. parts.Select(Int)];
    }

    private static IReadOnlyList<T> List<T>(string field, Func<string, T> read) =>
        field.Length == 0 ? [] : [.. field.Split(',').Select(read)];

    /// <summary>"a:412,b:88": shares in tenths of a percent.</summary>
    private static IReadOnlyList<Share<T>> Shares<T>(string field, Func<string, T> read)
    {
        if (field.Length == 0) return [];
        var list = new List<Share<T>>();
        foreach (var part in field.Split(','))
        {
            var colon = part.LastIndexOf(':');
            if (colon <= 0) throw new FormatException("share without value");
            list.Add(new Share<T>(read(part[..colon]), Int(part[(colon + 1)..]) / 1000.0));
        }
        return list;
    }
}

/// <summary>The embedded <see cref="StrategyPack"/>, read once on first use.</summary>
public static class StrategyData
{
    private static readonly Lazy<StrategyPack> Pack = new(Load);

    public static StrategyPack Default => Pack.Value;

    private static StrategyPack Load()
    {
        using var stream = typeof(StrategyData).Assembly.GetManifestResourceStream("PKForge.Domain.strategy.tsv.gz")
            ?? throw new InvalidOperationException("strategy.tsv.gz is not embedded");
        return StrategyPack.Parse(stream);
    }
}
