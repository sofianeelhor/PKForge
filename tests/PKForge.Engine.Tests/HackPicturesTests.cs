using PKForge.Domain;
using PKForge.Engine.EliteRedux;
using PKForge.Engine.Expansion;
using PKForge.Engine.GsChronicles;
using PKForge.Engine.RadicalRed;
using PKForge.Engine.SoulGold;
using PKHeX.Core;
using Xunit;

namespace PKForge.Engine.Tests;

/// <summary>A ROM hack's own Pokémon have a picture, not a "?", and its own forms are not shown as their species' usual look.</summary>
public sealed class HackPicturesTests
{
    // Nobody published a picture of these: Iron Heart and a Dewgong that turns into Kecleon's kind.
    private static readonly int[] EliteReduxUndrawn = [2501, 2572];

    // Drawn like the usual form on purpose: the hack only spells the form out, or keeps a pre-evolution's look.
    private static readonly string[] LooksUsual =
        ["Exeggcute|Alola", "Cubone|Alola", "Koffing|Galar", "Mime Jr.|Galar", "Urshifu|Single", "Minior|Shield", "Alcremie|Strawberry", "Greninja|Bond", "Greninja|Battle Bond"];

    // Soul Gold's own; no source has them.
    private static readonly string[] SoulGoldUndrawn = ["Lugia|Shadow", "Gardevoir|Mega Z"];

    [Fact]
    public void EveryEliteReduxPokemonHasAPicture()
    {
        var data = EliteReduxData.Instance;
        var missing = new List<string>();
        for (var id = 1; id <= data.MaxSpecies; id++)
        {
            if (!data.IsKnownSpecies(id) || EliteReduxUndrawn.Contains(id)) continue;
            var national = data.NationalIdOf(id);
            var (form, traits) = RomhackForms.Resolve(national, data.SpeciesName(id));
            if (national > 0 && RomhackForms.Word(national, form, traits, data.NameOf(id).Form) is null or "Gigantamax") continue;
            if (traits.Cosplay || LooksUsual.Contains($"{data.NameOf(id).Name}|{data.NameOf(id).Form}")) continue;
            if (ShowdownCatalog.HackPicture(ShowdownCatalog.EliteRedux, id) is null) missing.Add($"{id} {data.SpeciesName(id)}");
        }
        Assert.True(missing.Count == 0, string.Join("\n", missing));
    }

    [Theory]
    [InlineData("rr")]
    [InlineData("gsc")]
    [InlineData("unbound")]
    [InlineData("soulgold")]
    [InlineData("expansion")]
    [InlineData("quetzal")]
    public void EveryOtherHacksOwnFormHasAPicture(string game)
    {
        var hack = game switch { "rr" => CfruHack.RadicalRed, "gsc" => CfruHack.GsChronicles, "unbound" => CfruHack.Unbound, _ => null };
        var names = GameInfo.GetStrings("en").specieslist;
        var missing = new List<string>();
        var last = hack?.MaxSpecies ?? game switch { "soulgold" => SoulGoldData.Instance.MaxSpecies, "expansion" => ExpansionData.Instance.MaxSpecies, _ => 1528 };
        for (var id = 1; id <= last; id++)
        {
            var (national, form, traits, word) = Look(id);
            if (national <= 0 || word is null || traits.Gigantamax || traits.Cosplay || traits.FormArgument > 0) continue;
            var said = $"{names[national]}|{word}";
            if (traits.Own is null && !LooksUsual.Contains(said) && !SoulGoldUndrawn.Contains(said)) missing.Add($"{id} {said}");
        }
        Assert.True(missing.Count == 0, string.Join("\n", missing));

        (int, int, SpriteTraits, string?) Look(int id)
        {
            if (hack is not null) { var (f, t) = CfruForms.LookOf(hack, id); return (hack.SpeciesToNational(id), f, t, CfruForms.WordOf(hack, id)); }
            if (game == "quetzal")
            {
                var mon = new Quetzal.QuetzalMon
                {
                    Species = id, Nickname = "", Level = 1, Experience = 0, Nature = 0, Gender = 0, AbilitySlot = 0, HeldItem = 0,
                    Moves = [0, 0, 0, 0], Ivs = new int[6], Evs = new int[6], IsShiny = false, Ball = 4,
                };
                return (mon.National, mon.LookForm, mon.Traits, RomhackForms.Word(mon.National, mon.LookForm, mon.Traits, Quetzal.QuetzalFormat.FormLabel(id)));
            }
            var (nat, (form, plain), label) = game switch
            {
                "soulgold" => (SoulGoldData.Instance.NationalIdOf(id), SoulGoldData.Instance.FormOf(id), SoulGoldData.Instance.FormLabel(id)),
                _ => (ExpansionData.Instance.NationalIdOf(id), ExpansionData.Instance.FormOf(id), ExpansionData.Instance.FormLabel(id)),
            };
            return (nat, form, RomhackForms.Drawn(nat, form, plain, label), RomhackForms.Word(nat, form, plain, label));
        }
    }

    [Fact]
    public void RadicalReds_own_Pokemon_is_no_longer_a_question_mark()
    {
        var (_, traits) = CfruForms.LookOf(CfruHack.RadicalRed, 1375); // Chillet
        var look = new SpriteLook(0, 0, false, traits);
        Assert.Equal("showdown/front/rr1375.png", ShowdownCatalog.FrontPath(look));
        Assert.NotEqual(ShowdownCatalog.IconCell(new SpriteLook(0, 0, false)), ShowdownCatalog.IconCell(look));
    }

    [Fact]
    public void A_picture_of_its_own_changes_nothing_the_transfers_read()
    {
        // The form tables a Pokémon crosses by must stay as they were: only the drawn look carries the picture.
        Assert.Equal((0, default), CfruForms.Of(CfruHack.RadicalRed, 866));
        Assert.Equal("rr866", CfruForms.LookOf(CfruHack.RadicalRed, 866).Traits.Own);
        Assert.Equal("rr866", ShowdownCatalog.HackPicture((int)Species.Noibat, "sevii"));
    }
}
