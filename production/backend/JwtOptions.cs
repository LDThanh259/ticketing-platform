namespace Ticketing.Api;

public sealed class JwtOptions
{
    public string Authority { get; init; } = "http://localhost:8080/realms/ticket-dev";
    public string Audience { get; init; } = "ticketing-api";
    public bool RequireHttpsMetadata { get; init; } = true;

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Authority))
        {
            throw new InvalidOperationException("Jwt:Authority is required.");
        }

        if (string.IsNullOrWhiteSpace(Audience))
        {
            throw new InvalidOperationException("Jwt:Audience is required.");
        }
    }
}
