using System.Windows.Threading;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>
/// The Hear button of Properties and of the editor windows: one block live on its own, so a knob is heard while it turns. While the song plays live, only the lines of the
/// block are heard at their place in the song; else the song starts live at the first notes of the block, and those bars go round.
/// The M and S marks of the person are not touched: what is heard alone lies over them (<see cref="SongDocument.HeardAlone"/>).
/// </summary>
public partial class MainWindow
{
    private sealed record Hearing(SongDocument Doc, string Block)
    {
        // what goes round, in seconds; null: the song plays on
        public (double From, double To)? Loop { get; init; }

        // the button started the playback, so it stops it too
        public bool Started { get; init; }

        // it began at the place where the song played in another mode or stood paused, and stays there
        public bool AtPlace { get; init; }

        // the playback it belongs to: FuseChainHost.Asked
        public int Playback { get; init; }
    }

    private Hearing? hearing;
    private int hearAsked;
    private SongDocument? hearWaits;   // the song whose notes a press waits for
    private DispatcherTimer? hearClock;
    private bool hearInside;   // the place is in the bars that go round
    private bool hearJumped;   // the person jumped since the last look (SeekTo)
    private bool hearSounded;
    private int hearSilent;   // looks in a row without a playback
    private int hearGone;   // looks in a row without the block in the song

    /// <summary>For a test: holds a press at the place where it waits for the notes.</summary>
    internal Func<bool>? HearHeld { get; set; }

    /// <summary>For a test: whether a block is being built to be played.</summary>
    internal bool BuildsABlock => pendingBlock is not null;

    /// <summary>For a test: whether the take of a block plays.</summary>
    internal bool PlaysABlock => solo is not null;

    /// <summary>Whether the bars of the block go round, whatever Loop says.</summary>
    internal bool HearGoesRound => hearing is { Loop: not null };

    /// <summary>For a test: the play button of a block.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The task.</returns>
    internal Task PlayBlock(SongDocument doc, string block) => PlayBlockAsync(doc, block, null);

    // called once for every song that is opened
    private void WireHear(SongDocument doc)
    {
        // fire-and-forget-ok: ToggleHearAsync says in the status line why a block is not heard
        doc.HearRequested += block => _ = ToggleHearAsync(doc, block);
        doc.LineMarksChanged += byHand =>
        {
            if (byHand && hearing is { } now && ReferenceEquals(now.Doc, doc)) EndHearing(stop: false);   // M or S by hand: the marks count again
        };
        doc.BlockRenamed += (from, to) =>
        {
            if (hearing is not { } now || !ReferenceEquals(now.Doc, doc) || now.Block != from) return;
            hearing = now with { Block = to };
            doc.ShowHeardAlone(to);
        };
        doc.Closed += () =>
        {
            if (ReferenceEquals(hearWaits, doc)) ForgetHearAsked();
            if (hearing is { } now && ReferenceEquals(now.Doc, doc)) EndHearing(stop: false);   // closing stops the playback itself
        };
    }

    private async Task ToggleHearAsync(SongDocument doc, string block)
    {
        if (RefusedInLook("Hear a block")) return;
        int asked = ++hearAsked;
        hearWaits = null;
        bool started = hearing is { Started: true } mine && HearOwnsPlayback(mine);
        if (hearing is { } now && ReferenceEquals(now.Doc, doc) && now.Block == block)
        {
            EndHearing(stop: started);
            Status.Text = started ? "Stopped " + block + "." : "The whole song again.";
            return;
        }

        if (FuseChainHost.Shared is not { } live) return;
        if (doc.LinesWith(block).Count == 0)
        {
            Say($"{block} is on no line, so it has no sound of its own.");
            return;
        }

        CancelOlderSounds();
        PlaybackNow was = SoundingNow(live);
        hearWaits = doc;
        (int From, int To)? bars = doc.BarsOf(doc.LinesWith(block), out bool known);
        for (int i = 0; i < 40 && asked == hearAsked && (!known || HearHeld?.Invoke() == true); i++)
        {
            await Task.Delay(50);   // the notes are read beside the window
            if (asked == hearAsked) bars = doc.BarsOf(doc.LinesWith(block), out known);   // the lines too: the song can be another one by now
        }

        if (asked != hearAsked) return;   // another press, Stop, another start, or the song was closed
        hearWaits = null;
        if (HearLoop.Replaced(was, SoundingNow(live))) return;   // something else was played meanwhile: that counts
        if (doc.LinesWith(block).Count == 0) return;
        BeginHearing(live, doc, block, bars, started);
    }

    private void BeginHearing(FuseChainHost live, SongDocument doc, string block, (int From, int To)? bars, bool started)
    {
        if (hearing is { } other && !ReferenceEquals(other.Doc, doc)) EndHearing(stop: false);
        bool here = live.Playing && ReferenceEquals(live.PlayingSong, doc);
        // a pause counts as a place too: the block is heard from there. After it the song stands at its start place, as after every Stop
        double? at = here ? live.PositionSeconds : ReferenceEquals(doc, playingSong) && (audio.Playing || transportPaused) ? audio.Position.TotalSeconds : null;
        bool atPlace = at is not null && (!started || hearing is { AtPlace: true });
        bool own = !atPlace;
        (double From, double To)? loop = own && bars is { } b
            ? (SongPlaces.SecondsAt(doc.Parsed?.Project, b.From), SongPlaces.SecondsAt(doc.Parsed?.Project, b.To)) : null;
        hearing = new Hearing(doc, block) { Loop = loop, Started = started || own, AtPlace = atPlace, Playback = live.Asked };
        doc.ShowHeardAlone(block);
        bool heard = here && !transportPaused && live.HearLines(doc) == LineMarksHeard.Heard;
        if (!heard)
        {
            StopAudio(keepPosition: true);   // a build, a block or a mode that plays takes: no line can be taken out of those
            if (!live.PlayPulse(doc, everyLine: true))
            {
                EndHearing(stop: false);
                Say("Hear needs a master block.");
                return;
            }

            // also at a place: the person asked for another mode or for a pause, so this playback does not go on without the button
            hearing = hearing is { } begun ? begun with { Started = true, Playback = live.Asked } : null;
            live.StartAt(own ? loop?.From ?? 0 : at ?? 0);
        }
        else if (own && loop is { } from)
        {
            live.SeekSeconds(from.From);   // from one block to the next: the bars of the new one
        }

        (hearInside, hearJumped, hearSounded, hearSilent, hearGone) = (true, false, heard, 0, 0);
        hearClock ??= NewHearClock();
        hearClock.Start();
        Status.Text = $"Only {block}, live. The song is not changed.";
    }

    // a build that was asked for before the press would come through it when it is ready
    private void CancelOlderSounds()
    {
        if (builds.ManualBusy) builds.CancelAll();
        blockBuild?.Cancel();
        if (pendingBlock is { } waiting) waiting.Doc.ShowSoloPlay(null, 0);
        pendingBlock = null;
    }

    /// <summary>Stop or another start: a press that still waits for the notes may not start anything any more.</summary>
    private void ForgetHearAsked()
    {
        hearAsked++;
        hearWaits = null;
    }

    private PlaybackNow SoundingNow(FuseChainHost live) => new(live.Asked, audio.Playing ? playingSong : null, solo);

    // the button may only move or stop the playback it was pressed for: another Play, also of the same song, is not its own
    private bool HearOwnsPlayback(Hearing now) => FuseChainHost.Shared is { } live && !audio.Playing
        && HearLoop.Owns(now.Playback, live.Asked, now.Doc, live.Playing && !live.Making ? live.PlayingSong : null);

    private DispatcherTimer NewHearClock()
    {
        DispatcherTimer clock = new() { Interval = TimeSpan.FromMilliseconds(33) };
        clock.Tick += (_, _) => LookAtHearing();
        return clock;
    }

    internal void LookAtHearing()
    {
        if (hearing is not { } now || FuseChainHost.Shared is not { } live)
        {
            hearClock?.Stop();
            return;
        }

        if (!HearOwnsPlayback(now))
        {
            EndHearing(stop: false);
            return;
        }

        // taken out of the song (while it is typed a block can be away for a moment)
        hearGone = !now.Doc.IsChecking && now.Doc.Parsed is { } song && song.Blocks.All(b => b.Name != now.Block) ? hearGone + 1 : 0;
        if (hearGone > 30)
        {
            EndHearing(stop: now.Started);
            Status.Text = now.Block + " is not in the song any more.";
            return;
        }

        if (!live.Playing && !live.Making)
        {
            // a start or a jump has a moment without a playback; a start that never comes ends after a while
            if (++hearSilent > (hearSounded ? 10 : 450)) EndHearing(stop: false);
            return;
        }

        hearSilent = 0;
        if (!live.Playing || live.Making) return;
        hearSounded = true;
        if (now.Loop is not { } loop || transportPaused) return;
        if (live.Recording)
        {
            hearing = now with { Loop = null };   // a take goes on: a jump back would put its notes after the bars
            return;
        }

        (bool back, hearInside) = HearLoop.Look(hearInside, hearJumped, live.PositionSeconds, loop.From, loop.To);
        hearJumped = false;
        if (back) live.SeekSeconds(loop.From);
    }

    /// <summary>Ends hearing one block: the lines are heard as the marks of the person say.</summary>
    /// <param name="stop">Whether the playback stops too.</param>
    private void EndHearing(bool stop)
    {
        if (hearing is not { } was) return;
        hearing = null;
        hearClock?.Stop();
        if (stop)
        {
            StopAudio();   // first: nothing of the other lines is heard
            ShowStartPlace(was.Doc);
        }

        was.Doc.ShowHeardAlone(null);
    }
}
