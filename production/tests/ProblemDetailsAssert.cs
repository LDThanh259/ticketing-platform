using System.Net;
using System.Text.Json;
using Xunit;

namespace Ticketing.Api.Tests;

internal static class ProblemDetailsAssert
{
    public static async Task<JsonDocument> ReadAsync(HttpResponseMessage response, HttpStatusCode expectedStatus)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal((int)expectedStatus, root.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("title").GetString()));
        Assert.True(root.TryGetProperty("code", out var code), "problem payload must expose a numeric code");
        Assert.Equal(JsonValueKind.Number, code.ValueKind);
        Assert.True(code.GetInt32() > 0);
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("correlationId").GetString()));
        return doc;
    }
}
