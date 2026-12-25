using System.Text;
using PKForge.Domain;
using SkiaSharp.Views.Maui.Controls;
using SkiaSharp;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;

namespace PKForge.App.Views;

/// <summary>Renders text or binary payloads as QR codes in a themed window (Showdown sets, .pk transfers).</summary>
public static class QrPopup
{
    /// <summary>A Showdown set as a QR, on the Wonder Card of <paramref name="who"/>.</summary>
    public static Task ShowAsync(Grid host, QrSubject who, string payload)
    {
        var hints = new Dictionary<EncodeHintType, object> { [EncodeHintType.MARGIN] = 0 };
        var matrix = new QRCodeWriter().encode(payload, BarcodeFormat.QR_CODE, 1, 1, hints);
        return ShowAsync(host, who, "Showdown set", matrix);
    }

    /// <summary>
    /// Renders raw binary (a PKF1 .pk transfer envelope) as a byte-mode QR. The bytes
    /// map one-to-one onto ISO-8859-1 code points - exactly the mapping ZXing-based
    /// scanners reverse back into the same bytes - and level M keeps even the densest
    /// payload (a 344-byte Legends: Arceus entity plus envelope) comfortably inside
    /// one code.
    /// </summary>
    public static Task ShowBinaryAsync(Grid host, QrSubject who, byte[] payload)
    {
        var latin1 = Encoding.Latin1.GetString(payload);
        var hints = new Dictionary<EncodeHintType, object>
        {
            [EncodeHintType.ERROR_CORRECTION] = ZXing.QrCode.Internal.ErrorCorrectionLevel.M,
            [EncodeHintType.CHARACTER_SET] = "ISO-8859-1",
            // The card draws its own white margin round the code.
            [EncodeHintType.MARGIN] = 0,
        };
        var matrix = new QRCodeWriter().encode(latin1, BarcodeFormat.QR_CODE, 1, 1, hints);
        return ShowAsync(host, who, ".pk QR", matrix);
    }

    /// <summary>The facts a Wonder Card shows: level, nature and ability where the game has them, and the game.</summary>
    public static QrSubject Subject(EntityDetail d, SKImage? art, int generation, string? game)
    {
        var data = IPlatformApplication.Current?.Services.GetService<IGameDataService>();
        string? Name(IReadOnlyList<string>? names, int id) => names is not null && id > 0 && id < names.Count && names[id].Length > 0 ? names[id] : null;
        var facts = new List<string> { $"Lv. {d.Level}" };
        if (generation >= 3)
        {
            if (data is not null && d.Nature >= 0 && d.Nature < data.NatureNames.Count) facts.Add(data.NatureNames[d.Nature]);
            if ((d.AbilityName ?? Name(data?.AbilityNames, d.Ability)) is { } ability) facts.Add(ability);
        }
        if (game is { Length: > 0 }) facts.Add(game.StartsWith("Pokémon ", StringComparison.Ordinal) ? game["Pokémon ".Length..] : game);
        var name = string.IsNullOrWhiteSpace(d.Nickname) ? d.SpeciesName : d.Nickname;
        return new QrSubject(name, art, facts);
    }

    private static Task ShowAsync(Grid host, QrSubject who, string kind, BitMatrix matrix)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // One pixel a module; the card scales it up without smoothing.
        using var bitmap = new SKBitmap(matrix.Width, matrix.Height);
        for (var y = 0; y < matrix.Height; y++)
        for (var x = 0; x < matrix.Width; x++)
            bitmap.SetPixel(x, y, matrix[x, y] ? SKColors.Black : SKColors.White);
        var code = SKImage.FromBitmap(bitmap);

        if (Services.TouchMode.On) return QrSheet.ShowAsync(host, who, kind, code);

        var canvas = new SKCanvasView { EnableTouchEvents = true };
        var finger = new FingerTracker();
        SKRect card = SKRect.Empty;
        List<(string, SKRect)> keys = [];
        Grid overlay = null!;
        PadOverlay pad = null!;
        var closed = false;
        void Close()
        {
            if (closed) return;
            closed = true;
            host.Remove(overlay);
            pad?.Dispose();
            code.Dispose();
            done.TrySetResult();
        }

        canvas.PaintSurface += PaintGuard.Wrap("QrPopup.OnPaint", (_, args) =>
        {
            args.Surface.Canvas.Clear(SKColors.Transparent);
            (card, keys) = QrCard.Paint(args.Surface.Canvas, args.Info, who, kind, code);
        });
        canvas.Touch += TouchGuard.Wrap("QrPopup.Touch", (_, args) =>
        {
            if (finger.Tap(canvas, args) is { } at && (keys.Any(k => k.Item2.Contains(at)) || !card.Contains(at))) Close();
        });
        overlay = Kit.AttachOverlay(host, new Grid { Children = { canvas } });
        pad = new PadOverlay(Close, Close);
        return done.Task;
    }
}
