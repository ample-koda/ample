using System.IO;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Threading;
using Ample.Serendipity.Playback;
using Ample.Serendipity.Tracker;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Serendipity.Tests;

/// <summary>A project with a tracker file or a song with a tracker block, open in the editor of the Studio, on the shared WPF thread. Its sound goes nowhere.</summary>
internal sealed class TrackerStudioRig : IDisposable
{
    private readonly Stack<string> undone = new();
    private readonly Stack<string> done = new();
    private string text = string.Empty;

    private TrackerStudioRig(string folder, StudioSession session)
    {
        Folder = folder;
        Session = session;
    }

    internal string Folder { get; }

    internal StudioSession Session { get; }

    internal string Root => Session.ProjectRoot;

    internal Silent Output { get; } = new();

    internal TrackerView View { get; private set; } = null!;

    internal SongDocument? Song { get; private set; }

    internal List<string> Steps { get; } = [];

    internal string Text => Song?.Text ?? text;

    internal TrackerModule Module => View.Controller.Module ?? throw new InvalidOperationException("There is no module: " + View.StatusText);

    /// <summary>Opens a tracker file that is a fixture and runs a check on it.</summary>
    internal static void File(string fixture, Action<TrackerStudioRig> check, bool record = true) => Run([fixture], rig =>
    {
        string path = $"trackers/{fixture}.ampletracker";
        rig.text = TrackerSongs.Text(fixture);
        rig.Open(new TrackerView(
            TrackerHosts.OfFile(rig.Session, path, () => rig.text, rig.Wrote, () => rig.Step(rig.done, rig.undone), () => rig.Step(rig.undone, rig.done), _ => { }), rig.Output), record);
        check(rig);
    });

    /// <summary>Opens a song and the tracker block <c>t</c> in it.</summary>
    internal static void Block(string fixture, Action<TrackerStudioRig> check, string? song = null, bool record = true) => Run([fixture], rig =>
    {
        string text = song ?? TrackerSongs.Song(fixture, more: "\nmixer mix {\n  from t.audio -> audio1\n}\n\nmaster m {\n  from mix.audio -> audio\n}\n").Replace(
            $"  file trackers/{fixture}.ampletracker\n", TrackerSongs.Inline(fixture), StringComparison.Ordinal);
        System.IO.File.WriteAllText(rig.Session.FirstSong, text);
        rig.Song = new SongDocument(rig.Session, rig.Session.FirstSong, text);
        rig.Open(new TrackerBlockWindow(rig.Song, "t", () => { }, rig.Output).View, record);
        check(rig);
    });

    /// <summary>Runs a check in a new project, without an editor.</summary>
    internal static void Run(string[] fixtures, Action<TrackerStudioRig> check)
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-tracker-" + Guid.NewGuid().ToString("N"));
        // opened on a pool thread: the shared thread must not wait for work that comes back to it
        StudioSession session = Task.Run(() => StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot.Folder)).GetAwaiter().GetResult();
        using TrackerStudioRig rig = new(folder, session);
        TrackerSongs.CopyTo(rig.Root, fixtures);
        WpfThread.Run(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            try
            {
                check(rig);
            }
            finally
            {
                rig.View?.Close();
                rig.Song?.Close();
            }
        });
    }

    /// <summary>Waits until the editor has done all that was asked.</summary>
    internal void Idle() => WpfThread.PumpUntil(() => View.Controller.Idle.IsCompleted, leastMs: 0);

    /// <summary>Waits for work, on the loop of the thread, and gives what it made.</summary>
    internal static T Wait<T>(Task<T> work)
    {
        WpfThread.PumpUntil(() => work.IsCompleted, leastMs: 0);
        return work.GetAwaiter().GetResult();
    }

    /// <inheritdoc cref="Wait{T}"/>
    internal static void Wait(Task work)
    {
        WpfThread.PumpUntil(() => work.IsCompleted, leastMs: 0);
        work.GetAwaiter().GetResult();
    }

    /// <summary>Presses keys of the grid, each up again: a letter, a digit or the name of a key.</summary>
    internal void Press(params string[] keys)
    {
        foreach (string key in keys)
        {
            string[] parts = key.Split('+');
            string name = parts[^1];
            string code = name.Length == 1 ? char.IsAsciiDigit(name[0]) ? "Digit" + name : name == "." ? "Period" : "Key" + name.ToUpperInvariant() : name;
            if (name is "Up" or "Down" or "Left" or "Right") code = name = "Arrow" + name;
            View.Grid.Press(new TrackerChord(code, name, parts.Contains("Ctrl"), parts.Contains("Shift"), parts.Contains("Alt")));
            View.Grid.Lift(code);
            Idle();
        }
    }

    /// <summary>Puts the cursor somewhere.</summary>
    internal void At(int row, int channel, TrackerColumn column = TrackerColumn.Note)
    {
        View.Controller.Set(g => g with { Row = row, Channel = channel, Column = column, Selection = null, Nibble = 0 });
        Idle();
    }

    internal TrackerCell Cell(int row, int channel, int pattern = 0) => Module.Patterns[pattern].Cells[(row * Module.Patterns[pattern].Channels) + channel - 1];

    internal bool Do(TrackerEditCommand command)
    {
        bool changed = Wait(View.Controller.Run(command));
        Idle();
        return changed;
    }

    /// <summary>Does something that changes the text and checks that one Undo takes it back and one Redo puts it there again.</summary>
    internal void OneStep(Action change)
    {
        string before = Text;
        change();
        Idle();
        string after = Text;
        Assert.NotEqual(before, after);
        View.Controller.Host.Undo!();
        View.Controller.Refresh();
        Idle();
        Assert.Equal(before, Text);
        View.Controller.Host.Redo!();
        View.Controller.Refresh();
        Idle();
        Assert.Equal(after, Text);
    }

    /// <summary>A control below a view by its name for a screen reader.</summary>
    internal static T Named<T>(System.Windows.DependencyObject root, string name)
        where T : System.Windows.DependencyObject => All<T>(root).FirstOrDefault(c => AutomationProperties.GetName(c) == name) ?? throw new InvalidOperationException(
            $"There is no {typeof(T).Name} \"{name}\".");

    internal static IEnumerable<T> All<T>(System.Windows.DependencyObject root)
        where T : System.Windows.DependencyObject
    {
        HashSet<System.Windows.DependencyObject> seen = [];
        Stack<System.Windows.DependencyObject> open = new([root]);
        while (open.TryPop(out System.Windows.DependencyObject? next))
        {
            if (!seen.Add(next)) continue;
            if (next is T found) yield return found;
            foreach (object child in System.Windows.LogicalTreeHelper.GetChildren(next)) if (child is System.Windows.DependencyObject d) open.Push(d);
            if (next is Visual) for (int i = 0; i < VisualTreeHelper.GetChildrenCount(next); i++) open.Push(VisualTreeHelper.GetChild(next, i));
        }
    }

    public void Dispose()
    {
        Session.Dispose();
        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (IOException)
        {
            // a scanner can hold a file for a moment; the folder is in the temp folder
        }
    }

    private void Open(TrackerView view, bool record)
    {
        View = view;
        view.Controller.Refresh();
        WpfThread.PumpUntil(() => view.Controller.Module is not null || view.Controller.Problem is not null, leastMs: 0);
        if (record) view.Controller.Set(g => g with { Record = true });
        Idle();
    }

    private void Wrote(string after, string what)
    {
        done.Push(text);
        undone.Clear();
        Steps.Add(what);
        text = after;
    }

    private void Step(Stack<string> from, Stack<string> to)
    {
        if (!from.TryPop(out string? next)) return;
        to.Push(text);
        text = next;
    }

    /// <summary>An output that takes the frames when a test asks for them.</summary>
    internal sealed class Silent : ITrackerOutput
    {
        private readonly List<IAudioVoice> voices = [];

        public (int Rate, int Channels) Format => (44_100, 2);

        public IReadOnlyList<IAudioVoice> Voices => voices;

        public Task<bool> AddAsync(IAudioVoice voice)
        {
            voices.Add(voice);
            return Task.FromResult(true);
        }

        public void Remove(IAudioVoice voice) => voices.Remove(voice);

        /// <summary>Plays for a time and gives the loudest value.</summary>
        internal float Listen(double seconds)
        {
            float peak = 0;
            float[] buffer = new float[2 * 480];
            for (int left = (int)(seconds * 44_100); left > 0; left -= 480)
            {
                foreach (IAudioVoice voice in voices.ToArray())
                {
                    Array.Clear(buffer);
                    voice.Render(buffer, 480);
                    foreach (float v in buffer) peak = Math.Max(peak, Math.Abs(v));
                }

                Thread.Sleep(2);   // test-pattern-ok: the thread that makes the music gets its turn
            }

            return peak;
        }
    }
}
