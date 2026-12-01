using System.IO;
using System.Windows.Threading;
using Ample.Stairway.Playback;

namespace Ample.Stairway;

/// <summary>
/// The loop of a step editor (plan/native-studio-gaps.md F7, the web's "▶ Loop" of <c>web/app/stepseq.js</c>): the block is built and plays on its own, looped on the
/// audio clock of its player; a change of the song while it loops is built after a short pause and swapped in when the loop comes round, so the steps are heard as
/// they are edited. Its button, the block's play button, another block or Esc stop it.
/// </summary>
public partial class MainWindow
{
    private (SongDocument Doc, string Block)? stepLoop;
    private DispatcherTimer? stepLoopWatch;
    private DispatcherTimer? stepLoopPause;
    private CancellationTokenSource? stepLoopBuild;

    // called once for every song that is opened
    private void WireStepLoop(SongDocument doc)
    {
        doc.BlockLoopRequested += block => _ = ToggleStepLoopAsync(doc, block);
        doc.TextChanged += () =>
        {
            if (stepLoop is not { } now || !ReferenceEquals(now.Doc, doc)) return;
            stepLoopPause ??= NewStepLoopPause();
            stepLoopPause.Stop();   // a row of quick clicks is built once, after the last
            stepLoopPause.Start();
        };
    }

    private DispatcherTimer NewStepLoopPause()
    {
        DispatcherTimer pause = new() { Interval = TimeSpan.FromMilliseconds(400) };
        pause.Tick += (_, _) =>
        {
            pause.Stop();
            if (stepLoop is { } now) _ = SwapStepLoopAsync(now.Doc, now.Block);
        };
        return pause;
    }

    private bool SoloIs(SongDocument doc, string block) => solo is { } s && ReferenceEquals(s.Doc, doc) && s.Block == block;

    private bool StepLoopIs(SongDocument doc, string block) => stepLoop is { } s && ReferenceEquals(s.Doc, doc) && s.Block == block;

    private async Task ToggleStepLoopAsync(SongDocument doc, string block)
    {
        if (StepLoopIs(doc, block))
        {
            EndStepLoop();
            if (SoloIs(doc, block)) StopSolo();
            Status.Text = "Stopped the loop of " + block + ".";
            return;
        }

        EndStepLoop();
        stepLoop = (doc, block);
        MarkStepLoop(doc, block);
        if (!SoloIs(doc, block)) await PlayBlockAsync(doc, block, null);   // built (or from the cache) and played on its own, as its play button does
        if (!StepLoopIs(doc, block)) return;   // stopped or replaced while it was built
        if (!SoloIs(doc, block))
        {
            EndStepLoop();   // it could not be built or played: the status line says why
            return;
        }

        soloAudio.SetLoop((TimeSpan.Zero, soloAudio.Length));
        stepLoopWatch ??= NewStepLoopWatch();
        stepLoopWatch.Start();
        Status.Text = "Playing " + block + " in a loop: a change is built and comes in when the loop comes round (Loop again or Esc stops it).";
    }

    // the loop ends with the block's sound: Esc, the play button, another block or a closed song stop the sound, and so the loop
    private DispatcherTimer NewStepLoopWatch()
    {
        DispatcherTimer watch = new() { Interval = TimeSpan.FromMilliseconds(250) };
        watch.Tick += (_, _) =>
        {
            if (stepLoop is not { } now) { watch.Stop(); return; }
            if (!SoloIs(now.Doc, now.Block) && pendingBlock is null) EndStepLoop();
        };
        return watch;
    }

    private async Task SwapStepLoopAsync(SongDocument doc, string block)
    {
        if (session is not { } current || !StepLoopIs(doc, block) || !SoloIs(doc, block)) return;
        string text = doc.Text;
        if (text == soloText) return;   // the sound that loops is made from this text already
        stepLoopBuild?.Cancel();   // a newer change wins
        CancellationTokenSource cancel = new();
        stepLoopBuild = cancel;
        BuildRun run = BeginBuildLog(doc, block, "Loop block");
        (WaveSource? Sound, string Message) built;
        try
        {
            built = await Task.Run(() => current.BuildBlockAsync(doc.Path, text, block, cancel.Token, run));
        }
        catch (OperationCanceledException)
        {
            run.Fail("Build stopped: a newer change was made.", stopped: true);
            return;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            run.Fail("Not built: " + ex.Message);
            Status.Text = "The change of " + block + " was not built: " + ex.Message;
            return;
        }
        finally
        {
            if (ReferenceEquals(stepLoopBuild, cancel)) stepLoopBuild = null;
            cancel.Dispose();
        }

        if (built.Sound is not { } sound)
        {
            Status.Text = built.Message;   // the loop plays on with the sound before the change
            return;
        }

        if (!StepLoopIs(doc, block) || !SoloIs(doc, block) || doc.Text != text || !ReferenceEquals(session, current)) return;
        Stream stream;
        try
        {
            stream = await Task.Run(() => current.OpenBlockSound(sound, CancellationToken.None));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            Status.Text = "The sound of " + block + " could not be read: " + ex.Message;
            return;
        }

        if (!StepLoopIs(doc, block) || !SoloIs(doc, block) || doc.Text != text)
        {
            stream.Dispose();
            return;
        }

        Stream? before = soloStream;
        soloStream = stream;
        // at the loop's start, at the same place in the music, with a short crossfade; the new take loops over its own length
        soloAudio.SwapTo(stream, TakePlayer.SwapPoint.LoopReturn, 0, loopWholeTake: true);
        soloAudio.ReleaseWhenDone(before);
        soloText = text;
        Status.Text = "The change of " + block + " comes in when the loop comes round.";
    }

    private void EndStepLoop()
    {
        stepLoopBuild?.Cancel();
        stepLoopPause?.Stop();
        stepLoopWatch?.Stop();
        if (stepLoop is not { } was) return;
        stepLoop = null;
        soloAudio.SetLoop(null);
        MarkStepLoop(was.Doc, null);
    }

    private void MarkStepLoop(SongDocument doc, string? block)
    {
        if (doc.ShowBlockLoop(block) && ReferenceEquals(ActiveSong, doc)) ShowProperties();   // the Loop button of the step editor says what plays
    }
}
