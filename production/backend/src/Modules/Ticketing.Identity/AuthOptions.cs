namespace Ticketing.Identity;

public sealed class AuthOptions
{
    // Configuration binding appends to initialized arrays. Keep this empty so
    // configured production URLs cannot retain development origins by default.
    // Local origins come from appsettings; relative return URLs work without a list.
    public string[] AllowedReturnUrls { get; init; } = [];

    public string CallbackPath { get; init; } = "/auth/callback";

    public string ResolveReturnUrl(string? returnUrl)
    {
        if (string.IsNullOrWhiteSpace(returnUrl))
        {
            return "/";
        }

        if (returnUrl.StartsWith('/') && !returnUrl.StartsWith("//", StringComparison.Ordinal)
            && !returnUrl.StartsWith("/\\", StringComparison.Ordinal)
            && !returnUrl.Any(c => c == '\\' || char.IsControl(c)))
        {
            return returnUrl;
        }

        foreach (var allowed in AllowedReturnUrls)
        {
            if (string.Equals(allowed, returnUrl, StringComparison.OrdinalIgnoreCase))
            {
                return returnUrl;
            }

            if (Uri.TryCreate(allowed, UriKind.Absolute, out var allowedUri)
                && Uri.TryCreate(returnUrl, UriKind.Absolute, out var candidate)
                && string.Equals(allowedUri.GetLeftPart(UriPartial.Authority), candidate.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase)
                && candidate.AbsolutePath.StartsWith(allowedUri.AbsolutePath.TrimEnd('/') == string.Empty ? "/" : allowedUri.AbsolutePath, StringComparison.OrdinalIgnoreCase))
            {
                return returnUrl;
            }
        }

        throw new InvalidOperationException("Return URL is not allowlisted.");
    }
}
