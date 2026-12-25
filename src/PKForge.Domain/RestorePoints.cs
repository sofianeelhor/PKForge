using System.Globalization;

namespace PKForge.Domain;

/// <summary>What the write a restore point precedes was doing, for the list's filters.</summary>
public enum RestorePointKind { Other, Edit, Move, New, Release, Transfer, Items, World, Restore, Snapshot }

/// <summary>
/// Reads a restore point for the player: the kind of change it undoes (from the sentence
/// each write records) and when it was made, in their own time.
/// </summary>
public static class RestorePoints
{
    // First match wins: a restore's safety copy mentions "restore", a Bank arrival "moved".
    private static readonly (RestorePointKind Kind, string[] Marks)[] Rules =
    [
        (RestorePointKind.Snapshot, ["snapshot: "]),
        (RestorePointKind.Restore, ["safety copy", "restore"]),
        (RestorePointKind.Transfer, ["bank", "arrived", "joined the game", "another game", "sent to", "moved to pokémon", "transfer", "deposit", "withdr"]),
        (RestorePointKind.Release, ["released", "bye-bye", "live in the wilds", "emptied", "deleted", "cleared"]),
        (RestorePointKind.New, ["generated", "created, ", "made with hax", "random team", "egg", "gift", "cloned", "duplicat", "living dex", "imported", "showdown", "hatched"]),
        (RestorePointKind.Move, ["move ", "moved ", "swap", "sorted", "sort ", "box layout", "boxes"]),
        (RestorePointKind.Items, ["bag", "item", "apricorn", "bean", "preset", "pouch", "money"]),
        (RestorePointKind.World, ["clock", "roam", "flag", "honey", "pokédex", "dex ", "trainer", "entralink", "pokéwalker", "event", "underground", "fashion", "record", "hall of fame", "clear ", "place "]),
        (RestorePointKind.Edit, ["edit", "updated", "legal", "mine", "batch", "evolv", "nickname", "level", "shiny", "ability", "nature"]),
    ];

    public static RestorePointKind KindOf(string? description)
    {
        if (string.IsNullOrWhiteSpace(description)) return RestorePointKind.Other;
        // What is edited may carry any of the words below: "Edit Egg (Box 4, Slot 1)".
        if (description.StartsWith("Edit ", StringComparison.OrdinalIgnoreCase)) return RestorePointKind.Edit;
        foreach (var (kind, marks) in Rules)
            foreach (var mark in marks)
                if (description.Contains(mark, StringComparison.OrdinalIgnoreCase)) return kind;
        return RestorePointKind.Other;
    }

    private const string Safety = "Safety copy: the state right before this restore";

    /// <summary>What going back to <paramref name="point"/> records of itself.</summary>
    public static string GoingBackTo(BackupInfo point) =>
        $"{Safety} to {point.CreatedUtc.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)}";

    /// <summary>When a safety copy's restore went back to, in the player's time; null when it does not say.</summary>
    internal static DateTimeOffset? WentBackTo(string description) =>
        description.StartsWith(Safety + " to ", StringComparison.Ordinal)
        && DateTimeOffset.TryParse(description.AsSpan(Safety.Length + 4), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at.ToLocalTime() : null;

    /// <summary>The filter's name for a kind ("Moves").</summary>
    public static string Label(RestorePointKind kind) => kind switch
    {
        RestorePointKind.Edit => "Edits",
        RestorePointKind.Move => "Moves",
        RestorePointKind.New => "New Pokémon",
        RestorePointKind.Release => "Releases",
        RestorePointKind.Transfer => "Transfers",
        RestorePointKind.Items => "Items",
        RestorePointKind.World => "World",
        RestorePointKind.Restore => "Restores",
        RestorePointKind.Snapshot => "Snapshots",
        _ => "Other",
    };

    /// <summary>How many points of one save are kept beside those the player pinned.</summary>
    public const int Allowance = 20;

    /// <summary>
    /// Whether <paramref name="point"/>, once the player no longer keeps it, is deleted there and
    /// then: its save already has as many newer points as are kept.
    /// </summary>
    public static bool GoesAtOnce(IReadOnlyList<BackupInfo> points, BackupInfo point)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(point);
        return point.Pinned && points.Count(other => !other.Pinned && other.CreatedUtc > point.CreatedUtc
            && string.Equals(other.DocumentId, point.DocumentId, StringComparison.Ordinal)) >= Allowance;
    }

    /// <summary>The day a point was made: "Today", "Yesterday", "Dec 20", with the year when it isn't this one.</summary>
    public static string Day(DateTimeOffset createdUtc, DateTimeOffset now)
    {
        var day = createdUtc.ToOffset(now.Offset).Date;
        return (now.Date - day).Days switch
        {
            <= 0 => "Today",
            1 => "Yesterday",
            _ => day.ToString(day.Year == now.Year ? "MMM d" : "MMM d, yyyy", CultureInfo.InvariantCulture),
        };
    }

    /// <summary>
    /// When a point was made, as the player would say it: "just now", "12 min ago",
    /// "today 14:02", "yesterday 09:30", then the date. <paramref name="now"/> carries the
    /// player's time zone.
    /// </summary>
    public static string When(DateTimeOffset createdUtc, DateTimeOffset now)
    {
        var local = createdUtc.ToOffset(now.Offset);
        var age = now - local;
        if (age < TimeSpan.Zero) age = TimeSpan.Zero;
        var time = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (age < TimeSpan.FromMinutes(1)) return "just now";
        if (age < TimeSpan.FromHours(1)) return $"{(int)age.TotalMinutes} min ago";
        var days = (now.Date - local.Date).Days;
        return days switch
        {
            0 => $"today {time}",
            1 => $"yesterday {time}",
            < 7 => $"{local.ToString("dddd", CultureInfo.InvariantCulture)} {time}",
            _ => local.Year == now.Year
                ? $"{local.ToString("MMM d", CultureInfo.InvariantCulture)}, {time}"
                : $"{local.ToString("MMM d yyyy", CultureInfo.InvariantCulture)}, {time}",
        };
    }
}
