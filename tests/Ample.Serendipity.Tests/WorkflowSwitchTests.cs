using System.IO;
using System.Security.Cryptography;
using System.Windows;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Section 12 of the Nectar assignment, switching back: a song made in Nectar opens in AMPLE with its blocks and cables on the board, and no choice of a way of working writes in the
/// song, changes the key of a take or its bytes. The web Studio has the same in spec-tests/parity/nectar-switch.spec.ts, with the same song.
/// </summary>
[Collection(WorkflowAlone.Name)]
public sealed class WorkflowSwitchTests : IDisposable
{
    private static readonly string Song =
        File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "nectar", "switch-song.amplet")).Replace("\r\n", "\n", StringComparison.Ordinal);

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-switch-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        StudioBehaviour.Attach(null);
        KeyMap.ActiveProfile = KeyMap.ProfileVisualStudio;
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    private Task<StudioSession> Open(string name) => StudioSession.OpenAsync(Path.Combine(folder, name), StudioSession.FindAmpleRoot());

    private static async Task<(string Take, string Bytes, string Message)> Build(StudioSession session)
    {
        BuildOutcome made = await session.BuildAsync(session.FirstSong, Song);
        Assert.True(made.Audio is not null && made.MasterTakeId is not null, made.Message);
        await using Stream audio = made.Audio;
        return (made.MasterTakeId, Convert.ToHexString(await SHA256.HashDataAsync(audio)), made.Message);
    }

    [Fact]
    public async Task A_song_made_in_Nectar_opens_in_AMPLE_with_its_blocks_and_cables_and_not_a_character_changes()
    {
        using StudioSession session = await Open("project");
        WpfThread.Run(() =>
        {
            StudioBehaviour.Attach(new StudioSettings());
            StudioBehaviour.Choose(Workflow.Nectar);
            SongDocument doc = new(session, Path.Combine(folder, "project", "switch.amplet"), Song);
            Window window = new() { Width = 1200, Height = 800, Content = doc, ShowActivated = false };
            window.Show();
            try
            {
                WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 60_000);
                doc.ApplyLayout();
                Assert.True(doc.HasLanes);
                long revision = doc.Revision;
                foreach (string workflow in new[] { Workflow.Ample, Workflow.Nectar, Workflow.Ample })
                {
                    StudioBehaviour.Choose(workflow);
                    doc.ApplyLayout();
                    WpfThread.PumpUntil(() => !doc.IsChecking, 0, 60_000);
                    Assert.Equal(workflow == Workflow.Nectar, doc.HasLanes);
                    Assert.Equal(Song, doc.Text);
                    Assert.Equal(revision, doc.Revision);
                }

                BlockGraph board = BlockGraph.From(doc.Parsed!, doc.Parsed!.Spec ?? session.Spec);
                Assert.Equal(["band", "bass", "beat", "console", "out", "riff", "room"], board.Nodes.Select(n => n.Name).Order(StringComparer.Ordinal));
                Assert.Equal(6, board.Links.Count);
                Assert.DoesNotContain(doc.Parsed.Diagnostics, d => d.Severity == Severity.Error);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task Switching_the_workflow_renders_nothing_again_and_a_computer_without_Nectar_makes_the_same_bytes()
    {
        using StudioSession session = await Open("nectar");
        StudioBehaviour.Attach(new StudioSettings());
        StudioBehaviour.Choose(Workflow.Nectar);
        (string take, string bytes, _) = await Build(session);
        foreach (string workflow in new[] { Workflow.Ample, Workflow.Nectar })
        {
            StudioBehaviour.Choose(workflow);
            (string again, string same, string message) = await Build(session);
            Assert.Equal((take, bytes), (again, same));
            Assert.Contains(" 0 rendered)", message, StringComparison.Ordinal);
        }

        // every value of every behaviour, by itself
        foreach (Behaviour behaviour in Workflow.Behaviours)
        {
            foreach (string value in behaviour.Values) StudioBehaviour.Set(behaviour.Key, value);
            Assert.Equal(take, (await Build(session)).Take);
            StudioBehaviour.Set(behaviour.Key, null);
        }

        // a project of its own, by somebody who never chose: rendered from nothing, the same sound
        StudioBehaviour.Attach(new StudioSettings());
        using StudioSession other = await Open("ample");
        Assert.Equal(bytes, (await Build(other)).Bytes);
    }
}
