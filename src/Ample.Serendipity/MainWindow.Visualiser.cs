using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>
/// The Visualiser window (View > Windows > Visualiser, Ctrl+Shift+Y). It follows whatever Serendipity plays and reads what is already there: the level envelopes of the stems that the mixer
/// lane meters use (<see cref="LaneLevels"/>), the play position of the song player (or of Fuse and Pulse), the live peaks of the Fuse and Pulse blocks, the recent output of the one audio
/// output for the spectrum, and the sections of the song text. Nothing is rendered a second time.
/// </summary>
public partial class MainWindow
{
    private VisualiserWindow? visualiser;
    private readonly PlayheadInterpolator visualHead = new();
    private SongDocument? visualStemsSong;
    private List<StemFeed> visualStems = [];
    private SongDocument? visualSectionsSong;
    private long visualSectionsRevision = -1;
    private SongTimeline? visualSections;
    private SongDocument? visualLiveSong;
    private long visualLiveRevision = -1;
    private List<StemFeed> visualLive = [];
    private readonly float[] visualScope = new float[1024];
    private IReadOnlyList<double>? visualBands;
    private double visualBandsAt;

    private void VisualiserMenuClick(object sender, RoutedEventArgs e) => OpenVisualiser();

    /// <summary>Opens the Visualiser, or brings the open one to the front.</summary>
    /// <returns>The window.</returns>
    internal VisualiserWindow OpenVisualiser()
    {
        if (visualiser is { } open)
        {
            open.Activate();
            return open;
        }

        VisualiserWindow made = new(FillVisualiser, settings.Visualiser, () =>
        {
            if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
        });
        made.Closed += (_, _) =>
        {
            if (ReferenceEquals(visualiser, made)) visualiser = null;
        };
        visualiser = made;
        made.Show();
        return made;
    }

    /// <summary>Keeps the stems of the last build (name and level envelope) for the Visualiser, from the same envelopes the mixer meters read.</summary>
    private void KeepVisualiserStems(SongDocument song, IReadOnlyList<LaneSource> lanes, Dictionary<(string Mixer, int Index), float[]> envelopes)
    {
        List<StemFeed> stems = [];
        foreach (LaneSource lane in lanes.OrderBy(l => l.Mixer, StringComparer.Ordinal).ThenBy(l => l.Index))
        {
            string name = lane.Source.Length > 0 ? lane.Source : lane.Mixer + " " + (lane.Index + 1);
            if (!envelopes.TryGetValue((lane.Mixer, lane.Index), out float[]? envelope) || envelope.Length == 0) continue;
            if (stems.Any(s => s.Name == name)) continue;
            stems.Add(new StemFeed { Name = name, Envelope = envelope });
        }

        visualStemsSong = song;
        visualStems = stems;
    }

    // the stems of a song that plays live (Fuse, Pulse): the sources of its mixer lanes, read through the meters of the chain
    private List<StemFeed> LiveStems(SongDocument song)
    {
        if (!ReferenceEquals(song, visualLiveSong) || song.Revision != visualLiveRevision)
        {
            visualLiveSong = song;
            visualLiveRevision = song.Revision;
            visualLive = [];
            if (song.Parsed is { } doc)
            {
                foreach (BlockNode mixer in doc.Blocks.Where(b => b.Type is "mixer" or "bus"))
                {
                    foreach (FromLine link in mixer.Froms.Where(f => !f.Disabled && LaneLevels.LaneOf(f.Input) >= 0))
                    {
                        if (visualLive.All(s => s.Name != link.Block)) visualLive.Add(new StemFeed { Name = link.Block });
                    }
                }
            }
        }

        foreach (StemFeed stem in visualLive) stem.Live = FuseChainHost.Meter(stem.Name)?.PeakOut ?? 0f;
        return visualLive;
    }

    private SongTimeline? SectionsOf(SongDocument song, double secondsPerBar, ProjectInfo? map)
    {
        if (!ReferenceEquals(song, visualSectionsSong) || song.Revision != visualSectionsRevision)
        {
            visualSectionsSong = song;
            visualSectionsRevision = song.Revision;
            List<SongSection> found = SongSections.Read(song.Text.Split('\n'));
            visualSections = found.Count == 0 ? null : map is null ? SongTimeline.From(found, secondsPerBar) : SongTimeline.From(found, map);
        }

        return visualSections;
    }

    // a song whose tempo or meter changes: the bar that sounds gives the length of a bar and its beats
    private static void FollowMap(VisualiserInput into, ProjectInfo? project, double seconds)
    {
        into.Map = SongPlaces.Changes(project) ? project : null;
        if (into.Map is not { } map) return;
        int bar = Math.Max(1, (int)Math.Floor(SongPlaces.BarsAt(map, seconds) + 1e-9));
        into.SecondsPerBar = SongPlaces.SecondsAt(map, bar + 1) - SongPlaces.SecondsAt(map, bar);
        into.BeatsPerBar = Math.Max(1, (int)SongPlaces.BeatsIn(map, bar));
    }

    /// <summary>Fills what the Visualiser reads this frame (UI thread; cheap: it only reads state that is already kept).</summary>
    private void FillVisualiser(VisualiserInput into)
    {
        double wall = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        double latency = StudioAudioOutput.Shared.OutputLatency.TotalSeconds;   // the position is what was mixed; what is heard is a buffer later
        SongDocument? song = null;
        double heard = 0;
        into.Playing = false;
        into.Map = null;
        into.Master = 0f;
        if (audio.Playing && playingSong is { } built)
        {
            song = built;
            heard = Math.Max(0, visualHead.Now(audio.Position.TotalSeconds, wall) - latency);
            into.Playing = true;
            into.Master = audio.CurrentPeak;
            into.Stems = ReferenceEquals(song, visualStemsSong) ? visualStems : [];
            into.SecondsPerBar = BlockActivity.SecondsPerBar(tempo, (int)beatsPerBar);
            into.BeatsPerBar = (int)beatsPerBar;
            FollowMap(into, soundingProject, heard);
        }
        else if (FuseChainHost.Shared is { Playing: true, PlayingSong: { } live } fuse)
        {
            song = live;
            heard = Math.Max(0, visualHead.Now(fuse.PositionSeconds, wall) - latency);
            into.Playing = true;
            into.Master = StudioAudioOutput.Shared.Peak;
            into.Stems = LiveStems(live);   // no take to read ahead in: the stage reacts to the live peaks
            double liveTempo = live.Parsed?.Project?.Tempo is { } t and > 0 ? t : 120;
            double liveBeats = live.Parsed?.Project?.BeatsPerBar ?? 4;
            into.SecondsPerBar = BlockActivity.SecondsPerBar(liveTempo, (int)liveBeats);
            into.BeatsPerBar = (int)liveBeats;
            FollowMap(into, live.Parsed?.Project, heard);
        }
        else
        {
            visualHead.Reset();
            into.Stems = [];
        }

        into.Heard = heard;
        into.Title = song is null ? string.Empty : Path.GetFileNameWithoutExtension(song.Path);
        into.Sections = song is null ? null : SectionsOf(song, into.SecondsPerBar, into.Map);
        if (into.Playing && wall - visualBandsAt >= 1.0 / 30)
        {
            visualBandsAt = wall;
            StudioAudioOutput.Shared.Recent(visualScope);
            int rate = StudioAudioOutput.Shared.SampleRate;
            visualBands = rate > 0 ? LiveSpectrum.Bands(visualScope, rate) : null;
        }

        into.Bands = into.Playing ? visualBands : null;
        into.Scope = into.Playing ? visualScope : null;
    }

    /// <summary>
    /// A picture of the Visualiser: AMPLE_STUDIO_SHOT_VISUALISER=&lt;scene 0-8&gt;[:&lt;seconds of play first&gt;], silent. With AMPLE_STUDIO_SHOT_VISUALISER_MORPH=&lt;scene&gt; a second
    /// picture is taken halfway through the change to that scene. The pictures are the path of the shot plus .visualiser.png and .visualiser-morph.png.
    /// </summary>
    /// <returns>True when the picture waits for the play.</returns>
    private bool ShotVisualiser()
    {
        if (listenShotTaken || Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_VISUALISER")?.Split(':') is not [var sceneText, .. var rest]
            || shotPath is not { } path || !int.TryParse(sceneText, out int scene)) return false;
        listenShotTaken = true;
        double seconds = rest.Length > 0 && double.TryParse(rest[0], System.Globalization.CultureInfo.InvariantCulture, out double s) ? s : 6;
        StudioAudioOutput.Shared.Volume = 0f;
        audio.Volume = 0f;
        _ = BuildAndPlayAsync();
        DispatcherTimer open = new() { Interval = TimeSpan.FromSeconds(seconds) };
        open.Tick += (_, _) =>
        {
            open.Stop();
            VisualiserWindow window = OpenVisualiser();
            ShotWindows.Aside(window);   // drawn beside the screens like every window of a picture run
            window.Engine.Select(scene);
            DispatcherTimer settle = new() { Interval = TimeSpan.FromSeconds(2.5) };
            settle.Tick += (_, _) =>
            {
                settle.Stop();
                ShotWindow(window, path + ".visualiser.png");
                if (!int.TryParse(Environment.GetEnvironmentVariable("AMPLE_STUDIO_SHOT_VISUALISER_MORPH"), out int next))
                {
                    TakeShot();
                    return;
                }

                window.Engine.Select(next);
                DispatcherTimer half = new() { Interval = TimeSpan.FromSeconds(Math.Max(0.4, window.Engine.Transition.Length / 2)) };
                half.Tick += (_, _) =>
                {
                    half.Stop();
                    ShotWindow(window, path + ".visualiser-morph.png");
                    TakeShot();
                };
                half.Start();
            };
            settle.Start();
        };
        open.Start();
        return true;
    }
}
