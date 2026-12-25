using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PKForge.App.Views;

/// <summary>
/// The lower screen of a creation: the species' card, its Pokémon turning from light to itself in
/// step with the page above; then its own page, written line by line as each thing is decided.
/// </summary>
/// <param name="fresh">Nothing stood here before: the card comes in.</param>
/// <param name="bank">The Bank's own page, which rises over the card once its stats are known.</param>
internal sealed class BirthLower(Birth it, ISpriteService sprites, bool fresh, ILowerPage? bank = null) : ILowerPage
{
    private readonly DexEntryView _species = new(sprites);
    private readonly LowerMonView _file = new(sprites);
    private readonly ChipLayer _card = new(), _page = new();
    private object? _seen;
    private float? _opened;
    private bool _told;

    public event Action? Changed;

    public void Touch(SKTouchEventArgs args) => args.Handled = true;

    public void Free()
    {
        _card.Free();
        _page.Free();
        if (bank is not null && _told) bank.Changed -= Raise;
        _told = false;
    }

    private void Raise() => Changed?.Invoke();

    /// <summary>How far its own page has come over the card.</summary>
    private float Open(float tick)
    {
        if (it.Made is null || tick < (bank is null ? it.Time.Locks[0] : it.Time.LockOf(BirthChoice.Ivs) ?? it.Time.Full)) return 0;
        var since = tick - (_opened ??= tick);
        return bank is null ? Math.Clamp((since + 1) / 6, 0, 1) : 1 - MathF.Pow(1 - Math.Clamp((since + 1) / 8, 0, 1), 3);
    }

    /// <summary>The page above has painted a moment.</summary>
    public void Follow()
    {
        var tick = it.Tick;
        var m = it.Time.At(tick);
        var open = Open(tick);
        if (bank is not null && !_told) { bank.Changed += Raise; _told = true; }
        var still = m.Real >= 1 || m.Going >= 1;
        var now = (m.Decided, open, still ? 0 : (int)tick / 2, it.Made, it.Pending, fresh && tick < 9 ? tick : 0, tick >= it.Time.Full);
        if (now.Equals(_seen)) return;
        _seen = now;
        Changed?.Invoke();
    }

    public void Paint(SKCanvas canvas, SKImageInfo info)
    {
        var tick = it.Tick;
        var m = it.Time.At(tick);
        var open = Open(tick);
        var page = ChipPage.Lower(info);
        var full = new SKRectI(0, 0, info.Width, info.Height);
        if (bank is not null && open >= 1) { bank.Paint(canvas, info); return; }

        void Lay(ChipLayer layer, object key, float alpha, Action<SKCanvas> paint)
        {
            if (alpha <= 0) return;
            using var ink = alpha < 1 ? new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * alpha)) } : null;
            layer.Draw(canvas, info, page, full, key, a =>
            {
                a.Canvas.ResetMatrix();
                paint(a.Canvas);
            }, ink);
        }
        var come = fresh ? Math.Clamp((tick - 2) / 6, 0, 1) : 1;
        Lay(_card, 0, come * (bank is null ? 1 - open : 1), c => _species.PaintCard(c, info, it.Look.Species));
        if (bank is null && it.Made is { } made)
        {
            bool Knows(BirthChoice? choice) => choice is { } one ? it.Knows(one, tick, one is BirthChoice.Item or BirthChoice.Moves ? BirthChoice.Ability : null) : tick >= it.Time.Full;
            Lay(_page, (m.Decided, made, it.Pending, tick >= it.Time.Full), open, c => _file.PaintBorn(c, info, made, it.Pending, Knows));
        }
        if (it.Body is { } body && m.Going < 1)
        {
            var (from, to) = (body.Placed(page, _species.Stand(info, body.Art)), body.Placed(page, _file.Stand(info, body.Art)));
            var way = bank is null ? open : 0;
            canvas.Save();
            page.Enter(canvas);
            var real = m.Decided == 0 && m.Real <= 0 && !it.Time.IsRefused ? 1 - m.Light : m.Real;
            if (come >= 1 || tick > 4)
                body.Draw(new ChipArt(canvas, page), from.X + (to.X - from.X) * way, from.Foot + (to.Foot - from.Foot) * way, from.Step + (to.Step - from.Step) * way, real, tick, m.Going);
            canvas.Restore();
        }
        if (bank is null || open <= 0) return;
        // The Bank's page, rising from the screen's foot behind a line of light.
        var top = MathF.Round(info.Height * (1 - open));
        canvas.Save();
        canvas.ClipRect(new SKRect(0, top, info.Width, info.Height));
        bank.Paint(canvas, info);
        canvas.Restore();
        using var line = new SKPaint { Color = BirthArt.Toned(new(214, 246, 255)) };
        canvas.DrawRect(new SKRect(0, top - page.Unit, info.Width, top), line);
    }
}
