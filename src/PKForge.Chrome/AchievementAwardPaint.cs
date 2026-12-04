using PKForge.Domain.Achievements;
using SkiaSharp;
using static PKForge.Chrome.PaintKit;

namespace PKForge.Chrome;

/// <summary>One award to draw: its words, its tier, the item on its badge (trimmed) and its reward's tag.</summary>
/// <param name="Tag">The reward's name under the banner, or null.</param>
/// <param name="TagScheme">The colour scheme the reward gives, shown as a swatch on the tag, or null.</param>
/// <param name="TagArt">That scheme's scene, when it has one.</param>
public sealed record AchievementAward(
    AchievementTier Tier, string Caption, string Title, SKImage? Icon, string? Tag = null, ColorTheme? TagScheme = null, SKImage? TagArt = null);

/// <summary>
/// The award shown when an achievement is earned: its badge turns over like a coin, a banner in
/// the theme's colour unrolls from behind it with the title, and what it unlocked hangs under it
/// on a tag. Flat colours and whole art pixels, frame by frame at <see cref="FramesPerSecond"/>;
/// it leaves by the same way, faster.
/// </summary>
public static class AchievementAwardPaint
{
    public const int FramesPerSecond = 30;

    /// <summary>From this frame on, nothing moves until it leaves.</summary>
    public const int Settled = 30;

    /// <summary>How many frames leaving takes: the entrance run backwards, three frames at a time.</summary>
    public const int ExitFrames = Settled / ExitSpeed;

    /// <summary>The height it draws in, in art pixels.</summary>
    public const int ArtHeight = 46;

    private const int ExitSpeed = 3;
    private const float Badge = 30f;
    private const float Top = 7f;

    // The coin's width on each frame of its turn (art pixels), a little past its size before it settles.
    private static readonly int[] Turn = [2, 6, 12, 20, 30, 34, 30];
    // How much of the banner is out, in percent, from frame 9.
    private static readonly int[] Unroll = [0, 10, 26, 48, 74, 100];
    private static readonly int[] TagDrop = [-6, -2, 0];
    private static readonly (float X, float Y, int Start)[] Sparks = [(-17, -12, 7), (16, -14, 9), (-15, 13, 11), (18, 10, 8), (0, -18, 12)];
    private static readonly int[] SparkLife = [0, 1, 2, 1, 0];

    /// <summary>The frame to draw while leaving: <paramref name="leaving"/> frames after it started to go.</summary>
    public static int ExitFrame(int leaving) => Math.Max(0, Settled - leaving * ExitSpeed);

    /// <summary>The colours of an award in the current theme; every text reads at 4.5:1 or better.</summary>
    public static (SKColor Banner, SKColor Title, SKColor Caption) Inks(AchievementTier tier)
    {
        var white = T.Id == "lcd" ? T.Well : SKColors.White;
        var banner = PassportInk.Legible(T.Id == "lcd" ? T.Void : PassportInk.Current.Cover, white, 6.0);
        var caption = AchievementBadge.Light(tier);
        if (T.Id == "lcd") caption = white;
        for (var i = 0; i < 20 && PassportInk.Contrast(caption, banner) < 4.5; i++) caption = PassportInk.Mix(caption, white, 0.15f);
        return (banner, white, caption);
    }

    /// <summary>Draws frame <paramref name="frame"/> of the award, <paramref name="step"/> device pixels to an art pixel.</summary>
    public static void Paint(SKCanvas c, SKImageInfo info, AchievementAward award, int frame, int step, SKTypeface face)
    {
        c.Clear(SKColors.Transparent);
        if (frame <= 0) return;
        step = Math.Max(1, step);
        var wa = MathF.Floor(info.Width / (float)step);
        using var small = new SKFont(face, Size(step, 6));
        using var big = new SKFont(face, Size(step, 8));
        var (fill, titleInk, captionInk) = Inks(award.Tier);
        var metal = AchievementBadge.Metal(award.Tier);
        var paper = PassportInk.Current;

        c.Save();
        c.Translate(MathF.Floor((info.Width - wa * step) / 2f), 0);
        c.Scale(step);

        var room = MathF.Max(60f, wa - Badge - 16f);
        var title = Fitted(award.Title, big, room - 14f);
        var banner = MathF.Min(room, MathF.Ceiling(MathF.Max(92f, MathF.Max(big.MeasureFallback(title), small.MeasureFallback(award.Caption)) + 14f)));
        var left = MathF.Round((wa - (Badge + banner - 6f)) / 2f);
        var cx = left + Badge / 2f;
        var cy = Top + Badge / 2f;

        var unrolled = frame < 9 ? 0f : MathF.Round(banner * Unroll[Math.Min(frame - 9, Unroll.Length - 1)] / 100f);
        if (unrolled > 0)
        {
            var r = new SKRect(cx, Top + 4f, cx + Badge / 2f + unrolled - 6f, Top + 26f);
            var x = cx + Badge / 2f + 5f;
            if (award.Tag is { } tag && frame >= 24)
                Tag(c, tag, award, x - 2f, r.Bottom + 1f + TagDrop[Math.Min(frame - 24, TagDrop.Length - 1)], r.Bottom, wa, small, paper);
            Fill(c, new SKRect(r.Left, r.Bottom, r.Right + 1f, r.Bottom + 1f), T.Void);
            Fill(c, r, AchievementBadge.InkOnMetal);
            Fill(c, new SKRect(r.Left, r.Top + 1f, r.Right - 1f, r.Bottom - 1f), fill);
            Fill(c, new SKRect(r.Left, r.Top + 1f, r.Right - 1f, r.Top + 2f), metal);
            Fill(c, new SKRect(r.Left, r.Bottom - 2f, r.Right - 1f, r.Bottom - 1f), metal);
            if (frame >= 15)
            {
                Text(c, Typed(award.Caption, (frame - 15) * 5), x, r.Top + 6f, small, captionInk, room);
                Text(c, Typed(title, (frame - 16) * 3), x, r.Top + 14.5f, big, titleInk, room);
            }
        }

        Coin(c, award, frame, cx, cy, step, metal);

        foreach (var spark in Sparks)
        {
            var k = (frame - spark.Start) / 2;
            if (frame < spark.Start || k >= SparkLife.Length) continue;
            Spark(c, cx + spark.X, cy + spark.Y, SparkLife[k], k == 2 ? SKColors.White : AchievementBadge.Accent(award.Tier));
        }
        c.Restore();
    }

    private static float Size(int step, int units) => 12f * Math.Max(1, (int)MathF.Round(step * units / 12f)) / step;

    private static string Typed(string text, int letters) => text[..Math.Clamp(letters, 0, text.Length)];

    /// <summary>The badge, turning: a coin's edge while it is thin, then its face growing to full width.</summary>
    private static void Coin(SKCanvas c, AchievementAward award, int frame, float cx, float cy, int step, SKColor metal)
    {
        var face = SKRect.Create(cx - Badge / 2f, cy - Badge / 2f, Badge, Badge);
        if (frame > Turn.Length)
        {
            AchievementBadge.Draw(c, face, award.Icon, award.Tier, BadgeLook.Earned, SKColors.Black);
            return;
        }
        var width = Turn[frame - 1];
        if (width < 14)
        {
            Fill(c, new SKRect(cx - width / 2f - 1f, cy - 13f, cx + width / 2f + 1f, cy + 13f), AchievementBadge.InkOnMetal);
            Fill(c, new SKRect(cx - width / 2f, cy - 12f, cx + width / 2f, cy + 12f), metal);
            return;
        }
        // The badge scales in whole steps only: the turn squeezes a picture of it instead.
        using var picture = new SKBitmap((int)Badge * step, (int)Badge * step);
        using (var canvas = new SKCanvas(picture))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.Scale(step);
            AchievementBadge.Draw(canvas, new SKRect(0, 0, Badge, Badge), award.Icon, award.Tier, BadgeLook.Earned, SKColors.Black);
        }
        using var image = SKImage.FromBitmap(picture);
        c.DrawImage(image, new SKRect(cx - width / 2f, face.Top, cx + width / 2f, face.Bottom), new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
    }

    /// <summary>The reward's tag, sliding out from under the banner: the scheme's swatch and its name.</summary>
    private static void Tag(SKCanvas c, string words, AchievementAward award, float x, float y, float under, float wide, SKFont font, PassportInk ink)
    {
        var swatch = award.TagScheme is null ? 0f : 22f;
        var text = Fitted(words, font, wide - x - swatch - 12f);
        var r = SKRect.Create(x, y, MathF.Ceiling(font.MeasureFallback(text)) + swatch + 8f, 11f);
        c.Save();
        c.ClipRect(new SKRect(0, under, wide, ArtHeight));
        Fill(c, r, AchievementBadge.InkOnMetal);
        Fill(c, SKRect.Inflate(r, -1f, -1f), ink.Paper);
        if (award.TagScheme is { } scheme)
        {
            var chip = SKRect.Create(r.Left + 1f, r.Top + 1f, 20f, 9f);
            if (award.TagArt is { } art)
            {
                // The middle of the scene, at the chip's proportions.
                var height = MathF.Min(art.Height, art.Width * chip.Height / chip.Width);
                c.DrawImage(art, SKRect.Create(0, (art.Height - height) / 2f, art.Width, height), chip, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), null);
            }
            else
            {
                SKColor[] colors = [scheme.Deck, scheme.Blue, scheme.Cyan, scheme.InkSoft];
                for (var i = 0; i < colors.Length; i++) Fill(c, SKRect.Create(chip.Left + i * 5f, chip.Top, 5f, chip.Height), colors[i]);
            }
            Fill(c, SKRect.Create(chip.Right, chip.Top, 1f, chip.Height), AchievementBadge.InkOnMetal);
        }
        Text(c, text, r.Left + swatch + 4f, r.MidY, font, ink.Ink, wide);
        c.Restore();
    }

    private static void Spark(SKCanvas c, float x, float y, int size, SKColor color)
    {
        Fill(c, SKRect.Create(x, y, 1f, 1f), color);
        if (size < 1) return;
        Fill(c, SKRect.Create(x - size, y, size * 2f + 1f, 1f), color);
        Fill(c, SKRect.Create(x, y - size, 1f, size * 2f + 1f), color);
    }

    private static void Fill(SKCanvas c, SKRect r, SKColor color)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = false };
        c.DrawRect(r, paint);
    }
}
