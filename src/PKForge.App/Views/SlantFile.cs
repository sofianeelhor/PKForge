using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>One of the Bank's Pokémon beside a leaning box: who it is over its types' colours, and one page of what is known of it.</summary>
internal sealed class SlantFile(ISpriteService sprites)
{
    private static readonly string[] Pages = [.. BankMonCard.TabNames.Take(BankMonCard.SpritesTab)];
    private static readonly string[] StatNames = ["HP", "Attack", "Defense", "Sp. Atk", "Sp. Def", "Speed"];

    /// <summary>Where the Pokémon's own ground ends.</summary>
    public static float Split(SlantPage h) => 196 + MathF.Round((h.Height - TouchPage.Tall) * 0.45f);

    /// <summary>What is done with it, under the right thumb.</summary>
    public static DialPoint[] Act(SlantPage h) => [new(h.Width - 76, h.Height - 61, 2), new(h.Width + 4, h.Height - 61), new(h.Width + 4, h.Height - 6), new(h.Width - 94, h.Height - 6, 2)];

    /// <summary>Its picture as the Bank shows it, or null while it is on its way.</summary>
    public static SKBitmap? Front(ISpriteService sprites, BankMonCard.Shown shown, Action ready, out bool shiny)
    {
        var look = shown.Summary?.Look ?? shown.Entry.Info.Look;
        var (game, wears) = BankMonCard.Wears(shown, look, null);
        shiny = wears.Shiny;
        SKBitmap? sprite = null;
        if (game is not null && !sprites.TryGetVersionSprite(game, wears, ready, out sprite)) return null;
        if (sprite is not null) return sprite;
        if (!sprites.TryGetShowdownFront(look, ready, out sprite)) return null;
        sprite ??= sprites.GetSprite(look);
        if (sprite is null) sprites.Warm(look, ready);
        return sprite;
    }

    /// <summary>A picture as large as its place takes it, whole screen pixels to its own, its feet at a height.</summary>
    /// <returns>Where its top right corner is.</returns>
    public static SKPoint Stand(TouchArt a, SKBitmap sprite, float x, float foot, float wide, float tall, SKPaint? shade = null, float most = 6)
    {
        var from = ChipArt.Bounds(sprite);
        var u = a.P.Unit;
        var fit = MathF.Min(wide / from.Width, tall / from.Height) * u;
        var step = MathF.Min(fit >= 1 ? MathF.Floor(fit) : fit, MathF.Round(most * u / 3)) * 3 / u;
        a.A.Picture(SpriteImages.Of(sprite), from, x, foot, step, standing: true, shade);
        return new(x + from.Width * step / 6, foot - from.Height * step / 3);
    }

    /// <param name="cry">Null: it has none.</param>
    public void Paint(TouchArt a, SlantPage h, BankMonCard.Shown shown, int tab, Action<int> turn, Action? cry, bool crying)
    {
        var split = Split(h);
        a.Layer("file", (shown.Entry.Id, shown.Entry.Info, shown.Summary, tab, cry is null, crying), b =>
        {
            Head(b, h, shown, split);
            if (cry is not null)
            {
                DialPoint[] shape = [new(h.Width - 50, 4, 2), new(h.Width + 4, 4), new(h.Width + 4, 46), new(h.Width - 64, 46, 2)];
                b.A.Plate(shape, crying ? DialPlate.Gloss : DialPlate.Cold);
                SaveDial.Icon(b.A, "art_cry", h.Width - 27, 25, crying ? DialTone.Current.Ink : DialTone.Current.ColdInk, 1);
                b.Hit(shape, cry);
            }
            for (var i = 0; i < Pages.Length; i++)
            {
                var to = i;
                var shape = SlantPage.Quad(y => h.E(y, 10 + to * 60), y => h.E(y, 67 + to * 60), split - 1, split + 41);
                b.Button(shape, Pages[i], null, () => turn(to), i == tab ? TouchLook.Lit : TouchLook.Cold);
            }
            b.A.Plate(SlantPage.Quad(y => h.E(y), _ => h.Width + 2, split + 43, split + 44, 0), DialPlate.Flat(SlantArt.Edge));
            if (shown.Summary is not { } s) return;
            switch (tab)
            {
                case 0: Info(b, h, shown, s, split + 50); break;
                case 1: Stats(b, h, s, split + 50); break;
                default: Moves(b, h, s, split + 50); break;
            }
        }, new(h.E(h.Height) - 4, 0, h.Width + 1, h.Height));
    }

    private void Head(TouchArt b, SlantPage h, BankMonCard.Shown shown, float split)
    {
        var (t, d) = (DialTone.Current, b.A);
        var (info, s) = (shown.Entry.Info, shown.Summary);
        var egg = s?.IsEgg == true;
        float X(float y, float k = 12) => h.E(y, k);
        d.Plate(SlantPage.Quad(y => h.E(y), _ => h.Width + 2, -2, split, 0), DialPlate.Flat(SlantArt.High));
        IReadOnlyList<int> types = egg || s is null ? [] : s.Types;
        d.Canvas.Save();
        using (var sight = DialArt.Path(SlantPage.Quad(y => h.E(y), _ => h.Width + 2, -2, split, 0))) d.Canvas.ClipPath(sight);
        d.HeadBeamsOf(y => h.E(y), -2, split, [.. types.Where(TypeFacts.IsValid).Select(x => InfoKit.TypeColor(x).ToSKColor())], DialArt.AtRest);
        d.Canvas.Restore();
        var cx = h.Width - 118;
        if (egg) EggSprite.Draw(d.Canvas, SKRect.Create(cx - 40, split - 100, 80, 93));
        else if (Front(sprites, shown, b.Board.Arrived, out var shiny) is { } front)
        {
            var corner = Stand(b, front, cx, split - 6, 196, split - 52);
            if (shiny) d.Glyph(DialArt.Star, MathF.Min(corner.X + 4, h.Width - 12), MathF.Max(58, corner.Y + 4), Pksm.ShinyGold);
        }
        else b.Board.Waits();
        if (!egg && info.Species > 0)
        {
            var form = s?.FormName ?? "";
            var own = BankFilter.IsDefaultNamed(info.Nickname, shown.SpeciesName);
            var species = own ? form.Length > 0 ? $" {form}" : "" : form.Length > 0 ? $" {shown.SpeciesName} ({form})" : $" {shown.SpeciesName}";
            d.Text(ChipArt.Fit($"No. {info.Species:000}{species}", h.Width - 70 - X(20)), X(20), 20, t.Value, shade: t.Shade);
            if (DexFacts.Default.Genus(info.Species) is { } genus) d.Text(genus, X(36), 36, TouchArt.Soft, shade: t.Shade);
            var x = X(56);
            foreach (var type in types.Where(TypeFacts.IsValid).Take(2)) x = d.TypeTag(type, x, 48) + 4;
        }
        if (s?.Legal is { } legal) b.Verdict(X(86), 72, legal, null, 30);
        var (name, size) = TouchArt.Sized(egg ? "Egg" : info.Nickname, h.Width - 16 - X(split - 50));
        d.Text(name, X(split - 50), split - 50, t.Rim, size, shade: t.Shade);
        var level = $"Lv. {s?.Level ?? info.Level}";
        d.Text(level, X(split - 22), split - 22, t.Rim, 24, shade: t.Shade);
        if (!egg && s?.Gender is 0 or 1) SymbolArt.Draw(d.Canvas, s!.Gender == 1 ? '♀' : '♂', X(split - 22) + ChipArt.Measure(level, 24) + 12, split - 22, 14, s.Gender == 1 ? Pksm.Female : Pksm.SignalBlue);
    }

    private static void Info(TouchArt b, SlantPage h, BankMonCard.Shown shown, MonSummary s, float top)
    {
        var t = DialTone.Current;
        List<(string, string)> facts = [("Box", $"{shown.Entry.Box + 1:00}, row {shown.Entry.Slot / 6 + 1}")];
        void Add(string name, string? value) { if (!string.IsNullOrEmpty(value)) facts.Add((name, value)); }
        var id = s.Met?.Ids.TidText ?? (s.TrainerId is { } tid ? $"{tid:00000}" : "");
        Add("Trainer", id.Length > 0 && s.OriginalTrainer.Length > 0 ? $"{s.OriginalTrainer}, {id}" : s.OriginalTrainer);
        Add("Nature", s.NatureName);
        Add("Ability", s.AbilityName);
        if (s.HeldItem > 0) Add("Item", s.HeldItemName);
        Add("Ball", s.BallName);
        Add("From", BankMonCard.GameOf(shown.Entry.Info));
        var pitch = MathF.Min(21, (h.Foot - top) / facts.Count);
        for (var i = 0; i < facts.Count; i++)
        {
            var y = top + pitch * (i + 0.5f);
            b.A.Text(facts[i].Item1, h.E(y, 14), y, t.Label);
            b.A.Text(ChipArt.Fit(facts[i].Item2, Limit(h, y) - h.E(y, 66)), h.E(y, 66), y, t.Value);
        }
    }

    /// <summary>What is said ends clear of the plate at the foot.</summary>
    private static float Limit(SlantPage h, float y) => y > h.Height - 70 ? h.Width - 102 : h.Width - 12;

    private static void Stats(TouchArt b, SlantPage h, MonSummary s, float top)
    {
        if (s.Stats.Count < 6) return;
        var t = DialTone.Current;
        var known = s.EVs.Count >= 6 && s.IVs.Count >= 6;
        var pitch = MathF.Min(21, (h.Foot - top) / 6);
        var most = MathF.Max(1, s.Stats.Take(6).Max());
        for (var i = 0; i < 6; i++)
        {
            var y = top + pitch * (i + 0.5f);
            var way = s.NatureUp == s.NatureDown ? 0 : s.NatureUp == i ? 1 : s.NatureDown == i ? -1 : 0;
            var x = h.E(y, 14);
            b.A.Text(StatNames[i], x, y, way > 0 ? t.Best : way < 0 ? TouchArt.DangerInk : t.Label);
            b.A.Text(s.Stats[i].ToString(CultureInfo.InvariantCulture), x + 74, y, t.Value, align: SKTextAlign.Right);
            var room = h.Width - 198 - (x + 82);
            b.A.Rect(x + 82, y - 3, x + 82 + room, y + 3, t.Page);
            b.A.Rect(x + 82, y - 3, x + 82 + MathF.Round(room * s.Stats[i] / most), y + 3, way > 0 ? t.Best : t.GlossTop);
            if (known) b.A.Text($"{(s.ClassicTraining ? "DV" : "IV")} {s.IVs[i]}  {(s.ClassicTraining ? "Exp" : "EV")} {s.EVs[i]}", h.Width - 190, y, TouchArt.Soft);
        }
    }

    private static void Moves(TouchArt b, SlantPage h, MonSummary s, float top)
    {
        var t = DialTone.Current;
        var pitch = MathF.Min(30, (h.Foot - top) / 4);
        for (var i = 0; i < 4; i++)
        {
            if (i >= s.Moves.Count || s.Moves[i] is not { Id: > 0 } move) continue;
            var y = top + pitch * (i + 0.5f);
            var x = b.A.TypeTag(move.Type, h.E(y, 14), y - 7);
            var end = Limit(h, y);
            b.A.Text($"PP {move.PP}/{move.MaxPP}", end, y, TouchArt.Soft, align: SKTextAlign.Right);
            b.A.Text(ChipArt.Fit(move.Name, end - 62 - h.E(y, 76)), MathF.Max(x + 8, h.E(y, 76)), y, t.Value);
        }
    }
}
