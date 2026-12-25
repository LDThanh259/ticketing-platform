using SkiaSharp;
using Ticketing.Core.Exceptions;
using Ticketing.Media.Options;
using Microsoft.Extensions.Options;

namespace Ticketing.Media.Application.Services;

/// <summary>
/// Sinh thumbnail 200×200 cho ảnh upload bằng SkiaSharp (MIT — không vướng license như
/// SixLabors.ImageSharp).
/// Decode là biên cuối trước khi bytes đi vào thư viện native, nên có ba lớp chặn:
///   1. Chỉ nhận định dạng trong whitelist (jpeg/png/webp) — khớp AllowedImageContentTypes.
///   2. Chặn theo dung lượng file trước khi đọc header.
///   3. Chặn theo số pixel (width × height) trước khi cấp phát bộ nhớ decode — chống
///      decompression bomb và ảnh poly lớn hơn khai báo.
/// Mọi trường hợp không decode được đều ném ValidationException để tầng trên trả 400.
/// </summary>
public sealed class ImageProcessingService
{
    public const int ThumbnailMaxWidth = 200;
    public const int ThumbnailMaxHeight = 200;

    /// <summary>Trần pixel mặc định khi decode (25MP — ảnh chụp hay poster đều dưới mức này).</summary>
    public const long DefaultMaxDecodePixels = 25_000_000;

    /// <summary>Trần dung lượng file ảnh mặc định trước khi decode (32MB).</summary>
    public const long DefaultMaxDecodeBytes = 32L * 1024 * 1024;

    private static readonly SKEncodedImageFormat[] AllowedFormats =
        [SKEncodedImageFormat.Jpeg, SKEncodedImageFormat.Png, SKEncodedImageFormat.Webp];

    private readonly long _maxDecodePixels;
    private readonly long _maxDecodeBytes;

    public ImageProcessingService(IOptions<MediaModuleOptions>? options = null)
    {
        var configured = options?.Value;
        _maxDecodePixels = configured?.MaxImagePixels is > 0
            ? configured.MaxImagePixels
            : DefaultMaxDecodePixels;
        _maxDecodeBytes = configured?.MaxImageBytes is > 0
            ? configured.MaxImageBytes
            : DefaultMaxDecodeBytes;
    }

    public async Task<(byte[] bytes, int? width, int? height, string contentType)> GenerateThumbnailAsync(
        Stream source,
        CancellationToken cancellationToken = default)
    {
        using var bitmap = DecodeGuarded(source, cancellationToken);

        // Giữ tỉ lệ và chỉ thu nhỏ: ảnh đã nhỏ hơn 200px thì giữ nguyên.
        var scale = Math.Min(
            Math.Min((double)ThumbnailMaxWidth / bitmap.Width, (double)ThumbnailMaxHeight / bitmap.Height),
            1.0);

        using var scaled = scale < 1.0
            ? bitmap.Resize(
                new SKImageInfo(
                    Math.Max(1, (int)Math.Round(bitmap.Width * scale)),
                    Math.Max(1, (int)Math.Round(bitmap.Height * scale))),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))
            : null;
        var output = scaled ?? bitmap;

        using var image = SKImage.FromBitmap(output);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return (data.ToArray(), output.Width, output.Height, "image/png");
    }

    /// <summary>
    /// Bản thu nhỏ theo chiều rộng (giữ tỉ lệ, không phóng to), mã hoá WebP — cho ảnh thẻ sự
    /// kiện / banner public, thay vì bắt trình duyệt tải ảnh gốc. Cùng các lớp chặn decode
    /// như thumbnail.
    /// </summary>
    public (byte[] bytes, int width, int height, string contentType) ResizeToWidth(
        Stream source,
        int maxWidth,
        int quality = 80,
        CancellationToken cancellationToken = default)
    {
        if (maxWidth <= 0) throw new ArgumentOutOfRangeException(nameof(maxWidth));
        using var bitmap = DecodeGuarded(source, cancellationToken);
        var scale = Math.Min((double)maxWidth / bitmap.Width, 1.0);
        using var scaled = scale < 1.0
            ? bitmap.Resize(
                new SKImageInfo(
                    Math.Max(1, (int)Math.Round(bitmap.Width * scale)),
                    Math.Max(1, (int)Math.Round(bitmap.Height * scale))),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))
            : null;
        var output = scaled ?? bitmap;
        using var image = SKImage.FromBitmap(output);
        using var data = image.Encode(SKEncodedImageFormat.Webp, quality)
            ?? throw new ValidationException(message: "Image could not be encoded.");
        return (data.ToArray(), output.Width, output.Height, "image/webp");
    }

    private SKBitmap DecodeGuarded(Stream source, CancellationToken cancellationToken)
    {
        if (!source.CanSeek)
        {
            throw new ValidationException(message: "Image stream must be seekable to be inspected.");
        }

        var length = source.Length;
        if (length <= 0 || length > _maxDecodeBytes)
        {
            throw new ValidationException(
                message: $"Image size {length} exceeds the decode limit of {_maxDecodeBytes} bytes.");
        }

        // SKCodec.Create chỉ đọc header. Nhờ vậy chặn được ảnh có kích thước khai báo
        // khổng lồ mà không cần nạp pixel vào bộ nhớ.
        using var codec = SKCodec.Create(source);
        if (codec is null)
        {
            throw new ValidationException(message: "Image format is not supported.");
        }

        if (!AllowedFormats.Contains(codec.EncodedFormat))
        {
            throw new ValidationException(
                message: $"Image format '{codec.EncodedFormat}' is not allowed.");
        }

        var width = codec.Info.Width;
        var height = codec.Info.Height;
        var pixels = (long)width * height;
        if (pixels <= 0 || pixels > _maxDecodePixels)
        {
            throw new ValidationException(
                message: $"Image resolution {width}x{height} exceeds the decode limit of {_maxDecodePixels} pixels.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        return SKBitmap.Decode(codec)
            ?? throw new ValidationException(message: "Image could not be decoded.");
    }
}