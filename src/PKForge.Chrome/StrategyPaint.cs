using PKForge.Domain;
using PKForge.Domain.Strategy;
using SkiaSharp;
using static PKForge.Chrome.PaintKit;

namespace PKForge.Chrome;

/// <summary>Draws one type's pixel plate (the app's TypePlates) in a rectangle.</summary>
public delegate void TypePlatePainter(SKCanvas c, SKRect r, int type);

// ── Team check ────────────────────────────────────────────────────────────────

/// <summary>Everything Team check shows at one moment.</summary>
/// <param name="Scope">What is checked: "PARTY" or "BOX 3".</param>
/// <param name="Tab">The right panel's page: 0 coverage, 1 speed, 2 threats, 3 tips.</param>
/// <param name="Scroll">How far the right panel is scrolled, in design pixels.</param>
/// <param name="Stamp">Where the numbers come from ("Gen 9 OU · Smogon usage, October 2026").</param>
public sealed record TeamCheckScene(
    TeamReport Report,
    string Scope,
    bool CanPrev,
    bool CanNext,
    int Tab,
    float Scroll,
    Func<SpriteLook, SKImage?> Sprite,
    Func<SpeciesForm, string> Name,
    TypePlatePainter DrawType,
    string Stamp);

/// <summary>Where Team check's touch targets landed, in canvas pixels.</summary>
public sealed record TeamCheckHits(SKRect Previous, SKRect Next, IReadOnlyList<SKRect> Tabs, SKRect Panel, bool CanScrollDown);

// ── Speed tiers ───────────────────────────────────────────────────────────────

/// <summary>One rung of the speed ladder: a common Pokémon of the format, or the one being checked.</summary>
public sealed record SpeedRung(SKImage? Sprite, string Name, string Basis, int Speed, bool Self);

/// <summary>Everything the Speed screen shows.</summary>
/// <param name="Plan">The outspeed plan for the rung under the cursor, as lines; empty for none.</param>
/// <param name="CanApply">The plan can be written (A).</param>
public sealed record SpeedScene(
    string Name,
    SKImage? Sprite,
    int Speed,
    int BaseSpeed,
    string FormatLabel,
    int Level,
    IReadOnlyList<SpeedRung> Rungs,
    int Cursor,
    int Scroll,
    string Placement,
    string? PlanTitle,
    IReadOnlyList<string> Plan,
    bool CanApply,
    string Assumption,
    string Status,
    bool CanSwitchFormat = false);

/// <summary>Where the Speed screen's targets landed.</summary>
public sealed record SpeedHits(IReadOnlyList<(int Index, SKRect Rect)> Rows, SKRect Apply, SKRect Previous, SKRect Next, int VisibleRows);

// ── Sets ──────────────────────────────────────────────────────────────────────

/// <summary>One set in the list.</summary>
public sealed record SetCard(string Title, string Detail);

/// <summary>A set in full, with what applying it would do to the Pokémon at hand.</summary>
public sealed record SetSheet(
    string Title,
    string Detail,
    IReadOnlyList<(string Label, string Value)> Fields,
    int? TeraType,
    IReadOnlyList<(int Type, string Name)> Moves,
    string? Alternatives,
    IReadOnlyList<string> Changes,
    IReadOnlyList<string> NeedsNew,
    IReadOnlyList<string> Notes);

/// <summary>Everything the Sets screen shows.</summary>
/// <param name="Action">The focused action while <paramref name="InMenu"/>: 0 make, 1 apply.</param>
public sealed record SetsScene(
    string Name,
    SKImage? Sprite,
    IReadOnlyList<SetCard> Cards,
    int Cursor,
    int Scroll,
    SetSheet? Sheet,
    bool InMenu,
    int Action,
    bool CanMake,
    bool CanApply,
    string ApplyLabel,
    TypePlatePainter DrawType,
    string Status,
    string Credit);

/// <summary>Where the Sets screen's targets landed.</summary>
public sealed record SetsHits(IReadOnlyList<(int Index, SKRect Rect)> Rows, IReadOnlyList<SKRect> Actions, int VisibleRows);

/// <summary>
/// The battle helper's screens in the app's art direction: the box banner across the left, the
/// box well holding the list (the type grid, the speed ladder, the sets), and the cyan-rimmed
/// panel on the right with slanted tabs. Flat fills only; type plates are the app's own (drawn
/// through <see cref="TypePlatePainter"/>). Sizes are design pixels on a 1872-wide screen.
/// </summary>
public static class StrategyPaint
{
    public static float DesignWidth => UiScale.DesignWidth;

    private const float HeaderHeight = 88f;
    private const float Gap = 24f;
    private const float ListWidth = 1040f;
    private const float Inset = 22f;

    public static readonly IReadOnlyList<string> TeamTabs = ["Coverage", "Speed", "Threats", "Tips"];

    // Matchup colours carry a meaning, like the type colours: they never follow the theme.
    // Deep shades on a light theme's pale panels.
    public static SKColor WeakHard => Pksm.Illegal;
    public static SKColor Weak => Pksm.Signal(new(0xFF, 0x9A, 0x5A), new(0xA8, 0x48, 0x0C));
    public static SKColor Resist => Pksm.Legal;
    public static SKColor ResistHard => Pksm.Signal(new(0x3C, 0xC8, 0xC0), new(0x0F, 0x6E, 0x68));
    public static SKColor Immune => Pksm.Signal(new(0x9A, 0xA6, 0xC8), new(0x4A, 0x54, 0x70));

    /// <summary>The colour of a factor: red for ×4, orange for ×2, green for resists, grey-blue for none.</summary>
    public static SKColor FactorColor(double factor) => factor switch
    {
        >= 4 => WeakHard,
        > 1 => Weak,
        0 => Immune,
        <= 0.25 => ResistHard,
        < 1 => Resist,
        _ => T.SubInk,
    };

    /// <summary>"4", "2", "½", "¼", "0"; empty for ×1.</summary>
    public static string FactorGlyph(double factor) => factor switch
    {
        1 => "",
        0 => "0",
        0.25 => "1/4",
        0.5 => "1/2",
        _ => factor.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
    };

    // ══ Team check ═════════════════════════════════════════════════════════════

    public static TeamCheckHits PaintTeamCheck(SKCanvas c, SKImageInfo info, TeamCheckScene scene, SKTypeface face)
    {
        var unit = info.Width / DesignWidth;
        var height = info.Height / unit;
        c.Save();
        c.Scale(unit);

        var header = new SKRect(0, 0, ListWidth, HeaderHeight);
        using (var font = new SKFont(face, 40f)) StoragePaint.BoxHeader(c, header, scene.Scope, font, scene.CanPrev, scene.CanNext, 1f);
        var well = new SKRect(0, HeaderHeight + 16f, ListWidth, height);
        StoragePaint.WellPanel(c, well, 1f);
        PaintGrid(c, well, scene, face);

        var side = new SKRect(ListWidth + Gap, 0, DesignWidth, height);
        var tabs = TextTabs(c, new SKRect(side.Left, 0, side.Right, HeaderHeight), TeamTabs, scene.Tab, face);
        var panel = new SKRect(side.Left, HeaderHeight + 16f, side.Right, height);
        RimPanel(c, panel);
        var canScroll = PaintTeamPanel(c, panel, scene, face);

        c.Restore();
        SKRect Px(SKRect r) => new(r.Left * unit, r.Top * unit, r.Right * unit, r.Bottom * unit);
        return new TeamCheckHits(Px(new SKRect(0, 0, 150, HeaderHeight)), Px(new SKRect(ListWidth - 150, 0, ListWidth, HeaderHeight)),
            [.. tabs.Select(Px)], Px(panel), canScroll);
    }

    /// <summary>The type grid: each attacking type down the side, each member (or the counts, for a big box) across.</summary>
    private static void PaintGrid(SKCanvas c, SKRect well, TeamCheckScene scene, SKTypeface face)
    {
        var report = scene.Report;
        using var small = new SKFont(face, 26f);
        using var mid = new SKFont(face, 30f);
        using var glyph = new SKFont(face, 34f);
        if (report.Members.Count == 0)
        {
            using var big = new SKFont(face, 40f);
            Centered(c, "Nobody to check here.", well.MidX, well.MidY - 24f, big, T.Value);
            Centered(c, "L and R move between the party and the boxes.", well.MidX, well.MidY + 26f, small, T.SubInk);
            return;
        }
        var inner = new SKRect(well.Left + Inset + 10f, well.Top + Inset, well.Right - Inset - 10f, well.Bottom - Inset);
        var rows = report.Rows;
        const float plateWidth = 140f, countsWidth = 150f, headHeight = 124f;
        var rowHeight = Math.Min(44f, (inner.Height - headHeight) / Math.Max(1, rows.Count));
        var perMember = report.Members.Count <= 6;
        var columns = perMember ? report.Members.Count : 3;
        var colLeft = inner.Left + plateWidth + 14f;
        var colWidth = (inner.Right - countsWidth - colLeft) / Math.Max(1, columns);
        var sampling = new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None);

        // The heads: each member's sprite and name, or the three count columns.
        for (var i = 0; i < columns; i++)
        {
            var cell = new SKRect(colLeft + i * colWidth, inner.Top, colLeft + (i + 1) * colWidth, inner.Top + headHeight - 8f);
            if (perMember)
            {
                var member = report.Members[i];
                if (scene.Sprite(member.Look) is { } sprite)
                    c.DrawImage(sprite, Fit(sprite, new SKRect(cell.MidX - 48f, cell.Top - 14f, cell.MidX + 48f, cell.Top + 82f)), sampling);
                using var tiny = new SKFont(face, 22f);
                Centered(c, Fitted(member.Name, tiny, colWidth - 8f), cell.MidX, cell.Bottom - 10f, tiny, T.Value);
            }
            else Centered(c, i switch { 0 => "Weak", 1 => "Resist", _ => "Immune" }, cell.MidX, cell.MidY, mid, T.LabelInk);
        }
        Centered(c, "Weak / Res.", inner.Right - countsWidth / 2, inner.Top + headHeight / 2 - 4f, small, T.LabelInk);

        for (var r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            var top = inner.Top + headHeight + r * rowHeight;
            var band = new SKRect(inner.Left, top + 2f, inner.Right, top + rowHeight - 2f);
            using (var fill = new SKPaint { Color = row.IsHole ? WeakHard.WithAlpha(70) : EditorPaint.RowBand(r % 2 == 0), IsAntialias = true })
                c.DrawRoundRect(band, 8f, 8f, fill);
            scene.DrawType(c, new SKRect(inner.Left + 6f, band.Top + 3f, inner.Left + plateWidth, band.Bottom - 3f), row.Type);
            if (perMember)
            {
                for (var i = 0; i < row.Factors.Count; i++)
                {
                    var factor = row.Factors[i];
                    if (factor == 1) continue;
                    var cx = colLeft + (i + 0.5f) * colWidth;
                    FactorChip(c, new SKRect(cx - 34f, band.Top + 3f, cx + 34f, band.Bottom - 3f), factor, glyph);
                }
            }
            else
            {
                (int Count, SKColor Color)[] counts = [(row.Weak, Weak), (row.Resist, Resist), (row.Immune, Immune)];
                for (var i = 0; i < 3; i++)
                {
                    var (count, color) = counts[i];
                    var cell = new SKRect(colLeft + i * colWidth + 8f, band.Top + 8f, colLeft + (i + 1) * colWidth - 8f, band.Bottom - 8f);
                    var fillWidth = cell.Width * count / Math.Max(1, report.Members.Count);
                    using (var bar = new SKPaint { Color = color.WithAlpha(200), IsAntialias = true })
                        if (count > 0) c.DrawRoundRect(new SKRect(cell.Left, cell.Top, cell.Left + Math.Max(8f, fillWidth), cell.Bottom), 4f, 4f, bar);
                    Right(c, count.ToString(System.Globalization.CultureInfo.InvariantCulture), cell.Right, band.MidY, small, count > 0 ? T.Value : T.SubInk);
                }
            }
            var weakInk = row.IsHole ? WeakHard : row.Weak > 0 ? T.Value : T.SubInk;
            Right(c, $"{row.Weak}", inner.Right - countsWidth / 2 - 10f, band.MidY, mid, weakInk);
            Text(c, "/", inner.Right - countsWidth / 2 - 4f, band.MidY, mid, T.SubInk, 20f);
            Text(c, $"{row.Resist + row.Immune}", inner.Right - countsWidth / 2 + 14f, band.MidY, mid, row.Resist + row.Immune > 0 ? Resist : T.SubInk, 60f);
        }
    }

    /// <summary>A small plate holding a factor glyph, in the factor's colour.</summary>
    private static void FactorChip(SKCanvas c, SKRect r, double factor, SKFont font)
    {
        var color = FactorColor(factor);
        using (var fill = new SKPaint { Color = color.WithAlpha(60), IsAntialias = true }) c.DrawRoundRect(r, 6f, 6f, fill);
        using (var rim = new SKPaint { Color = color, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.5f })
            c.DrawRoundRect(SKRect.Inflate(r, -1.25f, -1.25f), 6f, 6f, rim);
        var text = FactorGlyph(factor);
        if (text.Length > 1)
        {
            using var narrow = new SKFont(font.Typeface, font.Size * 0.78f);
            Centered(c, text, r.MidX, r.MidY, narrow, color);
        }
        else Centered(c, text, r.MidX, r.MidY, font, color);
    }

    /// <summary>The right panel's page. Returns whether more lies below.</summary>
    private static bool PaintTeamPanel(SKCanvas c, SKRect panel, TeamCheckScene scene, SKTypeface face)
    {
        using var title = new SKFont(face, 34f);
        using var mid = new SKFont(face, 30f);
        using var small = new SKFont(face, 25f);
        var stampHeight = 60f;
        var content = new SKRect(panel.Left + 30f, panel.Top + 24f, panel.Right - 30f, panel.Bottom - stampHeight);
        c.Save();
        c.ClipRect(new SKRect(panel.Left + 4f, panel.Top + 4f, panel.Right - 4f, panel.Bottom - stampHeight));
        c.Translate(0, -scene.Scroll);
        var report = scene.Report;
        var y = content.Top;
        var width = content.Width;
        switch (scene.Tab)
        {
            case 0:
                y = Heading(c, "Hits super-effectively", content.Left, y, title);
                if (!report.Coverage.HasAttacks) y = Line(c, "No attacking move on this team.", content.Left, y, mid, T.SubInk, width);
                else
                {
                    y = Plates(c, report.Coverage.SuperEffective, content.Left, y, content.Right, scene.DrawType);
                    if (report.Coverage.SuperEffective.Count == 0) y = Line(c, "Nothing.", content.Left, y, mid, T.SubInk, width);
                    y += 18f;
                    y = Heading(c, "Walls the team", content.Left, y, title);
                    var walls = report.Coverage.Resisted.Concat(report.Coverage.Immune).ToList();
                    y = walls.Count == 0 ? Line(c, "None.", content.Left, y, mid, T.SubInk, width)
                        : Plates(c, walls, content.Left, y, content.Right, scene.DrawType);
                }
                y += 18f;
                y = Heading(c, "Weak spots", content.Left, y, title);
                var holes = report.Holes.ToList();
                if (holes.Count == 0) y = Line(c, "No type hits half the team with nothing to resist it.", content.Left, y, mid, T.SubInk, width);
                foreach (var hole in holes)
                    y = Line(c, $"{TypeFacts.Name(hole.Type)}: {hole.Weak} weak, none resists.", content.Left, y, mid, WeakHard, width);
                break;
            case 1:
                y = Heading(c, "Who moves first", content.Left, y, title);
                var fastest = Math.Max(1, report.SpeedOrder.Count > 0 ? report.SpeedOrder[0].Speed : 1);
                var sampling = new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None);
                foreach (var member in report.SpeedOrder)
                {
                    var row = new SKRect(content.Left, y, content.Right, y + 66f);
                    if (scene.Sprite(member.Look) is { } sprite)
                        c.DrawImage(sprite, Fit(sprite, new SKRect(row.Left - 16f, row.MidY - 48f, row.Left + 80f, row.MidY + 48f)), sampling);
                    Text(c, member.Name, row.Left + 76f, row.MidY - 12f, mid, T.Value, 280f);
                    Text(c, $"Lv. {member.Level}", row.Left + 76f, row.MidY + 18f, small, T.SubInk, 200f);
                    var bar = new SKRect(row.Left + 370f, row.MidY - 10f, row.Right - 90f, row.MidY + 10f);
                    using (var track = new SKPaint { Color = T.Band.WithAlpha(120), IsAntialias = true }) c.DrawRoundRect(bar, 4f, 4f, track);
                    using (var fill = new SKPaint { Color = T.Rim, IsAntialias = true })
                        c.DrawRoundRect(new SKRect(bar.Left, bar.Top, bar.Left + bar.Width * member.Speed / fastest, bar.Bottom), 4f, 4f, fill);
                    Right(c, member.Speed.ToString(System.Globalization.CultureInfo.InvariantCulture), row.Right, row.MidY, title, T.Value);
                    y += 74f;
                }
                y = Line(c, "At their current level, nature and EVs.", content.Left, y + 6f, small, T.SubInk, width);
                break;
            case 2:
                y = Heading(c, "Common threats", content.Left, y, title);
                if (report.Threats.Count == 0)
                    y = Line(c, report.FormatLabel is null ? "No usage numbers for this game." : $"None of {report.FormatLabel}'s most used Pokémon hits half the team super-effectively with its common moves.",
                        content.Left, y, mid, T.SubInk, width);
                foreach (var threat in report.Threats)
                {
                    var name = scene.Name(threat.Mon);
                    Text(c, name, content.Left, y + 20f, mid, T.Value, width - 220f);
                    Right(c, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{threat.Usage * 100:0}% of teams"), content.Right, y + 20f, small, T.SubInk);
                    y += 46f;
                    var plateLeft = content.Left;
                    foreach (var type in threat.MoveTypes.Take(4))
                    {
                        scene.DrawType(c, new SKRect(plateLeft, y, plateLeft + 112f, y + 32f), type);
                        plateLeft += 120f;
                    }
                    y += 42f;
                    y = Line(c, $"Hits {threat.HitsSuperEffective.Count} of yours hard: {string.Join(", ", threat.HitsSuperEffective)}.", content.Left, y, small, Weak, width);
                    if (threat.Speed > 0)
                        y = Line(c, threat.Faster.Count == 0 ? $"Usual Speed {threat.Speed}: all of yours are as fast or faster."
                            : $"Usual Speed {threat.Speed}: faster than {threat.Faster.Count} of yours.", content.Left, y, small, T.SubInk, width);
                    y += 16f;
                }
                break;
            default:
                y = Heading(c, "Tips", content.Left, y, title);
                if (report.Tips.Count == 0) y = Line(c, "Nothing to point out.", content.Left, y, mid, T.SubInk, width);
                foreach (var tip in report.Tips)
                {
                    y = Line(c, tip.Text, content.Left, y, mid, T.Value, width);
                    y = Line(c, tip.Why, content.Left + 20f, y, small, T.SubInk, width - 20f);
                    y += 12f;
                }
                break;
        }
        c.Restore();
        using (var stamp = new SKFont(face, 24f))
            Text(c, scene.Stamp, panel.Left + 30f, panel.Bottom - stampHeight / 2 - 4f, stamp, T.SubInk, panel.Width - 60f);
        return y - scene.Scroll > content.Bottom;
    }

    // ══ Speed tiers ════════════════════════════════════════════════════════════

    private const float RungHeight = 80f;

    public static int SpeedVisibleRows(SKSizeI size)
    {
        if (size.Width <= 0) return 1;
        var unit = size.Width / DesignWidth;
        var height = size.Height / unit;
        return Math.Max(1, (int)((height - HeaderHeight - 16f - 2 * Inset) / RungHeight));
    }

    public static SpeedHits PaintSpeed(SKCanvas c, SKImageInfo info, SpeedScene scene, SKTypeface face)
    {
        var unit = info.Width / DesignWidth;
        var height = info.Height / unit;
        c.Save();
        c.Scale(unit);

        var header = new SKRect(0, 0, ListWidth, HeaderHeight);
        using (var font = new SKFont(face, 40f)) StoragePaint.BoxHeader(c, header, scene.FormatLabel.ToUpperInvariant(), font, scene.CanSwitchFormat, scene.CanSwitchFormat, 1f);
        var well = new SKRect(0, HeaderHeight + 16f, ListWidth, height);
        StoragePaint.WellPanel(c, well, 1f);

        using var name = new SKFont(face, 36f);
        using var basis = new SKFont(face, 24f);
        using var speed = new SKFont(face, 40f);
        var rows = new List<(int, SKRect)>();
        var visible = Math.Max(1, (int)((well.Height - 2 * Inset) / RungHeight));
        var sampling = new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None);
        c.Save();
        c.ClipRect(SKRect.Inflate(well, -4f, -4f));
        for (var i = scene.Scroll; i < scene.Rungs.Count && i < scene.Scroll + visible; i++)
        {
            var rung = scene.Rungs[i];
            var top = well.Top + Inset + (i - scene.Scroll) * RungHeight;
            var row = new SKRect(well.Left + Inset + 12f, top, well.Right - Inset - 28f, top + RungHeight - 6f);
            rows.Add((i, row));
            var selected = i == scene.Cursor;
            if (selected) Chip(c, row, focused: true);
            else
            {
                using var band = new SKPaint { Color = rung.Self ? T.Rim.WithAlpha(70) : EditorPaint.RowBand(i % 2 == 0), IsAntialias = true };
                c.DrawRoundRect(row, 12f, 12f, band);
            }
            if (rung.Self && !selected)
                using (var rim = new SKPaint { Color = T.Rim, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3f })
                    c.DrawRoundRect(SKRect.Inflate(row, -1.5f, -1.5f), 12f, 12f, rim);
            if (rung.Sprite is { } sprite)
                c.DrawImage(sprite, Fit(sprite, new SKRect(row.Left + 4f, row.MidY - 48f, row.Left + 100f, row.MidY + 48f)), sampling);
            var ink = selected ? T.ChipInk : rung.Self ? T.Bright : T.Value;
            Text(c, rung.Self ? $"{rung.Name} (yours)" : rung.Name, row.Left + 108f, row.MidY - 13f, name, ink, row.Width - 300f);
            Text(c, rung.Basis, row.Left + 108f, row.MidY + 20f, basis, selected ? T.ChipInk : T.SubInk, row.Width - 300f);
            Right(c, rung.Speed.ToString(System.Globalization.CultureInfo.InvariantCulture), row.Right - 30f, row.MidY, speed, ink);
        }
        c.Restore();

        var panel = new SKRect(ListWidth + Gap, 0, DesignWidth, height);
        RimPanel(c, panel);
        var apply = PaintSpeedPanel(c, panel, scene, face);
        c.Restore();
        SKRect Px(SKRect r) => new(r.Left * unit, r.Top * unit, r.Right * unit, r.Bottom * unit);
        return new SpeedHits([.. rows.Select(r => (r.Item1, Px(r.Item2)))], Px(apply),
            Px(new SKRect(0, 0, 150, HeaderHeight)), Px(new SKRect(ListWidth - 150, 0, ListWidth, HeaderHeight)), visible);
    }

    private static SKRect PaintSpeedPanel(SKCanvas c, SKRect r, SpeedScene scene, SKTypeface face)
    {
        using var big = new SKFont(face, 40f);
        using var huge = new SKFont(face, 96f);
        using var mid = new SKFont(face, 30f);
        using var small = new SKFont(face, 25f);
        var y = r.Top + 26f;
        NameTab(c, r, y, scene.Name, big);
        y += 70f;
        if (scene.Sprite is { } sprite)
            c.DrawImage(sprite, Fit(sprite, new SKRect(r.Left + 30f, y + 10f, r.Left + 222f, y + 202f)), new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
        Text(c, scene.Speed.ToString(System.Globalization.CultureInfo.InvariantCulture), r.Left + 260f, y + 80f, huge, T.Bright, 300f);
        Text(c, $"Speed at Lv. {scene.Level} · base {scene.BaseSpeed}", r.Left + 260f, y + 150f, mid, T.Value, r.Width - 290f);
        y = Line(c, scene.Placement, r.Left + 260f, y + 176f, small, T.SubInk, r.Width - 290f);
        y = Math.Max(y, r.Top + 330f);

        var actionTop = r.Bottom - 70f - 76f;
        using (var rail = new SKPaint { Color = T.Rim.WithAlpha(90), IsAntialias = true }) c.DrawRect(new SKRect(r.Left + 30f, y, r.Right - 30f, y + 2f), rail);
        y += 22f;
        if (scene.PlanTitle is { } planTitle) y = Line(c, planTitle, r.Left + 30f, y, big, T.Value, r.Width - 60f);
        foreach (var line in scene.Plan)
        {
            if (y > actionTop - 40f) break;
            y = Line(c, line, r.Left + 30f, y, mid, T.Value, r.Width - 60f);
        }

        var apply = new SKRect(r.Left + 24f, actionTop, r.Right - 24f, actionTop + 70f);
        if (scene.CanApply)
        {
            Chip(c, apply, focused: true);
            Text(c, "A  Apply", apply.Left + 24f, apply.MidY, mid, T.ChipInk, apply.Width - 48f);
        }
        else
        {
            using var band = new SKPaint { Color = EditorPaint.RowBand(true), IsAntialias = true };
            c.DrawRoundRect(apply, 10f, 10f, band);
            Text(c, "Pick a faster Pokémon to outspeed it", apply.Left + 24f, apply.MidY, mid, T.SubInk, apply.Width - 48f);
        }
        var foot = scene.Status.Length > 0 ? scene.Status : scene.Assumption;
        Text(c, foot, r.Left + 30f, r.Bottom - 36f, small, T.SubInk, r.Width - 60f);
        return scene.CanApply ? apply : SKRect.Empty;
    }

    // ══ Sets ═══════════════════════════════════════════════════════════════════

    private const float CardHeight = 112f;
    private const float ActionHeight = 76f;

    public static int SetsVisibleRows(SKSizeI size)
    {
        if (size.Width <= 0) return 1;
        var unit = size.Width / DesignWidth;
        var height = size.Height / unit;
        return Math.Max(1, (int)((height - HeaderHeight - 16f - 2 * Inset) / CardHeight));
    }

    public static SetsHits PaintSets(SKCanvas c, SKImageInfo info, SetsScene scene, SKTypeface face)
    {
        var unit = info.Width / DesignWidth;
        var height = info.Height / unit;
        c.Save();
        c.Scale(unit);

        var header = new SKRect(0, 0, ListWidth, HeaderHeight);
        using (var font = new SKFont(face, 40f)) StoragePaint.BoxHeader(c, header, $"SETS · {scene.Name.ToUpperInvariant()}", font, false, false, 1f, chevrons: false);
        var well = new SKRect(0, HeaderHeight + 16f, ListWidth, height);
        StoragePaint.WellPanel(c, well, 1f);

        using var titleFont = new SKFont(face, 36f);
        using var detailFont = new SKFont(face, 25f);
        var rows = new List<(int, SKRect)>();
        var visible = Math.Max(1, (int)((well.Height - 2 * Inset - 50f) / CardHeight));
        if (scene.Cards.Count == 0)
        {
            Centered(c, "No common set for this Pokémon here.", well.MidX, well.MidY - 24f, titleFont, T.Value);
        }
        c.Save();
        c.ClipRect(SKRect.Inflate(well, -4f, -4f));
        for (var i = scene.Scroll; i < scene.Cards.Count && i < scene.Scroll + visible; i++)
        {
            var card = scene.Cards[i];
            var top = well.Top + Inset + (i - scene.Scroll) * CardHeight;
            var row = new SKRect(well.Left + Inset + 12f, top, well.Right - Inset - 28f, top + CardHeight - 8f);
            rows.Add((i, row));
            var selected = i == scene.Cursor;
            if (selected) Chip(c, row, focused: !scene.InMenu);
            else
            {
                using var band = new SKPaint { Color = EditorPaint.RowBand(i % 2 == 0), IsAntialias = true };
                c.DrawRoundRect(row, 12f, 12f, band);
            }
            Text(c, card.Title, row.Left + 34f, row.MidY - 18f, titleFont, selected ? T.ChipInk : T.Value, row.Width - 68f);
            Text(c, card.Detail, row.Left + 34f, row.MidY + 22f, detailFont, selected ? T.ChipInk : T.SubInk, row.Width - 68f);
        }
        c.Restore();
        using (var credit = new SKFont(face, 22f))
            Text(c, scene.Credit, well.Left + Inset + 20f, well.Bottom - Inset - 12f, credit, T.SubInk, well.Width - 2 * Inset - 40f);

        var panel = new SKRect(ListWidth + Gap, 0, DesignWidth, height);
        RimPanel(c, panel);
        var actions = PaintSetPanel(c, panel, scene, face);
        c.Restore();
        SKRect Px(SKRect r) => new(r.Left * unit, r.Top * unit, r.Right * unit, r.Bottom * unit);
        return new SetsHits([.. rows.Select(r => (r.Item1, Px(r.Item2)))], [.. actions.Select(Px)], visible);
    }

    private static List<SKRect> PaintSetPanel(SKCanvas c, SKRect r, SetsScene scene, SKTypeface face)
    {
        using var big = new SKFont(face, 38f);
        using var mid = new SKFont(face, 29f);
        using var small = new SKFont(face, 24f);
        var actions = new List<SKRect>();
        var y = r.Top + 26f;
        var sheet = scene.Sheet;
        if (sheet is null)
        {
            NameTab(c, r, y, scene.Name, big);
            if (scene.Sprite is { } sprite)
                c.DrawImage(sprite, Fit(sprite, new SKRect(r.MidX - 96f, y + 110f, r.MidX + 96f, y + 302f)), new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
            Line(c, "Try its evolution.", r.Left + 30f, y + 330f, mid, T.SubInk, r.Width - 60f);
            return actions;
        }
        NameTab(c, r, y, sheet.Title, big);
        y += 84f;
        y = Line(c, sheet.Detail, r.Left + 30f, y, small, T.SubInk, r.Width - 60f) + 4f;

        // The fields in two columns: caption, then value.
        // The fields two by two; a value too long for half the panel gets a whole row.
        var colWidth = (r.Width - 60f) / 2;
        var column = 0;
        foreach (var (label, value) in sheet.Fields)
        {
            var wide = mid.MeasureFallback(value) > colWidth - 124f;
            if (wide && column == 1) { column = 0; y += 44f; }
            var x = r.Left + 30f + column * colWidth;
            Text(c, label, x, y + 20f, small, T.LabelInk, 110f);
            Text(c, value, x + 112f, y + 20f, mid, T.Value, wide ? r.Width - 60f - 124f : colWidth - 124f);
            if (wide || column == 1) { column = 0; y += 44f; }
            else column = 1;
        }
        if (column == 1) y += 44f;
        y += 10f;
        if (sheet.TeraType is { } tera)
        {
            Text(c, "Tera", r.Left + 30f, y + 20f, small, T.LabelInk, 110f);
            scene.DrawType(c, new SKRect(r.Left + 142f, y + 3f, r.Left + 262f, y + 37f), tera);
            y += 48f;
        }

        // The moves, two by two, each with its type plate.
        for (var i = 0; i < sheet.Moves.Count; i++)
        {
            var (type, move) = sheet.Moves[i];
            var x = r.Left + 30f + i % 2 * colWidth;
            var rowY = y + i / 2 * 46f;
            scene.DrawType(c, new SKRect(x, rowY + 4f, x + 112f, rowY + 38f), type);
            Text(c, move, x + 124f, rowY + 21f, mid, T.Value, colWidth - 136f);
        }
        y += (sheet.Moves.Count + 1) / 2 * 46f + 6f;
        if (sheet.Alternatives is { } alternatives) y = Line(c, alternatives, r.Left + 30f, y, small, T.SubInk, r.Width - 60f);

        // What applying it would do.
        var actionTop = r.Bottom - 56f - 2 * ActionHeight;
        y += 6f;
        using (var rail = new SKPaint { Color = T.Rim.WithAlpha(90), IsAntialias = true }) c.DrawRect(new SKRect(r.Left + 30f, y, r.Right - 30f, y + 2f), rail);
        y += 14f;
        foreach (var (text, color) in sheet.Changes.Select(t => ("✓ " + t, Pksm.Legal))
                     .Concat(sheet.NeedsNew.Select(t => ("✗ " + t, Weak)))
                     .Concat(sheet.Notes.Select(t => ("· " + t, T.SubInk))))
        {
            if (y > actionTop - 34f) { Text(c, "…", r.Left + 30f, y + 12f, small, T.SubInk, 40f); break; }
            y = Line(c, text, r.Left + 30f, y, small, color, r.Width - 60f, maxLines: 2);
        }

        string[] labels = ["Make this set: a new Pokémon", scene.ApplyLabel];
        bool[] enabled = [scene.CanMake, scene.CanApply];
        for (var i = 0; i < 2; i++)
        {
            var row = new SKRect(r.Left + 24f, actionTop + i * ActionHeight, r.Right - 24f, actionTop + (i + 1) * ActionHeight - 6f);
            actions.Add(row);
            var focused = scene.InMenu && scene.Action == i;
            if (focused) Chip(c, row, focused: true);
            else
            {
                using var band = new SKPaint { Color = EditorPaint.RowBand(i % 2 == 0), IsAntialias = true };
                c.DrawRoundRect(row, 10f, 10f, band);
            }
            Text(c, labels[i], row.Left + 24f, row.MidY, mid, !enabled[i] ? T.SubInk : focused ? T.ChipInk : T.Value, row.Width - 48f);
        }
        if (scene.Status.Length > 0) Text(c, scene.Status, r.Left + 30f, r.Bottom - 30f, small, T.SubInk, r.Width - 60f);
        return actions;
    }

    // ══ Shared pieces ══════════════════════════════════════════════════════════

    /// <summary>The cyan-rimmed panel, flat.</summary>
    private static void RimPanel(SKCanvas c, SKRect r)
    {
        const float radius = 28f;
        using (var fill = new SKPaint { Color = T.PanelFill, IsAntialias = true }) c.DrawRoundRect(r, radius, radius, fill);
        using var rim = new SKPaint { Color = T.Rim, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3f };
        c.DrawRoundRect(SKRect.Inflate(r, -1.5f, -1.5f), radius, radius, rim);
    }

    /// <summary>The name tab run off the panel's left edge, like the summary's name banner.</summary>
    private static void NameTab(SKCanvas c, SKRect panel, float y, string text, SKFont font)
    {
        var tab = new SKRect(panel.Left - 2f, y, panel.Left + panel.Width * 0.84f, y + 70f);
        using (var path = Tab(tab, 0f, 34f))
        {
            using (var fill = new SKPaint { Color = T.BannerBottom, IsAntialias = true }) c.DrawPath(path, fill);
            Outline(c, path, Pksm.Ink, 3f);
        }
        Text(c, text, tab.Left + 30f, tab.MidY, font, Pksm.Ink, tab.Width - 80f);
    }

    /// <summary>Slanted text tabs over the panel; the active one stands out. Returns their rectangles.</summary>
    private static List<SKRect> TextTabs(SKCanvas c, SKRect r, IReadOnlyList<string> labels, int active, SKTypeface face)
    {
        var hits = new List<SKRect>();
        const float slant = 26f;
        var n = Math.Max(1, labels.Count);
        var step = (r.Width - slant - 8f) / n;
        var top = r.Top + 10f;
        var bottom = r.Bottom - 4f;
        using var font = new SKFont(face, 30f);
        for (var i = 0; i < labels.Count; i++)
        {
            var left = r.Left + 4f + i * step;
            var shape = new SKRect(left, top, left + step + slant - 6f, bottom);
            hits.Add(shape);
            var on = i == active;
            using var path = Parallelogram(on ? new SKRect(shape.Left - 4f, shape.Top - 6f, shape.Right + 2f, shape.Bottom + 2f) : shape, slant);
            using (var fill = new SKPaint { Color = on ? T.TabActiveBottom : T.TabBottom, IsAntialias = true }) c.DrawPath(path, fill);
            Outline(c, path, on ? Pksm.Ink : T.Rim, on ? 4f : 3f);
            Centered(c, labels[i], shape.MidX, shape.MidY, font, on ? Pksm.Ink : T.Value);
        }
        return hits;
    }

    private static float Heading(SKCanvas c, string text, float x, float y, SKFont font)
    {
        Text(c, text, x, y + 22f, font, T.LabelInk, 900f);
        return y + 54f;
    }

    /// <summary>Wrapped text from y; returns the y under it.</summary>
    private static float Line(SKCanvas c, string text, float x, float y, SKFont font, SKColor color, float width, int maxLines = 6)
    {
        var size = font.Size;
        var lines = Wrap(text, font, width).Take(maxLines).ToList();
        foreach (var line in lines)
        {
            Text(c, line, x, y + size * 0.62f, font, color, width);
            y += size * 1.3f;
        }
        return y + 4f;
    }

    /// <summary>Type plates in rows; returns the y under them.</summary>
    private static float Plates(SKCanvas c, IReadOnlyList<int> types, float left, float y, float right, TypePlatePainter draw)
    {
        const float w = 132f, h = 40f, gap = 10f;
        var x = left;
        foreach (var type in types)
        {
            if (x + w > right) { x = left; y += h + gap; }
            draw(c, new SKRect(x, y, x + w, y + h), type);
            x += w + gap;
        }
        return types.Count == 0 ? y : y + h + gap;
    }
}
