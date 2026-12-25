using Microsoft.Extensions.Options;
using SkiaSharp;
using Ticketing.Core.Exceptions;
using Ticketing.Media.Application.Services;
using Ticketing.Media.Options;
using Xunit;

namespace Ticketing.Media.Tests.Services;

/// <summary>
/// Decode là biên cuối trước khi bytes đi vào thư viện native, nên các chốt chặn phải
/// được kiểm chứng bằng dữ liệu thật: định dạng lạ, file cụt, kích thước khai báo lớn.
/// </summary>
public class ImageProcessingServiceTests
{
    [Fact]
    public async Task GenerateThumbnail_LargeImage_ResizesKeepingAspectRatio()
    {
        var service = new ImageProcessingService();

        var (bytes, width, height, contentType) =
            await service.GenerateThumbnailAsync(new MemoryStream(Png(1200, 600)));

        Assert.Equal("image/png", contentType);
        Assert.Equal(200, width);
        Assert.Equal(100, height);
        Assert.NotEmpty(bytes);
    }

    [Fact]
    public void ResizeToWidth_LargeImage_EncodesWebpKeepingAspectRatio()
    {
        var service = new ImageProcessingService();

        var (bytes, width, height, contentType) = service.ResizeToWidth(new MemoryStream(Png(1200, 600)), 480);

        Assert.Equal("image/webp", contentType);
        Assert.Equal(480, width);
        Assert.Equal(240, height);
        using var codec = SKCodec.Create(new MemoryStream(bytes));
        Assert.Equal(SKEncodedImageFormat.Webp, codec.EncodedFormat);
    }

    [Fact]
    public void ResizeToWidth_SmallImage_IsNotUpscaled()
    {
        var (_, width, height, _) = new ImageProcessingService().ResizeToWidth(new MemoryStream(Png(300, 100)), 960);

        Assert.Equal(300, width);
        Assert.Equal(100, height);
    }

    [Fact]
    public async Task GenerateThumbnail_SmallImage_IsNotUpscaled()
    {
        var service = new ImageProcessingService();

        var (_, width, height, _) = await service.GenerateThumbnailAsync(new MemoryStream(Png(50, 40)));

        Assert.Equal(50, width);
        Assert.Equal(40, height);
    }

    [Fact]
    public async Task GenerateThumbnail_Gif_IsRejected()
    {
        var service = new ImageProcessingService();
        // GIF không nằm trong whitelist jpeg/png/webp của pipeline upload.
        var gif = Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7");

        await Assert.ThrowsAsync<ValidationException>(() =>
            service.GenerateThumbnailAsync(new MemoryStream(gif)));
    }

    [Fact]
    public async Task GenerateThumbnail_TruncatedImage_IsRejected()
    {
        var service = new ImageProcessingService();
        var truncated = Png(40, 40)[..24];

        await Assert.ThrowsAsync<ValidationException>(() =>
            service.GenerateThumbnailAsync(new MemoryStream(truncated)));
    }

    [Fact]
    public async Task GenerateThumbnail_NonSeekableStream_IsRejected()
    {
        var service = new ImageProcessingService();

        using var source = new NonSeekableStream(new MemoryStream(Png(10, 10)));

        await Assert.ThrowsAsync<ValidationException>(() =>
            service.GenerateThumbnailAsync(source));
    }

    [Fact]
    public async Task GenerateThumbnail_TooManyPixels_IsRejectedBeforeDecode()
    {
        var service = new ImageProcessingService(
            Microsoft.Extensions.Options.Options.Create(new MediaModuleOptions { MaxImagePixels = 100 }));

        // 200x200 = 40.000 pixel, vượt trần 100 → phải chặn trước khi cấp phát bộ nhớ.
        await Assert.ThrowsAsync<ValidationException>(() =>
            service.GenerateThumbnailAsync(new MemoryStream(Png(200, 200))));
    }

    [Fact]
    public async Task GenerateThumbnail_TooManyBytes_IsRejectedBeforeDecode()
    {
        var service = new ImageProcessingService(
            Microsoft.Extensions.Options.Options.Create(new MediaModuleOptions { MaxImageBytes = 8 }));

        await Assert.ThrowsAsync<ValidationException>(() =>
            service.GenerateThumbnailAsync(new MemoryStream(Png(10, 10))));
    }

    private static byte[] Png(int width, int height)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height));
        bitmap.Erase(SKColors.SteelBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private sealed class NonSeekableStream(Stream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}