namespace Ticketing.Media.Application.Services;

/// <summary>
/// Sniffs content-type from magic bytes. Never trusts the client-declared
/// Content-Type header — used to validate what was actually uploaded.
/// Returns null when the format is not in the supported whitelist.
/// </summary>
public static class MagicByteSniffer
{
    public static string? DetermineContentType(ReadOnlySpan<byte> b)
    {
        // JPEG: FF D8 FF
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
        {
            return "image/jpeg";
        }

        // PNG: 89 50 4E 47 0D 0A 1A 0A
        if (b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47
            && b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A)
        {
            return "image/png";
        }

        // PDF: "%PDF"
        if (b.Length >= 4 && b[0] == (byte)'%' && b[1] == (byte)'P' && b[2] == (byte)'D' && b[3] == (byte)'F')
        {
            return "application/pdf";
        }

        // WebM/Matroska: 1A 45 DF A3 (EBML)
        if (b.Length >= 4 && b[0] == 0x1A && b[1] == 0x45 && b[2] == 0xDF && b[3] == 0xA3)
        {
            return "video/webm";
        }

        // ISO BMFF (mp4 / quicktime): 'ftyp' box at bytes 4..7
        if (b.Length >= 12 && b[4] == (byte)'f' && b[5] == (byte)'t' && b[6] == (byte)'y' && b[7] == (byte)'p')
        {
            // Differentiate via the major brand after 'ftyp'.
            var brand = string.Concat((char)b[8], (char)b[9], (char)b[10], (char)b[11]);
            return brand.ToLowerInvariant() == "qt  " ? "video/quicktime" : "video/mp4";
        }

        // RIFF container: possible WEBP image.
        if (b.Length >= 12 && b[0] == (byte)'R' && b[1] == (byte)'I' && b[2] == (byte)'F' && b[3] == (byte)'F'
            && b[8] == (byte)'W' && b[9] == (byte)'E' && b[10] == (byte)'B' && b[11] == (byte)'P')
        {
            return "image/webp";
        }

        return null;
    }
}
