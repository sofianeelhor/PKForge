using PKForge.App.Services;
using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>The Day Care for two thumbs: the same two halves on the whole screen, each with its own way out in the corner a thumb has.</summary>
public sealed partial class DaycareEditor
{
    private static readonly SKColor Ink = new(8, 10, 24);
    private const float BandTall = 68;

    private readonly Grid _screen;
    private readonly View _footer;
    private TouchBoard? _board;

    private TouchBoard Board => _board ??= new(_canvas, _canvas.InvalidateSurface)
    {
        Busy = () => _busy || _closed.Task.IsCompleted,
        Swiped = TurnFacility,
    };

    /// <summary>The keys' line and the margins are for the pad.</summary>
    private void Style()
    {
        var touch = TouchMode.On;
        _footer.IsVisible = !touch;
        _screen.Padding = touch ? new Thickness(0) : new Thickness(14, 12, 14, 0);
        _screen.RowSpacing = touch ? 0 : 10;
        _board?.Drop();
        _hits = null;
        _canvas.InvalidateSurface();
    }

    private static SKColor Half(DaycareSceneSlot? slot) => slot is { Occupied: true, Tint: { } tint } ? PksmPaint.Mix(tint, new(10, 24, 96), 0.5f) : new(22, 34, 74);

    private void PaintTouch(TouchArt a, DaycareScene scene)
    {
        var (p, t) = (a.P, DialTone.Current);
        var count = Math.Min(2, scene.Slots.Count);
        // A place for one has the whole screen.
        float Seam(float y) => count < 2 ? p.Width + 60 : p.Width * (0.6075f - 0.17f * y / p.Height);
        var band = p.Height - BandTall;
        var slots = scene.Slots.Take(2).ToList();
        a.Layer("halves", (count, string.Join('/', slots.Select(s => $"{s.Occupied}{s.Name}{s.Level}{s.Experience}{s.Tint}")), slots.ElementAtOrDefault(0)?.Sprite, slots.ElementAtOrDefault(1)?.Sprite), b =>
        {
            var d = b.A;
            for (var i = 0; i < Math.Max(1, count); i++) PaintHalf(d, p, i < count ? slots[i] : null, i == 0, Seam, band);
            if (count > 1) PaintSeam(d, p, Seam);
        });
        PaintEgg(a, scene, count < 2 ? p.Width * 0.62f : null, Seam);

        var can = scene.CanEdit;
        for (var i = 0; i < count; i++)
        {
            if (!slots[i].Occupied) continue;
            var (at, who) = (i, slots[i]);
            DialPoint[] shape = i == 0 ? [new(8, band + 7, 2), new(132, band + 7, 2), new(114, p.Height - 11, 2), new(8, p.Height - 11, 2)]
                : [new(p.Width - 114, band + 7, 2), new(p.Width - 8, band + 7, 2), new(p.Width - 8, p.Height - 11, 2), new(p.Width - 132, p.Height - 11, 2)];
            // The one that was seen there as the finger came down.
            a.Button(shape, "Withdraw", null, can ? () =>
            {
                if (_busy || at >= Facility.Slots.Count || Facility.Slots[at] is not { Occupied: true } now || now.Level != who.Level || DisplayName(now) != who.Name) return;
                (_cursor, _status) = (at, "");
                _ = WithdrawAsync();
            } : null, can ? TouchLook.Cold : TouchLook.Off, 24);
        }
        if (_info.Facilities.Count > 1)
        {
            var names = _info.Facilities.Select((f, i) => _info.Facilities.Count(g => g.Name == f.Name) > 1 ? $"{f.Name} {i + 1}" : f.Name).ToList();
            var x = 60f;
            for (var i = 0; i < names.Count; i++)
            {
                var to = i;
                var wide = ChipArt.Measure(names[i], 24) + 30;
                a.Button(ToolPieces.Strip(x, x + wide - 3), names[i], null, () => TurnFacility(to - _facility), i == _facility ? TouchLook.Lit : TouchLook.Cold, 24);
                x += wide;
            }
        }
        else a.Title(scene.Facility, 72, p.Width * 0.5f);
        a.Back(() => _closed.TrySetResult());
    }

    private static void PaintHalf(ChipArt d, TouchPage p, DaycareSceneSlot? slot, bool left, Func<float, float> seam, float band)
    {
        var fill = Half(slot);
        var lite = PksmPaint.Mix(fill, SKColors.White, 0.16f);
        d.Canvas.Save();
        using var half = new SKPath();
        if (left) { half.MoveTo(-2, -2); half.LineTo(seam(-2), -2); half.LineTo(seam(p.Height + 2), p.Height + 2); half.LineTo(-2, p.Height + 2); }
        else { half.MoveTo(seam(-2), -2); half.LineTo(p.Width + 2, -2); half.LineTo(p.Width + 2, p.Height + 2); half.LineTo(seam(p.Height + 2), p.Height + 2); }
        half.Close();
        d.Canvas.ClipPath(half);
        d.Rect(-2, -2, p.Width + 2, p.Height + 2, fill);
        // Square halftone: thick toward the outer top corner, gone toward the seam.
        for (var gy = 0f; gy < p.Height; gy += 7)
            for (var gx = 0f; gx < p.Width; gx += 7)
            {
                var r = MathF.Floor((1 - MathF.Min(1, ((left ? gx : p.Width - gx) + gy * 0.9f) / 330)) * 4);
                if (r <= 0) continue;
                var (x, y) = (gx + 3 - MathF.Ceiling(r / 2), gy + 3 - MathF.Ceiling(r / 2));
                d.Rect(x, y, x + r, y + r, lite);
            }
        if (slot is { Occupied: true })
        {
            // Its level in giant figures, a shade of the half; itself over them.
            var middle = seam(104);
            d.Text(slot.Level.ToString(System.Globalization.CultureInfo.InvariantCulture), left ? MathF.Min(middle, p.Width) - 112 : middle + 98, 104, PksmPaint.Mix(fill, SKColors.White, 0.13f), 96, SKTextAlign.Center);
            if (slot.Sprite is { } sprite)
            {
                var step = MathF.Max(1, MathF.Floor(MathF.Min(7, MathF.Min(p.Width * 0.34f / sprite.Width, (band - 90) / sprite.Height) * 3)));
                var cx = MathF.Round(p.Width * (left ? 0.2225f : 0.79f));
                d.Canvas.Save();
                // The left one turns to face the egg.
                if (left) d.Canvas.Scale(-1, 1, cx, 0);
                d.Picture(sprite, new(0, 0, sprite.Width, sprite.Height), cx, band - 6, step, standing: true);
                d.Canvas.Restore();
            }
        }
        d.Rect(-2, band, p.Width + 2, p.Height + 2, Ink);
        if (slot is not null)
        {
            var x = left ? slot.Occupied ? 146 : 20 : seam(band) + 14;
            var end = left ? MathF.Min(seam(band + 17), p.Width) - 12 : p.Width - (slot.Occupied ? 138 : 12);
            if (slot.Occupied)
            {
                var (name, size) = TouchArt.Sized(slot.Name, end - x);
                d.Text(name, x, band + 17, SKColors.White, size);
                var level = $"Lv. {slot.Level}";
                d.Text(level, x, band + 42, SKColors.White);
                var more = slot.Name == slot.Species ? slot.Experience ?? "" : slot.Experience is { } exp ? $"{slot.Species}, {exp}" : slot.Species;
                d.Text(ChipArt.Fit(more, end - x - ChipArt.Measure(level) - 10 - (left ? 10 : 0)), x + ChipArt.Measure(level) + 10, band + 42, new(168, 192, 236));
            }
            else
            {
                var ink = PksmPaint.Mix(fill, SKColors.White, 0.45f);
                d.Text("Empty", x, band + 17, ink, 24);
                d.Text(ChipArt.Fit("Leave a Pokémon here in the game.", end - x), x, band + 42, ink);
            }
        }
        d.Canvas.Restore();
    }

    private static void PaintSeam(ChipArt d, TouchPage p, Func<float, float> seam)
    {
        for (var y = 0f; y < p.Height + 1; y++)
        {
            var x = seam(y);
            d.Rect(x - 4, y, x + 3, y + 1, Ink);
            d.Rect(x - 5, y, x - 3, y + 1, new(244, 248, 255));
        }
    }

    private void PaintEgg(TouchArt a, DaycareScene scene, float? alone, Func<float, float> seam)
    {
        var d = a.A;
        var y = a.P.Height * 0.4167f;
        var x = MathF.Round(alone ?? seam(y));
        foreach (var (r, color) in new[] { (46f, Ink), (43f, scene.EggReady ? SKColors.White : new(96, 134, 206)), (40f, Ink), (39f, new SKColor(14, 20, 46)) })
            d.Poly(color, new(x, y - r), new(x + r, y), new(x, y + r), new(x - r, y));
        if (scene.Egg is { } egg)
        {
            using var ghost = scene.EggReady ? null : new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(new(40, 60, 120), SKBlendMode.SrcIn) };
            d.Picture(egg, new(0, 0, egg.Width, egg.Height), x, y, 12, standing: false, ghost);
        }
        void Label(string words, float at, SKColor ink)
        {
            var middle = alone ?? seam(at);
            var half = (ChipArt.Measure(words) + 20) / 2;
            d.Poly(Ink, new(middle - half + 3, at - 9), new(middle + half + 3, at - 9), new(middle + half - 3, at + 9), new(middle - half - 3, at + 9));
            d.Text(words, middle, at, ink, align: SKTextAlign.Center);
        }
        Label(scene.EggReady ? "Egg ready" : "No egg yet", y + 58, scene.EggReady ? SKColors.White : new(160, 190, 236));
        if (scene.EggReady) Label("Collect it in the game", y + 76, new(168, 192, 236));
        // Who just left, and where to.
        if (scene.Status.Length > 0) Label(ChipArt.Fit(scene.Status, 260), y + (scene.EggReady ? 94 : 76), SKColors.White);
    }
}
