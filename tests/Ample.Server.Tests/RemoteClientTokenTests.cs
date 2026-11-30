using System.Net;
using Ample.VisualStudio.Remote;

namespace Ample.Server.Tests;

/// <summary>The remote client with a session token from the person's credential store, and with a response that is read as a stream. A fake handler stands in for the server.</summary>
public sealed class RemoteClientTokenTests
{
    private sealed class FakeServer(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        public List<(string Method, string Path, string? Token)> Seen { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Seen) Seen.Add((request.Method.Method, request.RequestUri!.AbsolutePath, request.Headers.TryGetValues("X-Ample-Token", out IEnumerable<string>? v) ? v.Single() : null));
            return answer(request, cancellationToken);
        }
    }

    private static Task<HttpResponseMessage> Reply(HttpStatusCode status, string body = "ok") => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });

    private static RemoteOptions WithToken(Func<string?> token, Func<string?>? password = null) => new()
    {
        Url = "http://127.0.0.1:9",
        Mode = RemoteMode.Direct,
        User = "koda",
        TokenProvider = token,
        PasswordProvider = password ?? (() => throw new InvalidOperationException("a password must not be asked for")),
        Backoff = [TimeSpan.FromMilliseconds(5)],
    };

    [Fact]
    public async Task A_token_from_the_provider_is_sent_and_no_login_is_made()
    {
        FakeServer server = new((_, _) => Reply(HttpStatusCode.OK));
        using RemoteClient client = new(WithToken(() => "token-one"), server);
        Assert.Equal("ok", await client.GetStringAsync("/api/ping"));
        Assert.Equal([("GET", "/api/ping", "token-one")], server.Seen);
    }

    [Fact]
    public async Task A_token_the_server_refuses_ends_the_request_without_a_second_try_or_a_password()
    {
        FakeServer server = new((_, _) => Reply(HttpStatusCode.Unauthorized));
        int passwordAsked = 0;
        using RemoteClient client = new(WithToken(() => "stale", () => { passwordAsked++; return "pw"; }), server);
        RemoteAuthException refused = await Assert.ThrowsAsync<RemoteAuthException>(() => client.GetStringAsync("/api/ping"));
        Assert.Contains("refused the session token", refused.Message, StringComparison.Ordinal);
        Assert.Single(server.Seen);   // one request: no retry with the same token
        Assert.DoesNotContain(server.Seen, s => s.Path == "/api/login");
        Assert.Equal(0, passwordAsked);
    }

    [Fact]
    public async Task After_a_refused_token_the_provider_is_asked_again_and_a_new_token_is_used()
    {
        string current = "stale";
        FakeServer server = new((request, _) => Reply(request.Headers.GetValues("X-Ample-Token").Single() == "fresh" ? HttpStatusCode.OK : HttpStatusCode.Unauthorized));
        using RemoteClient client = new(WithToken(() => current), server);
        await Assert.ThrowsAsync<RemoteAuthException>(() => client.GetStringAsync("/api/ping"));
        current = "fresh";   // the person sets a new token
        Assert.Equal("ok", await client.GetStringAsync("/api/ping"));
        Assert.Equal(["stale", "fresh"], server.Seen.Select(s => s.Token));
    }

    [Fact]
    public async Task No_token_in_the_store_says_so_and_does_not_fall_back_to_a_password()
    {
        FakeServer server = new((_, _) => Reply(HttpStatusCode.OK));
        using RemoteClient client = new(WithToken(() => null), server);
        RemoteAuthException missing = await Assert.ThrowsAsync<RemoteAuthException>(() => client.GetStringAsync("/api/ping"));
        Assert.Contains("no session token", missing.Message, StringComparison.Ordinal);
        Assert.Empty(server.Seen);
    }

    // a body that counts how much of it was read
    private sealed class CountingStream(int length) : Stream
    {
        private int position;

        public int Reads { get; private set; }

        public bool Closed { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => length;

        public override long Position { get => position; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Reads++;
            int n = Math.Min(count, length - position);
            Array.Fill(buffer, (byte)7, offset, n);
            position += n;
            return n;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            Closed = true;
            base.Dispose(disposing);
        }
    }

    [Fact]
    public async Task With_response_headers_read_the_body_is_not_read_until_the_caller_reads_it_and_closing_the_response_closes_it()
    {
        CountingStream body = new(1_000_000);
        FakeServer server = new((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) }));
        using RemoteClient client = new(WithToken(() => "t"), server);
        HttpResponseMessage response = await client.SendAsync(b => new HttpRequestMessage(HttpMethod.Get, b + "/api/file"), HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(0, body.Reads);   // the answer is here before the body is
        byte[] first = new byte[10];
        Assert.Equal(10, await (await response.Content.ReadAsStreamAsync()).ReadAsync(first));
        Assert.True(body.Reads > 0);
        Assert.False(body.Closed);
        response.Dispose();
        Assert.True(body.Closed);
    }

    [Fact]
    public async Task The_default_overload_reads_the_whole_body_first()
    {
        CountingStream body = new(100_000);
        FakeServer server = new((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) }));
        using RemoteClient client = new(WithToken(() => "t"), server);
        using HttpResponseMessage response = await client.SendAsync(b => new HttpRequestMessage(HttpMethod.Get, b + "/api/file"));
        Assert.True(body.Reads > 0);
    }

    [Fact]
    public async Task A_request_that_is_cancelled_is_cancelled_and_not_retried_as_a_lost_connection()
    {
        using CancellationTokenSource cancel = new();
        FakeServer server = new(async (_, token) =>
        {
            cancel.Cancel();
            await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using RemoteClient client = new(WithToken(() => "t"), server);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.SendAsync(b => new HttpRequestMessage(HttpMethod.Get, b + "/api/x"), HttpCompletionOption.ResponseHeadersRead, cancel.Token));
        Assert.Single(server.Seen);
    }
}
