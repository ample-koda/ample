using System.Text.Json.Nodes;

namespace Ample.Assistant.Codex.Tests;

/// <summary>Finding 153: a conversation loses what is taken away and never gets more than it was started with.</summary>
public sealed class CodexAccessTests : IDisposable
{
    private static readonly CodexAccess Wide = new("/a", OwnTools: true, Inherit: true, "danger-full-access", "never");
    private static readonly CodexAccess Tight = new("/b", OwnTools: false, Inherit: false, "read-only", "untrusted");
    private readonly string home = Path.Combine(Path.GetTempPath(), "ample-codexaccess-" + Guid.NewGuid().ToString("N")[..8]);

    public CodexAccessTests() => Directory.CreateDirectory(home);

    public void Dispose()
    {
        try { Directory.Delete(home, recursive: true); } catch (IOException) { /* a process still holds it */ }
    }

    [Fact]
    public void Less_counts_and_more_never_does()
    {
        Assert.Equal(Tight with { CodexHome = "/a" }, Wide.Narrowed(Tight));   // the home stays: the thread is kept there
        Assert.Equal(Tight, Tight.Narrowed(Wide));
        Assert.False(Tight.Tightened(Wide));
        Assert.False(Wide.Tightened(Wide with { CodexHome = "/c" }));
        foreach (CodexAccess less in (CodexAccess[])[Wide with { OwnTools = false }, Wide with { Inherit = false }, Wide with { Sandbox = "workspace-write" }, Wide with { Approval = "on-request" }])
        {
            Assert.True(Wide.Tightened(less));
            Assert.False(less.Tightened(Wide));
        }

        Assert.Equal(("read-only", "untrusted"), (Wide.Narrowed(Wide with { Sandbox = "new-word" }).Sandbox, Wide.Narrowed(Wide with { Approval = "new-word" }).Approval));
    }

    [Fact]
    public void Only_the_own_tools_and_full_access_stop_a_turn_that_runs()
    {
        Assert.True(Wide.MustStop(Wide with { OwnTools = false }));
        Assert.True(Wide.MustStop(Wide with { Sandbox = "workspace-write" }));
        Assert.False(Wide.MustStop(Wide with { Inherit = false, Approval = "untrusted" }));
        Assert.False(Tight.MustStop(Tight));
        Assert.False((Tight with { Sandbox = "workspace-write" }).MustStop(Tight));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_turn_whose_own_tools_are_taken_away_is_interrupted_and_its_process_is_gone(bool revoke)
    {
        string log = Path.Combine(home, "asked.log");
        string fake = Path.Combine(home, "fake-codex.js");
        File.WriteAllText(fake, "require('readline').createInterface({input:process.stdin}).on('line',l=>{const m=JSON.parse(l);if(m.id===undefined)return;"
            + "require('fs').appendFileSync(" + JsonValue.Create(log)!.ToJsonString() + ",m.method+' '+JSON.stringify(m.params)+'\\n');"
            + "console.log(JSON.stringify({id:m.id,result:m.method==='config/read'?{config:{},layers:[]}:{}}));});");
        CodexAccess access = Wide with { CodexHome = home };
        await using CodexRpc rpc = await TestHost.Host.OpenAsync(fake, access, home, false, [], _ => { }, null, CancellationToken.None);
        TaskCompletionSource turn = new();
        int looks = 0;
        CodexAccess Now()
        {
            if (++looks == 3 && !revoke) turn.SetResult();
            return looks >= 3 && revoke ? access with { OwnTools = false } : access;
        }

        CodexTurnEnd end = await rpc.WaitTurnAsync(turn.Task, Now, TimeSpan.FromMilliseconds(20), TimeSpan.FromSeconds(30), ("t1", "u1"), CancellationToken.None);
        Assert.Equal(revoke ? CodexTurnEnd.Revoked : CodexTurnEnd.Done, end);
        Assert.Equal(revoke, (await File.ReadAllTextAsync(log)).Contains("turn/interrupt {\"threadId\":\"t1\",\"turnId\":\"u1\"}", StringComparison.Ordinal));
        if (revoke) await rpc.Ended.WaitAsync(TimeSpan.FromSeconds(30));
        else Assert.False(rpc.Exited);
        Assert.Equal(
            CodexTurnEnd.Waiting,
            await rpc.WaitTurnAsync(new TaskCompletionSource().Task, () => access, TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(50), ("t1", "u1"), CancellationToken.None));
    }
}
