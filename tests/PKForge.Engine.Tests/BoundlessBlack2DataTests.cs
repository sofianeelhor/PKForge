using PKHeX.Core;
using PKForge.Engine.BoundlessBlack2;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>
/// The Boundless Black 2 tables (generated from the v1.0.9 ROM) against PKHeX: every species
/// and every form must be the PKHeX species and form whose base stats and types it has, so
/// a wrong id or a form read in the wrong order fails here rather than in a box.
/// </summary>
public sealed class BoundlessBlack2DataTests
{
    private static readonly BoundlessBlack2Data Data = BoundlessBlack2Data.Instance;

    /// <summary>Newest first: a species is checked against the newest game that has it.</summary>
    private static readonly IPersonalTable[] Tables =
        [PersonalTable.SV, PersonalTable.ZA, PersonalTable.LA, PersonalTable.SWSH, PersonalTable.BDSP, PersonalTable.USUM, PersonalTable.AO, PersonalTable.B2W2];

    /// <summary>Forms whose stats or types the hack sets itself: Pikachu's costumes and caps
    /// (each with a second type or a new ability), Mega Starmie (Attack 100, not Legends
    /// Z-A's 140) and Terapagos' Terastal and Stellar forms (HP 90).</summary>
    private static readonly HashSet<(int Species, int Form)> HackOwnStats =
    [
        .. Enumerable.Range(1, 14).Select(form => (25, form)),
        (121, 1), (1084, 1), (1084, 2),
    ];

    private static bool SameStats(IPersonalInfo info, int[] stats, IReadOnlyList<int> types) =>
        info.HP == stats[0] && info.ATK == stats[1] && info.DEF == stats[2] && info.SPA == stats[3] && info.SPD == stats[4] && info.SPE == stats[5]
        && new HashSet<int> { info.Type1, info.Type2 }.SetEquals(types);

    private static bool IsInGame(IPersonalTable table, int national, int form) =>
        national <= table.MaxSpeciesID && form < table.GetFormEntry((ushort)national, 0).FormCount
        && table.IsPresentInGame((ushort)national, (byte)form);

    [Fact]
    public void EveryNationalSpeciesIsThereOnce()
    {
        var nationals = Data.SpeciesIds.Select(Data.NationalIdOf).Order().ToArray();
        Assert.Equal(Enumerable.Range(1, 1025), nationals);
        Assert.Equal(656, Data.NationalIdOf(710)); // Froakie heads the hack's newer species
        Assert.Equal(1025, Data.NationalIdOf(1085)); // Pecharunt
        Assert.Equal(809, Data.SpeciesFromNational(650)); // Chespin
    }

    [Fact]
    public void EverySpeciesHasTheStatsOfTheNewestGameWithIt()
    {
        var wrong = new List<string>();
        foreach (var species in Data.SpeciesIds)
        {
            var national = Data.NationalIdOf(species);
            var table = Tables.First(table => IsInGame(table, national, 0));
            if (!SameStats(table.GetFormEntry((ushort)national, 0), Data.BaseStats(species), Data.Types(species)))
                wrong.Add($"{species} {Data.SpeciesName(species)}");
        }
        Assert.Empty(wrong);
    }

    [Fact]
    public void EveryFormIsThePkhexFormWithItsStats()
    {
        var wrong = new List<string>();
        var checkedForms = 0;
        foreach (var species in Data.SpeciesIds)
        {
            var national = Data.NationalIdOf(species);
            var seen = new HashSet<(int, PKForge.Domain.SpriteTraits)>();
            for (var form = 0; form < Data.FormCount(species); form++)
            {
                var (pkForm, traits) = Data.FormOf(species, form);
                var label = $"{species} {Data.SpeciesName(species)} form {form}";
                if (pkForm < 0)
                {
                    wrong.Add($"{label}: no PKHeX form");
                    continue;
                }
                if (!seen.Add((pkForm, traits))) // also catches a form that fell back to form 0
                    wrong.Add($"{label}: PKHeX form {pkForm} twice");
                if (form == 0 || traits.Gigantamax || HackOwnStats.Contains((species, form)))
                    continue;
                checkedForms++;
                if (!Tables.Any(table => IsInGame(table, national, pkForm)
                                         && SameStats(table.GetFormEntry((ushort)national, (byte)pkForm), Data.BaseStats(species, form), Data.Types(species, form))))
                    wrong.Add($"{label}: PKHeX form {pkForm} has other stats");
            }
        }
        Assert.Empty(wrong);
        Assert.True(checkedForms > 300, $"only {checkedForms} forms checked");
    }

    [Fact]
    public void GigantamaxFormsAreTheHacksStrongerOnes()
    {
        var gigantamax = Data.SpeciesIds
            .SelectMany(species => Enumerable.Range(1, Data.FormCount(species) - 1).Select(form => (species, form)))
            .Where(pair => Data.FormOf(pair.species, pair.form).Traits.Gigantamax)
            .ToArray();
        Assert.Equal(31, gigantamax.Length); // the 30 "…ite G" stones, Urshifu's for both styles
        Assert.All(gigantamax, pair => Assert.True(Data.BaseStats(pair.species, pair.form).Sum() > Data.BaseStats(pair.species).Sum()));
    }

    [Fact]
    public void FormsTheHackNamesKeepItsNames()
    {
        Assert.Equal("Alolan Form", Data.FormName(19, 1));
        Assert.Equal((1, default), Data.FormOf(19, 1)); // Alolan Rattata
        Assert.Equal("Pikachu Rock Star", Data.FormName(25, 2));
        Assert.Equal((1, new PKForge.Domain.SpriteTraits(Cosplay: true)), Data.FormOf(25, 2));
        Assert.Equal(string.Empty, Data.FormName(6, 1)); // Mega Charizard X: a battle form
        Assert.Equal((7, default), Data.FormOf(928, 1)); // Minior's Red Core
        Assert.Equal((9, default), Data.FormOf(885, 0)); // Vivillon's form 0 is Archipelago
        Assert.Equal((6, default), Data.FormOf(885, 1)); // and form 1 Meadow
        Assert.Equal((0, default), Data.FormOf(885, 4)); // Icy Snow, PKHeX's form 0
        Assert.Equal((1, new PKForge.Domain.SpriteTraits(Gigantamax: true)), Data.FormOf(962, 3)); // Rapid Strike Urshifu
    }

    [Fact]
    public void MovesKeepTheNationalIds()
    {
        var national = GameInfo.GetStrings("en").movelist;
        static string Key(string name) => new(name.Where(char.IsAsciiLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        // ViceGrip, Hi Jump Kick, Faint Attack, SmellingSalt (Black 2's spellings) and the cut
        // "Elec. Terrain"; every other name is PKHeX's, punctuation aside.
        int[] oldSpellings = [11, 136, 185, 265, 604];
        var differing = Enumerable.Range(1, 919)
            .Where(move => Data.IsKnownMove(move) && Key(Data.MoveName(move)) != Key(national[move]))
            .ToArray();
        Assert.Equal(oldSpellings, differing);
        Assert.Equal(35, Data.MoveBasePp(1));
        Assert.False(Data.IsKnownMove(560)); // Flying Press: one the hack leaves out
    }

    [Fact]
    public void AbilitiesAndItemsMapToPkhex()
    {
        Assert.Equal(300, Data.AbilityToNational(299)); // Mind's Eye: the hack's ids shift past 298
        Assert.Equal(0, Data.AbilityToNational(400)); // Canopy is the hack's own
        Assert.Equal(299, Data.AbilityFromNational(300));
        Assert.Equal(22, Data.ItemToNational(22)); // Parlyz Heal: Black 2's ids are PKHeX's
        Assert.Equal(0, Data.ItemToNational(431)); // DexNav took the Poké Radar's slot
        Assert.Equal("Key", Data.ItemPocket(431));
        Assert.Equal("TMs", Data.ItemPocket(1024)); // TM96
        Assert.Equal(0, Data.ItemToNational(856)); // Venusaurite G
        var strings = GameInfo.GetStrings("en");
        Assert.Equal("Gengarite", strings.itemlist[Data.ItemToNational(639)]);
    }
}
