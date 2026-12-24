using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace Ample.Server.Lite;

/// <summary>
/// Decides whether the admin route of the hosted Remix may answer (security findings 52 and 180). The key is set (<c>AMPLE_REMIX_ADMIN_KEY</c>), the request
/// comes from this machine and did not come through a proxy, and it carries the key. The reverse proxy runs on this machine too, so an address of this machine
/// alone says nothing: a request that a proxy passed on has a forwarded header, and it is refused before its key is looked at. Wrong keys are counted.
/// </summary>
/// <param name="now">The clock (the tests give their own).</param>
internal sealed class LiteAdmin(Func<DateTime>? now = null)
{
    /// <summary>The header with the key.</summary>
    internal const string Header = "X-Ample-Admin";

    /// <summary>How many wrong keys a minute are looked at; after that no key is right until the minute is over.</summary>
    internal const int WrongKeysPerMinute = 10;

    private static readonly string[] ProxyHeaders = ["X-Forwarded-For", "X-Forwarded-Proto", "X-Forwarded-Host", "X-Real-IP", "Forwarded", "Via"];

    private readonly Func<DateTime> clock = now ?? (() => DateTime.UtcNow);
    private readonly Queue<DateTime> wrong = new();
    private readonly Lock sync = new();

    /// <summary>True when the request may use the admin route.</summary>
    /// <param name="context">The request.</param>
    internal bool Allows(HttpContext context)
    {
        string? key = Environment.GetEnvironmentVariable("AMPLE_REMIX_ADMIN_KEY");
        if (string.IsNullOrEmpty(key)) return false;
        if (context.Connection.RemoteIpAddress is not { } remote || !IPAddress.IsLoopback(remote)) return false;
        if (ProxyHeaders.Any(context.Request.Headers.ContainsKey)) return false;
        return KeyIsRight(context.Request.Headers[Header].FirstOrDefault() ?? string.Empty, key);
    }

    /// <summary>Compares a key and counts it when it is wrong, in one step, so many requests at once do not get more tries.</summary>
    /// <param name="given">The key of the request.</param>
    /// <param name="key">The key of the server.</param>
    internal bool KeyIsRight(string given, string key)
    {
        byte[] a = SHA256.HashData(Encoding.UTF8.GetBytes(given)), b = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        lock (sync)
        {
            DateTime at = clock();
            while (wrong.Count > 0 && wrong.Peek() <= at - TimeSpan.FromMinutes(1)) wrong.Dequeue();
            if (wrong.Count >= WrongKeysPerMinute) return false;
            if (CryptographicOperations.FixedTimeEquals(a, b)) return true;
            wrong.Enqueue(at);
            return false;
        }
    }
}
