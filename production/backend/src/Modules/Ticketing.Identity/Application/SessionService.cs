using System.Security.Claims;
using System.Text.Json;
using System.Diagnostics;
using Microsoft.AspNetCore.DataProtection;
using Ticketing.Identity.Infrastructure;

namespace Ticketing.Identity.Application;

public sealed class SessionData
{
    /// <summary>Opaque cookie secret. Never a sequential GUID; DB stores only its hash.</summary>
    public string SessionId { get; init; } = null!;
    public Guid? UserId { get; init; }
    public Guid? GuestId { get; init; }
    public string? ExternalSubject { get; init; }
    public string AuthStrength { get; init; } = "none";
    public string? AccessToken { get; init; }
    public string? RefreshToken { get; init; }
    public string? IdToken { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
}

public enum SessionRefreshFailure { None, SessionNotFound, RefreshTokenMissing, UserBlocked, InvalidRefreshToken, IdpRefreshFailed }
public sealed record SessionRefreshResult(SessionData? Session, SessionRefreshFailure Failure);

public sealed class SessionService
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly AuthServerOptions _authServerOptions;
    private readonly ISessionStore _sessionStore;
    private readonly IUserProvisioningService _userProvisioning;
    private readonly IUserStatusService _userStatus;
    private readonly IDataProtector _loginStateProtector;
    private readonly ILogger<SessionService> _logger;

    public SessionService(
        IHttpClientFactory httpClientFactory,
        AuthServerOptions authServerOptions,
        ISessionStore sessionStore,
        IUserProvisioningService userProvisioning,
        IUserStatusService userStatus,
        IDataProtectionProvider dataProtectionProvider,
        ILogger<SessionService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _authServerOptions = authServerOptions;
        _sessionStore = sessionStore;
        _userProvisioning = userProvisioning;
        _userStatus = userStatus;
        _loginStateProtector = dataProtectionProvider.CreateProtector("Ticketing.OidcLogin.v1");
        _logger = logger;
    }

    public IDataProtector LoginStateProtector => _loginStateProtector;

    public async Task<SessionData> ExchangeCodeForSessionAsync(
        string code,
        string redirectUri,
        string codeVerifier,
        CancellationToken cancellationToken = default)
    {
        var client = _httpClientFactory.CreateClient("oidc");
        var metadata = await GetOpenIdMetadataAsync(client, cancellationToken);

        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = redirectUri,
            ["client_id"] = BffClientId,
            ["code_verifier"] = codeVerifier
        };

        if (!string.IsNullOrEmpty(_authServerOptions.BffClientSecret))
        {
            form["client_secret"] = _authServerOptions.BffClientSecret;
        }

        var res = await client.PostAsync(metadata.TokenEndpoint, new FormUrlEncodedContent(form), cancellationToken);
        if (!res.IsSuccessStatusCode)
        {
            _logger.LogWarning(
                "OIDC token exchange failed. Status={StatusCode}",
                (int)res.StatusCode);
            res.EnsureSuccessStatusCode();
        }
        var json = await res.Content.ReadAsStringAsync(cancellationToken);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var access = root.GetProperty("access_token").GetString();
        var refresh = root.TryGetProperty("refresh_token", out var r) ? r.GetString() : null;
        var id = root.TryGetProperty("id_token", out var idt) ? idt.GetString() : null;
        var expiresIn = root.TryGetProperty("expires_in", out var ei) ? ei.GetInt32() : 300;
        if (string.IsNullOrEmpty(refresh))
        {
            _logger.LogWarning("OIDC authorization-code exchange returned no refresh token. Check that offline_access was granted.");
        }

        if (!string.IsNullOrEmpty(_authServerOptions.BffClientSecret)
            && !string.IsNullOrEmpty(access)
            && !string.IsNullOrEmpty(metadata.IntrospectionEndpoint))
        {
            await EnsureTokenActiveAsync(client, metadata.IntrospectionEndpoint, access, cancellationToken);
        }

        var subject = TryReadSubject(id ?? access)
            ?? throw new InvalidOperationException("OIDC token is missing the 'sub' claim.");

        var email = TryReadClaim(id, "email");
        var displayName = TryReadClaim(id, "preferred_username") ?? TryReadClaim(id, "name");
        var user = await _userProvisioning.FindOrCreateAsync(subject, email, displayName, cancellationToken);
        await EnsureUserCanSignInAsync(user.UserId, cancellationToken);

        var session = new SessionData
        {
            SessionId = SessionTokenGenerator.NewSecret(),
            UserId = user.UserId,
            ExternalSubject = subject,
            GuestId = null,
            AuthStrength = "oidc",
            AccessToken = access,
            RefreshToken = refresh,
            IdToken = id,
            ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(Math.Max(expiresIn - 30, 60))
        };

        await _sessionStore.SaveAsync(session, cancellationToken);
        return session;
    }

    public async Task<SessionData> CreateGuestSessionAsync(CancellationToken cancellationToken = default)
    {
        var guestId = Guid.NewGuid();
        var session = new SessionData
        {
            SessionId = SessionTokenGenerator.NewSecret(),
            UserId = null,
            GuestId = guestId,
            AuthStrength = "guest",
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(6)
        };
        await _sessionStore.SaveAsync(session, cancellationToken);
        return session;
    }

    public Task<SessionData?> GetSessionAsync(string sessionId) =>
        _sessionStore.GetAsync(sessionId);

    public async Task<SessionData?> RefreshSessionAsync(string sessionId, CancellationToken cancellationToken = default) =>
        (await RefreshSessionWithStatusAsync(sessionId, cancellationToken)).Session;

    public async Task<SessionRefreshResult> RefreshSessionWithStatusAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        var startedAt = Stopwatch.GetTimestamp();
        var data = await _sessionStore.GetAsync(sessionId, cancellationToken);
        if (data is null)
        {
            _logger.LogInformation("Session refresh rejected: session not found or expired.");
            return new(null, SessionRefreshFailure.SessionNotFound);
        }

        if (data.AuthStrength == "guest")
        {
            var rotated = new SessionData
            {
                SessionId = data.SessionId,
                UserId = null,
                GuestId = data.GuestId,
                ExternalSubject = data.ExternalSubject,
                AuthStrength = "guest",
                ExpiresAt = DateTimeOffset.UtcNow.AddHours(6)
            };
            await _sessionStore.SaveAsync(rotated, cancellationToken);
            return new(rotated, SessionRefreshFailure.None);
        }

        if (data.UserId is { } userId)
        {
            var canContinue = await CanUserContinueAsync(userId, cancellationToken);
            if (!canContinue)
            {
                _logger.LogInformation("Session refresh rejected: user is blocked.");
                return new(null, SessionRefreshFailure.UserBlocked);
            }
        }

        if (string.IsNullOrEmpty(data.RefreshToken))
        {
            _logger.LogInformation("Session refresh rejected: refresh token is missing.");
            return new(null, SessionRefreshFailure.RefreshTokenMissing);
        }

        var client = _httpClientFactory.CreateClient("oidc");
        try
        {
            var metadata = await GetOpenIdMetadataAsync(client, cancellationToken);
            var form = new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = data.RefreshToken,
                ["client_id"] = BffClientId
            };
            if (!string.IsNullOrEmpty(_authServerOptions.BffClientSecret)) form["client_secret"] = _authServerOptions.BffClientSecret;

            var res = await client.PostAsync(metadata.TokenEndpoint, new FormUrlEncodedContent(form), cancellationToken);
            if (!res.IsSuccessStatusCode)
            {
                var oauthError = await ReadOAuthErrorAsync(res, cancellationToken);
                if ((res.StatusCode is System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.Unauthorized)
                    )
                {
                    _logger.LogInformation(
                        "Session refresh rejected by identity provider. Status={StatusCode} OAuthError={OAuthError} ElapsedMs={ElapsedMs}",
                        (int)res.StatusCode, oauthError, Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
                }
                else
                {
                    _logger.LogWarning(
                        "Session refresh failed at identity provider. Status={StatusCode} OAuthError={OAuthError} ElapsedMs={ElapsedMs}",
                        (int)res.StatusCode, oauthError, Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
                }
                return new(null, (int)res.StatusCode is 400 or 401 ? SessionRefreshFailure.InvalidRefreshToken : SessionRefreshFailure.IdpRefreshFailed);
            }

            var json = await res.Content.ReadAsStringAsync(cancellationToken);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var access = root.GetProperty("access_token").GetString();
        var refresh = root.TryGetProperty("refresh_token", out var r) ? r.GetString() : data.RefreshToken;
        var id = root.TryGetProperty("id_token", out var idt) ? idt.GetString() : data.IdToken;
        var expiresIn = root.TryGetProperty("expires_in", out var ei) ? ei.GetInt32() : 300;

        var updated = new SessionData
        {
            SessionId = data.SessionId,
            UserId = data.UserId,
            GuestId = null,
            ExternalSubject = data.ExternalSubject,
            AuthStrength = "oidc",
            AccessToken = access,
            RefreshToken = refresh,
            IdToken = id,
            ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(Math.Max(expiresIn - 30, 60))
        };

            await _sessionStore.SaveAsync(updated, cancellationToken);
            _logger.LogDebug("Session refresh succeeded. RotatedRefreshToken={RotatedRefreshToken} ElapsedMs={ElapsedMs}",
                !string.IsNullOrEmpty(refresh) && refresh != data.RefreshToken, Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
            return new(updated, SessionRefreshFailure.None);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Session refresh could not reach identity provider.");
            return new(null, SessionRefreshFailure.IdpRefreshFailed);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Session refresh timed out at identity provider.");
            return new(null, SessionRefreshFailure.IdpRefreshFailed);
        }
    }

    private static async Task<string?> ReadOAuthErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            return document.RootElement.TryGetProperty("error", out var error) ? error.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public async Task<bool> RevokeSessionAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        var data = await _sessionStore.GetAsync(sessionId, cancellationToken);
        if (data is null)
        {
            await _sessionStore.DeleteAsync(sessionId, cancellationToken);
            return true;
        }

        if (!string.IsNullOrEmpty(data.RefreshToken))
        {
            var client = _httpClientFactory.CreateClient("oidc");
            try
            {
                var metadata = await GetOpenIdMetadataAsync(client, cancellationToken);
                if (!string.IsNullOrEmpty(metadata.RevocationEndpoint))
                {
                    var form = new Dictionary<string, string>
                    {
                        ["token"] = data.RefreshToken,
                        ["token_type_hint"] = "refresh_token",
                        ["client_id"] = BffClientId
                    };
                    if (!string.IsNullOrEmpty(_authServerOptions.BffClientSecret))
                    {
                        form["client_secret"] = _authServerOptions.BffClientSecret;
                    }

                    await client.PostAsync(metadata.RevocationEndpoint, new FormUrlEncodedContent(form), cancellationToken);
                }
            }
            catch
            {
                // Best-effort revoke at IdP.
            }
        }

        await _sessionStore.DeleteAsync(sessionId, cancellationToken);
        return true;
    }

    private async Task EnsureUserCanSignInAsync(Guid userId, CancellationToken cancellationToken)
    {
        var status = await _userStatus.CheckAccessAsync(userId, cancellationToken);
        if (status.Status is "banned" or "disabled")
        {
            await _sessionStore.RevokeAllForUserAsync(userId, cancellationToken);
            throw new ForbiddenException(BusinessErrorCodes.UserBlocked);
        }

        if (status.IsBlocked)
        {
            throw new ForbiddenException(BusinessErrorCodes.UserLocked);
        }

        await _userStatus.RecordSuccessfulLoginAsync(userId, cancellationToken);
    }

    private async Task<bool> CanUserContinueAsync(Guid userId, CancellationToken cancellationToken)
    {
        try
        {
            var status = await _userStatus.CheckAccessAsync(userId, cancellationToken);
            if (status.IsBlocked)
            {
                await _sessionStore.RevokeAllForUserAsync(userId, cancellationToken);
                return false;
            }

            return true;
        }
        catch (NotFoundException)
        {
            await _sessionStore.RevokeAllForUserAsync(userId, cancellationToken);
            return false;
        }
    }

    public ClaimsPrincipal? GetPrincipalFromSession(SessionData session)
    {
        if (session.AuthStrength == "guest")
        {
            var guestClaims = new List<Claim>
            {
                new("guest_id", session.GuestId?.ToString("n") ?? session.SessionId),
                new("auth_strength", "guest"),
                new(ClaimTypes.Role, "guest")
            };
            return new ClaimsPrincipal(new ClaimsIdentity(guestClaims)); // unauthenticated guest principal
        }

        var token = session.IdToken ?? session.AccessToken;
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }

        try
        {
            var parts = token.Split('.');
            if (parts.Length < 2)
            {
                return null;
            }

            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            switch (payload.Length % 4)
            {
                case 2: payload += "=="; break;
                case 3: payload += "="; break;
            }

            var bytes = Convert.FromBase64String(payload);
            var json = System.Text.Encoding.UTF8.GetString(bytes);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var claims = new List<Claim>();
            foreach (var prop in root.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.String)
                {
                    if (prop.Name == "sub" && session.UserId is { } internalUserId)
                    {
                        // Authorization uses `sub` as the internal user id; keep the
                        // OIDC subject available under its own claim.
                        claims.Add(new Claim("external_subject", prop.Value.GetString()!));
                        claims.Add(new Claim("sub", internalUserId.ToString()));
                    }
                    else
                    {
                        claims.Add(new Claim(prop.Name, prop.Value.GetString()!));
                    }
                }
                else if (prop.Value.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in prop.Value.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String)
                        {
                            claims.Add(new Claim(prop.Name, item.GetString()!));
                        }
                    }
                }
            }

            // IDENTITY-042: use the access token only when the ID token has no
            // authentication evidence at all. This prevents a weaker ID token
            // from being silently upgraded by a conflicting access token.
            if (session.IdToken is not null && session.AccessToken is not null
                && !claims.Any(c => c.Type is "acr" or "amr"))
            {
                MergeMissingStrongAuthClaims(claims, session.AccessToken);
            }

            if (!claims.Any(c => c.Type == "auth_strength"))
            {
                claims.Add(new Claim("auth_strength", "oidc"));
            }

            return new ClaimsPrincipal(new ClaimsIdentity(claims, "Session"));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Đọc `acr`/`amr` từ access token (payload base64url, chỉ đọc — không kiểm chữ
    /// ký tại đây vì token đã được server nhận từ token endpoint/refresh hợp lệ) và
    /// thêm claim còn thiếu. Không bao giờ chạy với dữ liệu do client tự gửi.
    /// </summary>
    private static void MergeMissingStrongAuthClaims(List<Claim> claims, string accessToken)
    {
        try
        {
            var parts = accessToken.Split('.');
            if (parts.Length < 2)
            {
                return;
            }

            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            switch (payload.Length % 4)
            {
                case 2: payload += "=="; break;
                case 3: payload += "="; break;
            }

            using var doc = JsonDocument.Parse(Convert.FromBase64String(payload));
            var root = doc.RootElement;

            if (!claims.Any(c => c.Type == "acr")
                && root.TryGetProperty("acr", out var acr)
                && acr.ValueKind == JsonValueKind.String)
            {
                claims.Add(new Claim("acr", acr.GetString()!));
            }

            if (root.TryGetProperty("amr", out var amr))
            {
                if (amr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in amr.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String && item.GetString() is { } val)
                        {
                            if (!claims.Any(c => c.Type == "amr" && string.Equals(c.Value, val, StringComparison.OrdinalIgnoreCase)))
                            {
                                claims.Add(new Claim("amr", val));
                            }
                        }
                    }
                }
                else if (amr.ValueKind == JsonValueKind.String && amr.GetString() is { } val)
                {
                    if (!claims.Any(c => c.Type == "amr" && string.Equals(c.Value, val, StringComparison.OrdinalIgnoreCase)))
                    {
                        claims.Add(new Claim("amr", val));
                    }
                }
            }
        }
        catch
        {
            // Access token không parse được — giữ nguyên claim từ id_token.
        }
    }

    private string BffClientId =>
        string.IsNullOrWhiteSpace(_authServerOptions.BffClientId) ? "ticketing-bff" : _authServerOptions.BffClientId;

    private async Task<OpenIdMetadata> GetOpenIdMetadataAsync(HttpClient client, CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync(".well-known/openid-configuration", cancellationToken);
        response.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var root = doc.RootElement;
        return new OpenIdMetadata(
            ToInternalEndpoint(root.GetProperty("token_endpoint").GetString()
                ?? throw new InvalidOperationException("OIDC metadata is missing token_endpoint.")),
            root.TryGetProperty("revocation_endpoint", out var revoke) && revoke.GetString() is { } revokeEndpoint
                ? ToInternalEndpoint(revokeEndpoint) : null,
            root.TryGetProperty("introspection_endpoint", out var introspect) && introspect.GetString() is { } introspectEndpoint
                ? ToInternalEndpoint(introspectEndpoint) : null);
    }

    private string ToInternalEndpoint(string endpoint)
    {
        if (string.IsNullOrWhiteSpace(_authServerOptions.InternalIssuer))
        {
            return endpoint;
        }

        var publicIssuer = _authServerOptions.Issuer.TrimEnd('/');
        if (endpoint.StartsWith(publicIssuer + "/", StringComparison.OrdinalIgnoreCase))
        {
            return _authServerOptions.InternalIssuer.TrimEnd('/') + endpoint[publicIssuer.Length..];
        }

        return endpoint;
    }

    private async Task EnsureTokenActiveAsync(HttpClient client, string introspectionEndpoint, string access, CancellationToken cancellationToken)
    {
        var introspectForm = new Dictionary<string, string>
        {
            ["token"] = access,
            ["token_type_hint"] = "access_token",
            ["client_id"] = BffClientId,
            ["client_secret"] = _authServerOptions.BffClientSecret!
        };

        var introspect = await client.PostAsync(introspectionEndpoint, new FormUrlEncodedContent(introspectForm), cancellationToken);
        if (!introspect.IsSuccessStatusCode)
        {
            throw new InvalidOperationException("Introspection endpoint responded with failure");
        }

        var introspectJson = await introspect.Content.ReadAsStringAsync(cancellationToken);
        using var introspectDoc = JsonDocument.Parse(introspectJson);
        var active = introspectDoc.RootElement.TryGetProperty("active", out var activeEl) && activeEl.GetBoolean();
        if (!active)
        {
            throw new InvalidOperationException("Introspection failed: token not active");
        }
    }

    private sealed record OpenIdMetadata(string TokenEndpoint, string? RevocationEndpoint, string? IntrospectionEndpoint);

    private static string? TryReadSubject(string? jwt) => TryReadClaim(jwt, "sub");

    private static string? TryReadClaim(string? jwt, string claimName)
    {
        if (string.IsNullOrEmpty(jwt))
        {
            return null;
        }

        try
        {
            var parts = jwt.Split('.');
            if (parts.Length < 2)
            {
                return null;
            }

            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            switch (payload.Length % 4)
            {
                case 2: payload += "=="; break;
                case 3: payload += "="; break;
            }

            using var doc = JsonDocument.Parse(Convert.FromBase64String(payload));
            return doc.RootElement.TryGetProperty(claimName, out var value) ? value.GetString() : null;
        }
        catch
        {
            return null;
        }
    }
}
