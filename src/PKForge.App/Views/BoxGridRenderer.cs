using PKForge.App.Services;
using PKForge.App.Theme;
using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The save box painter (<see cref="Paint"/>, see <see cref="StoragePaint"/>), plus the
/// square-cell grid helpers and badges the other grids (Bank, Bank search, Pokédex, second
/// screen) share.
/// </summary>
public static class BoxGridRenderer
{
    public const int Columns = 6;
    public const int Rows = 5;

    // Nearest keeps the pixel art crisp when scaling up.
    // Shared with the Bank grid; UI-thread only, never mutated.
    internal static readonly SKSamplingOptions SpriteSampling = new(SKFilterMode.Nearest, SKMipmapMode.None);

    // UI-thread only; recoloured on every use, so a theme change reaches it.
    private static readonly SKPaint Sparkle = new() { IsAntialias = true };

    /// <summary>The shiny sparkle's paint on <paramref name="wallpaper"/>: the current theme's gold, bright on a dark wallpaper.</summary>
    internal static SKPaint SparklePaint(SKColor wallpaper)
    {
        Sparkle.Color = Pksm.ShinyGoldOn(wallpaper);
        return Sparkle;
    }

    /// <summary>The box's wallpaper flat, cycling through the storage palette.</summary>
    public static SKColor WallpaperAt(int boxIndex) =>
        Pksm.BoxWallpapers[((boxIndex % Pksm.BoxWallpapers.Length) + Pksm.BoxWallpapers.Length) % Pksm.BoxWallpapers.Length];

    /// <summary>The square-cell layout every grid consumer shares: paint and hit-test agree.</summary>
    public static (float Cell, float OffsetX, float OffsetY) GridMetrics(SKSize canvasSize)
    {
        var cell = Math.Min(canvasSize.Width / (float)Columns, canvasSize.Height / (float)Rows);
        return (cell, (canvasSize.Width - cell * Columns) / 2f, (canvasSize.Height - cell * Rows) / 2f);
    }

    /// <summary>The slot rect for a flat index under the shared layout.</summary>
    public static SKRect SlotRect(SKSize canvasSize, int index)
    {
        var (cell, offsetX, offsetY) = GridMetrics(canvasSize);
        var gap = cell * 0.06f;
        var col = index % Columns;
        var row = index / Columns;
        return new SKRect(
            offsetX + col * cell + gap, offsetY + row * cell + gap,
            offsetX + (col + 1) * cell - gap, offsetY + (row + 1) * cell - gap);
    }

    /// <summary>The grid's outer bounds (what the crosshair brackets frame).</summary>
    public static SKRect GridBounds(SKSize canvasSize)
    {
        var (cell, offsetX, offsetY) = GridMetrics(canvasSize);
        return new SKRect(offsetX, offsetY, offsetX + cell * Columns, offsetY + cell * Rows);
    }

    /// <summary>
    /// The save box's layout: the canvas is the well, and the cells fill it inside a side
    /// margin, wider than tall. Unit 1 is 1920×1080 design pixels.
    /// </summary>
    public readonly record struct StorageLayout(SKRect Area, float CellWidth, float CellHeight, float Unit)
    {
        public SKRect Cell(int index)
        {
            var col = index % Columns;
            var row = index / Columns;
            return new SKRect(Area.Left + col * CellWidth, Area.Top + row * CellHeight,
                Area.Left + (col + 1) * CellWidth, Area.Top + (row + 1) * CellHeight);
        }
    }

    // The well is 992×702 design pixels; its insets scale with the canvas.
    // The storage screens (a save's boxes, the Bank) split the design's width between the well
    // and the panel beside it, 992 to 820: six 124-wide cells in the middle of the well, and the
    // party's cards wide enough for their names and numbers.
    internal const float DesignWellWidth = 992f;
    private const float DesignWellHeight = 702f;

    public static StorageLayout StorageMetrics(SKSize canvasSize)
    {
        var insetX = canvasSize.Width * StoragePaint.WellInsetX / DesignWellWidth;
        var insetY = canvasSize.Height * StoragePaint.WellInsetY / DesignWellHeight;
        var area = new SKRect(insetX, insetY, canvasSize.Width - insetX, canvasSize.Height - insetY);
        var cellWidth = area.Width / Columns;
        var cellHeight = area.Height / Rows;
        var unit = Math.Min(cellWidth / StoragePaint.DesignCellWidth, cellHeight / StoragePaint.DesignCellHeight);
        return new StorageLayout(area, cellWidth, cellHeight, unit);
    }

    /// <summary>
    /// The Pokémon exactly as its slot draws it, one icon pixel per bitmap pixel (40×30, the
    /// Showdown icon's own size), for effects that work on its art pixels (the transfer portal).
    /// Null when its art is not loaded yet.
    /// </summary>
    internal static SKBitmap? Snapshot(Domain.SlotSummary slot, ISpriteService sprites, bool bdspStyle)
    {
        var unit = 1f / StoragePaint.IconScale;
        var bitmap = new SKBitmap(PortalMon.Width, PortalMon.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        bitmap.Erase(SKColors.Transparent);
        // The cell whose icon rect is the bitmap: centred, its ground line 3 design units under the icon.
        var bottom = PortalMon.Height - 3f * unit;
        var cell = new SKRect(PortalMon.Width / 2f - StoragePaint.DesignCellWidth * unit / 2, bottom - StoragePaint.DesignCellHeight * unit,
            PortalMon.Width / 2f + StoragePaint.DesignCellWidth * unit / 2, bottom);
        var drawn = false;
        using (var canvas = new SKCanvas(bitmap))
        using (var font = new SKFont { Size = 6f })
            DrawStanding(canvas, cell, unit, 0f, slot, sprites, () => { }, new Ink(font, StoragePaint.Well), bdspStyle);
        var pixels = bitmap.Pixels;
        foreach (var pixel in pixels)
            if (pixel.Alpha > 0) { drawn = true; break; }
        if (drawn) return bitmap;
        bitmap.Dispose();
        return null;
    }

    /// <summary>What the no-sprite fallback writes with: the nickname or "#species".</summary>
    private readonly record struct Ink(SKFont Font, SKColor Shadow);

    // The BDSP icons are 128 px renders drawn smaller: smooth sampling, unlike the pixel set.
    private static readonly SKSamplingOptions IconSampling = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    // The visible part of each Showdown icon, by sheet cell: a shiny's PKHeX sprite is fitted
    // to it. Found once per icon; UI thread only.
    private static readonly Dictionary<SKRectI, SKRectI> IconFootprints = [];

    /// <summary>The drawn part of an icon on the sheet, where the shiny art takes its size from.</summary>
    internal static SKRectI FootprintOf(SKBitmap sheet, SKRectI source)
    {
        if (!IconFootprints.TryGetValue(source, out var visible))
            IconFootprints[source] = visible = StoragePaint.OpaqueBounds(sheet, source);
        return visible;
    }

    /// <summary>
    /// Draws one Pokémon standing on the cell's ground line, <paramref name="lift"/> pixels up.
    /// Order: the BDSP add-on icon (BDSP saves), the Showdown icon (a shiny wears PKHeX's shiny
    /// art at the icon's size, or keeps the icon when no shiny art exists), then PKHeX's art for
    /// eggs and forms Showdown does not draw. While an answer is loading nothing is drawn, so no
    /// stand-in flashes first.
    /// </summary>
    private static void DrawStanding(SKCanvas canvas, SKRect cell, float unit, float lift, Domain.SlotSummary slot,
        ISpriteService sprites, Action invalidate, Ink ink, bool bdspStyle)
    {
        var look = slot.Look;
        if (bdspStyle)
        {
            if (!sprites.TryGetBdspIcon(look, invalidate, out var icon)) return;
            if (icon is not null)
            {
                // As tall as a Showdown icon: the cells are narrower than the icons, as in the games.
                var side = 30f * StoragePaint.IconScale * unit * 0.97f;
                var fit = side / Math.Max(icon.Width, icon.Height);
                var iw = icon.Width * fit;
                var ih = icon.Height * fit;
                var bottom = cell.Bottom - lift;
                var iconImage = Services.SpriteImages.Of(icon);
                canvas.DrawImage(iconImage, new SKRect(cell.MidX - iw / 2, bottom - ih, cell.MidX + iw / 2, bottom), IconSampling);
                return;
            }
        }

        if (!slot.IsEgg)
        {
            if (!sprites.TryGetShowdownIcon(look, invalidate, out var sheet, out var source)) return;
            if (sheet is not null)
            {
                if (slot.IsShiny)
                {
                    if (!sprites.TryGetShinySprite(look, invalidate, out var shiny)) return;
                    if (shiny is not null)
                    {
                        var visible = FootprintOf(sheet, source);
                        var scale = StoragePaint.IconScale * unit;
                        var footprint = new SKSize(visible.Width * scale, visible.Height * scale);
                        var shinyImage = Services.SpriteImages.Of(shiny);
                        canvas.DrawImage(shinyImage,
                            StoragePaint.FootprintRect(cell, new SKSizeI(shiny.Width, shiny.Height), footprint, lift, unit), SpriteSampling);
                        return;
                    }
                }
                var sheetImage = Services.SpriteImages.Of(sheet);
                canvas.DrawImage(sheetImage, SKRect.Create(source.Left, source.Top, source.Width, source.Height),
                    StoragePaint.IconRect(cell, unit, lift), SpriteSampling, null);
                return;
            }
        }

        var bitmap = sprites.GetSprite(look);
        if (bitmap is null)
        {
            // invalidate is expected to be a coalescing, thread-safe repaint request.
            sprites.Warm(look, invalidate);
            PksmPaint.CenterText(canvas, slot.Nickname ?? $"#{slot.Species}", cell.MidX, cell.MidY - lift,
                ink.Font, ColorTheme.Current.Bright, ink.Shadow, SKTextAlign.Center);
            return;
        }
        // PKHeX's art fits a square tile and stands on the ground line with the icons.
        var box = 30f * StoragePaint.IconScale * unit * 0.93f;
        var fitScale = Math.Min(box / bitmap.Width, box / bitmap.Height);
        var w = bitmap.Width * fitScale;
        var h = bitmap.Height * fitScale;
        var ground = cell.Bottom - 14f * unit - lift;
        var image = Services.SpriteImages.Of(bitmap);
        canvas.DrawImage(image, new SKRect(cell.MidX - w / 2, ground - h, cell.MidX + w / 2, ground), SpriteSampling);
    }

    private static SKBitmap? _lockIcon;

    /// <summary>The padlock on its gold plate, filling <paramref name="dest"/>: the release-lock
    /// badge, and the mark on a locked Bank box.</summary>
    public static void DrawPadlock(SKCanvas canvas, SKRect dest)
    {
        _lockIcon ??= SKBitmap.Decode(PksmIcons.GetPng("padlock", PksmIcons.White));
        if (_lockIcon is null) return;
        var size = dest.Width;
        using var gold = new SKPaint { Color = UiTokens.SkShinyGold, IsAntialias = true };
        canvas.DrawRoundRectPx(SKRect.Inflate(dest, size * 0.16f, size * 0.16f), size * 0.22f, size * 0.22f, gold);
        var image = Services.SpriteImages.Of(_lockIcon);
        canvas.DrawImage(image, dest, SpriteSampling);
    }

    private static SKBitmap? _itemIcon;

    /// <summary>
    /// The held-item badge, as the Gen 4-7 PC boxes show it: a small bag glyph tucked into the
    /// slot's lower-right corner (top-right is the shiny star, top-left the mark, bottom-left the
    /// legality pip). Crisp white px_item on a logo-void plate with a pale rim, so it reads on
    /// every wallpaper and over any sprite. When the release lock owns the corner, the badge
    /// sits just left of it. Shared with the Bank, Bank search and second-screen grids.
    /// </summary>
    public static void DrawHeldItemBadge(SKCanvas canvas, SKRect rect, bool besideLock = false)
    {
        _itemIcon ??= SKBitmap.Decode(PksmIcons.GetPng("item", PksmIcons.White));
        var cell = Math.Min(rect.Width, rect.Height);
        var pad = cell * 0.05f;
        // Whole device pixels so the 16-px-grid glyph stays pixel-crisp under nearest sampling.
        var size = MathF.Max(8f, MathF.Round(cell * 0.20f));
        var right = rect.Right - pad - (besideLock ? cell * 0.26f + cell * 0.10f : 0f);
        var dest = new SKRect(MathF.Round(right - size), MathF.Round(rect.Bottom - pad - size),
            MathF.Round(right), MathF.Round(rect.Bottom - pad));
        var plate = SKRect.Inflate(dest, size * 0.14f, size * 0.14f);
        var corner = size * 0.2f;
        using var rim = new SKPaint { Color = Pksm.IndigoInk.WithAlpha(0xE6), IsAntialias = true };
        using var fill = new SKPaint { Color = Pksm.LogoVoid.WithAlpha(0xE6), IsAntialias = true };
        var outer = SKRect.Inflate(plate, MathF.Max(1f, size * 0.06f), MathF.Max(1f, size * 0.06f));
        canvas.DrawRoundRectPx(outer, corner * 1.2f, corner * 1.2f, rim);
        canvas.DrawRoundRectPx(plate, corner, corner, fill);
        if (_itemIcon is null) return;
        var image = Services.SpriteImages.Of(_itemIcon);
        canvas.DrawImage(image, dest, SpriteSampling);
    }

    /// <summary>Four-point gold sparkle star for shinies - shared with the Bank grid.</summary>
    public static void DrawSparkle(SKCanvas canvas, float cx, float cy, float radius, SKPaint paint)
    {
        using var path = new SKPath();
        var waist = radius * 0.32f;
        path.MoveTo(cx, cy - radius);
        path.LineTo(cx + waist, cy - waist);
        path.LineTo(cx + radius, cy);
        path.LineTo(cx + waist, cy + waist);
        path.LineTo(cx, cy + radius);
        path.LineTo(cx - waist, cy + waist);
        path.LineTo(cx - radius, cy);
        path.LineTo(cx - waist, cy - waist);
        path.Close();
        canvas.DrawPathPx(path, paint);
    }
}
