using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>
/// The partner scene (<see cref="PartnerScenePaint"/>) played over a page once a partner has been
/// chosen. With the Animations setting not on Full the caller says it in words.
/// </summary>
internal static class PartnerOverlay
{
    private static string Line(PartnerChoice partner) => $"{partner.Name} is your partner.";

    /// <summary>
    /// Makes <paramref name="partner"/> the partner from a storage screen, plays the scene, and says
    /// how to see it on the home screen when its widget is not there.
    /// </summary>
    public static async Task ChooseAsync(Grid host, PartnerChoice partner, ISpriteService sprites, Action<string> say)
    {
        await HomeWidgets.SetPartnerAsync(partner);
        // Said first: it is there when the scene is skipped or does not play, and the scene covers it otherwise.
        say(Line(partner));
        var played = await PlayAsync(host, partner, sprites);
        if (HomeWidgets.HasAny(HomeWidgetKind.Partner)) return;
        if (await WidgetMenu.OfferOnceAsync(host, HomeWidgetKind.Partner, $"The Partner widget shows {partner.Name} on your home screen.")) return;
        var how = $"Add the Partner widget from Settings, under {(TouchMode.On ? "Widgets" : "Home-screen widgets")}.";
        say(played ? how : $"{Line(partner)} {how}");
    }

    /// <summary>Plays the scene; says whether it did.</summary>
    public static Task<bool> PlayAsync(Grid host, PartnerChoice partner, ISpriteService sprites) => StageOverlay.PlayAsync(host, async () =>
    {
        if (await EvolutionOverlay.FrontAsync(sprites, new SpriteLook(partner.Species, partner.Form, partner.Shiny)) is not { } front) return null;
        var mon = new EvolutionMon(front);
        var line = Line(partner);
        return new StageOverlay.Scene(PartnerScenePaint.Length, EvolutionScenePaint.ScaleFor,
            (c, width, height, tick, dot) => PartnerScenePaint.Draw(c, width, height, mon, line.Length, tick, dot),
            line, null, mon.Dispose);
    });
}
