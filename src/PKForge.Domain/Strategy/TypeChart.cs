namespace PKForge.Domain.Strategy;

/// <summary>The three type charts the main series has used.</summary>
public enum TypeEra
{
    /// <summary>Red, Blue and Yellow: 15 types, Ghost cannot touch Psychic, Bug and Poison hit each other hard.</summary>
    Gen1,
    /// <summary>Gold to Black 2 / White 2: Dark and Steel added, Steel resists Ghost and Dark.</summary>
    Gen2To5,
    /// <summary>X / Y onward: Fairy added, Steel no longer resists Ghost and Dark.</summary>
    Gen6Plus,
}

/// <summary>
/// Type effectiveness per era, in the games' type numbering (Normal 0 to Fairy 17, as
/// <see cref="TypeFacts"/>). Written by hand from the games' charts and checked cell by cell
/// against Pokémon Showdown's (MIT); the unit tests pin the cells that changed between eras.
/// </summary>
public static class TypeChart
{
    // Rows attack, columns defend. '.' x1, '2' x2, 'h' x1/2, '0' no effect.
    //                      NoFiFlPoGrRoBuGhStFiWaGrElPsIcDrDaFa
    private static readonly string[] Modern =
    [
        /* Normal   */ ".....h.0h.........",
        /* Fighting */ "2.hh.2h02....h2.2h",
        /* Flying   */ ".2...h2.h..2h.....",
        /* Poison   */ "...hhh.h0..2.....2",
        /* Ground   */ "..02.2h.22.h2.....",
        /* Rock     */ ".h2.h.2.h2....2...",
        /* Bug      */ ".hhh...hhh.2.2..2h",
        /* Ghost    */ "0......2.....2..h.",
        /* Steel    */ ".....2..hhh.h.2..2",
        /* Fire     */ ".....h2.2hh2..2h..",
        /* Water    */ "....22...2hh...h..",
        /* Grass    */ "..hh22h.hh2h...h..",
        /* Electric */ "..2.0.....2hh..h..",
        /* Psychic  */ ".2.2....h....h..0.",
        /* Ice      */ "..2.2...hhh2..h2..",
        /* Dragon   */ "........h......2.0",
        /* Dark     */ ".h.....2.....2..hh",
        /* Fairy    */ ".2.h....hh.....22.",
    ];

    private static readonly double[,] Gen6 = Build(Modern);
    private static readonly double[,] Gen25 = Derive(Gen6, (a, d) => (a, d) switch
    {
        (Ghost, Steel) or (Dark, Steel) => 0.5,
        _ => double.NaN,
    });
    private static readonly double[,] Gen1Chart = Derive(Gen25, (a, d) => (a, d) switch
    {
        (Ghost, Psychic) => 0,
        (Bug, Poison) => 2,
        (Poison, Bug) => 2,
        (Ice, Fire) => 1,
        _ => double.NaN,
    });

    private const int Poison = 3, Bug = 6, Ghost = 7, Steel = 8, Fire = 9, Psychic = 13, Ice = 14, Dark = 16, Fairy = 17;

    /// <summary>The chart a game of this generation uses (1-9).</summary>
    public static TypeEra EraOf(int generation) => generation switch
    {
        <= 1 => TypeEra.Gen1,
        <= 5 => TypeEra.Gen2To5,
        _ => TypeEra.Gen6Plus,
    };

    /// <summary>Whether the type exists in this era (no Dark or Steel in Gen 1, no Fairy before Gen 6).</summary>
    public static bool Exists(TypeEra era, int type) => type switch
    {
        < 0 or >= TypeFacts.Count => false,
        Steel or Dark => era != TypeEra.Gen1,
        Fairy => era == TypeEra.Gen6Plus,
        _ => true,
    };

    /// <summary>Every type of the era, in the games' order.</summary>
    public static IReadOnlyList<int> Types(TypeEra era) =>
        [.. Enumerable.Range(0, TypeFacts.Count).Where(type => Exists(era, type))];

    /// <summary>One attacking type against one defending type; 1 for a type the era does not have.</summary>
    public static double Multiplier(TypeEra era, int attack, int defend)
    {
        if (!Exists(era, attack) || !Exists(era, defend)) return 1;
        return era switch
        {
            TypeEra.Gen1 => Gen1Chart[attack, defend],
            TypeEra.Gen2To5 => Gen25[attack, defend],
            _ => Gen6[attack, defend],
        };
    }

    /// <summary>One attacking type against a Pokémon of one or two types (a repeated type counts once).</summary>
    public static double Against(TypeEra era, int attack, IReadOnlyList<int> defender)
    {
        ArgumentNullException.ThrowIfNull(defender);
        var factor = 1.0;
        for (var i = 0; i < defender.Count; i++)
        {
            if (i > 0 && defender[i] == defender[0]) continue;
            factor *= Multiplier(era, attack, defender[i]);
        }
        return factor;
    }

    private static double[,] Build(string[] rows)
    {
        if (rows.Length != TypeFacts.Count) throw new InvalidOperationException("type chart needs 18 rows");
        var chart = new double[TypeFacts.Count, TypeFacts.Count];
        for (var a = 0; a < TypeFacts.Count; a++)
        {
            var row = rows[a];
            if (row.Length != TypeFacts.Count) throw new InvalidOperationException($"type chart row {a} is {row.Length} long");
            for (var d = 0; d < TypeFacts.Count; d++)
                chart[a, d] = row[d] switch { '2' => 2, 'h' => 0.5, '0' => 0, _ => 1 };
        }
        return chart;
    }

    private static double[,] Derive(double[,] from, Func<int, int, double> change)
    {
        var chart = (double[,])from.Clone();
        for (var a = 0; a < TypeFacts.Count; a++)
            for (var d = 0; d < TypeFacts.Count; d++)
                if (change(a, d) is var value && !double.IsNaN(value)) chart[a, d] = value;
        return chart;
    }
}
