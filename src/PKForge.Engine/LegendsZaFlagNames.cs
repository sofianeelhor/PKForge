using PKHeX.Core;

namespace PKForge.Engine;

/// <summary>
/// Names for the switches and values of a Legends: Z-A save. The game stores each one under the 64-bit
/// hash of its internal name, so a name is never guessed: it is shown only where its hash is a key of the save.
/// The names come from PKHeX (<see cref="TechnicalMachine9a"/>, <see cref="ColorfulScrew9a"/>, the gift cards),
/// and the way the others are built, what a few of them do and what a quest's value means from the
/// Z-A list of FlagsEditorEX (github.com/fattard/FlagsEditorEXPlugin, GPL-3.0).
/// </summary>
internal static class LegendsZaFlagNames
{
    /// <param name="Internal">The game's own name for it.</param>
    /// <param name="Text">What the player reads.</param>
    /// <param name="Order">Its place in a list: missions 2 before 10.</param>
    /// <param name="IsQuest">Its value is a quest's progress.</param>
    public sealed record Name(string Internal, string Text, string Category, bool Risky, int Order, bool IsQuest = false);

    /// <summary>The ones that list has as "unused?".</summary>
    private static readonly HashSet<string> Doubted = new(StringComparer.Ordinal)
    {
        "flag_FastTravel_a01_03", "flag_FastTravel_a01_04", "flag_FastTravel_a01_05", "flag_FastTravel_a01_06",
        "flag_FastTravel_a06_01", "flag_FastTravel_Cafe_15", "itb_a0502_79",
    };

    private static readonly string[] D1 = Numbers("0", 1000), D2 = Numbers("00", 100), D3 = Numbers("000", 1000), D4 = Numbers("0000", 10000);
    private static readonly Lock Gate = new();
    private static (string Print, IReadOnlyDictionary<ulong, Name> Names)? _last;

    private static string[] Numbers(string format, int count) =>
        [.. Enumerable.Range(0, count).Select(i => i.ToString(format, System.Globalization.CultureInfo.InvariantCulture))];

    /// <summary>The names of these keys. The last save's are kept: every read and write of one save asks again.</summary>
    public static IReadOnlyDictionary<ulong, Name> Of(SAV9ZA save, IReadOnlySet<ulong> keys)
    {
        var print = $"{GameInfo.CurrentLanguage}:{keys.Count}:{keys.Aggregate(0UL, (all, key) => all ^ key):X}";
        lock (Gate)
        {
            if (_last is { } last && last.Print == print) return last.Names;
            var names = new Search(keys).Run(save);
            _last = (print, names);
            return names;
        }
    }

    private sealed class Search(IReadOnlySet<ulong> keys)
    {
        private readonly Dictionary<ulong, Name> _found = [];

        public Dictionary<ulong, Name> Run(SAV9ZA save)
        {
            foreach (var mission in EncounterEvent.MGDB_G9A.Select(LegendsZaMission.Of).OfType<LegendsZaMission>())
                One(mission.Flag, $"{mission.Opens}: {mission.Title}", "Gifts", risky: true);
            One("flag_Ev_sys_lucario", "Lucario's ball appeared", "Gifts");
            Many("flag_ReceiveNPC_", D2, n => $"Item from someone, no. {n}", "Gifts");

            One("SYS_FLAG_GAME_CLEAR", "Main story finished", "Story", risky: true);
            One("FLAG_REPORT_ENABLE", "Saving and outfits", "Features", risky: true);
            One("FLAG_BAG_ENABLE", "The bag", "Features", risky: true);
            One("FLAG_MAINMENU_ENABLE", "The Y menu", "Features", risky: true);
            One("FLAG_FULL_DASH_ENABLE", "Dashing", "Features", risky: true);
            One("FLAG_ROLLING_ENABLE", "Rolling", "Features", risky: true);
            One("FLAG_TIPS_ENABLE", "Tourist tips", "Features", risky: true);

            Pairs("flag_FastTravel_a", D2, 20, "_", D2, 100, (a, b) => $"Area {a}, spot {b}", "Fly spots");
            Pairs("flag_FastTravel_wild_a", D2, 20, "_", D2, 100, (a, b) => $"Wild zone in area {a}, spot {b}", "Fly spots");
            Many("flag_FastTravel_Cafe_", D2, n => $"Café {n}", "Fly spots");
            Many("flag_FastTravel_Restaurant", D2, n => $"Restaurant {n}", "Fly spots");

            var items = GameInfo.Strings.GetItemStrings(EntityContext.Gen9a, GameVersion.ZA);
            foreach (var machine in TechnicalMachine9a.TechnicalMachines.OrderBy(m => items[m.ItemID], StringComparer.Ordinal))
                One(machine.FieldItem, $"{items[machine.ItemID]} picked up", "TMs found");
            foreach (var screw in ColorfulScrew9a.GetScrewLocations(save, false).Concat(ColorfulScrew9a.GetScrewLocations(save, true)).OrderBy(s => s.FieldItem, StringComparer.Ordinal))
                One(screw.FieldItem, $"Screw {screw.FieldItem[4..]}", "Colorful Screws");
            Pairs("itb_a", D4, 700, "_", D2, D2.Length, (a, b) => $"Item {a}_{b}", "Items on the ground");
            Pairs("itb_a", D4, 700, "_", D3, 200, (a, b) => $"Item {a}_{b}", "Items on the ground");
            Pairs("itd_d", D2, 30, "_", D2, 100, (a, b) => $"Item d{a}_{b}", "Items on the ground");
            for (var place = 0; place < 30; place++)
            {
                var at = D2[place];
                Pairs($"itd_d{at}_", D2, 30, "_", D2, 100, (a, b) => $"Item d{at}_{a}_{b}", "Items on the ground");
            }

            // Steps of a scene: the game's own numbers, as nobody says what each does.
            Pairs("flag_Ev_m", D2, 20, "_", D4, D4.Length, (a, b) => $"Event m{a}_{b}", "Story events", risky: true);
            Pairs("flag_Ev_d", D2, 20, "_", D4, D4.Length, (a, b) => $"Event d{a}_{b}", "Story events", risky: true);
            Pairs("flag_Ev_sub_", D3, 400, "_", D3, D3.Length, (a, b) => $"Event sub_{a}_{b}", "Story events", risky: true);

            Pairs("SYS_WORK_MAINQUEST_", D2, 30, "_", D2, 30, (a, b) => $"Main quest {int.Parse(a)}-{int.Parse(b)}", "Main quests", risky: true, quest: true);
            Many("SYS_WORK_MAINQUEST_", D2, n => $"Main quest {int.Parse(n)}", "Main quests", risky: true, quest: true);
            Pairs("SYS_WORK_DLCQUEST_", D2, 30, "_", D2, 30, (a, b) => $"Mega Dimension quest {int.Parse(a)}-{int.Parse(b)}", "Mega Dimension", risky: true, quest: true);
            One("SYS_WORK_DLCQUEST_03_01_2", "Mega Dimension quest 3-1, part 2", "Mega Dimension", risky: true, quest: true);
            // The game's own numbering, not the one on the player's mission list.
            Many("SYS_WORK_QUEST_", D1, n => $"Quest {n}", "Side quests", risky: true, quest: true);
            Pairs("SYS_WORK_MOMIJI_QUEST_", D4, 4000, "_", D4, 100, (a, b) => $"Task {a}-{b}", "Mable's research", risky: true, quest: true);
            return _found;
        }

        private void Add(ulong key, string name, string text, string category, bool risky, bool quest) =>
            _found.TryAdd(key, new Name(name, Doubted.Contains(name) ? $"{text} (maybe unused)" : text, category, risky, _found.Count, quest));

        private void One(string name, string text, string category, bool risky = false, bool quest = false)
        {
            var key = FnvHash.HashFnv1a_64(name);
            if (keys.Contains(key)) Add(key, name, text, category, risky, quest);
        }

        private void Many(string head, ReadOnlySpan<string> numbers, Func<string, string> text, string category, bool risky = false, bool quest = false)
        {
            var start = FnvHash.HashFnv1a_64(head);
            foreach (var number in numbers)
            {
                var key = FnvHash.HashFnv1a_64(number, start);
                if (keys.Contains(key)) Add(key, head + number, text(number), category, risky, quest);
            }
        }

        private void Pairs(string head, string[] firsts, int firstCount, string between, string[] seconds, int secondCount,
            Func<string, string, string> text, string category, bool risky = false, bool quest = false)
        {
            for (var i = 0; i < firstCount; i++)
            {
                var first = firsts[i];
                Many(head + first + between, seconds.AsSpan(0, secondCount), second => text(first, second), category, risky, quest);
            }
        }
    }
}
