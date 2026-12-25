using PKForge.Domain;
using SkiaSharp;
using static PKForge.App.Views.GiftInk;

namespace PKForge.App.Views;

/// <summary>The lower screen: who the gift is, its base stats, everything its card fixes and its moves in full.</summary>
internal sealed partial class MysteryGiftPage
{
    private readonly GiftCloth _lowerCloth = new();
    private string _published = "";

    /// <summary>The gift the top screen is about.</summary>
    private WonderCardEntry? Shown => Seen switch
    {
        View.Menu => _corner == 1 ? _today?.Entry : Current,
        View.Card => _open,
        View.Reception => _got,
        View.InSave => Chosen is { Empty: false } card ? EntryOf(card) : null,
        View.Numbers or View.Generations => null,
        _ => Current,
    };

    /// <summary>Sends the lower screen its picture, only when it changes.</summary>
    private void Publish()
    {
        if (_second is null || _claim is null) return;
        var e = Shown;
        // What was received is told once the ribbon has said so above.
        var where = Seen == View.Reception && _motion is null ? _gotWhere : "";
        var key = $"{e?.Gift.Id}:{e?.Title}:{where}:{(e is null ? Seen : 0)}:{GiftCloth.Ready}:{(e is not null && IsItem(e) ? GiftArt.Version : 0)}";
        if (key == _published) return;
        _published = key;
        if (e is null)
        {
            _second.GiftLower = (c, r) => Lower(c, r, Named);
            return;
        }
        BaseStats? stats = null;
        if (!IsItem(e) && e.Gift.Species > 0)
            try { stats = SourceOf(e).GetBaseStats(e.Gift.Species); }
            catch (Exception error) when (error is not OutOfMemoryException) { /* the rest of the card still shows */ }
        _second.GiftLower = (c, r) => Lower(c, r, g => PaintLower(g, e, stats, where));
    }

    private void Lower(SKCanvas c, SKRect r, Action<GiftCloth> paint)
    {
        var g = _lowerCloth;
        c.Save();
        c.Translate(r.Left, r.Top);
        g.Begin(c, r.Width, r.Height, 413);
        Ground(g, 0);
        paint(g);
        g.End();
        c.Restore();
    }

    private void PaintLower(GiftCloth g, WonderCardEntry e, BaseStats? stats, string where)
    {
        var d = e.Gift.Details ?? new EventGiftDetails();
        var colours = Colours(e);
        var right = g.W + 10;
        g.On(GiftPlane.Lean);
        float X(float v) => 214 + g.Extra / 2 + (v - 82) * GiftCloth.Slope;
        Tall(g, X, Above(g), Below(g), colours, 230);
        g.On(GiftPlane.Lean);

        const float name = 66, tall = 46;
        Band(g, -10, right, name, tall, Cloth, Seam);
        var end = g.W - 14;
        if (where.Length > 0)
        {
            GoldThread(g, -10, right, name, tall);
            end -= GiftCloth.Wide(where) + 10;
            g.Text(g.W - 14, name, where, Level, align: SKTextAlign.Right);
        }
        else
            foreach (var type in TypesOf(e).Reverse())
            {
                g.Rect(end - 54, name - 8, end, name + 8, Mix(Type(type), Dark, 0.45f));
                g.Rect(end - 53, name - 7, end - 1, name + 7, Mix(Type(type), Dark, 0.12f));
                g.Rect(end - 53, name - 7, end - 1, name - 6, Mix(Type(type), White, 0.4f));
                g.Text(end - 27, name + 0.5f, TypeFacts.Name(type), White, align: SKTextAlign.Center);
                end -= 58;
            }
        var level = IsItem(e) || d.IsEgg || e.Gift.Level <= 0 ? "" : $"Lv. {e.Gift.Level}";
        var room = end - 16 - (level.Length > 0 ? GiftCloth.Wide(level) + 10 : 0) - (e.Gift.Shiny ? 14 : 0);
        var size = GiftCloth.Wide(NameOf(e), 6) <= room ? 6 : 3;
        var x = g.Text(16, name + 1, GiftCloth.Cut(NameOf(e), room, size), GiftInk.Ink, size) + 8;
        if (e.Gift.Shiny) Star(g, x, name - 14);
        g.Text(x, name + 6, level, Level);

        if (IsItem(e))
        {
            for (var i = 0; i < Math.Min(5, d.Items.Count); i++)
            {
                var v = 142 + i * 50;
                g.On(GiftPlane.Lean);
                Band(g, -10, right, v, 40, Mix(Dyes[i % 5], Dark, 0.1f));
                var many = $"×{d.Items[i].Quantity}";
                var wide = g.W - 18 - 70 - GiftCloth.Wide(many, 6) - 10;
                var large = GiftCloth.Wide(d.Items[i].Name, 6) <= wide ? 6 : 3;
                g.Text(70, v, GiftCloth.Cut(d.Items[i].Name, wide, large), White, large);
                g.Text(g.W - 18, v, many, White, 6, SKTextAlign.Right);
                if (ItemOf(d.Items[i].Name) is { } art) g.Picture(art.Image, art.Drawn, 36, v, art.Drawn.Height > 20 ? 1 : 2);
            }
            return;
        }
        if (stats is not null) Hexagon(g, 104, 160, 47, stats);
        else Portrait(g, e, 104, 214);

        var facts = new (string Icon, string Text)[]
        {
            ("px_ability", d.FixedAbility), ("px_ball", d.BallName), ("px_item", d.HeldItemName), ("px_nature", d.FixedNature),
            ("art_card", d.OriginalTrainer.Length > 0 ? $"{d.OriginalTrainer}  {d.TrainerId}".TrimEnd() : "You"), ("px_calendar", Given(e)),
            ("art_howtoget", d.MetLocation.Length > 0 ? char.ToUpperInvariant(d.MetLocation[0]) + d.MetLocation[1..] : ""),
        }.Where(f => f.Text.Length > 0).ToArray();
        g.On(GiftPlane.Lean);
        for (var i = 0; i < facts.Length; i++)
        {
            var v = 120 + i * 18;
            g.Icon(facts[i].Icon, X(v) + 22, v, Pale);
            g.Text(X(v) + 37, v, GiftCloth.Cut(facts[i].Text, 150), White, shade: Mix(colours[0], Dark, 0.6f));
        }
        for (var i = 0; i < Math.Min(4, d.Moves.Count); i++)
        {
            var v = 263 + i * 27;
            var fact = i < d.MoveIds.Count ? DexFacts.Move(d.MoveIds[i]) : null;
            var type = Type(fact?.Type ?? 0);
            Band(g, -10, right, v, 24, Mix(type, Dark, 0.5f));
            g.Rect(12, v - 5, 22, v + 5, Mix(type, White, 0.3f));
            g.Text(30, v, GiftCloth.Cut(d.Moves[i], 134), White);
            if (fact is null) continue;
            g.Text(170, v, TypeFacts.CategoryName(TypeFacts.CategoryIn(e.Gift.Generation, fact.Category, fact.Type)), Soft);
            if (fact.Power > 0)
            {
                g.Text(268, v, $"{fact.Power}", White, align: SKTextAlign.Right);
                g.Text(274, v, "power", Soft);
            }
            if (fact.Accuracy > 0) g.Text(g.W - 16, v, $"{fact.Accuracy}%", White, align: SKTextAlign.Right);
        }
    }

    /// <summary>The base stats as a solid shape, each value at its corner.</summary>
    private static void Hexagon(GiftCloth g, float cx, float cy, float radius, BaseStats stats)
    {
        (string Name, int Value)[] values = [("HP", stats.Hp), ("Atk", stats.Atk), ("Def", stats.Def), ("Spe", stats.Spe), ("SpD", stats.SpD), ("SpA", stats.SpA)];
        SKPoint At(int i, float r) => P(cx + MathF.Sin(MathF.PI / 3 * i) * r, cy - MathF.Cos(MathF.PI / 3 * i) * r);
        SKPoint[] Shape(Func<int, float> reach) => [.. Enumerable.Range(0, 6).Select(i => At(i, reach(i)))];
        g.On(GiftPlane.Flat);
        g.Poly(Dark.WithAlpha(210), Shape(_ => radius));
        g.Poly(new SKColor(70, 34, 84), Shape(_ => radius * 0.5f));
        g.Poly(Cloth.WithAlpha(240), Shape(i => Math.Max(4, radius * Math.Min(1, values[i].Value / 160f))));
        for (var i = 0; i < 6; i++)
        {
            var p = At(i, radius + 13);
            if (i is 0 or 3)
            {
                g.Text(p.X - 3, p.Y + (i == 0 ? -4 : 5), values[i].Name, Soft, align: SKTextAlign.Right);
                g.Text(p.X + 3, p.Y + (i == 0 ? -4 : 5), $"{values[i].Value}", White);
                continue;
            }
            var x = p.X + (i < 3 ? 9 : -9);
            g.Text(x, p.Y - 6, values[i].Name, Soft, align: SKTextAlign.Center);
            g.Text(x, p.Y + 7, $"{values[i].Value}", White, align: SKTextAlign.Center);
        }
    }
}
