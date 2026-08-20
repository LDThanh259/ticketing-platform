using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Processing;
using Ticketing.Media.Options;

namespace Ticketing.Media.Application.Services;

/// <summary>
/// Resize ảnh tạo thumbnail đồng bộ (<1s với ImageSharp).
/// Hiện chỉ sinh 1 kích thước 200px.
/// </summary>
public sealed class ImageProcessingService
{
    public const int ThumbnailMaxWidth = 200;
    public const int ThumbnailMaxHeight = 200;

    public async Task<(byte[] bytes, int? width, int? height, string contentType)> GenerateThumbnailAsync(
        Stream source,
        string contentType,
        CancellationToken cancellationToken = default)
    {
        using var image = await Image.LoadAsync(source, cancellationToken);

        // Resize khi một trong hai chiều vượt ngưỡng.
        if (image.Width > ThumbnailMaxWidth || image.Height > ThumbnailMaxHeight)
        {
            image.Mutate(x => x.Resize(new ResizeOptions
            {
                Mode = ResizeMode.Max,
                Size = new Size(ThumbnailMaxWidth, ThumbnailMaxHeight)
            }));
        }

        await using var ms = new MemoryStream();
        await image.SaveAsync(ms, new PngEncoder(), cancellationToken);
        return (ms.ToArray(), image.Width, image.Height, "image/png");
    }
}
