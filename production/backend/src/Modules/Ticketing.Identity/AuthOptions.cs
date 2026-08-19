namespace Ticketing.Identity;

public sealed class AuthOptions
{
    public string[] AllowedReturnUrls { get; init; } =
    [
        "http://localhost:5173",
        "http://localhost:5173/",
        "/"
    ];

    public string CallbackPath { get; init; } = "/auth/callback";

    public string ResolveReturnUrl(string? returnUrl)
    {
        if (string.IsNullOrWhiteSpace(returnUrl))
        {
            return "/";
        }

        if (returnUrl.StartsWith('/') && !returnUrl.StartsWith("//", StringComparison.Ordinal))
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
