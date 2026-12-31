using Microsoft.Extensions.Options;
using Nexora.Document.Application;
using SkiaSharp;

namespace Nexora.Document.Infrastructure.Storage;

/// <summary>
/// Thumbnails with SkiaSharp. The dimensions are read from the header before anything is decoded; the result is a new JPEG on white,
/// turned upright by the EXIF orientation, so no metadata of the original (location, camera) is kept.
/// </summary>
public sealed class SkiaThumbnailMaker(IOptions<DocumentOptions> options) : IThumbnailMaker
{
    public byte[]? Create(byte[] image)
    {
        var settings = options.Value.Thumbnails;
        using var data = SKData.CreateCopy(image);
        using var codec = SKCodec.Create(data);
        if (codec is null || (long)codec.Info.Width * codec.Info.Height > settings.MaxSourcePixels)
        {
            return null;
        }

        using var source = SKBitmap.Decode(codec);
        if (source is null || source.Width == 0 || source.Height == 0)
        {
            return null;
        }

        var swapped = codec.EncodedOrigin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var scale = Math.Min(1f, (float)settings.Size / Math.Max(source.Width, source.Height));
        var width = Math.Max(1, (int)MathF.Round(source.Width * scale));
        var height = Math.Max(1, (int)MathF.Round(source.Height * scale));
        using var surface = SKSurface.Create(new SKImageInfo(swapped ? height : width, swapped ? width : height));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        canvas.Concat(Upright(codec.EncodedOrigin, width, height));
        using var picture = SKImage.FromBitmap(source);
        canvas.DrawImage(picture, new SKRect(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var result = surface.Snapshot();
        using var encoded = result.Encode(SKEncodedImageFormat.Jpeg, settings.Quality);
        return encoded?.ToArray();
    }

    /// <summary>Maps the stored picture (width x height) to its upright position.</summary>
    private static SKMatrix Upright(SKEncodedOrigin origin, float width, float height) => origin switch
    {
        SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, width, 0, 1, 0, 0, 0, 1),
        SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, width, 0, -1, height, 0, 0, 1),
        SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, height, 0, 0, 1),
        SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightTop => new SKMatrix(0, -1, height, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, height, -1, 0, width, 0, 0, 1),
        SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, width, 0, 0, 1),
        _ => SKMatrix.Identity,
    };
}
