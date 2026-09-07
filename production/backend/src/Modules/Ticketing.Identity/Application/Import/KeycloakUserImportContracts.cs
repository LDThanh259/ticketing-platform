using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Ticketing.Identity.Application.Import;

/// <summary>
/// Versioned input contract for IDENTITY-MIG-012 Keycloak user export.
///
/// Top-level keys (allowlist): format, version, exportedAt, users.
/// Row keys (allowlist): subject, username, email, emailVerified, enabled, createdAt.
/// The parser is STRICT: any unexpected key at either level fails the whole
/// file (reject file chứa field ngoài allowlist). version must be 1.
/// No credential material is ever part of the export — passwords are forced
/// to reset locally and Keycloak password hashes are never imported.
/// </summary>
public static class KeycloakUserImportFile
{
    public const string FormatName = "keycloak-user-export";
    public const int CurrentVersion = 1;

    public static readonly string[] TopLevelAllowed = ["format", "version", "exportedAt", "users"];
    public static readonly string[] RowAllowed = ["subject", "username", "email", "emailVerified", "enabled", "createdAt"];
}

public sealed record KeycloakUserImportRow
{
    public required string Subject { get; init; }
    public string? Username { get; init; }
    public required string Email { get; init; }
    public bool EmailVerified { get; init; }
    public bool Enabled { get; init; }
    public DateTimeOffset? CreatedAt { get; init; }
}

/// <summary>Parsed + validated input file. When Errors is non-empty the import
/// must stop before any read of the DB or write.</summary>
public sealed record KeycloakUserImportDocument
{
    public required int Version { get; init; }
    public DateTimeOffset? ExportedAt { get; init; }
    public required IReadOnlyList<KeycloakUserImportRow> Rows { get; init; }
    public required string Checksum { get; init; }
    public required IReadOnlyList<string> Errors { get; init; }
}

public static class KeycloakUserImportParser
{
    public static KeycloakUserImportDocument Parse(string json, string sourceName = "import file")
    {
        var rows = new List<KeycloakUserImportRow>();
        var errors = new List<string>();

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            return new KeycloakUserImportDocument
            {
                Version = 0,
                Rows = [],
                Checksum = "",
                Errors = [$"{sourceName} is not valid JSON: {ex.Message}"]
            };
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return InvalidDocument($"Root of {sourceName} must be a JSON object.");
            }

            var unknownTop = document.RootElement.EnumerateObject()
                .Select(p => p.Name)
                .Where(name => !KeycloakUserImportFile.TopLevelAllowed.Contains(name, StringComparer.Ordinal))
                .ToArray();
            if (unknownTop.Length > 0)
            {
                return InvalidDocument(
                    $"{sourceName} contains fields outside the allowlist: {string.Join(", ", unknownTop)}. Allowed: {string.Join(", ", KeycloakUserImportFile.TopLevelAllowed)}.");
            }

            if (!document.RootElement.TryGetProperty("version", out var versionElement) || versionElement.GetInt32() != KeycloakUserImportFile.CurrentVersion)
            {
                return InvalidDocument($"Unsupported or missing {sourceName} version (expected {KeycloakUserImportFile.CurrentVersion}).");
            }

            if (!document.RootElement.TryGetProperty("users", out var usersElement) || usersElement.ValueKind != JsonValueKind.Array)
            {
                return InvalidDocument($"{sourceName} must contain a 'users' array.");
            }

            if (document.RootElement.TryGetProperty("format", out var formatElement)
                && formatElement.ValueKind == JsonValueKind.String
                && formatElement.GetString() != KeycloakUserImportFile.FormatName)
            {
                return InvalidDocument($"Unexpected {sourceName} format '{formatElement.GetString()}'. Expected '{KeycloakUserImportFile.FormatName}'.");
            }

            var index = 0;
            foreach (var userElement in usersElement.EnumerateArray())
            {
                var prefix = $"users[{index}]";
                if (userElement.ValueKind != JsonValueKind.Object)
                {
                    errors.Add($"{prefix}: expected an object.");
                    index++;
                    continue;
                }

                var unknownRow = userElement.EnumerateObject()
                    .Select(p => p.Name)
                    .Where(name => !KeycloakUserImportFile.RowAllowed.Contains(name, StringComparer.Ordinal))
                    .ToArray();
                if (unknownRow.Length > 0)
                {
                    errors.Add($"{prefix}: fields outside the allowlist: {string.Join(", ", unknownRow)}.");
                    index++;
                    continue;
                }

                var subject = ReadString(userElement, "subject", prefix, errors);
                var email = ReadString(userElement, "email", prefix, errors);
                var username = ReadOptionalString(userElement, "username", prefix, errors);
                var emailVerified = ReadOptionalBool(userElement, "emailVerified", defaultValue: true, prefix, errors);
                var enabled = ReadOptionalBool(userElement, "enabled", defaultValue: true, prefix, errors);
                DateTimeOffset? createdAt = null;
                if (userElement.TryGetProperty("createdAt", out var createdAtElement) && createdAtElement.ValueKind != JsonValueKind.Null)
                {
                    if (createdAtElement.TryGetDateTimeOffset(out var parsedCreatedAt))
                    {
                        createdAt = parsedCreatedAt;
                    }
                    else
                    {
                        errors.Add($"{prefix}.createdAt: not a valid date-time.");
                    }
                }

                if (subject is null || email is null)
                {
                    index++;
                    continue;
                }

                if (string.IsNullOrWhiteSpace(subject) || subject.Length > 512)
                {
                    errors.Add($"{prefix}.subject: must be a non-empty string of at most 512 characters.");
                }

                if (!IsValidEmail(email))
                {
                    errors.Add($"{prefix}.email: '{Redact(email)}' is not a valid email address.");
                }

                if (email.Length > 320)
                {
                    errors.Add($"{prefix}.email: must be at most 320 characters.");
                }

                if (username is not null && username.Length > 512)
                {
                    errors.Add($"{prefix}.username: must be at most 512 characters.");
                }

                rows.Add(new KeycloakUserImportRow
                {
                    Subject = subject,
                    Username = username,
                    Email = email.Trim().ToLowerInvariant(),
                    EmailVerified = emailVerified,
                    Enabled = enabled,
                    CreatedAt = createdAt
                });
                index++;
            }
        }

        return new KeycloakUserImportDocument
        {
            Version = KeycloakUserImportFile.CurrentVersion,
            Rows = rows,
            Checksum = ComputeChecksum(rows),
            Errors = errors
        };
    }

    private static KeycloakUserImportDocument InvalidDocument(string message) =>
        new()
        {
            Version = 0,
            Rows = [],
            Checksum = "",
            Errors = [message]
        };

    private static string? ReadString(JsonElement element, string property, string prefix, List<string> errors)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String)
        {
            errors.Add($"{prefix}.{property}: required string is missing.");
            return null;
        }
        return value.GetString();
    }

    private static string? ReadOptionalString(JsonElement element, string property, string prefix, List<string> errors)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }
        if (value.ValueKind != JsonValueKind.String)
        {
            errors.Add($"{prefix}.{property}: expected a string or null.");
            return null;
        }
        return value.GetString();
    }

    private static bool ReadOptionalBool(JsonElement element, string property, bool defaultValue, string prefix, List<string> errors)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return defaultValue;
        }
        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            errors.Add($"{prefix}.{property}: expected a boolean.");
            return defaultValue;
        }
        return value.GetBoolean();
    }

    private static bool IsValidEmail(string email)
    {
        var trimmed = email.Trim();
        return trimmed.Length <= 320
            && trimmed.Contains('@')
            && !trimmed.StartsWith('@')
            && !trimmed.EndsWith('@')
            && !trimmed.Contains(' ')
            && !trimmed.Contains('\n')
            && !trimmed.Contains('\r');
    }

    /// <summary>Redact addresses for error messages — never echo raw email PII into logs.</summary>
    private static string Redact(string email)
    {
        var at = email.IndexOf('@');
        if (at <= 1)
        {
            return "***";
        }
        var local = email[..at];
        var visible = local.Length > 3 ? local[..2] : local[..1];
        return $"{visible}***@{email[(at + 1)..]}";
    }

    /// <summary>Stable sha-256 over the canonical, sorted row lines. Never over raw JSON.</summary>
    public static string ComputeChecksum(IEnumerable<KeycloakUserImportRow> rows)
    {
        var lines = rows
            .Select(r => string.Join("|", r.Subject, r.Email, r.EmailVerified ? "1" : "0", r.Enabled ? "1" : "0", r.Username ?? ""))
            .OrderBy(line => line, StringComparer.Ordinal)
            .ToArray();
        var canonical = string.Join("\n", lines);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
