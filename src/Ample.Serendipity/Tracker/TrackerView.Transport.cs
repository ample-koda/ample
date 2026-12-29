using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Shapes;
using System.Windows.Threading;
using Ample.Engine.Tracker;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>Where the tracker editor sounds.</summary>
public interface ITrackerOutput
{
    /// <summary>Gets the rate and the channels of the output.</summary>
    (int Rate, int Channels) Format { get; }

    /// <summary>Puts a voice on.</summary>
    /// <param name="voice">The voice.</param>
    /// <returns>Whether there is an output.</returns>
    Task<bool> AddAsync(IAudioVoice voice);

    /// <summary>Takes it off.</summary>
    /// <param name="voice">The voice.</param>
    void Remove(IAudioVoice voice);
}

/// <summary>The one output of the Studio.</summary>
public sealed class StudioTrackerOutput : ITrackerOutput
{
    /// <inheritdoc/>
    public (int Rate, int Channels) Format => StudioAudioOutput.Shared.ProbeFormat();

    /// <inheritdoc/>
    public Task<bool> AddAsync(IAudioVoice voice) => StudioAudioOutput.Shared.AddAsync(voice);

    /// <inheritdoc/>
    public void Remove(IAudioVoice voice) => StudioAudioOutput.Shared.Remove(voice);
}

/// <summary>Playing: the song, a pattern, a row, the keys, and what is typed or played while it sounds.</summary>
public sealed partial class TrackerView
{
    private const int MidiKeys = 1000;   // the keys of a MIDI keyboard, apart from those of the computer

    // the key whose note was written last while the song played: letting it go can write the end of that note, another key cannot
    private (int Key, int Channel)? along;

    private readonly ITrackerOutput output;
    private readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly TextBlock tempoText = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
    private readonly Rectangle left = new() { Height = 4, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Rectangle right = new() { Height = 4, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly HashSet<int> earMuted = [];
    private readonly HashSet<int> earSolo = [];
    private readonly List<(int Key, int Pitch, int Velocity)> chord = [];
    private readonly DispatcherTimer chordWait = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private TrackerFieldBox? octave;
    private TrackerFieldBox? step;
    private TrackerFieldBox? instrument;
    private ToggleButton? recordButton;
    private ToggleButton? followButton;
    private TrackerSound? sound;
    private TrackerMusic? music;
    private TrackerLoadedMark madeOf;
    private string? earProfile;   // how it sounds in this editor only
    private CancellationTokenSource? making;
    private Task<bool>? opened;
    private Task keysMade = Task.CompletedTask;   // ends when the keys have their sounds
    private readonly HashSet<int> pressed = [];   // the keys that are down now

    // The rows of what sounds are worked out while it sounds already. What is played before they are there waits with the frame that was heard, and is written when it is known
    // which row that was: "not known yet" is not "nothing plays", and the cursor is never the place of a note that was played along.
    private readonly List<(Moment At, bool Note, Func<TrackerGridModel, TrackerModule, TrackerRowTime, int, TrackerGridStep?> Step)> waiting = [];
    private CancellationTokenSource? walking;   // the walk over the rows of what sounds: a change of the text does not end it
    private volatile TrackerMusic? begun;       // what sounds from the moment that it sounds; music follows when this thread comes to it

    // the music that sounded when a key was struck, the frame of it that was heard, and the order on screen
    private readonly record struct Moment(TrackerMusic Music, long Frame, int Rate, int Order);

    // which module and settings the music was made of
    private readonly record struct TrackerLoadedMark(object? Loaded, string? Header);

    /// <summary>Gets whether something plays.</summary>
    public bool Playing => sound?.Playing == true;

    /// <summary>Gets the sound, for tests.</summary>
    internal TrackerSound? Sound => sound;

    /// <summary>Plays the song from its start.</summary>
    /// <returns>A task that ends when it sounds.</returns>
    public Task PlaySongAsync() => PlayAsync((maker, loaded, node, g, token) => (maker.Song(loaded, node, g.Sequence, null, token), 0, long.MaxValue), "Plays the song.");

    /// <summary>Plays the song from the cursor.</summary>
    /// <returns>A task that ends when it sounds.</returns>
    public Task PlayHereAsync() => PlayAsync(
        (maker, loaded, node, g, token) =>
        {
            TrackerMusic song = maker.Song(loaded, node, g.Sequence, null, token);
            song.When.Fill(song.Plan, token);   // they say where "here" is
            long at = TrackerFollow.FrameOf(song.Rows, g.Order, g.Row);
            // a row that the song never comes to is played as a start of its own
            return at >= 0 ? (song, at, long.MaxValue) : (maker.Song(loaded, node, g.Sequence, (g.Order, g.Row), token), 0, long.MaxValue);
        }, "Plays from here.");

    /// <summary>Plays the pattern on screen again and again.</summary>
    /// <returns>A task that ends when it sounds.</returns>
    public Task PlayPatternAsync() => PlayAsync((maker, loaded, node, g, token) => (maker.Pattern(loaded, node, g.Pattern, Near(g), token), 0, long.MaxValue), "Plays the pattern, again and again.");

    /// <summary>Plays the row of the cursor alone.</summary>
    /// <returns>A task that ends when it sounds.</returns>
    public Task PlayRowAsync() => PlayAsync(
        (maker, loaded, node, g, token) =>
        {
            TrackerMusic pattern = maker.Pattern(loaded, node, g.Pattern, Near(g), token);
            pattern.When.Fill(pattern.Plan, token);
            int at = -1;
            for (int i = 0; i < pattern.Rows.Count && at < 0; i++) if (pattern.Rows[i].Row == g.Row) at = i;
            if (at < 0) return (pattern, 0, 1);
            long from = pattern.Rows[at].Frame;
            return (pattern, from, from + TrackerFollow.LengthOf(pattern.Rows, at, outputRate));
        }, string.Empty);

    /// <summary>Stops the sound.</summary>
    public void Stop()
    {
        making?.Cancel();
        walking?.Cancel();
        begun = null;
        sound?.Stop();
        pressed.Clear();
        sound?.KeysUp();
        Stopped(null);
    }

    private int outputRate = 48000;

    private WrapPanel Transport()
    {
        WrapPanel bar = new() { Margin = new Thickness(8, 6, 8, 2) };
        bar.Children.Add(ThenPattern(Tool("▶ Song", "Play song", "Plays the song from its start", () => Start(PlaySongAsync()))));
        bar.Children.Add(ThenPattern(Tool("▶ Pattern", "Play pattern", "Plays this pattern again and again (Shift+F6)", () => Start(PlayPatternAsync()))));
        bar.Children.Add(ThenPattern(Tool("▶ Here", "Play from here", "Plays the song from the cursor (F7)", () => Start(PlayHereAsync()))));
        bar.Children.Add(ThenPattern(Tool("■ Stop", "Stop", "Stops the sound (F8)", Stop)));
        recordButton = Toggle("● Record", "Record", "While it is on, the keys write in the pattern (Ctrl+Space)", on => Controller.Set(g => g with { Record = on }));
        followButton = Toggle("Follow", "Follow", "The pattern goes along with the row that sounds", on => Controller.Set(g => g with { Follow = on }));
        bar.Children.Add(ThenPattern(recordButton));
        bar.Children.Add(ThenPattern(followButton));
        octave = Small(bar, new TrackerField("octave", "Octave", "int", 0, 9, "4"), text => Controller.Set(g => g with { Octave = int.Parse(text, CultureInfo.InvariantCulture) }));
        step = Small(bar, new TrackerField("step", "Step", "int", 0, 64, "1"), text => Controller.Set(g => g with { EditStep = int.Parse(text, CultureInfo.InvariantCulture) }));
        instrument = Small(bar, new TrackerField("ins", "Instrument", "int", 0, 3999, "1"), text => Controller.Set(g => g with { Instrument = int.Parse(text, CultureInfo.InvariantCulture) }));
        bar.Children.Add(tempoText);
        StackPanel meter = new() { Width = 90, VerticalAlignment = VerticalAlignment.Center };
        left.SetResourceReference(Shape.FillProperty, "Accent");
        right.SetResourceReference(Shape.FillProperty, "Accent");
        right.Margin = new Thickness(0, 2, 0, 0);
        meter.Children.Add(left);
        meter.Children.Add(right);
        AutomationProperties.SetName(meter, "Level");
        bar.Children.Add(meter);
        if (Host.PlayInSong is { } inSong) bar.Children.Add(Tool("In the song", "Play in the song", "Plays the whole song that this block is in", inSong));
        if (Host.ShowSource is { } source) bar.Children.Add(Tool("Text", "Show the text", "Shows the text of the row under the cursor", () => source(LineOfCursor())));
        bar.Children.Add(Tool("Export…", "Export", "Saves the module for another tracker, or its sound as WAV, FLAC or MP3, whole or in parts", Export));
        return bar;
    }

    // After a click with the mouse the note keys go to the pattern again; whoever walks the bar with the keyboard stays where they are.
    private T ThenPattern<T>(T button)
        where T : ButtonBase
    {
        // the button has clicked by then, and marks the event as handled
        button.AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler((_, _) => Grid.Focus()), handledEventsToo: true);
        return button;
    }

    /// <summary>Asks what to export, and where.</summary>
    public void Export() => TrackerExportWindow.Open(Window.GetWindow(this), ExportSource());

    // the music and the block as they are when the button is pressed, not as they were when the window opened
    private TrackerExportSource ExportSource()
    {
        TrackerHost host = Host;
        string text = host.Text();   // the text of an editor is read on its own thread; the module is read on another one
        return new TrackerExportSource(TrackerHosts.ExportName(host, text), host.ProjectRoot, token =>
        {
            TrackerDocument? now = host.Read(text, token);
            if (now?.Load.Loaded is not { } loaded || host.Node(text) is not { } node)
            {
                throw new Ample.Core.Abstractions.AmpleException("AMP5810", now?.Load.Message ?? "There is no music to export.");
            }

            return (loaded, node);
        }, GoTo)
        {
            Refresh = () => text = host.Text(),
            First = Controller is { Document.IsText: true, Module: { } module } ? TrackerCells.FormatNames[(int)module.Profile.Format].ToLowerInvariant() : "original",
        };
    }

    private static TrackerFieldBox Small(Panel bar, TrackerField field, Action<string> write)
    {
        TextBlock label = new() { Text = field.Title, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0) };
        TrackerFieldBox box = new(field, field.Title, field.Default, write) { Width = 46 };
        bar.Children.Add(label);
        bar.Children.Add(box);
        return box;
    }

    private void ReadTransport()
    {
        TrackerGridModel g = Controller.Grid;
        recordButton!.IsChecked = g.Record;
        recordButton.IsEnabled = Controller.Editable || Host.MakeEditable is not null;
        followButton!.IsChecked = g.Follow;
        octave!.Show(TrackerCells.Number(g.Octave));
        step!.Show(TrackerCells.Number(g.EditStep));
        instrument!.Show(TrackerCells.Number(g.Instrument));
        if (!Playing) ShowTempo(null);
    }

    private void ShowTempo(TrackerRowTime? at)
    {
        TrackerSequence? s = Controller.Module is { } m && Controller.Grid.Sequence < m.Sequences.Length ? m.Sequences[Controller.Grid.Sequence] : null;
        double tempo = (at?.TempoTenThousandths ?? s?.Tempo ?? 1_250_000) / 10_000.0;
        tempoText.Text = string.Create(CultureInfo.InvariantCulture, $"tempo {tempo:0.####}   speed {at?.Speed ?? s?.Speed ?? 6}");
    }

    private void StartSound()
    {
        clock.Tick += (_, _) => Tick();
        chordWait.Tick += (_, _) => PlayedChord();
    }

    private void EndSound()
    {
        making?.Cancel();
        walking?.Cancel();
        waiting.Clear();
        clock.Stop();
        chordWait.Stop();
        if (sound is not { } old) return;
        sound = null;
        output.Remove(old);
        old.Dispose();
    }

    // the voice is made when something first has to sound: a view that is only read takes no thread
    private async Task<TrackerSound?> SoundAsync()
    {
        if (closed) return null;
        if (sound is null)
        {
            (int rate, int channels) = output.Format;
            outputRate = rate;
            TrackerSound made = sound = new TrackerSound(rate, channels);
            made.Ended += why => Dispatcher.BeginInvoke(() =>
            {
                if (!made.Playing) Stopped(why);   // a newer start can have come in between
            });
            opened = output.AddAsync(made);
            keysMade = SeenAsync(KeysAsync());
        }

        if (await opened!) return sound;
        Say("There is no sound output, so this cannot be heard.");
        return null;
    }

    private void Start(Task play) => _ = SeenAsync(play);

    // a start that nobody waits for still says why it failed
    private async Task SeenAsync(Task work)
    {
        try
        {
            await work;
        }
        catch (OperationCanceledException)
        {
            // another start, or Stop, came first
        }
        catch (Exception ex) when (ex is Ample.Core.Abstractions.AmpleException or InvalidOperationException or System.IO.IOException or ArgumentException or UnauthorizedAccessException)
        {
            Say(ex.Message);
        }
    }

    private async Task PlayAsync(
        Func<TrackerMusicMaker, Ample.Audio.Tracker.TrackerLoaded, Ample.Language.BlockNode?, TrackerGridModel, CancellationToken, (TrackerMusic Music, long From, long Until)> make, string line)
    {
        await Controller.Idle;
        if (Controller.Document is not { Load.Loaded: { } loaded } document || await SoundAsync() is not { } voice) return;
        CancellationTokenSource stop = Newest();
        CancellationToken token = stop.Token;
        TrackerGridModel g = Controller.Grid;
        TrackerMusicMaker maker = new(Host.ProjectRoot, voice.Rate);
        TrackerMusic made = await Task.Run(
            () =>
            {
                (TrackerMusic now, long from, long until) = make(maker, loaded, Heard(document.Host), g, token);
                voice.Play(now, from, until, token);
                begun = now;
                return now;
            }, token);
        // a Stop or another start came first; a change of the text ends the token as well, but only makes the music that comes behind this one
        if (!ReferenceEquals(begun, made) || (token.IsCancellationRequested && !voice.Playing)) return;
        bool lost = RefuseWaiting(made);
        music = made;
        begun = null;
        if (!token.IsCancellationRequested) madeOf = MarkOf(document);
        clock.Start();
        walking?.Cancel();
        walking = new CancellationTokenSource();
        // fire-and-forget-ok: SeenAsync says what went wrong. The music sounds already; from here on the row that plays is shown
        _ = SeenAsync(WalkAsync(made, walking.Token));
        if (maker.Said.Count > 0) Say(maker.Said[0]);
        else if (line.Length > 0 && !lost) Say(line);
    }

    private async Task WalkAsync(TrackerMusic made, CancellationToken token)
    {
        await Task.Run(() => made.When.Fill(made.Plan, token), token);
        WriteWaiting();
    }

    // only the newest wish of a person is worked on
    private CancellationTokenSource Newest()
    {
        making?.Cancel();
        return making = new CancellationTokenSource();
    }

    private TrackerLoadedMark MarkOf(TrackerDocument document) => new(document.Load.Loaded, Host.Block is null ? null : document.Host);

    // the text is another one: what plays goes over to it at a frame that is still to come, and the keys get the new sounds
    private void MusicChanged()
    {
        if (sound is null || Controller.Document is not { Load.Loaded: { } loaded } document || MarkOf(document) == madeOf) return;
        madeOf = MarkOf(document);
        keysMade = SeenAsync(KeysAsync());
        if (!sound.Playing || (begun ?? music) is not { } old) return;
        TrackerSound voice = sound;
        CancellationToken token = Newest().Token;
        TrackerGridModel g = Controller.Grid;
        // fire-and-forget-ok: SeenAsync says what went wrong
        _ = SeenAsync(ChangeAsync());

        async Task ChangeAsync()
        {
            TrackerMusicMaker maker = new(Host.ProjectRoot, voice.Rate);
            TrackerMusic next = await Task.Run(
                () =>
                {
                    Ample.Language.BlockNode? node = Heard(document.Host);
                    TrackerPlayOptions was = old.Plan.Options;
                    (int, int)? start = was.StartOrder > 0 || was.StartRow > 0 ? (was.StartOrder, was.StartRow) : null;
                    TrackerMusic made = old.Pattern >= 0 ? maker.Pattern(loaded, node, old.Pattern, Near(g), token) : maker.Song(loaded, node, was.Sequence, start, token);
                    if (!voice.Change(made, token)) return old;
                    made.When.Fill(made.Plan, token);   // the edit is on its way already; until it is heard the rows of before are right
                    return made;
                }, token);
            if (!token.IsCancellationRequested) music = next;
        }
    }

    /// <summary>Lets the editor sound as another program would play the module. Only for the ear: nothing is written.</summary>
    /// <param name="profile">A profile, or empty for what the module says.</param>
    internal void HearAs(string profile)
    {
        Volatile.Write(ref earProfile, profile);
        madeOf = default;
        MusicChanged();
    }

    // any thread; the host gives a block of its own every time, so it can be changed
    private Ample.Language.BlockNode? Heard(string text)
    {
        Ample.Language.BlockNode? node = Host.Node(text);
        if (node is null || Volatile.Read(ref earProfile) is not { Length: > 0 } profile) return node;
        node.Parameters.RemoveAll(p => p.Name == "profile");
        node.Parameters.Add(new Ample.Language.Parameter("profile", profile, node.Line));
        return node;
    }

    private async Task KeysAsync()
    {
        if (sound is not { } voice || Controller.Document is not { Load.Loaded: { } loaded } document) return;
        TrackerMusicMaker maker = new(Host.ProjectRoot, voice.Rate);
        await Task.Run(() => voice.SetKeys(maker.Keys(loaded, Heard(document.Host), CancellationToken.None)));
    }

    // the tempo and speed where the song plays this pattern, for a pattern that is played alone
    private TrackerRowTime? Near(TrackerGridModel g)
    {
        if (music is not { Pattern: < 0 } song) return null;
        foreach (TrackerRowTime row in song.Rows) if (row.Pattern == g.Pattern) return row;
        return null;
    }

    private void Tick()
    {
        if (sound is not { } voice || music is not { } now || Controller.Module is not { } module) return;
        (float l, float r) = voice.TakePeaks();
        left.Width = 90 * Math.Clamp(l, 0, 1);
        right.Width = 90 * Math.Clamp(r, 0, 1);
        ShowLevels(voice.ChannelLevels);
        WriteWaiting();
        if (!voice.Playing)
        {
            Stopped(null);
            return;
        }

        int at = TrackerFollow.IndexAt(now.Rows, voice.Heard);
        if (at < 0) return;
        TrackerRowTime row = now.Rows[at];
        if (now.Pattern >= 0) row = row with { Order = Controller.Grid.Order, Pattern = now.Pattern };   // the pattern is played alone, so it is in no order
        Grid.Playing = row;
        ShowTempo(row);
        if (Controller.Grid.Follow && (now.Pattern < 0 || now.Pattern == Controller.Grid.Pattern)) Controller.Set(g => g.Following(module, row));
        PlayingRow(row, voice.Heard - now.Rows[at].Frame);
    }

    private void Stopped(string? why)
    {
        clock.Stop();
        RefuseWaiting(null);
        Grid.Playing = null;
        left.Width = right.Width = 0;
        ShowLevels([]);
        ShowTempo(null);
        PlayingRow(null, 0);
        if (why is not null) Say(why);
    }

    // a key of the piano: it sounds, and with Record on it is written; while the song plays it goes to the row that is heard
    private void Piano(int offset, bool down)
    {
        if (!down)
        {
            Release(offset);
            Ended(offset);
            return;
        }

        if (Controller.Grid.Record && !Allowed()) return;
        Play([(offset, offset, -1)], (g, m) => g.PlayKey(m, offset), (then, m, row, late) => Wrote(offset, then.PlayAlong(m, offset, row, late)));
    }

    private TrackerGridStep Wrote(int key, TrackerGridStep made)
    {
        if (made.Command is TrackerEditCommand.SetCell cell) along = (key, cell.Channel);
        return made;
    }

    private void Ended(int key)
    {
        TrackerGridModel then = Controller.Grid;
        bool writes = TrackerEditorSettings.Shared.RecordOff && then.Record;
        // whether its note was written last is only known when that is done, so this is asked in its turn
        if (writes && Along(false, (_, m, row, late) => Mine() is { } channel && TrackerGridModel.HasPlace(m, row, channel) ? then.EndAlong(m, channel, row, late) : null)) return;
        Controller.Do((_, _) =>
        {
            _ = Mine();
            return null;
        });

        int? Mine()
        {
            if (along is not { } last || last.Key != key) return null;
            along = null;
            return last.Channel;
        }
    }

    // atCursor writes at the cursor; played writes at the row that is heard, with the state of the moment that the key was struck
    private void Play(
        IReadOnlyList<(int Key, int Offset, int Velocity)> keys,
        Func<TrackerGridModel, TrackerModule, TrackerGridStep> atCursor,
        Func<TrackerGridModel, TrackerModule, TrackerRowTime, int, TrackerGridStep> played)
    {
        if (TrackerEditorSettings.Shared.Hear) _ = SeenAsync(DownAsync(keys));
        TrackerGridModel then = Controller.Grid;
        if (!then.Record) return;
        if (then.Follow && Along(true, (_, m, row, late) => TrackerGridModel.HasPlace(m, row, then.Channel)
            ? played(then, m, row, late)
            : new TrackerGridStep(then, null, "The note was not written: the row that sounded is not in the music any more."))) return;
        Controller.Do((g, m) => atCursor(g, m) with { Notes = default });   // the note is heard already
    }

    // Writes at the row that is heard now, at once or when it is known which one that is. False when nothing plays.
    private bool Along(bool note, Func<TrackerGridModel, TrackerModule, TrackerRowTime, int, TrackerGridStep?> step)
    {
        if (sound is not { Playing: true } voice || (begun ?? music) is not { } now) return false;
        if (now.When.IsKnown && now.Rows.Count == 0) return false;   // it has no rows at all
        waiting.Add((new Moment(now, voice.Heard, voice.Rate, Controller.Grid.Order), note, step));
        WriteWaiting();
        return true;
    }

    // In the order of playing, up to the first one whose row is not known yet: the end of a note has to find that note.
    private void WriteWaiting()
    {
        while (waiting.Count > 0 && waiting[0].At.Music.When.IsKnown)
        {
            (Moment at, _, Func<TrackerGridModel, TrackerModule, TrackerRowTime, int, TrackerGridStep?> step) = waiting[0];
            waiting.RemoveAt(0);
            IReadOnlyList<TrackerRowTime> rows = at.Music.Rows;
            if (rows.Count == 0) continue;
            int i = Math.Max(0, TrackerFollow.IndexAt(rows, at.Frame)), late = TrackerFollow.TicksLate(rows, i, at.Frame, at.Rate);
            TrackerRowTime row = at.Music.Pattern >= 0 ? rows[i] with { Order = at.Order, Pattern = at.Music.Pattern } : rows[i];
            Controller.Do((g, m) => step(g, m, row, late) is { } made ? made with { Next = g, Notes = default } : null);   // the cursor stays, wherever it is by now
        }
    }

    // What sounded has ended or another music begins, so nobody works out its rows any more. next: the music that begins, or null. Whether a note was refused.
    private bool RefuseWaiting(TrackerMusic? next)
    {
        WriteWaiting();
        List<(Moment At, bool Note, Func<TrackerGridModel, TrackerModule, TrackerRowTime, int, TrackerGridStep?> Step)> lost = waiting.FindAll(w => !ReferenceEquals(w.At.Music.When, next?.When));
        if (lost.Count == 0) return false;
        waiting.RemoveAll(w => !ReferenceEquals(w.At.Music.When, next?.When));
        int notes = lost.Count(w => w.Note);
        const string Why = "the music stopped before it was known which row sounded.";
        if (notes > 0) Say(notes == 1 ? "The note was not written: " + Why : $"{TrackerCells.Number(notes)} notes were not written: {Why}");
        return notes > 0;
    }

    private void Release(int key)
    {
        pressed.Remove(key);
        sound?.KeyUp(key);
    }

    private async Task DownAsync(IReadOnlyList<(int Key, int Offset, int Velocity)> keys)
    {
        TrackerGridModel g = Controller.Grid;
        foreach ((int key, _, _) in keys) pressed.Add(key);
        if (Controller.Module is null || await SoundAsync() is not { } voice) return;
        await keysMade;   // the first key after opening is heard too
        foreach ((int key, int offset, int velocity) in keys)
        {
            int note = TrackerNote.Min + (g.Octave * 12) + offset;
            if (note is < TrackerNote.Min or > TrackerNote.Max) continue;
            (VolumeCommand how, ushort volume) = velocity < 0 ? (VolumeCommand.None, (ushort)0) : (VolumeCommand.Volume, (ushort)Math.Clamp(velocity * 64 / 127, 1, 64));
            voice.KeyDown(key, new TrackerCell((byte)note, (byte)Math.Clamp(g.Instrument, 0, 255), how, volume, TrackerEffect.None, 0));
            if (!pressed.Contains(key)) voice.KeyUp(key);   // it was let go while its sound was made
        }

        clock.Start();
    }

    // the cells of a command that are worth hearing (Notes of a step): the keys that made them sounded already
    private void Hear(TrackerGridStep made)
    {
        if (made.Notes.IsDefaultOrEmpty || !TrackerEditorSettings.Shared.Hear) return;
        int first = TrackerNote.Min + (Controller.Grid.Octave * 12);
        List<(int Key, int Offset, int Velocity)> keys =
            [.. made.Notes.Where(n => n is >= TrackerNote.Min and <= TrackerNote.Max).Select((n, i) => ((2 * MidiKeys) + i, n - first, -1))];
        if (keys.Count == 0) return;
        // fire-and-forget-ok: SeenAsync says what went wrong
        _ = SeenAsync(ShortAsync());

        async Task ShortAsync()
        {
            await DownAsync(keys);
            await Task.Delay(250);
            foreach ((int key, _, _) in keys) Release(key);
        }
    }

    private readonly PatternFront keys;
    private InputRouter? router;   // the one that was asked for the notes: a note ends there

    // while the pattern has the keyboard the notes of a device are its own: it plays and writes them itself
    private void TakeNotes()
    {
        LeaveNotes();
        router = LiveMidi.Router;
        router.SetFront(keys);
    }

    private void LeaveNotes()
    {
        router?.DropFront(keys);
        router = null;
    }

    // from the thread of the device; the notes that come within 30 ms are one chord. A key that goes up is heard also when the pattern lost the keyboard meanwhile
    private sealed class PatternFront(TrackerView view) : ILiveFront
    {
        public void NoteOn(int channel, int pitch, int velocity, long ticks) => Say(LiveMidiKind.NoteOn, channel, pitch, velocity, ticks);

        public void NoteOff(int channel, int pitch, long ticks) => Say(LiveMidiKind.NoteOff, channel, pitch, 0, ticks);

        public void Program(int channel, int program) => Say(LiveMidiKind.Program, channel, 0, program, 0);

        public void Bend(int channel, double semitones)
        {
        }

        public void Control(int channel, int controller, int value)
        {
        }

        public void Pressure(int channel, int pitch, int value)
        {
        }

        // the router ends every note by itself
        public void AllNotesOff()
        {
        }

        private void Say(LiveMidiKind kind, int channel, int number, int value, long ticks) => view.Dispatcher.BeginInvoke(() =>
        {
            if (!view.closed) view.PlayedMidi(new LiveMidiMessage(string.Empty, kind, channel, number, value, ticks));
        });
    }

    /// <summary>A message of a MIDI keyboard (UI thread).</summary>
    /// <param name="message">The message.</param>
    internal void PlayedMidi(LiveMidiMessage message)
    {
        switch (message.Kind)
        {
            case LiveMidiKind.NoteOn when message.Value > 0:
                if (Controller.Grid.Record && !Allowed()) return;
                chord.Add((MidiKeys + message.Number, message.Number, message.Value));
                if (chord.Count == 1) chordWait.Start();
                break;
            case LiveMidiKind.NoteOn or LiveMidiKind.NoteOff:
                if (chord.Exists(c => c.Pitch == message.Number)) PlayedChord();
                Release(MidiKeys + message.Number);
                Ended(MidiKeys + message.Number);
                break;
            case LiveMidiKind.Program:
                Controller.Set(g => g with { Instrument = message.Value + 1 });
                break;
        }
    }

    /// <summary>The notes that came together are written and heard (a timer does it; tests call it).</summary>
    internal void PlayedChord()
    {
        chordWait.Stop();
        if (chord.Count == 0) return;
        List<(int Key, int Offset, int Velocity)> keys = [.. chord.OrderBy(c => c.Pitch).Select(c => (c.Key, OffsetOf(c.Pitch), c.Velocity))];
        chord.Clear();
        int velocity = keys[0].Velocity, offset = keys[0].Offset;
        int[] offsets = [.. keys.Select(k => k.Offset)];
        if (keys.Count > 1) Play(keys, (g, m) => g.PlayChord(m, offsets, velocity), (then, m, row, late) => then.PlayChordAlong(m, offsets, row, late, velocity));
        else Play(keys, (g, m) => g.PlayKey(m, offset, velocity), (then, m, row, late) => Wrote(keys[0].Key, then.PlayAlong(m, offset, row, late, velocity)));
    }

    // MIDI note 60 is C-5, as in every tracker
    private int OffsetOf(int pitch) => pitch - (Controller.Grid.Octave * 12);

    private int LineOfCursor()
    {
        if (Controller.Document is not { IsText: true } document) return 0;
        TrackerGridModel g = Controller.Grid;
        return document.LineOf(g.Pattern, g.Row);
    }
}
