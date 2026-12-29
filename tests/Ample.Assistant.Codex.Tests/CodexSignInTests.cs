namespace Ample.Assistant.Codex.Tests;

/// <summary>The sign-in with a code: only a page of OpenAI is shown, and it ends in every way it can end.</summary>
public sealed class CodexSignInTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-codexsignin-" + Guid.NewGuid().ToString("N"));

    public CodexSignInTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        try { Directory.Delete(folder, true); } catch (IOException) { /* a child may still hold the folder */ }
    }

    private CodexSignIn Start(string url, string then = "")
    {
        string script = Path.Combine(folder, "fake-" + Guid.NewGuid().ToString("N") + ".js");
        File.WriteAllText(
            script,
            "const send=o=>console.log(JSON.stringify({jsonrpc:'2.0',...o}));"
            + "require('readline').createInterface({input:process.stdin}).on('line',l=>{const m=JSON.parse(l);if(m.id===undefined)return;"
            + "if(m.method==='initialize')return send({id:m.id,result:{}});"
            + "if(m.method==='account/login/start'){send({id:m.id,result:{userCode:'ABCD-1234',verificationUrl:'" + url + "'}});" + then + "}});");
        return new CodexSignIn(TestHost.Host, script, Path.Combine(folder, "home"), folder);
    }

    [Theory]
    [InlineData("https://auth.openai.com/codex/device", true)]
    [InlineData("https://openai.com/x", true)]
    [InlineData("https://chatgpt.com/auth/device", true)]
    [InlineData("http://auth.openai.com/codex/device", false)]
    [InlineData("https://openai.com.evil.example/", false)]
    [InlineData("https://evil.example/openai.com", false)]
    [InlineData("https://notopenai.com/", false)]
    [InlineData("https://user" + "@auth.openai.com/", false)]
    [InlineData("https://auth.openai.com:8443/", false)]
    [InlineData("file:///C:/Windows/System32/calc.exe", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("calc.exe", false)]
    [InlineData("", false)]
    public void Only_an_https_address_on_the_sign_in_hosts_of_openai_is_a_sign_in_page(string url, bool expected) =>
        Assert.Equal(expected, CodexSignIn.IsSignInAddress(url));

    [Theory]
    [InlineData("https://openai.com.evil.example/codex/device")]
    [InlineData("http://auth.openai.com/codex/device")]
    [InlineData("")]
    public async Task A_page_that_is_not_of_openai_is_never_given_to_the_person(string url)
    {
        await using CodexSignIn signIn = Start(url);
        CodexTestException refused = await Assert.ThrowsAsync<CodexTestException>(() => signIn.BeginAsync(CancellationToken.None));
        Assert.Equal(CodexProblem.SignIn, refused.Problem);
        Assert.Equal((string.Empty, string.Empty), (signIn.Address, signIn.Code));
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false,error:'denied'", false)]
    public async Task What_codex_says_is_how_it_ended(string success, bool linked)
    {
        await using CodexSignIn signIn = Start("https://auth.openai.com/codex/device", "send({method:'account/login/completed',params:{success:" + success + "}});");
        await signIn.BeginAsync(CancellationToken.None);
        Assert.Equal(("https://auth.openai.com/codex/device", "ABCD-1234"), (signIn.Address, signIn.Code));
        CodexSignInResult result = await signIn.WaitAsync(CodexSignIn.Limit).WaitAsync(Patience);
        Assert.Equal(new CodexSignInResult(linked, false, linked ? null : "denied"), result);
    }

    [Fact]
    public async Task A_codex_that_stops_ends_the_sign_in_in_place_of_waiting_for_ever()
    {
        await using CodexSignIn signIn = Start("https://auth.openai.com/codex/device", "setTimeout(()=>process.exit(1),300);");
        await signIn.BeginAsync(CancellationToken.None);
        CodexSignInResult result = await signIn.WaitAsync(CodexSignIn.Limit).WaitAsync(Patience);
        Assert.False(result.Linked);
        Assert.Contains("stopped", result.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_code_that_nobody_uses_ends_at_the_limit_and_a_late_answer_changes_nothing()
    {
        Assert.Equal(TimeSpan.FromMinutes(15), CodexSignIn.Limit);
        await using CodexSignIn signIn = Start("https://auth.openai.com/codex/device");
        await signIn.BeginAsync(CancellationToken.None);
        CodexSignInResult result = await signIn.WaitAsync(TimeSpan.FromMilliseconds(50)).WaitAsync(Patience);
        Assert.Contains("not used in time", result.Problem, StringComparison.Ordinal);
        signIn.Cancel();
        Assert.Equal(result, await signIn.WaitAsync(CodexSignIn.Limit).WaitAsync(Patience));
    }

    [Fact]
    public async Task Cancel_and_closing_both_let_the_one_who_waits_go()
    {
        CodexSignIn signIn = Start("https://auth.openai.com/codex/device");
        await signIn.BeginAsync(CancellationToken.None);
        Task<CodexSignInResult> waits = signIn.WaitAsync(CodexSignIn.Limit);
        await signIn.DisposeAsync();
        Assert.True((await waits.WaitAsync(Patience)).Cancelled);
        Assert.True(signIn.Rpc.Ended.IsCompleted);
    }

    [Fact]
    public async Task Whoever_cancels_and_whoever_waits_close_the_process_once()
    {
        CodexSignIn signIn = Start("https://auth.openai.com/codex/device");
        await signIn.BeginAsync(CancellationToken.None);
        int closed = 0;
        signIn.Rpc.BeforeLetGo = () => Interlocked.Increment(ref closed);

        // as the server does it: a cancel closes the sign-in, which lets the one that waits go, and that one closes it as well
        async Task Follow()
        {
            await signIn.WaitAsync(CodexSignIn.Limit);
            await signIn.DisposeAsync();
            Assert.Equal(1, Volatile.Read(ref closed));   // the second one waits until the process is let go of
        }

        Task follows = Follow();
        await signIn.DisposeAsync();
        await follows.WaitAsync(Patience);
        await signIn.DisposeAsync();
        Assert.Equal(1, closed);
    }
}
