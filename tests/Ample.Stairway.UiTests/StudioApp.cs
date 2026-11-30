using System.Diagnostics;
using System.IO;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Conditions;
using FlaUI.Core.Tools;
using FlaUI.UIA3;

namespace Ample.Stairway.UiTests;

/// <summary>A test that runs only when AMPLE_STUDIO_UITESTS=1 (it opens a window on the desktop).</summary>
public sealed class UiFactAttribute : FactAttribute
{
    /// <summary>Initializes a new instance of the <see cref="UiFactAttribute"/> class.</summary>
    public UiFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_STUDIO_UITESTS") != "1") Skip = "UI test: set AMPLE_STUDIO_UITESTS=1 (it opens the Studio window)";
    }
}

/// <summary>
/// The Studio as a process of the test: a scratch project and a settings file of its own, so the person's recent list and layout are never touched.
/// Only this process is driven (UI Automation patterns on its own window) and only this process is closed.
/// </summary>
internal sealed class StudioApp : IDisposable
{
    private readonly UIA3Automation automation = new();
    private readonly string scratch;
    private readonly Application app;

    private StudioApp(string scratch, Application app, Window main)
    {
        this.scratch = scratch;
        this.app = app;
        Main = main;
    }

    public Window Main { get; }

    /// <summary>Gets the process id of the Studio (to find its popups and tool windows on the desktop).</summary>
    public int ProcessId => app.ProcessId;

    /// <summary>Finds an element of the Studio by name in any of its top-level windows (popups, the suggestion list), not only in the main window.</summary>
    public AutomationElement? FindAnywhere(string name) =>
        automation.GetDesktop().FindAllChildren(By.ByProcessId(app.ProcessId)).Select(w => w.Name == name ? w : w.FindFirstDescendant(By.ByName(name))).FirstOrDefault(e => e is not null);

    /// <summary>Gets the scratch project the Studio opened (it stays until the app object is disposed).</summary>
    public string ProjectFolder => Path.Combine(scratch, "project");

    /// <summary>Gets the scratch folder (to start the Studio again on the same project and settings).</summary>
    public string ScratchFolder => scratch;

    public AutomationBase Automation => automation;

    public ConditionFactory By => automation.ConditionFactory;

    /// <summary>Starts the Studio on a new scratch project (it makes its starter song) and waits for the window.</summary>
    public static StudioApp Start(string? reuse = null, IReadOnlyDictionary<string, string>? environment = null)
    {
        // a second start on the same scratch folder sees what the first one left (its project, its settings and its recovery drafts)
        string scratch = reuse ?? Path.Combine(Path.GetTempPath(), "ample-ui-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        string exe = Path.Combine(AppContext.BaseDirectory, "Ample.Stairway.exe");
        ProcessStartInfo start = new(exe) { WorkingDirectory = FindRepositoryRoot(), UseShellExecute = false };
        start.Environment["AMPLE_STUDIO_PROJECT"] = Path.Combine(scratch, "project");
        start.Environment["AMPLE_STUDIO_SETTINGS"] = Path.Combine(scratch, "settings.json");
        foreach ((string name, string value) in environment ?? new Dictionary<string, string>()) start.Environment[name] = value;   // a test hook of one test
        Application app = Application.Launch(start);
        UIA3Automation probe = new();
        try
        {
            Window main = app.GetMainWindow(probe, TimeSpan.FromSeconds(40)) ?? throw new TimeoutException("the Studio window did not appear");
            StudioApp studio = new(scratch, app, main);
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

    private static string FindRepositoryRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    /// <summary>Waits until an element with this name shows up in the window (the song opens and the panels fill in after the start).</summary>
    public AutomationElement WaitFor(string name, TimeSpan? timeout = null) =>
        Retry.WhileNull(() => Main.FindFirstDescendant(By.ByName(name)), timeout ?? TimeSpan.FromSeconds(20), TimeSpan.FromMilliseconds(200)).Result
        ?? throw new TimeoutException($"nothing named '{name}' showed up");

    /// <summary>The tab of an open file (not the entry of the same name in the Solution Explorer): the text of a tab item.</summary>
    public AutomationElement? DocumentTab(string name) =>
        // the text of a tab sits in a tab item; the entry of the Solution Explorer sits in a tree
        Main.FindAllDescendants(By.ByName(name)).FirstOrDefault(e => e.Parent?.ControlType == FlaUI.Core.Definitions.ControlType.TabItem);

    /// <summary>Waits until the tab of a file shows up.</summary>
    public AutomationElement WaitForTab(string name) =>
        Retry.WhileNull(() => DocumentTab(name), TimeSpan.FromSeconds(20), TimeSpan.FromMilliseconds(200)).Result
        ?? throw new TimeoutException($"no tab named '{name}' showed up");

    /// <summary>Opens a menu and runs one of its items (by patterns: no mouse).</summary>
    /// <summary>
    /// Chooses a block on the board through UI Automation only (the board lists its cards as list items with the SelectionItem pattern, Z29): no key or click goes
    /// to the desktop. Null chooses the first card. Gives the name of the chosen block once the board says it in its item status.
    /// </summary>
    public string ChooseBlock(string? name = null)
    {
        AutomationElement board = WaitFor("Block board");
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

    public void Menu(string menu, string item)
    {
        MenuItem top = WaitFor(menu).AsMenuItem();
        top.Expand();
        MenuItem entry = Retry.WhileNull(() => top.Items.FirstOrDefault(i => i.Name == item), TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(100)).Result
            ?? throw new TimeoutException($"menu {menu} has no item '{item}'");
        entry.Invoke();
    }

    /// <summary>
    /// Tries to bring the Studio to the front and says whether the window in front now belongs to its process (checked right before any real key is sent; Windows may refuse to
    /// change the window in front, and then no key may be sent).
    /// </summary>
    public bool BringToFront()
    {
        Main.SetForeground();
        Thread.Sleep(150);
        return GetWindowThreadProcessId(GetForegroundWindow(), out uint pid) != 0 && pid == (uint)app.ProcessId;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    public string StatusText() => Main.FindFirstDescendant(By.ByAutomationId("Status"))?.AsLabel()?.Text ?? string.Empty;

    /// <summary>Closes the Studio (a clean close, as a person does it) and waits for the process to end; the scratch project stays for the test to look at.</summary>
    public void CloseApp()
    {
        try
        {
            if (!app.HasExited) app.Close();   // the window is asked to close: a clean song closes without a question
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or TimeoutException)
        {
            // the process ended while it was being closed
        }

        if (!Retry.WhileFalse(() => app.HasExited, TimeSpan.FromSeconds(20), TimeSpan.FromMilliseconds(100)).Result) app.Kill();   // only the process this test started
    }

    public void Dispose()
    {
        CloseApp();
        automation.Dispose();
        app.Dispose();
        try { Directory.Delete(scratch, recursive: true); }
        catch (IOException) { /* a file is still released a moment later; the folder is in the temp folder */ }
    }
}
