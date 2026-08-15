using System.Resources;

namespace Ticketing.Core.Resources;

public static class BusinessErrorResource
{
    private static readonly ResourceManager ResourceManager =
        new("Ticketing.Core.Resources.BusinessErrorMessages", typeof(BusinessErrorResource).Assembly);

    public static string GetMessage(int errorCode, string? defaultMessage = null)
    {
        var key = $"ERR_{errorCode}";
        try
        {
            var msg = ResourceManager.GetString(key);
            if (!string.IsNullOrEmpty(msg))
            {
                return msg;
            }
        }
        catch
        {
            // Fallback if resource lookup fails
        }

        return defaultMessage ?? $"Business error occurred (Code: {errorCode}).";
    }
}
