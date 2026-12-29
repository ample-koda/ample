using System.IO;
using System.Windows.Threading;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>
/// The loop of a step editor (plan/native-studio-gaps.md F7, the web's "▶ Loop" of <c>web/app/stepseq.js</c>): the block is built and plays on its own, looped on the
/// audio clock of its player; a change of the song while it loops is built after a short pause and swapped in when the loop comes round, so the steps are heard as
/// they are edited. Its button, the block's play button, another block or Esc stop it.
/// </summary>
public partial class MainWindow
{
    private (SongDocument Doc, string Block)? stepLoop;
    private PatternChoice.Draft? patternLoop;   // PAT: the pattern alone, and the bars that go round; null: the block of a step editor, all of it
    private bool loopOfWindow;   // the pattern that goes round is the one of the Patterns window, not the one of the rack
    private DispatcherTimer? stepLoopWatch;
    private DispatcherTimer? stepLoopPause;
    private CancellationTokenSource? stepLoopBuild;

    // called once for every song that is opened
    private void WireStepLoop(SongDocument doc)
    {
        doc.StrumRequested += block => ShowStrum(doc, block);
        doc.BlockLoopRequested += block => _ = ToggleStepLoopAsync(doc, block);
        doc.PatternLoopRequested += block =>
        {
            // fire-and-forget-ok: both say in the status line why a pattern could not be made or played
            _ = StepLoopIs(doc, block) ? ToggleStepLoopAsync(doc, block) : LoopPatternAsync(doc, block, window: true);
        };
        doc.PatternShown += _ => { if (ReferenceEquals(doc, ActiveDocument)) ShowPatternSwitch(); };
        doc.PatternShown += block => { if (patternLoop is not null && StepLoopIs(doc, block)) SwapSoon(); };   // the pattern that is shown is the one that is heard
        doc.TextChanged += () => { if (stepLoop is { } now && ReferenceEquals(now.Doc, doc)) SwapSoon(); };
    }

    private void SwapSoon()
    {
        stepLoopPause ??= NewStepLoopPause();
        stepLoopPause.Stop();   // a row of quick clicks is built once, after the last
        stepLoopPause.Start();
    }

    // the pattern of a block that goes round alone, or null when the block plays what it has in the song
    private string? PatternAlone(SongDocument doc, string block) =>
        patternLoop is { } draft && StepLoopIs(doc, block) ? (draft.Pattern.Length > 0 ? draft.Pattern : DrumPatternSet.Main) : null;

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
        Status.Text = "Playing " + block + " in a loop. A change plays next loop. Loop again or Esc stops it.";
        _ = SwapStepLoopAsync(doc, block);   // fire-and-forget-ok: it says itself what fails. A change made while the sound was made comes in now
    }

    /// <summary>PAT: the pattern of a block goes round. Only that block is made, with that pattern alone, so it plays at once; a step that changes is heard when it comes round.</summary>
    private async Task LoopPatternAsync(SongDocument doc, string block, bool window = false)
    {
        (PatternChoice.Draft? draft, string? why) = PatternDraft(doc, block, window);
        if (draft is null)
        {
            Say(why + (why?.EndsWith('.') == true ? string.Empty : "."));
            return;
        }

        EndStepLoop();
        stepLoop = (doc, block);
        patternLoop = draft;
        loopOfWindow = window;
        MarkStepLoop(doc, block);
        RefreshTransport();
        string asked = doc.Text;
        await PlayBlockAsync(doc, block, null, draft.Text);
        if (!StepLoopIs(doc, block)) return;   // stopped or replaced while it was made
        if (!SoloIs(doc, block))
        {
            if (doc.Text != asked)
            {
                await LoopPatternAsync(doc, block, window);   // a step was changed while the first sound was made: that sound is of the pattern before it
                return;
            }

            EndStepLoop();   // it could not be made or played: the status line says why
            RefreshTransport();
            return;
        }

        SetPatternRegion(doc, block, draft.Bars);
        stepLoopWatch ??= NewStepLoopWatch();
        stepLoopWatch.Start();
        FollowWithMetronome();
        RefreshTransport();
        Status.Text = $"Playing {(draft.Pattern.Length > 0 ? $"pattern {draft.Pattern} of {block}" : $"the pattern of {block}")} in a loop. You hear a change the next time it repeats.";
        _ = SwapStepLoopAsync(doc, block);   // fire-and-forget-ok: it says itself what fails. A change made while the sound was opened comes in now
    }

    // the pattern alone, from the song as it is now
    private (PatternChoice.Draft? Made, string? Why) PatternDraft(SongDocument doc, string block, bool window)
    {
        if (session is not { } current) return (null, "Open a song first");
        try
        {
            // the pattern that is open in the rack or the sequencer (Nectar 2), when it is one of this block
            OpenPattern? open = window ? doc.PatternInWindow(block) : doc.PatternInRack() is { } shown && shown.Block == block ? shown : null;
            return PatternChoice.Of(doc.Text, current.Parse, block, SequenceTextOf(doc, block), open?.Pattern, open?.Bars);
        }
        catch (Exception e) when (e is Ample.Core.Abstractions.AmpleException or IOException or UnauthorizedAccessException)
        {
            return (null, "The sequence cannot be read: " + e.Message);
        }
    }

    // the sequence of a sequencer: kept in the song, or its file inside the project
    private static string? SequenceTextOf(SongDocument doc, string block)
    {
        if (doc.Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is not { Type: "sequencer" } node) return null;
        if (EmbeddedSequence.Read(doc.Text, node.Line) is { } kept) return kept;
        if (PlaylistEditors.FileOf(node) is not { Length: > 0 } file) return null;
        string full = Ample.Audio.Engine.EngineFiles.Resolve(doc.ProjectRoot, file);   // refuses a path or a link that leads out of the project
        return File.Exists(full) ? File.ReadAllText(full) : null;
    }

    private void SetPatternRegion(SongDocument doc, string block, int bars)
    {
        ProjectInfo? project = doc.Parsed?.Project;
        int first = doc.Parsed?.Blocks.FirstOrDefault(b => b.Name == block)?.Parts.Select(p => p.At).DefaultIfEmpty(1).Min() ?? 1;
        soloAudio.SetLoop((TimeSpan.Zero, TimeSpan.FromSeconds(SongPlaces.SecondsAt(project, first + bars) - SongPlaces.SecondsAt(project, first))));
    }

    /// <summary>Whether a pattern goes round, or is being made for that.</summary>
    private bool PatternLoops => playsPattern && stepLoop is not null;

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
        string written = doc.Text, text = written;
        int bars = 0;
        if (patternLoop is not null)
        {
            if (PatternDraft(doc, block, loopOfWindow).Made is not { } draft) return;   // half a line while somebody types: the loop plays on
            (patternLoop, text, bars) = (draft, draft.Text, draft.Bars);
        }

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

        if (!StepLoopIs(doc, block) || !SoloIs(doc, block) || doc.Text != written || !ReferenceEquals(session, current)) return;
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

        if (!StepLoopIs(doc, block) || !SoloIs(doc, block) || doc.Text != written)
        {
            stream.Dispose();
            return;
        }

        Stream? before = soloStream;
        soloStream = stream;
        // at the loop's start, at the same place in the music, with a short crossfade; the new take loops over its own length
        soloAudio.SwapTo(stream, TakePlayer.SwapPoint.LoopReturn, 0, loopWholeTake: bars == 0);
        if (bars > 0) SetPatternRegion(doc, block, bars);
        soloAudio.ReleaseWhenDone(before);
        soloText = text;
        Status.Text = "Change of " + block + " plays next loop.";
    }

    private void EndStepLoop()
    {
        stepLoopBuild?.Cancel();
        stepLoopPause?.Stop();
        stepLoopWatch?.Stop();
        if (stepLoop is not { } was) return;
        stepLoop = null;
        patternLoop = null;
        loopOfWindow = false;
        soloAudio.SetLoop(null);
        MarkStepLoop(was.Doc, null);
        RefreshTransport();   // PAT: the Play button stops showing a loop
    }

    private void MarkStepLoop(SongDocument doc, string? block)
    {
        if (doc.ShowBlockLoop(block) && ReferenceEquals(ActiveSong, doc)) ShowProperties();   // the Loop button of the step editor says what plays
    }
}
