using System.IO;
using System.Windows;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>Which of the two versions of the song sounds while an older state is looked at.</summary>
internal enum LookSide
{
    /// <summary>The song of the checkpoint.</summary>
    Then,

    /// <summary>The song as it is now, with what is not saved.</summary>
    Now,
}

/// <summary>
/// Playing in Look only: Play makes the sound of the checkpoint, and Then and Now switch between it and the song as it is now, at the same bar. Both are built in a
/// folder of their own (<see cref="StudioSession.BuildBesideAsync"/>), so nothing is saved.
/// </summary>
public partial class MainWindow
{
    private readonly Dictionary<LookSide, (string Take, ProjectInfo? Project)> lookSounds = [];   // what was built since this song is shown
    private (BuildTicket Ticket, LookSide Side)? lookMaking;   // the version that is made now, and plays when it is ready
    private double? lookPlace;   // the bar where the next Play starts, after a switch while the sound was paused

    /// <summary>Gets where the loaded song is, in seconds; 0 when none is loaded.</summary>
    internal double HeardSeconds => audio.Position.TotalSeconds;

    /// <summary>Gets the version that Play gives while an older state is shown.</summary>
    internal LookSide LookHears { get; private set; }

    // whether the loaded sound is one of the two versions: the song of now may have been playing already when the older state was opened
    private bool LookSounds => TransportLoaded && look?.Document is SongDocument shown
        && (FuseChainHost.Shared is { Playing: true } fuse ? fuse.PlayingSong : playingSong) is { } heard && (ReferenceEquals(heard, shown) || ReferenceEquals(heard, shown.SongOfNow));

    // a document closes: what was built of it stops
    private void ForgetSoundOf(IStudioDocument doc)
    {
        builds.CancelFor(doc);
        if (!ReferenceEquals(doc, playingSong)) return;
        StopAudio();
        playingSong = null;
        freeRegion = null;
        built?.Dispose();
        built = null;
        builtText = string.Empty;
    }

    // another file is shown, or none: what was built for the one before is not heard any more
    private void StartLookSound(IStudioDocument? before)
    {
        lookSounds.Clear();
        lookPlace = null;
        if (before is not null) ForgetSoundOf(before);
        if (look is not null && TransportLoaded && !LookSounds) StopAudio(keepPosition: true);   // Play then plays what is shown
        LookHears = LookSounds ? LookSide.Now : LookSide.Then;
    }

    private void ShowLookSides(Look shown)
    {
        bool song = shown.Document is SongDocument;
        LookHear.Visibility = song ? Visibility.Visible : Visibility.Collapsed;
        LookHearNow.IsEnabled = song && NowFiles(shown.Path) is not null;
        LookHearNow.ToolTip = LookHearNow.IsEnabled ? "Play the song as it is now, also what is not saved, at the same bar" : shown.Path + " is not in the project now";
        ShowLookSide();
    }

    private void ShowLookSide()
    {
        LookSide side = lookMaking?.Side ?? LookHears;
        LookHearThen.IsChecked = side == LookSide.Then;
        LookHearNow.IsChecked = side == LookSide.Now;
    }

    private void LookHearClick(object sender, RoutedEventArgs e)
    {
        ShowLookSide();   // a click flips the button; it follows what is heard
        RunHistory(() => HearAsync(ReferenceEquals(sender, LookHearNow) ? LookSide.Now : LookSide.Then));
    }

    /// <summary>
    /// Switches to the other version: at once and at the same bar while a sound plays, else for the next Play. While a version is made, the other one is made and
    /// played in its place.
    /// </summary>
    /// <param name="side">The version.</param>
    /// <returns>When it is switched.</returns>
    internal async Task HearAsync(LookSide side)
    {
        if (look is null || side == (lookMaking?.Side ?? LookHears)) return;
        if (lookMaking is not null || (TransportLoaded && !transportPaused))
        {
            if (!TransportLoaded) LookHears = side;   // the choice stays when the build is stopped
            await PlayLookAsync(side);
            return;
        }

        if (TransportLoaded)
        {
            lookPlace = PlaceNow();
            StopAudio(keepPosition: true);
        }

        LookHears = side;
        ShowLookSide();
    }

    /// <summary>Builds a version when it was not built yet and plays it from where the sound is.</summary>
    /// <param name="side">The version.</param>
    /// <returns>When it plays, or when it is said why not.</returns>
    internal async Task PlayLookAsync(LookSide side)
    {
        if (look is not { } shown || session is not { } current) return;
        string path = shown.Path, name = Path.GetFileName(path);
        if (shown.Document is not SongDocument song)
        {
            Say(name + " is no song: choose a song of this checkpoint to play it.");
            return;
        }

        if ((side == LookSide.Then ? shown.Files : NowFiles(path)) is not { } files)
        {
            Say(path + " is not in the project now.");
            return;
        }

        if (builds.Start(BuildKind.Manual, song) is not { } ticket)
        {
            Status.Text = "A Debug build is running; stop it first" + KeyMap.Hint("debug-stop") + ".";
            return;
        }

        lookMaking = (ticket, side);
        ShowLookSide();
        ShowBuildBusy();
        BuildRun? run = null;
        Stream? candidate = null;
        bool playing = false;   // the sound is there: what fails now is the playing
        try
        {
            ProjectInfo? project = null;
            string message = string.Empty;
            if (lookSounds.TryGetValue(side, out (string Take, ProjectInfo? Project) known))
            {
                candidate = await Task.Run(() => current.OpenMaster(known.Take));
                project = known.Project;
            }

            if (candidate is null)
            {
                Status.Text = "Building " + name + "…";
                BuildRun log = run = BeginBuildLog(song, name, side == LookSide.Then ? "Checkpoint" : "Now");
                (BuildOutcome outcome, project) = await Task.Run(() => current.BuildBesideAsync(path, files, side == LookSide.Then, ticket.Token, log), ticket.Token);
                // fire-and-forget-ok: KeepTakesUnderLimitAsync catches and shows its own failure in the status line
                _ = KeepTakesUnderLimitAsync(current);
                (candidate, message) = (outcome.Audio, outcome.Message + " ");
                if (outcome.MasterTakeId is { } take && ReferenceEquals(look?.Document, song)) lookSounds[side] = (take, project);
            }

            if (!builds.Owns(ticket) || !ReferenceEquals(session, current) || !ReferenceEquals(look?.Document, song)) return;
            if (candidate is null)
            {
                Say(message.Trim(), ToastKind.Error);
                return;
            }

            playing = true;
            PutLookSound(song, candidate, project);
            candidate = null;
            LookHears = side;
            Say(message + (side == LookSide.Then ? $"Playing {name} as it was at {LookName(shown.NodeId)}." : $"Playing {name} as it is now."));
        }
        catch (OperationCanceledException)
        {
            run?.Fail("Build stopped.", stopped: true);
            if (builds.Owns(ticket)) Say("Build stopped.");
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or InvalidOperationException or NAudio.MmException
            or System.Runtime.InteropServices.COMException)
        {
            string failed = FailedWords(playing, ex.Message);
            run?.Fail(failed);
            if (builds.Owns(ticket)) Say(failed, ToastKind.Error);
        }
        finally
        {
            if (candidate is not null) await candidate.DisposeAsync();
            builds.Finish(ticket);
            if (ReferenceEquals(lookMaking?.Ticket, ticket)) lookMaking = null;
            if (!windowClosed)
            {
                ShowBuildBusy();
                ShowLookSide();
            }
        }
    }

    // the sound goes on at the same bar; in a song with the same tempo that is the same moment, and then the two fade into each other
    private void PutLookSound(SongDocument song, Stream wav, ProjectInfo? project)
    {
        double at = audio.Position.TotalSeconds, from = Math.Max(0, SongPlaces.SecondsAt(project, PlaceNow()));
        if (audio.Playing && Math.Abs(from - at) < 0.002) audio.SwapTo(wav, TakePlayer.SwapPoint.Now, 0);
        else
        {
            StopAudio(keepPosition: true);
            audio.Play(wav, TimeSpan.FromSeconds(from));
        }

        lookPlace = null;
        SoundGoesIn(song, wav, song.Text, song.Revision, project);
    }

    // the bar that is heard, or the one where Play starts
    private double PlaceNow()
    {
        if (FuseChainHost.Shared is { Playing: true } fuse) return SongPlaces.BarsAt(fuse.PlayingSong?.Parsed?.Project, fuse.PositionSeconds);
        if (!LookSounds) return lookPlace ?? StartBarOf(look?.Document as SongDocument);
        return SongPlaces.BarsAt(soundingProject, TransportRules.From(audio.Position, audio.Length).TotalSeconds);
    }

    // the texts that are other than on the disk: the open documents with what is not saved. Null when the song is not there now
    private Dictionary<string, string>? NowFiles(string song)
    {
        if (session is not { } current || current.InProject(Path.Combine(current.ProjectRoot, song)) is not { } full) return null;
        Dictionary<string, string> files = new(StringComparer.Ordinal);
        foreach (IStudioDocument doc in OpenDocuments().Where(d => d.Dirty && current.InProject(d.Path) is not null)) files[current.RelativePath(doc.Path)] = doc.Text;
        if (files.ContainsKey(song)) return files;
        try
        {
            files[song] = File.ReadAllText(full);
            return files;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
