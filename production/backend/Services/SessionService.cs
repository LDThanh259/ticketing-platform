using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Security.Claims;

namespace Ticketing.Api.Services;

public sealed class SessionData
{
    public string SessionId { get; init; } = null!;
    public string? AccessToken { get; init; }
    public string? RefreshToken { get; init; }
    public string? IdToken { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
}

public sealed class SessionService
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly JwtOptions _jwtOptions;
    private readonly ConcurrentDictionary<string, SessionData> _store = new();

    public SessionService(IHttpClientFactory httpClientFactory, JwtOptions jwtOptions)
    {
        _httpClientFactory = httpClientFactory;
        _jwtOptions = jwtOptions;
    }

    public async Task<SessionData> ExchangeCodeForSessionAsync(string code, string redirectUri, CancellationToken cancellationToken = default)
    {
        var client = _httpClientFactory.CreateClient("oidc");

        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = redirectUri,
            ["client_id"] = "spa"
            // For PKCE you'd include code_verifier; for BFF a confidential client with client_secret is recommended
        };

        var res = await client.PostAsync("protocol/openid-connect/token", new FormUrlEncodedContent(form), cancellationToken);
        res.EnsureSuccessStatusCode();
        var json = await res.Content.ReadAsStringAsync(cancellationToken);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var access = root.GetProperty("access_token").GetString();
        var refresh = root.TryGetProperty("refresh_token", out var r) ? r.GetString() : null;
        var id = root.TryGetProperty("id_token", out var idt) ? idt.GetString() : null;
        var expiresIn = root.TryGetProperty("expires_in", out var ei) ? ei.GetInt32() : 300;

        var sessionId = Guid.NewGuid().ToString("n");
        var session = new SessionData
        {
            SessionId = sessionId,
            AccessToken = access,
            RefreshToken = refresh,
            IdToken = id,
            ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(expiresIn - 30)
        };

        // If confidential client credentials are available, perform token introspection as an acceptance check
        if (!string.IsNullOrEmpty(_jwtOptions.ClientId) && !string.IsNullOrEmpty(_jwtOptions.ClientSecret) && !string.IsNullOrEmpty(access))
        {
            try
            {
                var introspectForm = new Dictionary<string, string>
                {
                    ["token"] = access,
                    ["token_type_hint"] = "access_token",
                    ["client_id"] = _jwtOptions.ClientId!,
                    ["client_secret"] = _jwtOptions.ClientSecret!
                };

                var introspect = await client.PostAsync("protocol/openid-connect/token/introspect", new FormUrlEncodedContent(introspectForm), cancellationToken);
                if (introspect.IsSuccessStatusCode)
                {
                    var introspectJson = await introspect.Content.ReadAsStringAsync(cancellationToken);
                    using var introspectDoc = JsonDocument.Parse(introspectJson);
                    var active = introspectDoc.RootElement.TryGetProperty("active", out var activeEl) && activeEl.GetBoolean();
                    if (!active)
                    {
                        throw new InvalidOperationException("Introspection failed: token not active");
                    }
                }
                else
                {
                    throw new InvalidOperationException("Introspection endpoint responded with failure");
                }
            }
            catch (Exception ex)
            {
                // If introspection fails, do not create a session
                throw new InvalidOperationException("Token introspection failed", ex);
            }
        }

        _store[sessionId] = session;
        return session;
    }

    public Task<SessionData?> GetSessionAsync(string sessionId)
    {
        if (sessionId == null) return Task.FromResult<SessionData?>(null);
        _store.TryGetValue(sessionId, out var data);
        return Task.FromResult(data);
    }

    public async Task<bool> RefreshSessionAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        if (!_store.TryGetValue(sessionId, out var data) || string.IsNullOrEmpty(data.RefreshToken)) return false;
        var client = _httpClientFactory.CreateClient("oidc");
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = data.RefreshToken,
            ["client_id"] = "spa"
        };

        var res = await client.PostAsync("protocol/openid-connect/token", new FormUrlEncodedContent(form), cancellationToken);
        if (!res.IsSuccessStatusCode) return false;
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
            AccessToken = access,
            RefreshToken = refresh,
            IdToken = id,
            ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(expiresIn - 30)
        };

        _store[sessionId] = updated;
        return true;
    }

    public async Task<bool> RevokeSessionAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        if (!_store.TryGetValue(sessionId, out var data) || string.IsNullOrEmpty(data.RefreshToken))
        {
            _store.TryRemove(sessionId, out _);
            return true;
        }

        var client = _httpClientFactory.CreateClient("oidc");
        var form = new Dictionary<string, string>
        {
            ["token"] = data.RefreshToken,
            ["token_type_hint"] = "refresh_token",
            ["client_id"] = "spa"
        };

        var res = await client.PostAsync("protocol/openid-connect/revoke", new FormUrlEncodedContent(form), cancellationToken);
        // For best-effort, consider success if 200 or 400 (already revoked)
        _store.TryRemove(sessionId, out _);
        return res.IsSuccessStatusCode || res.StatusCode == System.Net.HttpStatusCode.BadRequest;
    }

    public ClaimsPrincipal? GetPrincipalFromSession(SessionData session)
    {
        var token = session.IdToken ?? session.AccessToken;
        if (string.IsNullOrEmpty(token)) return null;

        // Decode JWT payload without validation. Production MUST validate signatures.
        try
        {
            var parts = token.Split('.');
            if (parts.Length < 2) return null;
            string payload = parts[1];
            // base64url to base64
            payload = payload.Replace('-', '+').Replace('_', '/');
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
                    claims.Add(new Claim(prop.Name, prop.Value.GetString()!));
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
            var identity = new ClaimsIdentity(claims, "Session");
            return new ClaimsPrincipal(identity);
        }
        catch
        {
            return null;
        }
    }
}
