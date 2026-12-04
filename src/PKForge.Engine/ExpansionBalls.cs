using PKHeX.Core;

namespace PKForge.Engine;

/// <summary>
/// The ball numbering of pokeemerald-expansion and of every hack built on it (Soul Gold's
/// include/constants/pokeball.h; the older engines store the ball's item id, in the same order):
/// 1 is a Poké Ball and 4 a Master Ball, where PKHeX counts 1 Master, 4 Poké. The real saves
/// agree: their starters and first catches all hold 1.
/// </summary>
internal static class ExpansionBalls
{
    /// <summary>PKHeX's ball for each stored id 0-27. 0 is "none" or the Strange Ball depending on the
    /// engine's age and 25 is the Park Ball, which PKHeX does not have: both read as none.</summary>
    private static readonly Ball[] National =
    [
        Ball.None, Ball.Poke, Ball.Great, Ball.Ultra, Ball.Master, Ball.Premier, Ball.Heal, Ball.Net, Ball.Nest, Ball.Dive,
        Ball.Dusk, Ball.Timer, Ball.Quick, Ball.Repeat, Ball.Luxury, Ball.Level, Ball.Lure, Ball.Moon, Ball.Friend, Ball.Love,
        Ball.Fast, Ball.Heavy, Ball.Dream, Ball.Safari, Ball.Sport, Ball.None, Ball.Beast, Ball.Cherish,
    ];

    /// <summary>The app's ball behind a stored id, 0 when it has none.</summary>
    public static int ToNational(int stored) => (uint)stored < (uint)National.Length ? (int)National[stored] : 0;

    /// <summary>The stored id of an app ball. Throws before anything is written for a ball these games lack.</summary>
    public static int FromNational(int ball, string game)
    {
        if (ball > 0 && Array.IndexOf(National, (Ball)Math.Min(ball, byte.MaxValue)) is > 0 and var stored)
            return stored;
        var names = GameInfo.GetStrings("en").balllist;
        throw new InvalidOperationException((uint)ball < (uint)names.Length && ball > 0
            ? $"{game} doesn't have the {names[ball]}."
            : $"Ball {ball} does not exist in {game}.");
    }
}
