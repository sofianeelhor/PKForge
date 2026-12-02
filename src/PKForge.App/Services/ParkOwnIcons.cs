using System.Security.Cryptography;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Services;

/// <summary>
/// Poképark residents drawn with their own game's box icon (<see cref="ParkPokemon.Icon"/>): a ROM
/// hack's fakemon, which PMD's sprites (drawn by national species) would show as whatever species
/// its id maps to. The icon stands on the ground and hops a pixel as it moves, as box icons do;
/// it is its own portrait. Gen 3 icons face left, so it is mirrored while facing right. Kept by
/// resident id, registered whenever the roster is read. Any thread.
/// </summary>
internal static class ParkOwnIcons
{
    // Two cells side by side, 32×33: resting (one pixel down) and the hop (one pixel up).
    private const int Size = 32;
    private const int CellHeight = Size + 1;

    /// <param name="Mirrored">The same sheet flipped left to right, for facing right.</param>
    private sealed record Icon(SKBitmap Sheet, SKBitmap Mirrored, SKBitmap Portrait, SKRect Bounds, SKPoint Feet, string Key)
    {
        public SKBitmap SheetFacing(int direction) => FacesRight(direction) ? Mirrored : Sheet;
        public SKRect BoundsFacing(int direction) => FacesRight(direction) ? new(-Bounds.Right, Bounds.Top, -Bounds.Left, Bounds.Bottom) : Bounds;
        public SKPoint FeetFacing(int direction) => FacesRight(direction) ? new(-Feet.X, Feet.Y) : Feet;
    }

    /// <summary>South-east, east and north-east, in PMD's direction order (0 south, then SE, E, NE, N, NW, W, SW).</summary>
    private static bool FacesRight(int direction) => (((direction % 8) + 8) % 8) is 1 or 2 or 3;

    private static readonly Lock Gate = new();
    private static readonly Dictionary<string, Icon> ById = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Icon> ByPng = new(StringComparer.Ordinal);

    /// <summary>Takes in the icons of <paramref name="residents"/> (those without one are left as they were).</summary>
    public static void Register(IEnumerable<ParkPokemon> residents)
    {
        foreach (var mon in residents)
        {
            if (mon.Icon is not { Length: > 0 } png) continue;
            var hash = Convert.ToHexString(SHA1.HashData(png))[..12];
            lock (Gate)
            {
                if (ById.TryGetValue(mon.Id, out var known) && known.Key == hash) continue;
                if (!ByPng.TryGetValue(hash, out var icon))
                {
                    if (Build(png, hash) is not { } built) continue;
                    ByPng[hash] = icon = built;
                }
                ById[mon.Id] = icon;
            }
        }
    }

    /// <summary>A file-safe key for the resident's icon (residents of one hack species share it), or null.</summary>
    public static string? Key(string? residentId) => Find(residentId)?.Key is { } key ? "rom-" + key : null;

    /// <summary>The icon as a portrait, or null when the resident has none.</summary>
    public static SKBitmap? Portrait(string? residentId) => Find(residentId)?.Portrait;

    /// <summary>The frame for a pose and <paramref name="direction"/>: resting, or hopping while it
    /// moves; null when the resident has none.</summary>
    public static ParkSpriteFrame? Frame(string? residentId, ParkPose pose, int direction, long elapsedMs)
    {
        if (Find(residentId) is not { } icon) return null;
        var period = PeriodOf(pose);
        var cell = period == 0 ? 0 : (int)(Math.Max(0, elapsedMs) / period % 2);
        return new(icon.SheetFacing(direction), SKRect.Create(cell * Size, 0, Size, CellHeight), icon.BoundsFacing(direction), icon.FeetFacing(direction));
    }

    /// <summary>The pose as an animation (for the living park widget), or null when the resident has none.</summary>
    public static ParkSpriteClip? Clip(string? residentId, ParkPose pose, int direction)
    {
        if (Find(residentId) is not { } icon) return null;
        var period = PeriodOf(pose);
        SKRectI Cell(int i) => SKRectI.Create(i * Size, 0, Size, CellHeight);
        var (sheet, feet) = (icon.SheetFacing(direction), icon.FeetFacing(direction));
        return period == 0
            ? new(sheet, [Cell(0)], [feet], [1000], false)
            : new(sheet, [Cell(0), Cell(1)], [feet, feet], [period, period], false);
    }

    /// <summary>How long each of the two cells shows: quick while walking, slower while doing
    /// something, still while resting.</summary>
    private static int PeriodOf(ParkPose pose) => pose switch
    {
        ParkPose.Sleep or ParkPose.Sit or ParkPose.Lie => 0,
        ParkPose.Walk or ParkPose.Hop or ParkPose.Dance or ParkPose.Spin or ParkPose.Charge or ParkPose.Fly => 180,
        _ => 420,
    };

    private static Icon? Find(string? residentId)
    {
        if (residentId is null) return null;
        lock (Gate) return ById.GetValueOrDefault(residentId);
    }

    private static Icon? Build(byte[] png, string key)
    {
        using var decoded = SKBitmap.Decode(png);
        if (decoded is null) return null;
        var portrait = new SKBitmap(Size, Size, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(portrait))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.DrawBitmap(decoded, 0, 0);
        }
        var sheet = SheetOf(decoded, mirrored: false);
        var mirroredSheet = SheetOf(decoded, mirrored: true);
        // The opaque pixels, for the feet (the bottom middle) and the head.
        int left = Size, top = Size, right = -1, bottom = -1;
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
            {
                if (portrait.GetPixel(x, y).Alpha == 0) continue;
                left = Math.Min(left, x); right = Math.Max(right, x);
                top = Math.Min(top, y); bottom = Math.Max(bottom, y);
            }
        if (right < 0) { left = top = 0; right = bottom = Size - 1; }
        // Relative to the cell's middle, in the resting cell (one pixel down).
        const float middleX = Size / 2f, middleY = CellHeight / 2f;
        var bounds = new SKRect(left - middleX, top + 1 - middleY, right + 1 - middleX, bottom + 2 - middleY);
        var feet = new SKPoint((left + right + 1) / 2f - middleX, bottom + 2 - middleY);
        return new Icon(sheet, mirroredSheet, portrait, bounds, feet, key);
    }

    /// <summary>The two cells (resting one pixel down, the hop), each flipped within its cell when <paramref name="mirrored"/>.</summary>
    private static SKBitmap SheetOf(SKBitmap icon, bool mirrored)
    {
        var sheet = new SKBitmap(Size * 2, CellHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(sheet);
        canvas.Clear(SKColors.Transparent);
        foreach (var (cell, y) in new[] { (0, 1), (1, 0) })
        {
            canvas.Save();
            if (mirrored)
            {
                canvas.Translate((cell + 1) * Size, y);
                canvas.Scale(-1, 1);
            }
            else canvas.Translate(cell * Size, y);
            canvas.DrawBitmap(icon, 0, 0);
            canvas.Restore();
        }
        return sheet;
    }
}
