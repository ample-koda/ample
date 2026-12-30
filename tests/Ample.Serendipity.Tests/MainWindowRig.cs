using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The real main window with a real project of two revisions: "first" (tagged) and the tip of garage. It reads a settings file and a project of the test. A dialog that
/// a check expects is answered (<see cref="Expect"/>); any other one is closed and fails the check with its name. A class that uses it is in the collection
/// "Studio settings (process-wide AMPLE_STUDIO_SETTINGS)".
/// </summary>
internal sealed class MainWindowRig : IDisposable
{
    public const string One = "composition \"one\" { ample 4  tempo 120  master-seed 1 }\n";
    public const string Two = "composition \"two\" { ample 4  tempo 90  master-seed 1 }\n";
    public const string Edited = "composition \"edited\" { ample 4  tempo 70  master-seed 1 }\n";

    private readonly string folder = Directory.CreateTempSubdirectory("ample-window-").FullName;
    private readonly Dictionary<string, string?> environment = [];
    private readonly List<(FieldInfo Field, object? Value)> hooks;
    private readonly DispatcherTimer questions;
    private readonly int ringWas;
    private readonly Ample.Serendipity.MidiLive.IMidiBackend machineWas = Ample.Serendipity.MidiLive.LiveMidi.Machine;
    private readonly List<Exception> failures = [];
    private readonly List<string> asked = [];
    private readonly HashSet<Window> answered = [];
    private readonly Queue<(string Title, Action<Window> Act)> expected = new();

    /// <summary>Initializes a new instance of the <see cref="MainWindowRig"/> class.</summary>
    /// <param name="sourceControl">False: source control is off for the project.</param>
    /// <param name="history">False: the project has no history yet.</param>
    /// <param name="start">A test about the start: gets the rig before there is a window (<see cref="Set"/>, <see cref="Folder"/>) and gives the start; the window is not waited for.</param>
    public MainWindowRig(bool sourceControl = true, bool history = true, Func<MainWindowRig, Startup.StartStage?>? start = null)
    {
        // the window hands its own functions to static hooks (the keys of the editors, the questions of the assistant): the tests after this one get theirs back
        hooks = [.. typeof(MainWindow).Assembly.GetTypes().Where(t => !t.ContainsGenericParameters && !t.Name.StartsWith('<'))   // not the caches of the compiler
            .SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Where(f => !f.IsInitOnly && !f.IsLiteral && typeof(Delegate).IsAssignableFrom(f.FieldType))
            .Select(f => (f, f.GetValue(null)))];
        string project = Path.Combine(folder, "project"), home = Path.Combine(folder, "home");
        WpfThread.Step("make the project of the test");
        using (StudioSession made = Do(StudioSession.OpenAsync(project, global::Ample.Testing.RepoRoot.Folder)).WithSourceControl(home))
        {
            System.IO.File.WriteAllText(Path.Combine(project, "song.amplet"), One);
            System.IO.File.WriteAllText(Path.Combine(project, "notes.txt"), "saved notes");
            if (history)
            {
                Do(made.TurnOnSourceControlAsync(new SourceControlSetup(made.SourceControlSystems.All[0], "first snapshot", true, null, null)));
                Do(made.TagAsync("first", "line:garage", "the start"));
            }

            System.IO.File.WriteAllText(Path.Combine(project, "song.amplet"), Two);
            if (history) Do(made.CheckpointAsync("second"));
            if (!sourceControl) made.TurnOffSourceControl();
        }

        WpfThread.Step("read the project before it opens");
        BeforeOpening = Contents();
        HistoryBefore = HistoryRows();
        Set("AMPLE_STUDIO_SETTINGS", Path.Combine(folder, "settings", "settings.json"));
        Set("AMPLE_STUDIO_PROJECT", project);
        Set("AMPLE_HOME", home);   // the choices about source control of this test, never the person's own
        ringWas = Ample.Serendipity.Playback.FuseBranch.BackgroundMs;   // the window sets the start buffer of the settings for the whole process
        if (machineWas is Ample.Serendipity.MidiLive.WindowsMidiBackend) Ample.Serendipity.MidiLive.LiveMidi.Machine = new PortsFakes.Backend();   // no test asks this PC for its keyboards
        Ample.Serendipity.MidiLive.LiveMidi.OutputThreads = false;   // a test looks at once what was sent
        Startup.StartStage? stage = start?.Invoke(this);
        WpfThread.Step("make the main window");
        Window = new MainWindow(stage) { ShowInTaskbar = false, ShowActivated = false };
        stage?.Hide(Window);
        // a question nobody expects would keep the check waiting: it is closed, and the check fails with its name. It is looked for before the window shows
        // (one can come while it opens) and also when it is not the active window: a test machine does not always give a new window the focus
        questions = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        questions.Tick += (_, _) =>
        {
            if (!System.Windows.Interop.ComponentDispatcher.IsThreadModal) return;
            foreach (Window dialog in Application.Current.Windows.OfType<Window>().Where(w => w.IsVisible && !ReferenceEquals(w, Window) && TakesInput(w)).ToList())
            {
                if (answered.Contains(dialog)) continue;
                if (expected.TryPeek(out (string Title, Action<Window> Act) next) && dialog.Title.StartsWith(next.Title, StringComparison.Ordinal))
                {
                    expected.Dequeue();
                    answered.Add(dialog);   // it may stay for a while: an act that runs ends the dialog itself
                    try
                    {
                        next.Act(dialog);
                    }
                    catch (Exception exception) when (exception is not OutOfMemoryException)
                    {
                        failures.Add(exception);   // the check hears it at its end; the dialog must not stay
                        dialog.Close();
                    }

                    return;
                }

                asked.Add($"{dialog.GetType().Name} \"{dialog.Title}\"");
                dialog.Close();
            }
        };
        questions.Start();
        WpfThread.Step("show the main window");
        Window.Show();
        if (start is not null) return;
        WpfThread.Step("wait for the song");
        WpfThread.PumpUntil(() => Window.OpenDocuments().OfType<SongDocument>().Any(), 0);
    }

    public MainWindow Window { get; }

    // while a dialog waits, Windows turns off every other window of the thread: the one that still takes input is that dialog
    private static bool TakesInput(Window window) => IsWindowEnabled(new System.Windows.Interop.WindowInteropHelper(window).Handle);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(IntPtr window);

    /// <summary>Gets the folder of the test, with the project and the settings in it.</summary>
    public string Folder => folder;

    /// <summary>Gets a hash of every file of the project before the window opened it (<see cref="Contents"/>).</summary>
    public IReadOnlyDictionary<string, string> BeforeOpening { get; }

    /// <summary>Hashes the files of the project; not the lock of who has it open, nor the two files SQLite keeps next to a database while it is read. What
    /// the write-ahead file of a database holds counts as the database: when SQLite moves it over is not up to the Studio.</summary>
    /// <returns>The hashes by project path.</returns>
    public IReadOnlyDictionary<string, string> Contents()
    {
        string root = Path.Combine(folder, "project");
        return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(f => (Full: f, Path: Path.GetRelativePath(root, f).Replace('\\', '/')))
            .Where(f => !f.Path.StartsWith(".ample/locks/", StringComparison.Ordinal) && !f.Path.EndsWith("-shm", StringComparison.Ordinal) && !f.Path.EndsWith("-wal", StringComparison.Ordinal))
            .ToDictionary(f => f.Path, f => HashOf(f.Full), StringComparer.Ordinal);
    }

    /// <summary>Gets every row of the history before the window opened the project (<see cref="HistoryRows"/>).</summary>
    public IReadOnlyList<string> HistoryBefore { get; }

    /// <summary>Reads every table of the history as it is on the disk; empty when there is none.</summary>
    /// <returns>A line for each table and each row.</returns>
    public IReadOnlyList<string> HistoryRows()
    {
        string file = Path.Combine(folder, "project", ".ample", "history.db");
        List<string> rows = [];
        if (!System.IO.File.Exists(file)) return rows;
        using Microsoft.Data.Sqlite.SqliteConnection connection = new($"Data Source={file};Mode=ReadOnly;Pooling=False");
        connection.Open();
        foreach (string table in Query("SELECT name FROM sqlite_master WHERE type = 'table' AND name LIKE 'h\\_%' ESCAPE '\\' ORDER BY name"))
        {
            rows.Add(table);
            rows.AddRange(Query($"SELECT * FROM {table} ORDER BY rowid"));
        }

        return rows;

        List<string> Query(string sql)
        {
            using Microsoft.Data.Sqlite.SqliteCommand command = connection.CreateCommand();
            command.CommandText = sql;
            using Microsoft.Data.Sqlite.SqliteDataReader reader = command.ExecuteReader();
            List<string> found = [];
            while (reader.Read()) found.Add(string.Join(" | ", Enumerable.Range(0, reader.FieldCount).Select(i => reader.GetValue(i))));
            return found;
        }
    }

    private static string HashOf(string file)
    {
        string ahead = file + "-wal";
        return Hash(file) + (System.IO.File.Exists(ahead) && new FileInfo(ahead).Length > 0 ? Hash(ahead) : string.Empty);

        static string Hash(string path)
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
        }
    }

    public StudioSession Session => Window.OpenSession!;

    public SongDocument Song => Window.OpenDocuments().OfType<SongDocument>().Single();

    public string File(string path) => Path.Combine(folder, "project", path);

    /// <summary>Runs a check on the shared WPF thread, with what follows an await on that thread, as in the program.</summary>
    /// <param name="body">The check.</param>
    /// <param name="sourceControl">False: source control is off for the project.</param>
    /// <param name="history">False: the project has no history yet.</param>
    public static void Check(Action<MainWindowRig> body, bool sourceControl = true, bool history = true) => WpfThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        new MainWindowRig(sourceControl, history).Run(body);
    });

    /// <summary>Runs a check and ends the rig. A fault of the check comes first: what the end of the rig says after it is mostly a consequence.</summary>
    /// <param name="body">The check.</param>
    public void Run(Action<MainWindowRig> body)
    {
        try
        {
            WpfThread.Step("the check itself");
            body(this);
        }
        catch (Exception first)
        {
            try
            {
                Dispose();
            }
            catch (Exception late) when (late is not OutOfMemoryException)
            {
                throw new AggregateException("The check failed (the first one), and so did the end of the rig.", first, late);
            }

            throw;
        }

        Dispose();
    }

    /// <summary>Runs the message loop until the work is done.</summary>
    /// <param name="work">The work.</param>
    public static void Do(Task work)
    {
        WpfThread.PumpUntil(() => work.IsCompleted, 0);
        work.GetAwaiter().GetResult();
    }

    /// <summary>Runs the message loop until the work is done.</summary>
    /// <typeparam name="T">What it gives.</typeparam>
    /// <param name="work">The work.</param>
    /// <returns>What it gave.</returns>
    public static T Do<T>(Task<T> work)
    {
        Do((Task)work);
        return work.Result;
    }

    /// <summary>Says which dialog comes next and what the person does with it.</summary>
    /// <param name="title">How its title starts.</param>
    /// <param name="act">What is done; the dialog must be closed or closing after it.</param>
    public void Expect(string title, Action<Window> act) => expected.Enqueue((title, act));

    public void Dispose()
    {
        try
        {
            WpfThread.Step("close the main window");
            Window.LeaveLookOnly();
            foreach (IStudioDocument doc in Window.OpenDocuments()) doc.MarkSaved(doc.Text);   // no question about unsaved work
            Window.Takes.Stop();
            if (Window.Takes.Pending is not null) Window.Takes.Discard();   // nor about a take
            Window.Close();
        }
        finally
        {
            WpfThread.Step("put back what the main window changed");
            questions.Stop();
            Ample.Serendipity.MidiLive.LiveMidi.Machine = machineWas;
            Ample.Serendipity.MidiLive.LiveMidi.OutputThreads = true;
            Ample.Serendipity.Playback.FuseBranch.BackgroundMs = ringWas;
            // test-pattern-ok: every class that uses this rig is in the collection of the Studio settings, which runs alone; the old value is put back in Dispose
            foreach ((string name, string? value) in environment) Environment.SetEnvironmentVariable(name, value);
            foreach ((FieldInfo field, object? value) in hooks) field.SetValue(null, value);
            try { Directory.Delete(folder, true); }
            catch (IOException) { /* a file of the temporary project is still held */ }
        }

        Assert.Empty(failures);
        Assert.Empty(asked);
        Assert.Empty(expected.Select(e => e.Title));   // a question that did not come is a finding too
    }

    /// <summary>Sets an environment variable until the end of the check.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="value">Its value.</param>
    public void Set(string name, string value)
    {
        if (!environment.ContainsKey(name)) environment[name] = Environment.GetEnvironmentVariable(name);
        // test-pattern-ok: every class that uses this rig is in the collection of the Studio settings, which runs alone; the old value is put back in Dispose
        Environment.SetEnvironmentVariable(name, value);
    }
}
