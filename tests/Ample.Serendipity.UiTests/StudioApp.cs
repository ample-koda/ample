using System.Diagnostics;
using System.IO;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Conditions;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.UIA3;

namespace Ample.Serendipity.UiTests;

/// <summary>A test that runs only when AMPLE_STUDIO_UITESTS=1 (it opens a window on the desktop).</summary>
public sealed class UiFactAttribute : FactAttribute
{
    /// <summary>Initializes a new instance of the <see cref="UiFactAttribute"/> class.</summary>
    /// <param name="plays">Whether the test plays through the sound device of the machine; it is skipped where there is none.</param>
    public UiFactAttribute(bool plays = false)
    {
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_UITESTS") != "1") Skip = "UI test: set AMPLE_STUDIO_UITESTS=1 (it opens the Studio window)";
        else if (plays && !SoundDevice.IsThere) Skip = SoundDevice.Missing;
    }
}

/// <summary>
/// The Studio as a process of the test: a scratch project and a settings file of its own, so the person's recent list and layout are never touched.
/// Only this process is driven (UI Automation patterns on its own window) and only this process is closed.
/// </summary>
internal sealed partial class StudioApp : IDisposable
{
    private readonly UIA3Automation automation = new();
    private readonly string scratch;
    private readonly Application app;

    /// <summary>Gets the Studio that was started last and is not disposed yet (for the dump of a failed check).</summary>
    public static StudioApp? Active { get; private set; }

    private StudioApp(string scratch, Application app, Window main)
    {
        Active = this;
        this.scratch = scratch;
        this.app = app;
        Main = main;
    }

    public Window Main { get; private set; }

    /// <summary>After the question of the first start: it was the only window there was, so the main window is looked for again.</summary>
    /// <param name="question">The title of the window that was answered.</param>
    public void FollowMain(string question)
    {
        Window? found = Retry.WhileNull(
            () =>
            {
                IntPtr handle = TaskbarWindow(ProcessId);
                if (handle == IntPtr.Zero) return null;
                Window window = automation.FromHandle(handle).AsWindow();
                if (window.Properties.FrameworkId.ValueOrDefault != "WPF" || window.IsOffscreen) return null;
                string title = window.Title;   // read once: the window of the question loses its title while it closes
                return title.Length > 0 && title != question ? window : null;
            },
            TimeSpan.FromSeconds(40), TimeSpan.FromMilliseconds(200), ignoreException: true).Result;
        Main = found ?? throw new TimeoutException($"the main window did not come after '{question}'{Dump()}");
        PlaceForInput();
    }

    /// <summary>Gets the process id of the Studio (to find its popups and tool windows on the desktop).</summary>
    public int ProcessId => app.ProcessId;

    /// <summary>Finds an element of the Studio by name in any of its top-level windows (popups, the suggestion list), not only in the main window.</summary>
    public AutomationElement? FindAnywhere(string name) =>
        automation.GetDesktop().FindAllChildren(By.ByProcessId(app.ProcessId)).Select(w => w.Name == name ? w : w.FindFirstDescendant(By.ByName(name))).FirstOrDefault(e => e is not null);

    /// <summary>Finds an item of an open menu by name; a tab or a button with the same name is not one.</summary>
    /// <param name="name">The name of the item.</param>
    /// <returns>The item, or null.</returns>
    public AutomationElement? FindMenuItem(string name) =>
        automation.GetDesktop().FindAllChildren(By.ByProcessId(app.ProcessId))
            .Select(w => w.FindFirstDescendant(By.ByName(name).And(By.ByControlType(ControlType.MenuItem)))).FirstOrDefault(e => e is not null);

    /// <summary>Gets the scratch project the Studio opened (it stays until the app object is disposed).</summary>
    public string ProjectFolder => Path.Combine(scratch, "project");

    /// <summary>
    /// The text of a file that the Studio may be writing at this moment: <c>File.ReadAllText</c> stops there with "used by another process", and while it reads it
    /// keeps the Studio from saving.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <returns>Its text.</returns>
    public static string TextOf(string file)
    {
        // test-pattern-ok: the wait between two looks at a file that another program writes, five seconds at most
        for (Stopwatch waited = Stopwatch.StartNew(); ; Thread.Sleep(50))
        {
            try
            {
                using FileStream open = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using StreamReader reader = new(open);
                return reader.ReadToEnd();
            }
            catch (IOException e) when (e is not (FileNotFoundException or DirectoryNotFoundException) && waited.Elapsed < TimeSpan.FromSeconds(5))
            {
                // being written: the next look
            }
        }
    }

    /// <summary>Gets the scratch folder (to start the Studio again on the same project and settings).</summary>
    public string ScratchFolder => scratch;

    public AutomationBase Automation => automation;

    public ConditionFactory By => automation.ConditionFactory;

    /// <summary>Sets a behaviour of the workflow as the person's own value, in the settings that this Studio wrote when it closed (call it after <see cref="CloseApp"/>).</summary>
    /// <param name="behaviour">The behaviour ("typing.layout").</param>
    /// <param name="value">The value.</param>
    public void ChooseOwn(string behaviour, string value)
    {
        string file = Path.Combine(scratch, "settings.json");
        System.Text.Json.Nodes.JsonObject settings = System.Text.Json.Nodes.JsonNode.Parse(TextOf(file))!.AsObject();
        Part(Part(settings, "WorkflowChoice"), "Own")[behaviour] = value;
        File.WriteAllText(file, settings.ToJsonString());

        static System.Text.Json.Nodes.JsonObject Part(System.Text.Json.Nodes.JsonObject whole, string name)
        {
            string key = whole.Select(p => p.Key).FirstOrDefault(k => k.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? name;
            if (whole[key] is not System.Text.Json.Nodes.JsonObject) whole[key] = new System.Text.Json.Nodes.JsonObject();
            return whole[key]!.AsObject();
        }
    }

    /// <summary>
    /// Chooses a workflow in the settings of a scratch folder with the rule of the Studio itself, as a click in its menu does: the keys and the mouse are kept beside the choice, so a
    /// file with the choice alone is somebody who chose Nectar with the keys and the mouse of AMPLE.
    /// </summary>
    /// <param name="scratch">The scratch folder; its Studio does not run.</param>
    /// <param name="workflow">The workflow ("nectar").</param>
    public static void ChooseWorkflow(string scratch, string workflow)
    {
        string file = Path.Combine(scratch, "settings.json");
        StudioSettings settings = StudioSettings.Load(file);
        WorkflowRules.Choose(settings, workflow);
        if (!settings.Save(file)) throw new IOException("the settings were not written: " + file);
    }

    /// <summary>The middle of the faders of a mixer, from its top: a strip of the start lanes is low, and its fader does not stand where that of a high one does.</summary>
    /// <param name="mixer">The mixer.</param>
    /// <param name="scale">The scale of the screen; the answer is at 100 %.</param>
    public static double FaderY(AutomationElement mixer, double scale = 1)
    {
        ArgumentNullException.ThrowIfNull(mixer);
        StripBox fader = new MixerStripPlan(Math.Max(MixerStripPlan.LeastHeight, mixer.BoundingRectangle.Height / scale)).Fader;
        return fader.Y + (fader.Height / 2);
    }

    /// <summary>Waits until an element has its place (a view that was just chosen has none for a moment) and gives it.</summary>
    /// <param name="element">The element.</param>
    public System.Drawing.Rectangle PlaceOf(AutomationElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        System.Drawing.Rectangle last = default;
        bool still = Retry.WhileFalse(() =>
        {
            System.Drawing.Rectangle now = element.BoundingRectangle;
            bool same = now.Width > 0 && now.Height > 0 && now == last;
            last = now;
            return same;
        }, TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result;
        return still ? last : throw new TimeoutException($"{element.ClassName} has no place: {last}" + Dump());
    }

    /// <summary>Starts the Studio on a new scratch project (it makes its starter song) and waits for the window.</summary>
    /// <param name="reuse">A scratch folder of an earlier start, or null for a new one.</param>
    /// <param name="environment">Extra environment variables (a test hook of one test).</param>
    /// <param name="exe">Another build of the Studio to start (the release build), or null for the one next to the tests.</param>
    public static StudioApp Start(string? reuse = null, IReadOnlyDictionary<string, string>? environment = null, string? exe = null)
    {
        // a second start on the same scratch folder sees what the first one left (its project, its settings and its recovery drafts); disposing the first deletes the folder
        if (reuse is not null && !Directory.Exists(reuse)) throw new DirectoryNotFoundException("The scratch folder of the earlier start is gone (dispose the first Studio last): " + reuse);
        string scratch = reuse ?? Path.Combine(Path.GetTempPath(), "ample-ui-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        exe ??= Path.Combine(AppContext.BaseDirectory, "Ample.Serendipity.exe");
        ProcessStartInfo start = new(exe) { WorkingDirectory = FindRepositoryRoot(), UseShellExecute = false };
        start.Environment["AMPLE_STUDIO_PROJECT"] = Path.Combine(scratch, "project");
        start.Environment["AMPLE_STUDIO_SETTINGS"] = Path.Combine(scratch, "settings.json");
        start.Environment["AMPLE_STUDIO_UITEST_LAYOUT"] = "1";   // lays the windows out by itself: a session without an active desktop holds WPF layout back
        start.Environment["AMPLE_STUDIO_UITEST_THEME"] = "neon";   // these tests were written for the arrangement of AMPLE Neon and AMPLE Dark; MetalThemeUiTests asks for AMPLE Metal
        foreach ((string name, string value) in environment ?? new Dictionary<string, string>()) start.Environment[name] = value;   // a test hook of one test
        Application app = Application.Launch(start);
        UIA3Automation probe = new();
        try
        {
            Window main = WaitForMainWindow(app, probe, TimeSpan.FromSeconds(40));
            StudioApp studio = new(scratch, app, main);
            studio.PlaceForInput();
            probe.Dispose();
            return studio;
        }
        catch
        {
            app.Kill();
            probe.Dispose();
            Directory.Delete(scratch, recursive: true);
            throw;
        }
    }

    /// <summary>
    /// The main window as WPF gives it to UI Automation. While the Studio's UI thread is busy right after the window is shown (a cold first start on a slow PC), UI Automation
    /// gets no answer from WPF and gives a plain Win32 element of the window (class HwndWrapper[...], no children); that element stays empty for ever, so every later lookup in it
    /// fails ("no tab named 'song.amplet'"). The element is asked for again until WPF answers.
    /// </summary>
    private static Window WaitForMainWindow(Application app, UIA3Automation automation, TimeSpan timeout)
    {
        Stopwatch clock = Stopwatch.StartNew();
        string last = "no window";
        while (clock.Elapsed < timeout)
        {
            if (app.HasExited) throw new InvalidOperationException($"the Studio ended at the start (exit code {app.ExitCode})");
            IntPtr handle = app.MainWindowHandle;
            if (handle == IntPtr.Zero) handle = TaskbarWindow(app.ProcessId);   // a question at the start belongs to a main window that is not shown yet
            if (handle != IntPtr.Zero)
            {
                try
                {
                    AutomationElement element = automation.FromHandle(handle);
                    string framework = element.Properties.FrameworkId.ValueOrDefault ?? string.Empty;
                    if (framework == "WPF") return element.AsWindow();
                    last = $"framework '{framework}', class {element.Properties.ClassName.ValueOrDefault}";
                }
                catch (Exception ex) when (ex is TimeoutException or System.Runtime.InteropServices.COMException)
                {
                    last = ex.Message;   // the UI thread did not answer in time: asked again
                }
            }

            Thread.Sleep(200);
        }

        throw new TimeoutException($"the Studio window did not appear as a WPF window ({last})");
    }

    internal static string FindRepositoryRoot()
    {
        string? dir = global::Ample.Testing.RepoRoot.FolderOrNull;
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    /// <summary>Gives the element of a lookup, or throws with the dump of the window when the lookup found nothing (a bare Assert.NotNull says nothing).</summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="value">The result of the lookup.</param>
    /// <param name="what">The text of the lookup (filled in by the compiler).</param>
    /// <returns>The element.</returns>
    public T Need<T>(T? value, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string what = "") where T : class =>
        value ?? throw new TimeoutException($"lookup found nothing: {what}{Dump()}");

    /// <summary>Waits until an element with this name shows up in the window (the song opens and the panels fill in after the start).</summary>
    public AutomationElement WaitFor(string name, TimeSpan? timeout = null) =>
        Retry.WhileNull(() => Main.FindFirstDescendant(By.ByName(name)), timeout ?? TimeSpan.FromSeconds(20), TimeSpan.FromMilliseconds(200)).Result
        ?? throw new TimeoutException($"nothing named '{name}' showed up{Dump()}");

    /// <summary>The tab of a view of the song (Blocks, Source, Arrangement, Piano roll, Mixer, Playlist). The buttons of the transport bar have the same names and come first
    /// in the tree, but they have no selection pattern, so the control type is asked too.</summary>
    public TabItem ViewTab(string name) =>
        (Retry.WhileNull(() => Main.FindFirstDescendant(By.ByName(name).And(By.ByControlType(FlaUI.Core.Definitions.ControlType.TabItem))),
            TimeSpan.FromSeconds(20), TimeSpan.FromMilliseconds(200)).Result
        ?? throw new TimeoutException($"no view tab named '{name}' showed up{Dump()}")).AsTabItem();

    /// <summary>The tab of an open file (not the entry of the same name in the Project panel): the text of a tab item.</summary>
    public AutomationElement? DocumentTab(string name) =>
        // the text of a tab sits in a tab item; the entry of the Project panel sits in a tree
        Main.FindAllDescendants(By.ByName(name)).FirstOrDefault(e => e.Parent?.ControlType == FlaUI.Core.Definitions.ControlType.TabItem);

    /// <summary>
    /// What the Studio shows, for the message of a timeout: every top-level window of the process (title, class, automation id, state), the tabs, the Project panel rows, the
    /// status text and the first 200 names of the main window. Every property is read on its own and never throws (an element may not support it or may be gone). With
    /// AMPLE_STUDIO_UITEST_SHOTS=&lt;folder&gt; it also saves a picture of each window and of the desktop.
    /// </summary>
    public string Dump()
    {
        System.Text.StringBuilder text = new();
        static string Read(Func<object?> get)
        {
            try { return get()?.ToString() ?? string.Empty; }
            catch (Exception ex) { return "(" + ex.GetType().Name + ")"; }
        }

        try
        {
            text.AppendLine().Append("process exited=").Append(Read(() => app.HasExited)).Append(" exit code=").Append(Read(() => app.ExitCode))
                .Append(" responding=").Append(Read(() => System.Diagnostics.Process.GetProcessById(app.ProcessId).Responding));
            AutomationElement[] top = [.. automation.GetDesktop().FindAllChildren(By.ByProcessId(app.ProcessId))];
            text.AppendLine().Append("windows (").Append(top.Length).Append("): ");
            foreach (AutomationElement w in top)
            {
                text.Append("[title='").Append(Read(() => w.Name)).Append("' class=").Append(Read(() => w.ClassName)).Append(" id=").Append(Read(() => w.AutomationId))
                    .Append(" type=").Append(Read(() => w.ControlType)).Append(" offscreen=").Append(Read(() => w.IsOffscreen)).Append(" bounds=").Append(Read(() => w.BoundingRectangle))
                    .Append("] ");
            }

            text.AppendLine().Append("main window: title='").Append(Read(() => Main.Title)).Append("' class=").Append(Read(() => Main.ClassName))
                .Append(" framework=").Append(Read(() => Main.FrameworkType)).Append(" offscreen=").Append(Read(() => Main.IsOffscreen))
                .Append(" modal windows=").Append(Read(() => Main.ModalWindows.Length));
            SaveDesktop();
        }
        catch (Exception ex)
        {
            text.AppendLine().Append("(the windows could not be listed: ").Append(ex.Message).Append(')');
        }

        List<string> tabs = [], rows = [], names = [];
        try
        {
            foreach (AutomationElement e in Main.FindAllDescendants())
            {
                string name = Read(() => e.Name), id = Read(() => e.AutomationId);
                if (Read(() => e.ControlType) == nameof(FlaUI.Core.Definitions.ControlType.TabItem)) tabs.Add(name);
                if (id.StartsWith("file:", StringComparison.Ordinal)) rows.Add(id);
                if (name.Length > 0 && names.Count < 200 && !names.Contains(name)) names.Add(name);
            }
        }
        catch (Exception ex)
        {
            text.AppendLine().Append("(the main window could not be read: ").Append(ex.Message).Append(')');
        }

        // an error that nothing caught is written to errors.log next to the settings (App.xaml.cs): the last 2000 characters
        string log = Path.Combine(scratch, "errors.log");
        string errors = Read(() => !File.Exists(log) ? "none" : TextOf(log) is { Length: > 2000 } all ? all[^2000..] : TextOf(log));
        text.AppendLine().Append("errors.log: ").Append(errors);
        string status = Read(StatusText);
        text.AppendLine().Append("tabs: [").Append(string.Join(" | ", tabs)).Append(']').AppendLine().Append("explorer rows: [").Append(string.Join(" | ", rows)).Append(']')
            .AppendLine().Append("status: ").Append(status).AppendLine().Append("names (").Append(names.Count).Append("): [").Append(string.Join(" | ", names)).Append(']');
        return text.ToString();
    }

    // a picture of every top-level window of the Studio at a timeout (#2528: each window through PrintWindow, never a copy of the screen, which on a shared
    // desktop holds other people's windows), when AMPLE_STUDIO_UITEST_SHOTS names a folder
    private void SaveDesktop()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_UITEST_SHOTS") is not { Length: > 0 }) return;
        try
        {
            Pictures("timeout-" + DateTime.Now.ToString("HHmmss", System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (Exception)
        {
            // a picture is a help, never the reason a test fails differently
        }
    }

    /// <summary>Waits until the tab of a file shows up.</summary>
    public AutomationElement WaitForTab(string name) =>
        Retry.WhileNull(() => DocumentTab(name), TimeSpan.FromSeconds(45), TimeSpan.FromMilliseconds(200)).Result
        ?? throw new TimeoutException($"no tab named '{name}' showed up{Dump()}");

    /// <summary>
    /// The block board, after choosing the Blocks view of the song when another view is in front (the Studio restores the last view, and a test may have
    /// shown the piano roll before).
    /// </summary>
    public AutomationElement BlockBoard()
    {
        AutomationElement? shown = Main.FindFirstDescendant(By.ByName("Block board"));
        if (shown is not null && !shown.Properties.IsOffscreen.ValueOrDefault) return shown;
        AutomationElement? view = Retry.WhileNull(
            () => Main.FindFirstDescendant(By.ByName("Blocks").And(By.ByControlType(FlaUI.Core.Definitions.ControlType.TabItem))),
            TimeSpan.FromSeconds(20), TimeSpan.FromMilliseconds(200)).Result;
        view?.Patterns.SelectionItem.Pattern.Select();
        return WaitFor("Block board");
    }

    /// <summary>
    /// Chooses a block on the board through UI Automation only (the board lists its cards as list items with the SelectionItem pattern, Z29): no key or click goes
    /// to the desktop. Null chooses the first card. Gives the name of the chosen block once the board says it in its item status.
    /// </summary>
    public string ChooseBlock(string? name = null)
    {
        AutomationElement board = BlockBoard();
        AutomationElement card = Retry.WhileNull(
            () => board.FindAllChildren(By.ByControlType(FlaUI.Core.Definitions.ControlType.ListItem)).FirstOrDefault(c => name is null || c.Name == name),
            TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(200)).Result
            ?? throw new TimeoutException($"the board has no card '{name ?? "(any)"}'");
        string chosen = card.Name;
        card.Patterns.SelectionItem.Pattern.Select();
        bool said = Retry.WhileFalse(() => (board.Properties.ItemStatus.ValueOrDefault ?? string.Empty) == "block " + chosen, TimeSpan.FromSeconds(5),
            TimeSpan.FromMilliseconds(100)).Result;
        return said ? chosen : throw new TimeoutException($"the board did not choose {chosen}: '{board.Properties.ItemStatus.ValueOrDefault}'");
    }

    /// <summary>Opens a menu and runs one of its items (by patterns: no mouse).</summary>
    public void Menu(string menu, params string[] path)
    {
        ArgumentNullException.ThrowIfNull(path);
        MenuItem at = WaitFor(menu).AsMenuItem();
        foreach (string item in path)
        {
            at.Expand();
            MenuItem open = at;
            at = Retry.WhileNull(() => open.Items.FirstOrDefault(i => i.Name == item), TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(100)).Result
                ?? throw new TimeoutException($"menu {menu} has no item '{string.Join(" > ", path)}'");
        }

        at.Invoke();
    }

    /// <summary>Runs a command of the command palette, by its full title.</summary>
    /// <param name="title">The title, such as "Project > Delete a.txt".</param>
    public void Command(string title)
    {
        Menu("View", "Command palette…");
        AutomationElement box = Retry.WhileNull(() => FindAnywhere("Type a command"), TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(100)).Result
            ?? throw new TimeoutException("the command palette did not open");
        box.Patterns.Value.Pattern.SetValue(title);
        AutomationElement row = Retry.WhileNull(
            () => FindAnywhere("Commands")?.FindAllDescendants().FirstOrDefault(r => r.Patterns.SelectionItem.IsSupported && r.Name.StartsWith(title, StringComparison.Ordinal)),
            TimeSpan.FromSeconds(5),
            TimeSpan.FromMilliseconds(100)).Result ?? throw new TimeoutException("the command palette has no " + title);
        row.Patterns.Invoke.Pattern.Invoke();
    }

    /// <summary>
    /// Right-clicks an element and waits for an item of the menu that opens. This is the only place in the UI tests that sends a right-click: it is real input, so
    /// it is sent only while the Studio is in front. Another window can come in front at that moment (an installer or a PowerShell window on the VM), and then no
    /// menu opens: only then the click is tried again, three times at most. With the Studio in front and no menu, it fails at once with the open windows and
    /// their menu items.
    /// </summary>
    /// <param name="element">The element to click.</param>
    /// <param name="expectMenuItem">The name of a menu item that shows the menu is open.</param>
    /// <param name="log">Gets the number of tries (the test output).</param>
    /// <param name="atCentre">True to click the middle of the element instead of its clickable point (a text editor).</param>
    /// <returns>The menu item.</returns>
    public AutomationElement RightClickInFront(AutomationElement element, string expectMenuItem, Action<string>? log = null, bool atCentre = false)
    {
        ArgumentNullException.ThrowIfNull(element);
        for (int tries = 1; ; tries++)
        {
            System.Drawing.Point at = atCentre ? element.BoundingRectangle.Center() : element.GetClickablePoint();
            Click(at, MouseButton.Right);   // checks the window in front right before the click (#2528)
            AutomationElement? item = Retry.WhileNull(() => FindAnywhere(expectMenuItem), TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(200)).Result;
            if (item is not null)
            {
                log?.Invoke($"right-clicks until '{expectMenuItem}' showed: {tries}");
                return item;
            }

            bool front = IsInFront();
            if (front || tries == 3)
            {
                string open = string.Join("; ", Automation.GetDesktop().FindAllChildren(By.ByProcessId(Main.Properties.ProcessId.Value))
                    .Select(w => $"{w.ClassName} '{w.Name}': " + string.Join(", ", w.FindAllDescendants(By.ByControlType(ControlType.MenuItem)).Select(m => m.Name))));
                throw new TimeoutException($"no '{expectMenuItem}' after {tries} right-click(s) (Studio in front: {front}; windows: {open})");
            }
        }
    }

    /// <summary>Opens a submenu of the open context menu and gives an item in it.</summary>
    /// <param name="submenu">The name of the submenu.</param>
    /// <param name="item">The name of the item.</param>
    /// <returns>The item.</returns>
    public AutomationElement SubmenuItem(string submenu, string item)
    {
        AutomationElement parent = FindAnywhere(submenu) ?? throw new TimeoutException($"no submenu '{submenu}'");
        parent.Patterns.ExpandCollapse.Pattern.Expand();
        return Retry.WhileNull(() => FindAnywhere(item), TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(200)).Result
            ?? throw new TimeoutException($"no '{item}' in '{submenu}'");
    }

    /// <summary>Gets whether the window in front belongs to the Studio (nothing is changed).</summary>
    /// <returns>True when it does.</returns>
    public bool IsInFront() => GetWindowThreadProcessId(GetForegroundWindow(), out uint pid) != 0 && pid == (uint)app.ProcessId;

    /// <summary>Names the window in front for a failure message: the title of one of the Studio, and of another program only that it is one (its title can be private).</summary>
    /// <returns>The words.</returns>
    public string Front()
    {
        IntPtr front = GetForegroundWindow();
        if (front == IntPtr.Zero) return "no window";
        return IsInFront() ? $"'{automation.FromHandle(front).Properties.Name.ValueOrDefault}' of the Studio" : "a window of another program";
    }

    /// <summary>
    /// Tries to bring the Studio to the front and says whether the window in front now belongs to its process (checked right before any real key is sent; Windows may refuse to
    /// change the window in front, and then no key may be sent).
    /// </summary>
    public bool BringToFront()
    {
        Main.SetForeground();
        // asked again until Windows has moved it (#2528)
        return Retry.WhileFalse(IsInFront, TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(50)).Result;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    public string StatusText() => Main.FindFirstDescendant(By.ByAutomationId("Status"))?.AsLabel()?.Text ?? string.Empty;

    /// <summary>Gets how the Studio closed: how long it took and what was answered, or that it was killed and what it showed.</summary>
    public string CloseReport { get; private set; } = string.Empty;

    /// <summary>Gets the reports of the Studios that did not close by themselves and were killed; <see cref="StudioClosesAttribute"/> fails their test.</summary>
    public static List<string> Killed { get; } = [];

    /// <summary>
    /// Closes the Studio as a person does and waits for the process to end; the scratch project stays for the test to look at. A dialog that the test left open
    /// is closed first, and the question about changes that are not saved gets "Keep drafts".
    /// </summary>
    public void CloseApp()
    {
        if (app.HasExited) return;
        Stopwatch closing = Stopwatch.StartNew();
        List<string> answers = [];
        bool asked = false;
        bool exited = Retry.WhileFalse(
            () =>
            {
                if (app.HasExited) return true;
                if (Dialog() is not { } dialog) asked = asked || AskToClose();
                else if (!Answer(dialog, answers)) asked = false;   // the window did not get the request, or this answer took it back
                return false;
            },
            TimeSpan.FromSeconds(20), TimeSpan.FromMilliseconds(100), ignoreException: true).Result || app.HasExited;
        string said = answers.Count == 0 ? string.Empty : "; answered: " + string.Join(", ", answers);
        CloseReport = exited ? $"closed in {closing.ElapsedMilliseconds} ms{said}" : $"did not exit in 20 s and was killed{said}" + Dump();
        if (exited) return;
        Killed.Add(CloseReport);
        app.Kill();   // only the process this test started
    }

    // The main window is asked to close, and never killed from here: the Closed handler still writes the last Redux steps ("Closed the project"). Not Close of
    // FlaUI: it waits five seconds in which nobody answers a question. And not Process.CloseMainWindow: that takes the first visible window without an owner, and
    // the tip beside an open suggestions list is one, so the tip got the request and the Studio stayed. False: a dialog holds the window, so it did not get the request.
    private bool AskToClose()
    {
        IntPtr window = Main.Properties.NativeWindowHandle.Value;
        return IsWindowEnabled(window) && PostMessageW(window, CloseMessage, IntPtr.Zero, IntPtr.Zero);
    }

    private const uint CloseMessage = 0x0010;   // WM_CLOSE

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(IntPtr window);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr window, uint message, IntPtr first, IntPtr second);

    // the dialog in front: a dialog that a dialog opened comes first
    private Window? Dialog()
    {
        Window? front = null;
        Window[] next = Main.ModalWindows;
        while (next.Length > 0)
        {
            front = next[0];
            next = front.ModalWindows;
        }

        return front;
    }

    // true: the question of the close itself, so the close goes on
    private bool Answer(Window dialog, List<string> answers)
    {
        string title = dialog.Title;
        if (dialog.FindFirstDescendant(By.ByName("Keep drafts").And(By.ByControlType(ControlType.Button))) is { } drafts)
        {
            drafts.AsButton().Invoke();
            answers.Add($"Keep drafts in '{title}'");
            return true;
        }

        dialog.Close();
        answers.Add($"closed '{title}'");
        return false;
    }

    public void Dispose()
    {
        if (ReferenceEquals(Active, this)) Active = null;
        CloseApp();
        automation.Dispose();
        app.Dispose();
        try { Directory.Delete(scratch, recursive: true); }
        catch (IOException) { /* a file is still released a moment later; the folder is in the temp folder */ }
    }
}
