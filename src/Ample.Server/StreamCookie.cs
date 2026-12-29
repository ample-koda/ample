using System.Security.Cryptography;
using System.Text;

namespace Ample.Server;

/// <summary>
/// The cookie of the page. The event stream (an EventSource) and the language server socket cannot send a header, so they need a cookie; the cookie holds a key made from the
/// token, not the token itself. The browser sends the cookies of 127.0.0.1 to every port, so a program that listens on another port got the whole token (security finding 254);
/// now it gets a key that opens nothing but the event stream and the language server socket.
/// </summary>
internal static class StreamCookie
{
    /// <summary>The start of the name of the cookie.</summary>
    public const string Prefix = "ample-stream-";

    /// <summary>The key of a token: a keyed hash of a fixed text, so the token cannot be got back from it.</summary>
    /// <param name="token">The launch token or a session token.</param>
    public static string KeyOf(string token) => Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(token), "ample-event-stream"u8));

    /// <summary>Whether a value is the key of the token (a comparison that takes the same time whatever the value).</summary>
    /// <param name="key">The value from the cookie.</param>
    /// <param name="token">The token.</param>
    public static bool Matches(string key, string token) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(KeyOf(token)));

    /// <summary>Whether a key may open this path: only the event stream and the language server sockets.</summary>
    /// <param name="path">The path of the request.</param>
    public static bool ServesPath(Microsoft.AspNetCore.Http.PathString path) =>
        path.Equals("/api/events", StringComparison.OrdinalIgnoreCase) || path.StartsWithSegments("/lsp", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether the visitor is on https: this connection, or the proxy on this machine says so (finding 33: the cookie never goes to the http address of the same host).</summary>
    /// <param name="context">The request.</param>
    public static bool IsSecure(Microsoft.AspNetCore.Http.HttpContext context) =>
        context.Request.IsHttps
        || (context.Connection.RemoteIpAddress is { } peer && System.Net.IPAddress.IsLoopback(peer)
            && string.Equals(context.Request.Headers["X-Forwarded-Proto"].FirstOrDefault(), "https", StringComparison.OrdinalIgnoreCase));

    /// <summary>The Set-Cookie header value for a token.</summary>
    /// <param name="token">The token that was accepted.</param>
    /// <param name="port">The port of the server.</param>
    /// <param name="secure">Whether the connection is https.</param>
    public static string Header(string token, int port, bool secure) =>
        $"{Prefix}{port}={KeyOf(token)}; path=/; max-age=604800; samesite=strict; httponly{(secure ? "; secure" : "")}";
}
