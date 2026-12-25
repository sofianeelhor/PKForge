using PKForge.Domain;
using SkiaSharp;
using static PKForge.App.Views.GiftInk;

namespace PKForge.App.Views;

/// <summary>The lower screen: under the land, its run layer by layer, and all the saves together as the bedrock.</summary>
internal sealed partial class HallTour
{
    private readonly GiftCloth _lowerCloth = new();
    private string _published = "";

    /// <summary>Sends the lower screen its picture, only when it changes.</summary>
    private void Publish()
    {
        if (_second is null || _claim is null || !_arrived || _stops.Count == 0) return;
        var (at, won) = (_at, Here.Won);
        var member = Seen == View.See && _member >= 0 && HallFigure.MovesOf(Team.Members[_member]).Count > 0 ? _member : -1;
        var key = $"{at}:{(member >= 0 ? won : -1)}:{member}:{GiftCloth.Ready}";
        if (key == _published) return;
        _published = key;
        _second.MuseumLower = (c, r) =>
        {
            if (_closed) return;
            var g = _lowerCloth;
            c.Save();
            c.Translate(r.Left, r.Top);
            g.Begin(c, r.Width, r.Height, 413);
            if (member >= 0 && at == _at) _figure.Card(g, won, member);
            else PaintLower(g, _stops[at]);
            g.End();
            c.Restore();
        };
    }

    private void PaintLower(GiftCloth g, Stop stop)
    {
        var (hall, hour) = (stop.Hall, stop.Country.Hour);
        var (badges, records) = (hall.Reading.Badges, hall.Reading.Records);
        var tight = badges.Count > 8 && records.Count > 8;
        var line = tight ? 14f : 16f;
        HallCrew.Backdrop(g, 70, Mix(hour.Middle, hour.Top, 0.5f), Mix(hour.Middle, hour.Horizon, 0.22f), 6);

        var facts = new List<(string What, string Value)>();
        if (!hall.Reading.Unknown) facts.Add(("Champion", Crowned(hall)));
        if (hall.IsChampion) facts.Add(("First clear", FirstClear(hall.Reading) is { Length: > 0 } first ? first : "Date not kept"));
        if (stop.Time.Length > 0) facts.Add(("Played", stop.Time));
        if (hall.BadgeCount is { } won) facts.Add(("Badges", $"{won.Earned} of {won.Total}"));
        if (hall.DexTotal > 0) facts.Add(("Pokédex", $"{Museum.Count(hall.DexCaught)} caught, {Museum.Count(hall.DexSeen)} seen of {Museum.Count(hall.DexTotal)}"));
        facts.Add(("Pokémon", Museum.Count(hall.Pokemon)));

        // Each layer as thick as what it holds, and what is left shared between them.
        var rows = records.Count <= 5 ? records.Count : (records.Count + 1) / 2;
        var pad = tight ? 10 : 14;
        var parts = new List<(char What, float High)>();
        if (badges.Count > 0) parts.Add(('b', badges.Count <= 8 ? 48 : tight ? 70 : 80));
        parts.Add(('f', pad + facts.Count * line));
        if (records.Count > 0) parts.Add(('r', pad + rows * line));
        float top = tight ? 54 : 58, bedrock = g.H - 58;
        // With little to say, the lines breathe before the layers do.
        var lines = facts.Count + rows;
        var air = Math.Clamp((bedrock - top - parts.Sum(p => p.High)) * 0.5f / lines, 0, 8);
        line += air;
        parts = [.. parts.Select(p => (p.What, p.High + air * (p.What == 'f' ? facts.Count : p.What == 'r' ? rows : 0)))];
        var more = Math.Max(0, bedrock - top - parts.Sum(p => p.High)) / parts.Count;
        var earth = !stop.Unwon ? Mix(hour.Near, new SKColor(30, 70, 150), 0.3f) : Mix(hour.Near, hour.Front, 0.3f);
        var label = Mix(earth, White, 0.62f);
        var y = top;
        for (var k = 0; k < parts.Count; k++)
        {
            var (what, high) = (parts[k].What, parts[k].High + more);
            HallCrew.Rock(g, y, y + high, Mix(earth, hour.Front, 0.12f + 0.22f * k), hour.Front, k);
            var middle = y + high / 2 + 1;
            if (what == 'b')
            {
                var deep = (badges.Count + 7) / 8;
                for (var i = 0; i < badges.Count; i++)
                    Badge(g, badges[i], 30 + i % 8 * (g.W - 60) / 7, middle + (i / 8 - (deep - 1) / 2f) * 34, 2, Mix(earth, White, 0.13f));
            }
            else if (what == 'f')
                for (var i = 0; i < facts.Count; i++)
                {
                    var at = middle + (i - (facts.Count - 1) / 2f) * line;
                    g.Text(14, at, facts[i].What, label, shade: hour.Front);
                    g.Text(g.W - 14, at, facts[i].Value, White, align: SKTextAlign.Right, shade: hour.Front);
                }
            else
            {
                var two = records.Count > 5;
                var wide = two ? (g.W - 46) / 2 : g.W - 28;
                for (var i = 0; i < records.Count; i++)
                {
                    var (at, left) = (middle + (i % rows - (rows - 1) / 2f) * line, 14 + i / rows * (wide + 18));
                    var value = Museum.Count(records[i].Value);
                    // In two columns the contest already says where it was.
                    var text = two && records[i].Facility == "Pokéathlon" ? records[i].Label : $"{records[i].Facility} · {records[i].Label}";
                    g.Text(left, at, GiftCloth.Cut(text, wide - 10 - GiftCloth.Wide(value)), label, shade: hour.Front);
                    g.Text(left + wide, at, value, White, align: SKTextAlign.Right, shade: hour.Front);
                }
            }
            y += high;
        }
        HallCrew.Rock(g, y, g.H + 12, Mix(hour.Front, new SKColor(0, 0, 8), 0.4f), hour.Front, parts.Count);

        g.On(GiftPlane.Flat);
        GameIcon(g, stop, 32, 29, 36, 1);
        var name = g.Text(58, 19, GiftCloth.Cut(hall.Trainer, 230, 6), White, 6);
        Sex(g, hall, name + 10, 22);
        var id = $"ID {hall.TrainerId:00000}";
        g.Text(58, 40, GiftCloth.Cut(hall.Region.Length > 0 ? $"{stop.Game} · {hall.Region}" : stop.Game, g.W - 84 - GiftCloth.Wide(id)), new SKColor(226, 238, 255));
        g.Text(g.W - 14, 40, id, new SKColor(226, 238, 255), align: SKTextAlign.Right);

        g.Text(14, bedrock + 15, _stops.Count == 1 ? "Your only save" : $"All {_stops.Count} saves", Label);
        var totals = _totals;
        var widths = totals.Select(t => Math.Max(GiftCloth.Wide(t.What), GiftCloth.Wide(t.Value))).ToArray();
        var gap = (g.W - 28 - widths.Sum()) / (totals.Count - 1);
        var x = 14f;
        for (var k = 0; k < totals.Count; k++)
        {
            g.Text(x, bedrock + 31, totals[k].Value, White);
            g.Text(x, bedrock + 45, totals[k].What, new SKColor(120, 150, 200));
            x += widths[k] + gap;
        }
    }
}
