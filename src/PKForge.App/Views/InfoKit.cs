using PKForge.App.Theme;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>
/// The shared info vocabulary of every editor and picker: type badges in the official
/// type colours, the physical/special/status category icon, a stat old→new delta grid,
/// base-stat bars, tag chips, detail lines and the info card they sit on. One look,
/// defined once - screens compose these instead of styling their own.
/// </summary>
public static class InfoKit
{
    // ---------- Type badge ----------

    /// <summary>Tera Stellar has no type colour of its own; the games draw it prismatic.</summary>
    private static readonly Color StellarColor = Color.FromArgb("#3E8FB0");

    public static Color TypeColor(int type) => type == TypeFacts.Stellar ? StellarColor : TypePalette.ForType(type);

    // ---------- Category icon ----------

    // ---------- Text ----------

    /// <summary>Colour per learn source: level-up blue, machines gold, tutors violet, eggs green, the rest grey.</summary>
    public static Color LearnColor(LearnKind kind) => kind switch
    {
        LearnKind.LevelUp or LearnKind.Evolution => UiTokens.Blueprint,
        LearnKind.Machine => Color.FromArgb("#E2B64A"),
        LearnKind.Tutor => Color.FromArgb("#B294E8"),
        LearnKind.Egg => UiTokens.Green,
        _ => UiTokens.InkSoft,
    };

    // ---------- Numbers ----------

    /// <summary>"90", or an em dash for moves without fixed power.</summary>
    public static string Power(int power) => power > 0 ? power.ToString() : "—";

    /// <summary>"100", or an em dash for moves that never miss.</summary>
    public static string Accuracy(int accuracy) => accuracy > 0 ? accuracy.ToString() : "—";

    /// <summary>The compact move numbers line every move surface uses.</summary>
    public static string MoveNumbers(MoveChoice move) =>
        $"Pow {Power(move.Power)} · Acc {Accuracy(move.Accuracy)} · PP {move.PP}";

    // ---------- Card ----------

    // ---------- Stat delta grid ----------

    // ---------- Base stats ----------
}
