using System.Security.Cryptography;
using System.Text;
using Ticketing.Media.Application.Services;
using Xunit;

namespace Ticketing.Media.Tests.Services;

public class MagicByteSnifferTests
{
    [Fact]
    public void Detect_JPEG_ReturnsImageJpeg()
    {
        var header = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01 };
        var result = MagicByteSniffer.DetermineContentType(header);
        Assert.Equal("image/jpeg", result);
    }

    [Fact]
    public void Detect_PNG_ReturnsImagePng()
    {
        var header = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        var result = MagicByteSniffer.DetermineContentType(header);
        Assert.Equal("image/png", result);
    }

    [Fact]
    public void Detect_PDF_ReturnsApplicationPdf()
    {
        var header = "%PDF-1.4"u8.ToArray();
        var result = MagicByteSniffer.DetermineContentType(header);
        Assert.Equal("application/pdf", result);
    }

    [Fact]
    public void Detect_Unknown_ReturnsNull()
    {
        var header = new byte[] { 0x00, 0x01, 0x02, 0x03 };
        var result = MagicByteSniffer.DetermineContentType(header);
        Assert.Null(result);
    }

    [Fact]
    public void Detect_Empty_ReturnsNull()
    {
        var result = MagicByteSniffer.DetermineContentType(ReadOnlySpan<byte>.Empty);
        Assert.Null(result);
    }
}