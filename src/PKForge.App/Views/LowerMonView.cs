using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using PKForge.Domain.Strategy;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The Pokémon under the save's cursor, on the lower screen:
/// the name banner, the Pokémon and its species card on the left; on the right one bar of five icon
/// tabs over a panel of nine lines, one fact to a line. A line with a chevron, the ability, the item
/// and the types open what is behind them in the same panel. Facts past the ninth line scroll.
/// One canvas, drawn in a 1240-wide design space, so a new Pokémon or a page turn is a repaint.
/// </summary>
public sealed class LowerMonView : ContentView
{
    private const float DesignWidth = 1240;
    // The panel: its left edge, where the value column starts, the values, their right end; the first line's top.
    private const float P0 = 624, ColumnX = 879, ValueX = 897, RightX = 1224, LinesTop = 129, LabelX = P0 + 24;
    private const float TabX = 633, TabStep = 108.6f, TabTop = 24, TabBottom = 117, TabSlant = 27;
    private const float DetailTop = 256;
    private const float Big = 48, Small = 36;
    private const int LinesShown = 9;

    private static readonly string[] StatCaps = ["HP", "Atk", "Def", "SpA", "SpD", "Spe"];
    private static readonly int[] RadarOrder = [0, 1, 2, 5, 4, 3];
    private static readonly string[] TabIcons = ["tab_info", "tab_stats", "tab_moves", "tab_origin", "tab_legality"];

    private static ColorTheme T => ColorTheme.Current;
    // The artist's bright line; other themes bring their own.
    private static SKColor Edge => T.Id == "default" ? new(0x16, 0xBC, 0xE6) : T.Light ? T.Rim : T.Cyan;
    private static SKColor LabelInk => T.Label;
    private static SKColor ValueInk => T.Value;
    private static SKColor Raised => Pksm.Signal(new(0xFA, 0x8C, 0x96), new(0xB0, 0x2E, 0x3C));
    private static SKColor Lowered => Pksm.Signal(new(0x82, 0xB4, 0xFA), new(0x1E, 0x5A, 0xAA));
    private static SKColor Odd => Pksm.Signal(new(0xFF, 0x9A, 0x5A), new(0xA8, 0x48, 0x0C));

    private readonly ISpriteService _sprites;
    private readonly SKCanvasView _canvas = new() { EnableTouchEvents = true };
    private readonly StatusToast _toast = new(top: 8);

    private MonSummary? _summary;
    private bool _pending;
    private string? _caption;
    private SummaryPage _page = SummaryPage.Info;
    // What is open in place of the lines ("ability", "move2"...); null for the lines.
    private string? _open;
    private float _scroll, _lines, _detail; // scroll offset and content height, design pixels
    private float _viewBottom = 939;
    private long _wavesUntil;
    private readonly List<(SKRect Where, string Key)> _hits = [];
    private readonly Dictionary<string, PokemonHistoryRecord?> _histories = new(StringComparer.Ordinal);

    /// <summary>Raised when a tab or a sideways swipe turns the page.</summary>
    public event Action<SummaryPage>? PageChanged;

    /// <summary>Makes the shown Pokémon legal; null where the host cannot.</summary>
    public Func<Task>? Fix { get; set; }

    public LowerMonView(ISpriteService sprites)
    {
        _sprites = sprites;
        _canvas.PaintSurface += PaintGuard.Wrap("LowerMonView.Paint", Paint);
        _canvas.Touch += TouchGuard.Wrap("LowerMonView.OnTouch", OnTouch);
        Content = new Grid { Children = { _canvas, _toast } };
        Unloaded += (_, _) => _fling?.Stop();
        if (!SummaryInk.FaceReady) _ = WarmFontsAsync();
    }

    private async Task WarmFontsAsync()
    {
        await Task.WhenAll(PixelFont.WarmAsync(), PixelFont.WarmFallbackAsync());
        Redraw();
    }

    private void Redraw() => MainThread.BeginInvokeOnMainThread(_canvas.InvalidateSurface);

    /// <param name="caption">Which Pokémon this is, where the name alone does not say (the compared sides).</param>
    public void Show(MonSummary? summary, bool pending = false, string? caption = null)
    {
        // The verdict arriving for the Pokémon already shown keeps its place on the page.
        var same = summary is not null && _summary is not null && KeyOf(summary) == KeyOf(_summary);
        if (!same)
        {
            _wavesUntil = 0;
            _scroll = 0;
            _fling?.Stop();
        }
        (_summary, _pending, _caption) = (summary, pending, caption);
        if (_open is not null && (summary is null || DetailOf(summary, _open) is null)) (_open, _scroll) = (null, 0);
        _canvas.InvalidateSurface();
    }

    private static (int, int, string, string, int, int?, string) KeyOf(MonSummary s) =>
        (s.Species, s.Form, s.Nickname, s.OriginalTrainer, s.Level, s.TrainerId, $"{s.Fields?.Pid}{string.Join(',', s.IVs)}{string.Join(',', s.Moves.Select(m => m.Id))}");

    public void SetPage(SummaryPage page, bool raise = false)
    {
        if (_page == page && _open is null) return;
        var turned = _page != page;
        (_page, _open, _scroll) = (page, null, 0);
        _fling?.Stop();
        _canvas.InvalidateSurface();
        if (raise && turned) PageChanged?.Invoke(page);
    }

    // ── What the lines say ──────────────────────────────────────────────

    /// <param name="Art">Draws the value, or adds to it from where it ends (x, middle).</param>
    /// <param name="Open">What a touch opens; the line then ends in a chevron.</param>
    /// <param name="Span">Lines it takes.</param>
    /// <param name="Whole">Draws the whole line instead (its top, its height).</param>
    private sealed record Line(string Label, string Value, Action<SKCanvas, float, float>? Art = null, string? Open = null,
        SKColor? Tone = null, SKColor? LabelTone = null, bool Wrong = false, int Span = 1, Action<SKCanvas, float, float>? Whole = null);

    private List<Line> LinesOf(MonSummary s) => _page switch
    {
        SummaryPage.Info => Info(s),
        SummaryPage.Stats => Stats(s),
        SummaryPage.Moves => MoveLines(s),
        SummaryPage.Origin => Origin(s),
        _ => Legality(s),
    };

    private List<Line> Info(MonSummary s)
    {
        var f = s.Fields;
        List<Line> lines = [new("OT", s.OriginalTrainer.Length > 0 ? s.OriginalTrainer : "—", f?.OtGender is { } sex ? (c, x, y) => Sex(c, sex, x + 30, y) : null)];
        if (s is { TrainerId: not null, Met.Ids: var ids })
        {
            lines.Add(new("ID", ids.TidText));
            if (s.SecretId is not null) lines.Add(new("SID", ids.SidText));
        }
        if (s.Nature is { } nature && s.NatureName is { } name)
            lines.Add(f?.StatNature is null ? NatureLine("Nature", name, nature) : new("Nature", name));
        if (f?.StatNature is { } mint) lines.Add(NatureLine("Mint", f.StatNatureName ?? $"#{mint}", mint));
        if (s.Characteristic is { } trait) lines.Add(new("Trait", trait));
        lines.Add(new("Ball", s.BallName));
        if (s.IsEgg) lines.Add(new("Egg", "Not hatched yet"));
        else lines.Add(new("Friendship", $"{s.Friendship}/255", Open: "friendship"));
        if (s.Pokerus is { } rus)
            lines.Add(new("Pokérus", rus.Status switch { PokerusStatus.Infectious => "Infected", PokerusStatus.Cured => "Cured", _ => "None" },
                Open: rus.Status is PokerusStatus.Infectious or PokerusStatus.Cured ? "pokerus" : null));
        if (s.Markings.Count > 0) lines.Add(new("Markings", "", (c, x, y) => Marks(c, x, y, s.Markings)));
        if (s.IsShiny) lines.Add(new("Shiny", f?.Shiny switch { ShinyKind.Square => "Square", ShinyKind.Star => "Star", _ => "Yes" }, Tone: Pksm.ShinyGold));
        if (f?.FormArgument is not null) lines.Add(new("Form", s.FormName.Length > 0 ? s.FormName : s.SpeciesName, Open: "form"));
        if (f?.HandlerName is { } handler) lines.Add(new("Handler", handler, Open: "handler"));
        return lines;
    }

    private static List<Line> Stats(MonSummary s)
    {
        if (s.Stats.Count != 6) return [new("Stats", s.IsEgg ? "Once it hatches" : "Not recorded")];
        var follows = s.Fields?.StatNature ?? s.Nature; // a mint moves the changes off the nature
        var up = follows is { } n ? NatureFacts.Raised(n) : null;
        var down = follows is { } m ? NatureFacts.Lowered(m) : null;
        List<Line> lines =
        [
            new("", "", Whole: (c, y, h) =>
            {
                foreach (var (x, text) in new[] { (954f, "Base"), (1029f, s.ClassicTraining ? "DV" : "IV"), (1113f, s.ClassicTraining ? "Exp" : "EV"), (1212f, "Stat") })
                    Text(c, text, x, y + h / 2, Small, LabelInk, SKTextAlign.Right);
            }),
        ];
        int At(IReadOnlyList<int> list, int i) => i < list.Count ? list[i] : 0;
        for (var i = 0; i < 6; i++)
        {
            var stat = i;
            var tone = up == stat ? Raised : down == stat ? Lowered : LabelInk;
            lines.Add(new(StatCaps[stat], "", LabelTone: tone, Whole: (c, y, h) =>
            {
                if (up == stat || down == stat)
                    PickerCard.StatArrow(c, new SKPoint(LabelX + SummaryInk.Width(StatCaps[stat], Big) + 20, y + h / 2), up == stat, tone);
                var iv = At(s.IVs, stat);
                Numbers(c, y + h / 2, At(s.BaseStats, stat), iv, At(s.EVs, stat), s.Stats[stat], iv >= s.Caps.IvMax ? Edge : null);
            }));
        }
        lines.Add(new("Total", "", LabelTone: Pksm.Ink, Whole: (c, y, h) => Numbers(c, y + h / 2, s.BaseTotal, s.IvTotal, s.EvTotal, s.Stats.Sum(), Pksm.Ink, Pksm.Ink)));

        void Stars(SKCanvas c, float y)
        {
            if (s.ClassicTraining || s.IVs.Count != 6) return;
            var rank = IvRank.Stars(s.IVs);
            for (var i = 0; i < 4; i++) Star(c, 1086 + i * 33, y - 14, i < rank);
        }
        if (s.HiddenPowerType is { } hidden)
            lines.Add(new("Hidden", "", (c, x, y) =>
            {
                TypePlates.Paint(c, new SKRect(ValueX, y - 26, ValueX + 168, y + 26), hidden);
                Stars(c, y);
            }));
        else if (!s.ClassicTraining && s.IVs.Count == 6) lines.Add(new("IV rank", "", (c, _, y) => Stars(c, y)));
        if (s.TeraType is { } tera && TypeFacts.IsValid(tera) || s.TeraType == TypeFacts.Stellar)
            lines.Add(new("Tera", "", (c, x, y) => TypePlates.Paint(c, new SKRect(ValueX, y - 26, ValueX + 168, y + 26), s.TeraType!.Value)));
        else if (s.TeraTypeName is { } teraName) lines.Add(new("Tera", teraName));
        if (s.Battle is { } battle)
        {
            if (battle.Speed is { } speed) lines.Add(new("Speed", $"{speed.Speed} at Lv. {battle.SpeedLevel}", Open: "speed"));
            if (battle.Tier is { } tier) lines.Add(new("Tier", tier, Open: "tier"));
        }
        return lines;
    }

    private static void Numbers(SKCanvas c, float y, int atBase, int iv, int ev, int stat, SKColor? ivInk = null, SKColor? all = null)
    {
        foreach (var (x, value, room, ink) in new[]
        {
            (954f, atBase, 72f, all ?? ValueInk), (1029f, iv, 66f, ivInk ?? ValueInk),
            (1113f, ev, 78f, all ?? (ev == 0 ? PksmPaint.Mix(LabelInk, T.PanelFill, 0.35f) : ValueInk)),
        })
        {
            var text = value.ToString(CultureInfo.InvariantCulture);
            var size = SummaryInk.Width(text, Small) <= room ? Small : 28;
            Text(c, text, x, y, size, ink, SKTextAlign.Right);
        }
        Text(c, stat.ToString(CultureInfo.InvariantCulture), 1212, y, stat > 999 ? Small : Big, Pksm.Ink, SKTextAlign.Right);
    }

    /// <summary>The verdict of each filled slot, in the order the summary lists the moves.</summary>
    private static List<MoveVerdict?> VerdictsOf(MonSummary s)
    {
        var verdicts = s.MoveVerdicts?.Moves.Where(v => v.Move > 0).ToList() ?? [];
        return [.. s.Moves.Select((m, i) => i < verdicts.Count && verdicts[i].Move == m.Id ? verdicts[i] : null)];
    }

    private static List<Line> MoveLines(MonSummary s)
    {
        if (s.Moves.Count == 0) return [new("Moves", s.IsEgg ? "Once it hatches" : "None")];
        var lines = new List<Line>();
        var verdicts = VerdictsOf(s);
        for (var i = 0; i < s.Moves.Count; i++)
        {
            var move = s.Moves[i];
            var bad = verdicts[i] is { Valid: false };
            lines.Add(new("", "", Open: $"move{i}", Wrong: bad && !verdicts[i]!.LegalIfHatched, Span: 2, Whole: (c, y, h) =>
            {
                var (first, second) = (y + h * 0.30f, y + h * 0.70f);
                TypePlates.Paint(c, new SKRect(LabelX + 3, first - 27, LabelX + 195, first + 27), move.Type);
                Text(c, move.Category.ToString(), LabelX + 9, second, Small, LabelInk);
                Fitted(c, move.Name, ValueX - 3, first, 306, Pksm.Ink);
                Text(c, InfoKit.Power(move.Power), ValueX, second, Small, ValueInk);
                Text(c, InfoKit.Accuracy(move.Accuracy) is var hit && hit.All(char.IsAsciiDigit) ? hit + "%" : hit, ValueX + 100, second, Small, ValueInk);
                var full = move.PP == move.MaxPP;
                Text(c, full ? $"PP {move.PP}" : $"{move.PP}/{move.MaxPP}", 1212, second, Small, !full && move.PP * 4 <= move.MaxPP ? Odd : ValueInk, SKTextAlign.Right);
            }));
        }
        if (s.Battle?.Coverage is { } reach)
            lines.Add(new("Hits hard", reach.SuperEffective.Count switch { 0 => "Nothing", 1 => "1 type", var n => $"{n} types" }, Open: reach.HasAttacks ? "coverage" : null));
        if (s.RelearnMoves.Count > 0)
            lines.Add(new("Relearn", s.RelearnMoves.Count == 1 ? "1 move" : $"{s.RelearnMoves.Count} moves", Open: "relearn", Wrong: s.MoveVerdicts?.Relearn.Any(v => !v.Valid) == true));
        if (s.Fields?.TechRecordCount is { } records) lines.Add(new("Records", records == 0 ? "None" : records.ToString(CultureInfo.InvariantCulture), Open: records > 0 ? "records" : null));
        return lines;
    }

    private List<Line> Origin(MonSummary s)
    {
        var lines = new List<Line>();
        if (s.Met is { } met)
        {
            lines.Add(new(met.WasEgg ? "Hatched" : "Met at", met.MetLocationName.Length > 0 ? met.MetLocationName : "—"));
            if (!met.WasEgg && met.MetLevel > 0) lines.Add(new("Level", met.MetLevel.ToString(CultureInfo.InvariantCulture)));
            if (met.MetDate.Length > 0) lines.Add(new("Date", Day(met.MetDate)));
            if (met.WasEgg && met.EggLocationName.Length > 0)
            {
                lines.Add(new("Egg from", met.EggLocationName));
                if (met.EggDate.Length > 0) lines.Add(new("Egg date", Day(met.EggDate)));
            }
            lines.Add(new("Game", met.VersionName.Length > 0 ? met.VersionName : "Unknown"));
        }
        else lines.Add(new("Met at", "Not readable"));
        if (HistoryOf(s) is { Trips.Count: > 0 } history) lines.Add(new("Trips", history.Trips.Count.ToString(CultureInfo.InvariantCulture), Open: "trips"));
        if (s.Met is { LanguageName.Length: > 0 } spoken) lines.Add(new("Language", spoken.LanguageName));
        lines.Add(new("Format", $"{s.Format.ToUpperInvariant()}, Gen {s.Generation}"));
        if (s.Fields?.Pid is { } pid) lines.Add(new("PID", pid.ToString("X8", CultureInfo.InvariantCulture), Open: s.Fields.EncryptionConstant is null ? null : "pid"));
        var awards = s.RibbonCount + s.MarkCount;
        lines.Add(new("Ribbons", awards == 0 ? "None" : "", awards == 0 ? null : (c, x, y) =>
        {
            var drawn = 0;
            foreach (var art in s.RibbonArt.Take(4))
                if (RibbonImage(art) is { } image)
                {
                    var box = PixelFit.Rect(image, SKRect.Create(x + drawn * 75, y - 36, 72, 72));
                    c.DrawImage(image, box, PixelFit.Sampling(image, box));
                    drawn++;
                }
            if (drawn == 0) Text(c, awards.ToString(CultureInfo.InvariantCulture), x, y, Big, ValueInk);
        }, awards == 0 ? null : "ribbons"));
        if (s.Met is { Fateful: true }) lines.Add(new("Event", "Fateful encounter", Tone: Pksm.Legal));
        if (s.Fields is { } f && (f.OtMemory ?? f.HandlerMemory) is not null) lines.Add(new("Memory", f.OtMemory is not null && f.HandlerMemory is not null ? "2 memories" : "1 memory", Open: "memories"));
        return lines;
    }

    private List<Line> Legality(MonSummary s)
    {
        if (_pending) return [new("Legality", "Checking…")];
        if (s.Legal is null) return [new("Legality", "Not checked", Open: "unchecked")];
        if (s.LegalityChecks is not { } checks)
            return [new("Legality", s.Legal == true ? "Legal" : "Illegal", Open: s.Legal == true ? null : "why", Tone: s.Legal == true ? Pksm.Legal : null, Wrong: s.Legal == false)];
        return
        [
            .. checks.Select(check =>
            {
                var (word, sign, tone) = check.Judgement switch
                {
                    LegalityJudgement.Invalid => (check.Reasons.Count > 1 ? $"{check.Reasons.Count} wrong" : "1 wrong", '✗', Pksm.OnDark(Pksm.Ink)),
                    LegalityJudgement.Fishy => ("Unusual", '●', Odd),
                    _ => ("Valid", '✓', Pksm.Legal),
                };
                var wrong = check.Judgement == LegalityJudgement.Invalid;
                return new Line(check.Name, "", (c, x, y) =>
                {
                    SymbolArt.Draw(c, sign, x + 14, y, 32, tone);
                    Text(c, word, x + 42, y, Big, wrong ? Pksm.OnDark(Pksm.Ink) : ValueInk, shadow: !wrong);
                }, check.Judgement == LegalityJudgement.Valid || check.Reasons.Count == 0 && !wrong ? null : $"check:{check.Name}", Wrong: wrong);
            }),
        ];
    }

    private static string Day(string date) =>
        DateTime.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day.ToString("MMM d, yyyy", CultureInfo.InvariantCulture) : date;

    private PokemonHistoryRecord? HistoryOf(MonSummary s)
    {
        if (s.HistoryKey is not { } key) return null;
        if (_histories.TryGetValue(key, out var record)) return record;
        try { record = PokemonHistorySetting.Store.Find([key]); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { record = null; }
        return _histories[key] = record;
    }

    // ── What opens behind a line ────────────────────────────────────────

    /// <summary>A piece of an opened page: draws at y (or only measures when the canvas is null) and returns its height.</summary>
    private delegate float Block(SKCanvas? c, float y);

    private sealed record Detail(string Title, List<Block> Blocks);

    private Detail? DetailOf(MonSummary s, string key)
    {
        var f = s.Fields;
        if (key.StartsWith("move", StringComparison.Ordinal) && int.TryParse(key.AsSpan(4), out var slot))
            return slot < s.Moves.Count ? MoveDetail(s, slot) : null;
        if (key.StartsWith("check:", StringComparison.Ordinal))
        {
            if (_pending || s.LegalityChecks?.FirstOrDefault(c => c.Name == key[6..]) is not { } check || check.Judgement == LegalityJudgement.Valid) return null;
            List<Block> why = [.. check.Reasons.Select(r => Para(r))];
            if (check.Judgement == LegalityJudgement.Invalid) AddFix(why);
            return new(check.Name, why);
        }
        switch (key)
        {
            case "ability": return s.AbilityName is { } ability && Said(s.AbilityEffect) ? new(ability, [Para(s.AbilityEffect!)]) : null;
            case "item": return s.HeldItemName is { } item && Said(s.HeldItemEffect) ? new(item, [Para(s.HeldItemEffect!)]) : null;
            case "types": return s.Battle is { } battle ? TypesDetail(battle) : null;
            case "speed": return s.Battle is { Speed: { } speed } fast ? new("Speed", SpeedBlocks(fast, speed)) : null;
            case "tier":
                return s.Battle is { Tier: { } tier } ranked
                    ? new(tier, [Para($"Its Smogon tier in {ranked.GameKey switch { "7b" => "Let's Go", "8b" => "BDSP", var gen => $"Gen {gen}" }}."), Para($"Usage of {ranked.Month}.", LabelInk)])
                    : null;
            case "friendship":
            {
                if (s.IsEgg) return null;
                List<Block> bond = [Para(s.Friendship switch
                {
                    >= 255 => "It loves you deeply.",
                    >= 220 => "It is very friendly toward you.",
                    >= 150 => "It is quite friendly.",
                    >= 70 => "It is warming up to you.",
                    _ => "It is still getting used to you.",
                })];
                if (f?.WithHandler == true && f.OtFriendship is { } first) bond.Add(Pair("With its OT", $"{first}"));
                if (f?.HandlerFriendship is { } second && f.HandlerName is { } who) bond.Add(Pair($"With {who}", $"{second}"));
                return new("Friendship", bond);
            }
            case "pokerus":
                return s.Pokerus switch
                {
                    { Status: PokerusStatus.Infectious } rus => new("Pokérus", [Pair("Strain", $"{rus.Strain}"), Pair("Days left", $"{rus.Days}"), Para("It gains twice the EVs, and can pass it on to the party.")]),
                    { Status: PokerusStatus.Cured } => new("Pokérus", [Para("It can't pass it on anymore, but still gains twice the EVs.")]),
                    _ => null,
                };
            case "form": return f?.FormArgument is { } about ? new(s.FormName.Length > 0 ? s.FormName : s.SpeciesName, [Para(about)]) : null;
            case "handler":
            {
                if (f?.HandlerName is not { } handler) return null;
                List<Block> facts = [Pair("Now with", f.WithHandler == true ? handler : "Its OT")];
                if (f.HandlerGender is { } sex) facts.Add(Pair("Gender", sex == 1 ? "Female" : "Male"));
                if (f.HandlerLanguage is { } spoken) facts.Add(Pair("Language", spoken));
                if (f.HandlerFriendship is { } bond) facts.Add(Pair("Friendship", $"{bond}/255"));
                return new(handler, facts);
            }
            case "coverage": return s.Battle is { Coverage: { HasAttacks: true } reach } ? new("Its attacks", CoverageBlocks(reach)) : null;
            case "relearn":
                return s.RelearnMoves.Count == 0 ? null : new("Relearn", [.. s.RelearnMoves.Select(m => Para(m)),
                    .. (s.MoveVerdicts?.Relearn.Where(v => !v.Valid) ?? []).Select(v => Para(v.Reason, Pksm.Illegal))]);
            case "records": return f?.TechRecordNames is { Count: > 0 } names ? new("Records", [.. names.Select(n => Para(n))]) : null;
            case "pid": return f is { Pid: { } pid, EncryptionConstant: { } ec } ? new("PID", [Pair("PID", pid.ToString("X8", CultureInfo.InvariantCulture)), Caption("Encryption constant"), Para(ec.ToString("X8", CultureInfo.InvariantCulture))]) : null;
            case "memories": return (f?.OtMemory ?? f?.HandlerMemory) is null ? null : new("Memories", [.. new[] { f!.OtMemory, f.HandlerMemory }.Where(Said).Select(m => Para(m!))]);
            case "trips": return HistoryOf(s) is { Trips.Count: > 0 } history ? new("Trips", TripBlocks(history)) : null;
            case "ribbons":
                return s.RibbonNames.Count == 0 ? null
                    : new(s.MarkCount == 0 ? "Ribbons" : s.RibbonCount == 0 ? "Marks" : "Ribbons, marks", [.. s.RibbonNames.Select((name, i) => Award(name, i < s.RibbonArt.Count ? s.RibbonArt[i] : null))]);
            case "unchecked": return s.Legal is null && !_pending ? new("Not checked", [Para("Legality can't be checked on a ROM hack.")]) : null;
            case "why":
            {
                if (s.Legal != false) return null;
                List<Block> why = [.. s.LegalityLines.Where(Said).Select(l => Para(l))];
                AddFix(why);
                return new("Illegal", why);
            }
            default: return key.StartsWith("text:", StringComparison.Ordinal) && LinesOf(s).FirstOrDefault(l => l.Label == key[5..]) is { } line ? new(line.Label, [Para(line.Value)]) : null;
        }
    }

    private static bool Said(string? text) => !string.IsNullOrWhiteSpace(text);

    private void AddFix(List<Block> blocks)
    {
        if (Fix is null) return;
        blocks.Add(Para("Its PID, nature or IVs may change.", LabelInk));
        blocks.Add((c, y) =>
        {
            if (c is null) return 120;
            var r = new SKRect(LabelX + 10, y + 10, 1212, y + 106);
            Slab(c, r, 14, 24, (T.BannerTop, T.BannerBottom), Pksm.Ink);
            Text(c, "Make it legal", r.MidX - 8, r.MidY, Big, Pksm.Ink, SKTextAlign.Center);
            _hits.Add((r, "fix"));
            return 120;
        });
    }

    private Detail MoveDetail(MonSummary s, int slot)
    {
        var move = s.Moves[slot];
        List<Block> blocks =
        [
            (c, y) =>
            {
                if (c is not null)
                {
                    TypePlates.Paint(c, new SKRect(LabelX + 10, y + 4, LabelX + 202, y + 58), move.Type);
                    Text(c, move.Category.ToString(), LabelX + 224, y + 31, Big, ValueInk);
                }
                return 78;
            },
            Pair("Power", InfoKit.Power(move.Power)), Pair("Accuracy", InfoKit.Accuracy(move.Accuracy)),
            Pair("PP", move.PPUps > 0 ? $"{move.PP}/{move.MaxPP}, {move.PPUps} PP Up{(move.PPUps > 1 ? "s" : "")}" : $"{move.PP}/{move.MaxPP}"),
        ];
        if (Said(move.Effect)) { blocks.Add((_, _) => 18); blocks.Add(Para(move.Effect)); }
        if (VerdictsOf(s)[slot] is { } verdict)
        {
            blocks.Add(Para(verdict.Reason, verdict.Valid ? Pksm.Legal : verdict.LegalIfHatched ? Odd : Pksm.Illegal));
            if (verdict is { Valid: false, LegalIfHatched: false }) AddFix(blocks);
        }
        return new(move.Name, blocks);
    }

    private static Detail TypesDetail(MonBattleInfo battle)
    {
        var card = battle.Defense;
        var blocks = new List<Block>();
        void Group(string title, Func<double, bool> pick)
        {
            var any = false;
            foreach (var (factor, types) in card.Groups.Where(g => pick(g.Factor)))
            {
                any = true;
                blocks.Add(Plates(title, Matchup.FactorLabel(factor), [.. types.Select(t => t.Type)]));
            }
            if (!any && title == "Weak to") blocks.Add(Pair(title, "Nothing"));
        }
        Group("Weak to", f => f > 1);
        Group("Resists", f => f is > 0 and < 1);
        Group("Immune to", f => f == 0);
        blocks.AddRange(card.Notes.Select(n => Para(n, LabelInk)));
        return new("Types", blocks);
    }

    private static List<Block> SpeedBlocks(MonBattleInfo battle, SpeedPlacement speed)
    {
        string List(IEnumerable<SpeedBenchmark> list) => string.Join(", ", list.Select(b => $"{battle.Names.GetValueOrDefault(b.Mon, "?")}{(b.Scarf ? " (Scarf)" : "")} {b.Speed}"));
        List<Block> blocks = [Pair($"At Lv. {battle.SpeedLevel}", $"{speed.Speed}")];
        foreach (var (title, list) in new[] { ("Faster than", speed.Outspeeds), ("As fast as", speed.Ties), ("Slower than", speed.OutspedBy) })
            if (list.Count > 0) { blocks.Add(Caption(title)); blocks.Add(Para(List(list))); }
        blocks.Add(Para($"It beats {speed.BeatenCount} of {speed.Total} common speeds in {battle.FormatLabel}, at 31 IVs and no boosts.", LabelInk));
        return blocks;
    }

    private static List<Block> CoverageBlocks(CoverageReport reach)
    {
        List<Block> blocks = [reach.SuperEffective.Count > 0 ? Plates("Hit hard", "×2", reach.SuperEffective) : Pair("Hit hard", "Nothing")];
        if (reach.Resisted.Count > 0) blocks.Add(Plates("Hit weakly", "×½", reach.Resisted));
        if (reach.Immune.Count > 0) blocks.Add(Plates("Can't hit", "×0", reach.Immune));
        return blocks;
    }

    private static List<Block> TripBlocks(PokemonHistoryRecord history)
    {
        var blocks = new List<Block>();
        foreach (var trip in history.Trips.OrderByDescending(t => t.At).Take(8))
        {
            blocks.Add(Caption(trip.At.LocalDateTime.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)));
            blocks.Add(Para($"{trip.FromGame} to {trip.ToGame}"));
            if (trip.Restored) blocks.Add(Para($"Got its {trip.ToGame} data back.", LabelInk));
        }
        if (history.Trips.Count > 8) blocks.Add(Para($"And {history.Trips.Count - 8} earlier.", LabelInk));
        var kept = history.Departures.Select(d => d.Game).Distinct(StringComparer.Ordinal).ToList();
        if (kept.Count > 0) blocks.Add(Para($"Saved copies: {string.Join(", ", kept)}. Each comes back when it returns there.", LabelInk));
        return blocks;
    }

    private const float DetailLeft = LabelX + 10, DetailWidth = 1212 - DetailLeft;

    private static Block Para(string text, SKColor? ink = null) => (c, y) =>
    {
        var lines = SummaryInk.Wrap(text, Big, DetailWidth);
        var (size, pitch) = (Big, 63f);
        if (lines.Count > 7) (size, pitch, lines) = (Small, 48f, SummaryInk.Wrap(text, Small, DetailWidth));
        if (c is not null)
            for (var i = 0; i < lines.Count; i++) Text(c, lines[i], DetailLeft, y + pitch * (i + 0.5f), size, ink ?? ValueInk);
        return pitch * lines.Count + 18;
    };

    private static Block Caption(string text) => (c, y) =>
    {
        if (c is not null) Text(c, text, DetailLeft, y + 30, Big, LabelInk);
        return 60;
    };

    private static Block Pair(string label, string value) => (c, y) =>
    {
        if (c is not null)
        {
            Text(c, label, DetailLeft, y + 32, Big, LabelInk);
            var room = DetailWidth - SummaryInk.Width(label, Big) - 24;
            var size = SummaryInk.Width(value, Big) <= room ? Big : Small;
            Text(c, SummaryInk.Fit(value, size, room), 1212, y + 32, size, ValueInk, SKTextAlign.Right);
        }
        return 66;
    };

    private static Block Plates(string title, string factor, IReadOnlyList<int> types) => (c, y) =>
    {
        var top = y + 60;
        if (c is not null)
        {
            var x = DetailLeft + Text(c, title, DetailLeft, y + 30, Big, LabelInk) + 18;
            Text(c, factor, x, y + 30, Big, ValueInk);
            for (var i = 0; i < types.Count; i++)
            {
                var (px, py) = (DetailLeft + i % 3 * 189, top + i / 3 * 63);
                TypePlates.Paint(c, new SKRect(px, py, px + 180, py + 54), types[i]);
            }
        }
        return 60 + (types.Count + 2) / 3 * 63 + 14;
    };

    private static Block Award(string name, string? art) => (c, y) =>
    {
        var lines = SummaryInk.Wrap(name, Small, DetailWidth - 96);
        var height = Math.Max(84, 44 * lines.Count + 12);
        if (c is null) return height;
        if (art is not null && RibbonImage(art) is { } image)
        {
            var box = PixelFit.Rect(image, SKRect.Create(DetailLeft, y + height / 2 - 36, 72, 72));
            c.DrawImage(image, box, PixelFit.Sampling(image, box));
        }
        for (var i = 0; i < lines.Count; i++)
            Text(c, lines[i], DetailLeft + 96, y + height / 2 + (i - (lines.Count - 1) / 2f) * 44, Small, ValueInk);
        return height;
    };

    // ── Drawing ─────────────────────────────────────────────────────────

    private float _unit = 1;

    private void Paint(object? sender, SKPaintSurfaceEventArgs args)
    {
        args.Surface.Canvas.Clear(SKColors.Transparent);
        _hits.Clear();
        if (_summary is { } s) Draw(args.Surface.Canvas, args.Info, s);
    }

    // While a Pokémon is being created: which of its choices are told by now (null asks whether all are).
    private Func<BirthChoice?, bool>? _knows;

    /// <summary>The page of a Pokémon being created, on another canvas: only what is decided is written, and the Pokémon is drawn over it (see <see cref="Stand"/>).</summary>
    internal void PaintBorn(SKCanvas c, SKImageInfo info, MonSummary s, bool pending, Func<BirthChoice?, bool> knows)
    {
        (_summary, _pending, _knows, _page) = (s, pending, knows, SummaryPage.Info);
        _hits.Clear();
        Draw(c, info, s);
        _knows = null;
    }

    private static SKRect Room(float height) => new(30, 192, 576, height - 364);

    /// <summary>Where a drawing this large is laid down: its corner, and the screen's pixels to one of its own.</summary>
    internal (float Left, float Top, float Pixel) Stand(SKImageInfo info, SKSizeI art)
    {
        var unit = info.Width / DesignWidth;
        var (left, top, k) = Laid(Room(info.Height / unit), art.Width, art.Height);
        return (left * unit, top * unit, k * unit);
    }

    // Whole steps, so its pixels stay square; it stands low in the room, over its card.
    private static (float Left, float Top, float Step) Laid(SKRect room, int width, int height)
    {
        var k = Math.Clamp(MathF.Floor(Math.Min(room.Width / width, room.Height / height)), 1, 6);
        return (MathF.Round(room.MidX - width * k / 2), MathF.Round(room.Bottom - height * k - (room.Height - height * k) / 3), k);
    }

    /// <summary>What each line waits for while a Pokémon is being created.</summary>
    private static BirthChoice DecidedBy(string label) => label switch
    {
        "Nature" or "Mint" or "Trait" => BirthChoice.Nature,
        "Ball" => BirthChoice.Ball,
        "Friendship" or "Pokérus" => BirthChoice.Ivs,
        _ => BirthChoice.Level,
    };

    private void Draw(SKCanvas c, SKImageInfo info, MonSummary s)
    {
        _unit = info.Width / DesignWidth;
        var height = info.Height / _unit;
        c.Save();
        c.Scale(_unit);
        PaintLeft(c, s, height);
        PaintRight(c, s, height - 45);
        c.Restore();
    }

    private void PaintLeft(SKCanvas c, MonSummary s, float height)
    {
        // The banner runs off the screen's corner, on a darker block of its own.
        using (var block = Shape([(new(-40, -40), 0), (new(618, -40), 0), (new(618, 102), 21), (new(-40, 102), 0)])) Fill(c, block, T.NameFrame);
        using (var banner = Shape([(new(-40, 24), 0), (new(561, 24), 0), (new(588, 117), 0), (new(-40, 117), 0)]))
        {
            Ramp(c, banner, T.BannerTop, T.BannerBottom);
            Stroke(c, banner, Pksm.Ink, 5);
        }
        Fitted(c, s.IsEgg ? "Egg" : s.DisplayName, 285, 70, 510, Pksm.Ink, SKTextAlign.Center, 60);

        if (CryButton.Shows(s.Species, s.Form, s.Generation, s.Traits.Gigantamax, s.IsEgg) && CryButton.Icon(false) is { } cry)
        {
            var playing = Environment.TickCount64 < _wavesUntil;
            var box = PixelFit.Rect(cry, SKRect.Create(24, 135, 64, 64));
            using (var shade = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(Shade, SKBlendMode.SrcIn) })
                c.DrawImage(cry, SKRect.Create(box.Left + 3, box.Top + 3, box.Width, box.Height), PixelFit.Sampling(cry, box), shade);
            using var ink = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(playing ? Edge : Pksm.Ink, SKBlendMode.SrcIn) };
            c.DrawImage(cry, box, PixelFit.Sampling(cry, box), ink);
            _hits.Add((new SKRect(0, 118, 130, 222), "cry"));
        }
        if (!s.IsEgg)
        {
            var levelRight = s.Gender is 0 or 1 ? 522f : 570f;
            if (s.Gender is 0 or 1) Sex(c, s.Gender, 552, 165);
            if (s.Level > 0) Text(c, $"Lv. {s.Level}", levelRight, 165, Big, Pksm.Ink, SKTextAlign.Right);
        }
        if (Said(_caption)) Text(c, SummaryInk.Fit(_caption!, 28, 230), 104, 165, 28, ValueInk);

        var card = height - 342;
        if (_page == SummaryPage.Stats && s.Stats.Count == 6) Hexagon(c, new(303, (200 + card) / 2 + 4), s);
        else if (_knows is null) Pokemon(c, s, Room(height));
        SpeciesCard(c, s, card, height);
    }

    private void Pokemon(SKCanvas c, MonSummary s, SKRect room)
    {
        if (s.IsEgg)
        {
            EggSprite.Draw(c, SKRect.Create(room.MidX - 130, room.MidY - 140, 260, 280));
            return;
        }
        if (!_sprites.TryGetShowdownFront(s.Look, Redraw, out var sprite)) return;
        if (sprite is null)
        {
            sprite = _sprites.GetSprite(s.Look);
            if (sprite is null) { _sprites.Warm(s.Look, Redraw); return; }
        }
        var (left, top, k) = Laid(room, sprite.Width, sprite.Height);
        c.DrawImage(SpriteImages.Of(sprite), SKRect.Create(left, top, sprite.Width * k, sprite.Height * k), new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
    }

    private void SpeciesCard(SKCanvas c, MonSummary s, float top, float height)
    {
        using (var card = Shape([(new(39, top), 24), (new(579, top), 24), (new(579, height + 60), 0), (new(39, height + 60), 0)]))
        {
            Fill(c, card, T.Frame);
            Stroke(c, card, PksmPaint.Mix(T.FrameEdge, T.Frame, 0.2f), 4);
        }
        void Row(string label, string value, string key, float y0, float y1, bool dark, bool opens)
        {
            var hot = _open == key;
            if (hot || dark)
            {
                using var band = new SKPaint { Color = hot ? T.BannerBottom : PksmPaint.Mix(T.Frame, T.Shadow, 0.6f) };
                c.DrawRectPx(new SKRect(42, y0, 576, y1), band);
            }
            var mid = (y0 + y1) / 2;
            var ink = hot ? Pksm.Ink : ValueInk;
            Text(c, label, 60, mid, Big, hot ? Pksm.Ink : LabelInk);
            if (_knows?.Invoke(key == "item" ? BirthChoice.Item : BirthChoice.Ability) == false) return;
            if (opens) Chevron(c, 552, mid, ink);
            var right = opens ? 537f : 558f;
            Fitted(c, value, right, mid, right - 60 - SummaryInk.Width(label, Big) - 24, ink, SKTextAlign.Right);
            if (opens) _hits.Add((new SKRect(24, y0, 590, y1), key));
        }
        Row("Ability", s.IsEgg ? "—" : s.AbilityName ?? "—", "ability", top + 165, top + 252, true, !s.IsEgg && DetailOf(s, "ability") is not null);
        Row("Item", s.IsEgg ? "—" : s.HeldItemName ?? "No item", "item", top + 252, top + 342, false, !s.IsEgg && DetailOf(s, "item") is not null);

        using (var tab = Shape([(new(24, top - 3), 15), (new(384, top - 3), 6), (new(408, top + 75), 8), (new(24, top + 75), 15)]))
        {
            Ramp(c, tab, T.TabTop, T.TabBottom);
            Stroke(c, tab, Edge, 4);
        }
        Fitted(c, s.FormName.Length > 0 ? $"{s.SpeciesName} ({s.FormName})" : s.SpeciesName, 51, top + 37, 324, T.Light ? T.SpeciesInk : PksmPaint.Mix(Edge, SKColors.White, 0.2f));
        var (word, tone) = _pending ? ("Checking…", ValueInk) : s.Legal switch { true => ("Legal", Pksm.Legal), false => ("Illegal", Pksm.Illegal), _ => ("Not checked", ValueInk) };
        if (_knows?.Invoke(null) != false) Fitted(c, word, 558, top + 39, 140, tone, SKTextAlign.Right);

        if (s.IsEgg) return;
        var types = s.Types.Where(TypeFacts.IsValid).ToList();
        var x = 309 - (types.Count * 180 + Math.Max(0, types.Count - 1) * 24) / 2f;
        foreach (var type in types)
        {
            var plate = new SKRect(x, top + 96, x + 180, top + 150);
            if (_open == "types")
                using (var frame = new SKPaint { Color = MenuPaint.CursorInk }) c.DrawRectPx(SKRect.Inflate(plate, 6, 6), frame);
            TypePlates.Paint(c, plate, type);
            x += 204;
        }
        if (s.Battle is not null && types.Count > 0) _hits.Add((new SKRect(42, top + 78, 576, top + 164), "types"));
    }

    private void PaintRight(SKCanvas c, MonSummary s, float bottom)
    {
        var detail = _open is null ? null : DetailOf(s, _open);
        _viewBottom = bottom - 5;
        using (var panel = Shape([(new(P0, 54), 42), (new(1300, 54), 0), (new(1300, bottom), 0), (new(P0, bottom), 42)]))
        {
            Fill(c, panel, detail is null ? T.LabelColumn : T.PanelFill);
            if (detail is null)
                using (var values = new SKPaint { Color = T.PanelFill }) c.DrawRectPx(new SKRect(ColumnX, 56, 1300, bottom - 1), values);
            Stroke(c, panel, Edge, 5);
        }
        if (detail is null) PaintLines(c, s);
        else PaintDetail(c, detail);
        PaintTabs(c, s);
        PaintThumb(c);
    }

    private float ContentHeight => _open is null ? _lines : _detail;
    private float ViewTop => _open is null ? LinesTop : DetailTop;
    private float MaxScroll => Math.Max(0, ContentHeight - (_viewBottom - ViewTop));

    private void PaintLines(SKCanvas c, MonSummary s)
    {
        var lines = LinesOf(s);
        var pitch = (_viewBottom - LinesTop) / LinesShown;
        _lines = lines.Sum(l => l.Span) * pitch;
        _scroll = Math.Clamp(_scroll, 0, MaxScroll);
        c.Save();
        c.ClipRect(new SKRect(P0 + 3, TabBottom, DesignWidth, _viewBottom + 2));
        var y = LinesTop - _scroll;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (_knows?.Invoke(DecidedBy(line.Label)) == false) line = line with { Value = "", Art = null, Open = null };
            var h = line.Span * pitch;
            if (y + h > TabBottom && y < _viewBottom)
            {
                if (line.Wrong)
                    using (var band = new SKPaint { Shader = PixelArt.LinearGradient(new(0, y), new(0, y + h), [new(0x7C, 0x22, 0x3A), new(0x52, 0x14, 0x30)], SKShaderTileMode.Clamp) })
                        c.DrawRectPx(new SKRect(P0 + 3, y + 1, 1300, y + h - 1), band);
                else if (i > 0 && !lines[i - 1].Wrong) Glow(c, P0 + 42, RightX - 24, y);
                PaintLine(c, line, y, h);
            }
            y += h;
        }
        c.Restore();
    }

    private void PaintLine(SKCanvas c, Line line, float y, float h)
    {
        var mid = y + h / 2;
        var pale = Pksm.OnDark(Pksm.Ink);
        if (line.Label.Length > 0)
            Fitted(c, line.Label, LabelX, mid, ValueX - LabelX - 4, line.Wrong ? pale : line.LabelTone ?? LabelInk, shadow: !line.Wrong);
        var open = line.Open;
        var right = open is null ? RightX : RightX - 30;
        var x = ValueX;
        if (line.Value.Length > 0)
        {
            var ink = line.Wrong ? pale : line.Tone ?? ValueInk;
            // Beside its art a value keeps to its own half; one too long even in small letters opens in full.
            var room = right - ValueX - (line.Art is null ? 0 : 60);
            if (SummaryInk.Width(line.Value, Small) > room && open is null) { open = $"text:{line.Label}"; right = RightX - 30; room = right - ValueX; }
            x += Fitted(c, line.Value, ValueX, mid, room, ink, shadow: !line.Wrong);
        }
        line.Art?.Invoke(c, x, mid);
        line.Whole?.Invoke(c, y, h);
        if (open is null) return;
        Chevron(c, line.Span > 1 ? 1228 : 1218, line.Span > 1 ? y + h * 0.30f : mid, line.Wrong ? pale : ValueInk);
        _hits.Add((new SKRect(P0, Math.Max(TabBottom, y), DesignWidth, Math.Min(_viewBottom, y + h)), open));
    }

    private void PaintDetail(SKCanvas c, Detail detail)
    {
        Chevron(c, LabelX + 20, 186, Pksm.Ink, back: true);
        var size = new[] { 72f, 60f, Big, Small }.First(k => k == Small || SummaryInk.Width(detail.Title, k) <= 1212 - LabelX - 46);
        Text(c, SummaryInk.Fit(detail.Title, size, 1212 - LabelX - 46), LabelX + 46, 186, size, Pksm.Ink);
        Glow(c, P0 + 42, RightX - 24, 244);
        _hits.Add((new SKRect(P0, TabBottom, DesignWidth, 250), "back"));
        _detail = 12 + detail.Blocks.Sum(b => b(null, 0));
        _scroll = Math.Clamp(_scroll, 0, MaxScroll);
        c.Save();
        c.ClipRect(new SKRect(P0 + 3, DetailTop - 6, DesignWidth, _viewBottom));
        var y = DetailTop + 12 - _scroll;
        foreach (var block in detail.Blocks) y += block(c, y);
        c.Restore();
    }

    private void PaintThumb(SKCanvas c)
    {
        if (MaxScroll <= 0) return;
        var view = _viewBottom - ViewTop;
        var length = Math.Max(48, view * view / ContentHeight);
        var y = ViewTop + _scroll / MaxScroll * (view - length);
        using var thumb = new SKPaint { Color = Edge };
        c.DrawRectPx(new SKRect(1234, y, 1240, y + length), thumb);
    }

    /// <summary>One bar cut by plain slanted lines; only the open tab is a piece of its own, laid over it.</summary>
    private void PaintTabs(SKCanvas c, MonSummary s)
    {
        static float X(int i) => TabX + i * TabStep;
        SKPath Piece(float left, float right) =>
            Shape([(new(left, TabTop), 8), (new(right, TabTop), 8), (new(right + TabSlant, TabBottom), 8), (new(left + TabSlant, TabBottom), 8)]);
        var active = (int)_page;
        using (var bar = Piece(X(0), X(5)))
        {
            Ramp(c, bar, T.TabTop, T.TabBottom);
            using (var cut = new SKPaint { Color = Edge, IsAntialias = true })
                for (var i = 1; i < 5; i++)
                {
                    if (i == active || i == active + 1) continue;
                    using var line = MenuPaint.Quad(new(X(i) - 3, TabTop), new(X(i) + 3, TabTop), new(X(i) + TabSlant + 3, TabBottom), new(X(i) + TabSlant - 3, TabBottom));
                    c.DrawPathPx(line, cut);
                }
            Stroke(c, bar, Edge, 6);
        }
        using (var open = Piece(X(active), X(active + 1)))
        {
            Ramp(c, open, T.BannerTop, T.BannerBottom);
            Stroke(c, open, Pksm.Ink, 6);
        }
        for (var i = 0; i < 5; i++)
        {
            if (TabImage(TabIcons[i]) is not { } icon) continue;
            // The artist's 16 × 16 icon, four pixels to its one.
            var at = SKRect.Create(MathF.Round(X(i) + (TabStep + TabSlant) / 2) - 32, MathF.Round((TabTop + TabBottom) / 2) - 32, 64, 64);
            using var tint = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(i == 4 && !_pending && s.Legal == false ? Pksm.Illegal : T.TabIcon, SKBlendMode.SrcIn) };
            c.DrawImage(icon, at, new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None), tint);
        }
    }

    private static void Hexagon(SKCanvas c, SKPoint center, MonSummary s)
    {
        const float radius = 138;
        SKPoint At(int corner, float r)
        {
            var angle = -MathF.PI / 2 + corner * MathF.PI / 3;
            return new(center.X + r * MathF.Cos(angle), center.Y + r * MathF.Sin(angle));
        }
        SKPath Ring(Func<int, float> r)
        {
            var path = new SKPath();
            path.MoveTo(At(0, r(0)));
            for (var i = 1; i < 6; i++) path.LineTo(At(i, r(i)));
            path.Close();
            return path;
        }
        using (var back = Ring(_ => radius))
        {
            Fill(c, back, T.LabelColumn);
            Stroke(c, back, T.ToolEdge, 4);
        }
        foreach (var k in new[] { 0.33f, 0.66f })
            using (var ring = Ring(_ => radius * k)) Stroke(c, ring, T.WellEdge, 3);
        var most = Math.Max(1, s.Stats.Max()) * 1.02f;
        var type = s.Types.FirstOrDefault(TypeFacts.IsValid, -1);
        var ink = type >= 0 ? InfoKit.TypeColor(type).ToSKColor() : T.BannerBottom;
        using (var shape = Ring(i => radius * (0.16f + 0.84f * s.Stats[RadarOrder[i]] / most)))
        {
            Fill(c, shape, PksmPaint.Mix(ink, SKColors.White, 0.1f).WithAlpha(205));
            Stroke(c, shape, Pksm.Ink, 5);
        }
        var follows = s.Fields?.StatNature ?? s.Nature;
        for (var i = 0; i < 6; i++)
        {
            var stat = RadarOrder[i];
            var at = At(i, radius);
            var (dx, dy) = i switch { 0 => (0f, -28f), 3 => (0f, 30f), 1 or 2 => (54f, 0f), _ => (-54f, 0f) };
            var tone = follows is { } n && NatureFacts.Raised(n) == stat ? Raised : follows is { } m && NatureFacts.Lowered(m) == stat ? Lowered : ValueInk;
            Text(c, StatCaps[stat], at.X + dx, at.Y + dy, Small, tone, SKTextAlign.Center);
        }
    }

    // ── Small pieces ────────────────────────────────────────────────────

    private static SKColor Shade => T.Light ? SKColors.White.WithAlpha(0x90) : MenuPaint.Outline;

    /// <summary>A line of text on its middle, its hard shade three pixels down and right.</summary>
    private static float Text(SKCanvas c, string text, float x, float midY, float size, SKColor ink, SKTextAlign align = SKTextAlign.Left, bool shadow = true)
    {
        var baseline = MathF.Round(SummaryInk.Center(midY, size));
        x = MathF.Round(align switch { SKTextAlign.Right => x - SummaryInk.Width(text, size), SKTextAlign.Center => x - SummaryInk.Width(text, size) / 2, _ => x });
        if (shadow) SummaryInk.Draw(c, text, x + 3, baseline + 3, size, Shade);
        return SummaryInk.Draw(c, text, x, baseline, size, ink);
    }

    /// <summary>The text in the largest whole step of the pixel font that fits, cut only under the smallest.</summary>
    private static float Fitted(SKCanvas c, string text, float x, float midY, float room, SKColor ink, SKTextAlign align = SKTextAlign.Left, float big = Big, bool shadow = true)
    {
        var size = big;
        while (size > Small && SummaryInk.Width(text, size) > room) size -= 12;
        return Text(c, SummaryInk.Fit(text, size, room), x, midY, size, ink, align, shadow);
    }

    private static readonly string[] ChevronRows = ["#...", "##..", ".##.", "..##", ".##.", "##..", "#..."];

    private static void Chevron(SKCanvas c, float x, float y, SKColor ink, bool back = false) => Pixels(c, ChevronRows, x, y, 3, ink, back);

    private static void Pixels(SKCanvas c, string[] rows, float cx, float cy, float side, SKColor ink, bool mirror = false)
    {
        using var paint = new SKPaint { Color = ink };
        var (left, top) = (MathF.Round(cx - rows[0].Length * side / 2), MathF.Round(cy - rows.Length * side / 2));
        for (var r = 0; r < rows.Length; r++)
            for (var i = 0; i < rows[r].Length; i++)
                if (rows[r][mirror ? rows[r].Length - 1 - i : i] == '#') c.DrawRect(left + i * side, top + r * side, side, side, paint);
    }

    private static readonly string[] StarRows = ["....#....", "....#....", "...###...", "#########", ".#######.", "..#####..", "..#####..", ".##...##.", ".#.....#."];

    private static void Star(SKCanvas c, float x, float y, bool lit) =>
        Pixels(c, StarRows, x + 14, y + 14, 3, lit ? Pksm.ShinyGold : PksmPaint.Mix(LabelInk, T.PanelFill, 0.55f));

    private static void Sex(SKCanvas c, int gender, float x, float y) =>
        SymbolArt.Draw(c, gender == 1 ? '♀' : '♂', x, y, 32, gender == 1 ? Pksm.Female : Pksm.SignalBlue);

    /// <summary>A nature with the stats it raises and lowers after its name, which goes small when all three would not fit.</summary>
    private static Line NatureLine(string label, string name, int nature)
    {
        if (NatureFacts.Raised(nature) is not { } up || NatureFacts.Lowered(nature) is not { } down) return new(label, name);
        return new(label, "", (c, x, y) =>
        {
            var changes = 16 + 14 + SummaryInk.Width(StatCaps[up], Small) + 18 + 14 + SummaryInk.Width(StatCaps[down], Small);
            x += Text(c, name, x, y, SummaryInk.Width(name, Big) + changes <= RightX + 8 - x ? Big : Small, ValueInk) + 16;
            PickerCard.StatArrow(c, new SKPoint(x, y), true, Raised);
            x += 14 + Text(c, StatCaps[up], x + 14, y, Small, Raised) + 18;
            PickerCard.StatArrow(c, new SKPoint(x, y), false, Lowered);
            Text(c, StatCaps[down], x + 14, y, Small, Lowered);
        });
    }

    // The six markings in the games' order: outlined when off, full when on.
    private static readonly (string[] Off, string[] On)[] MarkArt =
    [
        (["..####..", ".#....#.", "#......#", "#......#", "#......#", "#......#", ".#....#.", "..####.."], ["..####..", ".######.", "########", "########", "########", "########", ".######.", "..####.."]),
        (["...##...", "...##...", "..#..#..", "..#..#..", ".#....#.", ".#....#.", "#......#", "########"], ["...##...", "...##...", "..####..", "..####..", ".######.", ".######.", "########", "########"]),
        (["########", "#......#", "#......#", "#......#", "#......#", "#......#", "#......#", "########"], ["########", "########", "########", "########", "########", "########", "########", "########"]),
        ([".##.##.", "#..#..#", "#.....#", "#.....#", ".#...#.", "..#.#..", "...#..."], [".##.##.", "#######", "#######", "#######", ".#####.", "..###..", "...#..."]),
        (["...#...", "..#.#..", "###.###", ".#...#.", ".#...#.", "#..#..#", "##...##"], ["...#...", "..###..", "#######", ".#####.", ".#####.", "#######", "##...##"]),
        (["...#...", "..#.#..", ".#...#.", "#.....#", ".#...#.", "..#.#..", "...#..."], ["...#...", "..###..", ".#####.", "#######", ".#####.", "..###..", "...#..."]),
    ];

    private static void Marks(SKCanvas c, float x, float y, IReadOnlyList<CosmeticMarking> marks)
    {
        for (var i = 0; i < marks.Count && i < MarkArt.Length; i++)
        {
            // From Gen 7 a marking is blue or red; before, it is only on.
            var value = marks[i].Value;
            Pixels(c, value == 0 ? MarkArt[i].Off : MarkArt[i].On, x + 16 + i * 54, y, 4, value == 2 ? Pksm.Illegal : value == 1 && marks.Any(m => m.Value == 2) ? Pksm.SignalBlue : ValueInk);
        }
    }

    /// <summary>A rule between two lines, lit in its middle and gone at both ends.</summary>
    private static void Glow(SKCanvas c, float left, float right, float y)
    {
        var lit = PksmPaint.Mix(T.GlowMid, T.GlowHigh, 0.25f);
        using var shader = PixelArt.LinearGradient(new(left, 0), new(right, 0), [lit.WithAlpha(0), lit, lit.WithAlpha(0)], SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = shader };
        c.DrawRectPx(new SKRect(left, y - 2, right, y + 2), paint);
    }

    /// <summary>A closed shape through the points, each corner rounded by its own radius.</summary>
    private static SKPath Shape((SKPoint At, float Radius)[] corners)
    {
        var path = new SKPath();
        for (var i = 0; i < corners.Length; i++)
        {
            var (at, radius) = corners[i];
            var (from, to) = (Toward(at, corners[(i + corners.Length - 1) % corners.Length].At, radius), Toward(at, corners[(i + 1) % corners.Length].At, radius));
            if (i == 0) path.MoveTo(from); else path.LineTo(from);
            if (radius > 0) path.QuadTo(at, to);
        }
        path.Close();
        return path;

        static SKPoint Toward(SKPoint a, SKPoint b, float distance)
        {
            var length = SKPoint.Distance(a, b);
            var t = length <= 0 ? 0 : Math.Min(0.5f, distance / length);
            return new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
        }
    }

    private static void Slab(SKCanvas c, SKRect r, float radius, float slant, (SKColor Top, SKColor Bottom) colors, SKColor rim)
    {
        using var shape = Shape([(new(r.Left, r.Top), radius), (new(r.Right - slant, r.Top), radius), (new(r.Right, r.Bottom), radius), (new(r.Left, r.Bottom), radius)]);
        Ramp(c, shape, colors.Top, colors.Bottom);
        Stroke(c, shape, rim, 5);
    }

    private static void Fill(SKCanvas c, SKPath shape, SKColor color)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        c.DrawPathPx(shape, paint);
    }

    private static void Ramp(SKCanvas c, SKPath shape, SKColor top, SKColor bottom)
    {
        var bounds = shape.Bounds;
        using var shader = PixelArt.LinearGradient(new(0, bounds.Top), new(0, bounds.Bottom), [top, bottom], SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = shader, IsAntialias = true };
        c.DrawPathPx(shape, paint);
    }

    private static void Stroke(SKCanvas c, SKPath shape, SKColor color, float width)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width, StrokeJoin = SKStrokeJoin.Round };
        c.DrawPathPx(shape, paint);
    }

    private static readonly Dictionary<string, SKImage?> Images = new(StringComparer.Ordinal);

    private static SKImage? TabImage(string name) => Asset($"ui/design/{name}.png");
    private static SKImage? RibbonImage(string name) => Asset($"ribbons/{name}.png");

    private static SKImage? Asset(string path)
    {
        if (Images.TryGetValue(path, out var known)) return known;
        SKImage? image = null;
        try
        {
            using var stream = FileSystem.OpenAppPackageFileAsync(path).GetAwaiter().GetResult();
            using var bitmap = SKBitmap.Decode(stream);
            image = bitmap is null ? null : SKImage.FromBitmap(bitmap);
        }
        catch (Exception error) when (error is IOException or Java.IO.IOException) { }
        return Images[path] = image;
    }

    // ── Touch: a tap opens, a drag scrolls, a sideways swipe turns the page ─

    private const float Slop = 20, SwipeTurn = 130; // design pixels
    private SKPoint _start;
    private float _startScroll;
    private bool _dragging, _swiping, _onPanel;
    private readonly List<(long At, float Y)> _trail = [];
    private VsyncLoop? _fling;
    private float _velocity;

    private void OnTouch(object? sender, SKTouchEventArgs args)
    {
        args.Handled = true;
        if (_summary is null || _unit <= 0) return;
        var at = new SKPoint(args.Location.X / _unit, args.Location.Y / _unit);
        var now = Environment.TickCount64;
        switch (args.ActionType)
        {
            case SKTouchAction.Pressed:
                _fling?.Stop();
                (_start, _startScroll, _dragging, _swiping) = (at, _scroll, false, false);
                _onPanel = at.X >= P0 && at.Y > TabBottom;
                _trail.Clear();
                _trail.Add((now, at.Y));
                if (at.X >= P0 && at.Y <= TabBottom + 6)
                    SetPage((SummaryPage)Math.Clamp((int)MathF.Floor((at.X - TabX - TabSlant / 2) / TabStep), 0, 4), raise: true);
                break;
            case SKTouchAction.Moved when _onPanel:
                var (dx, dy) = (at.X - _start.X, at.Y - _start.Y);
                // The first clear direction wins for the whole gesture.
                if (!_dragging && !_swiping && Math.Max(Math.Abs(dx), Math.Abs(dy)) > Slop) (_dragging, _swiping) = (Math.Abs(dy) >= Math.Abs(dx), Math.Abs(dy) < Math.Abs(dx));
                if (!_dragging) break;
                ScrollTo(_startScroll - dy);
                _trail.Add((now, at.Y));
                if (_trail.Count > 6) _trail.RemoveAt(0);
                break;
            case SKTouchAction.Released:
                if (_dragging) Fling(now);
                else if (_swiping && Math.Abs(at.X - _start.X) > SwipeTurn) SetPage(SummaryNavigation.Turn(_page, at.X < _start.X ? 1 : -1), raise: true);
                else if (!_swiping && SKPoint.Distance(at, _start) <= Slop && (_onPanel || at.X < P0)) Tap(at);
                (_dragging, _swiping) = (false, false);
                break;
            case SKTouchAction.Cancelled:
                (_dragging, _swiping) = (false, false);
                break;
        }
    }

    private void Tap(SKPoint at)
    {
        if (_hits.LastOrDefault(h => h.Where.Contains(at)).Key is not { } key) return;
        switch (key)
        {
            case "cry": _ = CryAsync(); return;
            case "fix": if (Fix is { } fix) _ = fix(); return;
        }
        // Touching what is open closes it.
        (_open, _scroll) = (key == "back" || key == _open ? null : key, 0);
        _canvas.InvalidateSurface();
    }

    private void ScrollTo(float y)
    {
        var target = Math.Clamp(y, 0, MaxScroll);
        if (Math.Abs(target - _scroll) < 0.25f) return;
        _scroll = target;
        _canvas.InvalidateSurface();
    }

    private void Fling(long now)
    {
        var recent = _trail.Where(t => now - t.At <= 100).ToList();
        if (recent.Count < 2 || recent[^1].At <= recent[0].At) return;
        _velocity = -(recent[^1].Y - recent[0].Y) / (recent[^1].At - recent[0].At);
        if (Math.Abs(_velocity) < 0.2f) return;
        _fling ??= new VsyncLoop(elapsed =>
        {
            var target = _scroll + _velocity * elapsed;
            _velocity *= MathF.Pow(0.94f, elapsed / 16f);
            ScrollTo(target);
            return target > 0 && target < MaxScroll && Math.Abs(_velocity) >= 0.04f;
        });
        _fling.Start();
    }

    private async Task CryAsync()
    {
        if (_summary is not { } s) return;
        var played = await CryButton.PlayAsync(s.Species, s.Form, s.Generation, s.Traits.Gigantamax, s.IsEgg, notice => _toast.Show(notice, NoticeTone.Problem));
        if (!played || !ReferenceEquals(_summary, s)) return;
        _wavesUntil = Environment.TickCount64 + CryButton.WavesMs;
        _canvas.InvalidateSurface();
        Dispatcher.StartTimer(TimeSpan.FromMilliseconds(CryButton.WavesMs + 16), () =>
        {
            _canvas.InvalidateSurface();
            return false;
        });
    }
}
