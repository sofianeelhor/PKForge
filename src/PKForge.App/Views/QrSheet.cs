using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>A QR code for the fingers' mode: as large as the page is high, whose it is beside it.</summary>
internal sealed class QrSheet : TouchOverlay
{
    private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly QrSubject _who;
    private readonly string _kind;
    private readonly SKImage _code;

    private QrSheet(Grid host, QrSubject who, string kind, SKImage code) : base(host) => (_who, _kind, _code) = (who, kind, code);

    /// <param name="code">One pixel to a module; freed as it closes.</param>
    public static Task ShowAsync(Grid host, QrSubject who, string kind, SKImage code)
    {
        var sheet = new QrSheet(host, who, kind, code);
        sheet.Open();
        return sheet._done.Task;
    }

    protected override void Leave() => Close();

    protected override void Close()
    {
        if (Closed) return;
        base.Close();
        _code.Dispose();
        _done.TrySetResult();
    }

    protected override void Paint(TouchArt a)
    {
        if (Closed) return;
        var (p, t) = (a.P, DialTone.Current);
        a.Ground();
        // Every module the same whole number of screen pixels, and the white margin of four that scanners need.
        var u = p.Unit;
        var module = MathF.Max(1, MathF.Floor((p.Height - 24) * u / (_code.Width + 8)));
        var paper = module * (_code.Width + 8) / u;
        var x0 = MathF.Round((p.Width - 26 - paper) * u) / u;
        var y0 = MathF.Round((p.Height - paper) / 2 * u) / u;
        var c = a.A.Canvas;
        using (var white = new SKPaint { Color = SKColors.White }) c.DrawRect(SKRect.Create(x0, y0, paper, paper), white);
        c.DrawImage(_code, SKRect.Create(x0 + 4 * module / u, y0 + 4 * module / u, module * _code.Width / u, module * _code.Height / u), ChipArt.Nearest);

        var room = x0 - 24;
        a.Title(_kind, 62, room - 62);
        var facts = _who.Facts.Take(4).ToList();
        var foot = p.Height - 24 - facts.Count * 20;
        var (name, size) = TouchArt.Sized(_who.Name, room - 36, 36);
        a.A.Text(name, 30, foot - 22, t.Rim, size, shade: t.Shade);
        for (var i = 0; i < facts.Count; i++) a.A.Text(ChipArt.Fit(facts[i], room - 36), 31, foot + 10 + i * 20, t.ColdInk, shade: t.Shade);
        if (_who.Art is { } art)
        {
            var (top, feet) = (54f, foot - 48);
            var fit = MathF.Min((room - 60) * u / art.Width, (feet - top) * u / art.Height);
            if (fit >= 1) fit = MathF.Floor(fit);
            var (w, h) = (art.Width * fit / u, art.Height * fit / u);
            c.DrawImage(art, SKRect.Create(MathF.Round((room / 2 + 10 - w / 2) * u) / u, MathF.Round((feet - h) * u) / u, w, h), fit >= 1 ? ChipArt.Nearest : ChipArt.Soft);
        }
        a.Back(Leave);
    }
}
