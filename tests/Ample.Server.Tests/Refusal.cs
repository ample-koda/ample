using System.Net;
using System.Text.Json;

namespace Ample.Server.Tests;

/// <summary>
/// An exact check of a refused request (#2531): the status and the error code of the answer, never only "not 200" (a 500 from a crash, a 404 of a mistyped
/// route and a 401 of a missing token all pass a not-200 check). What was not written is checked by the test itself, next to the call.
/// </summary>
public static class Refusal
{
    /// <summary>Checks that a request was refused with this status and, when given, this AMP code in the problem body.</summary>
    /// <param name="response">The answer.</param>
    /// <param name="status">The status it must have.</param>
    /// <param name="code">The code of the problem body (<c>code</c>), or null when the route answers without one.</param>
    /// <returns>A task.</returns>
    public static async Task Is(HttpResponseMessage response, HttpStatusCode status, string? code)
    {
        string body = await response.Content.ReadAsStringAsync(CancellationToken.None);
        Assert.True(status == response.StatusCode, $"expected {(int)status} {status}, got {(int)response.StatusCode} {response.StatusCode}: {body}");
        if (code is null) return;
        string? found = null;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("code", out JsonElement c)) found = c.GetString();
        }
        catch (JsonException)
        {
            // not JSON: found stays null and the assert below names the body
        }

        Assert.True(code == found, $"expected the code {code}, got {found ?? "none"}: {body}");
    }
}
