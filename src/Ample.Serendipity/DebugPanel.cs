using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>One row of the call stack of the Debug panel: what it says, and where it leads.</summary>
/// <param name="Text">The row (helper, file and line).</param>
/// <param name="File">The full path, or the origin when it is not a file of the project.</param>
/// <param name="Line">The 1-based line, or 0.</param>
/// <param name="Variables">What the frame had, or none (an error's stack has no values).</param>
public sealed record DebugStackRow(string Text, string File, int Line, IReadOnlyList<NotePipeline.DebugVariable> Variables)
{
    /// <inheritdoc />
    public override string ToString() => Text;   // what a list and a screen reader show
}

/// <summary>
/// The Debug panel of the Studio (plan/native-studio-build-log.md BL6): the state of a Debug build (running, waiting at a line, ended, the error), the buttons
/// Continue, Step over, Step into, Step out and Stop, the call stack (a row leads to its line, and shows the variables of its frame) and the variables. It only
/// shows; the window drives the build (<c>MainWindow.Debug.cs</c>).
/// </summary>
public sealed class DebugPanel : DockPanel
{
    /// <summary>The keys that drive a waiting build, for in a sentence: only the ones that have keys now.</summary>
    /// <param name="all">Whether stepping out is named too.</param>
    /// <returns>The sentence with a space before it, or nothing.</returns>
    internal static string StepKeys(bool all)
    {
        List<string> parts = [];
        void Add(string id, string does) { if (KeyMap.Now(id) is { } keys) parts.Add(keys + " " + does); }
        Add("build-play", "continues");
        Add("debug-step-over", "steps over");
        Add("debug-step-into", "steps into");
        if (all) Add("debug-step-out", "steps out");
        return parts.Count == 0 ? string.Empty : " " + string.Join(", ", parts) + ".";
    }

    private static string IdleText => "Not debugging. Debug build" + KeyMap.Hint("debug-build") + " stops at the breakpoints of helper code.";
    private readonly TextBlock state = new() { Margin = new Thickness(8, 4, 8, 4), TextWrapping = TextWrapping.Wrap, Text = IdleText };
    private readonly ListBox stack = new() { BorderThickness = new Thickness(0) };
    private readonly ListBox variables = new() { BorderThickness = new Thickness(0) };
    private readonly ListBox watchList = new() { BorderThickness = new Thickness(0) };
    private readonly TextBox watchBox = new() { Margin = new Thickness(0, 0, 0, 2) };
    private readonly List<string> watches = [];
    private IReadOnlyList<NotePipeline.DebugVariable> shown = [];
    private readonly List<Button> stepButtons = [];
    private readonly Button stopButton;

    /// <summary>Initializes a new instance of the <see cref="DebugPanel"/> class.</summary>
    public DebugPanel()
    {
        SetResourceReference(BackgroundProperty, "Panel");
        TextElement.SetFontSize(this, 12);
        state.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        AutomationProperties.SetAutomationId(state, "DebugState");

        StackPanel bar = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 4, 6, 0) };
        bar.Children.Add(StepButton("Continue", DebugResume.Continue));
        bar.Children.Add(StepButton("Step Over", DebugResume.StepOver));
        bar.Children.Add(StepButton("Step Into", DebugResume.StepInto));
        bar.Children.Add(StepButton("Step Out", DebugResume.StepOut));
        stopButton = Make("Stop Debugging", () => StopRequested?.Invoke());
        bar.Children.Add(stopButton);
        SetDock(bar, Dock.Top);
        Children.Add(bar);
        SetDock(state, Dock.Top);
        Children.Add(state);

        AutomationProperties.SetName(stack, "Call stack list");
        AutomationProperties.SetName(variables, "Variables list");
        foreach (ListBox list in new[] { stack, variables })
        {
            list.SetResourceReference(Control.BackgroundProperty, "Back");
            list.SetResourceReference(Control.ForegroundProperty, "Text");
        }

        stack.SelectionChanged += (_, _) =>
        {
            if (stack.SelectedItem is not DebugStackRow row) return;
            ShowVariables(row.Variables);
            if (row.Line > 0) FrameRequested?.Invoke(row.File, row.Line);
        };

        Grid lists = new();
        lists.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        lists.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        lists.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        lists.Children.Add(Captioned("Call Stack", stack, 0));
        lists.Children.Add(Captioned("Locals", variables, 1));
        AutomationProperties.SetName(watchList, "Watch list");
        AutomationProperties.SetAutomationId(watchBox, "WatchInput");
        AutomationProperties.SetName(watchBox, "Add a watch (a variable or an expression, then Enter)");
        watchList.SetResourceReference(Control.BackgroundProperty, "Back");
        watchList.SetResourceReference(Control.ForegroundProperty, "Text");
        watchBox.ToolTip = "Type a variable or an expression (x * 2, len(name), bar > 4) and press Enter; Delete removes the chosen watch.";
        watchBox.KeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Enter) return;
            AddWatch(watchBox.Text);
            watchBox.Clear();
            e.Handled = true;
        };
        watchList.KeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Delete || watchList.SelectedIndex < 0) return;
            watches.RemoveAt(watchList.SelectedIndex);
            ShowWatches();
            e.Handled = true;
        };
        DockPanel watchPanel = new() { Margin = new Thickness(4) };
        TextBlock watchHead = new() { Text = "Watch", Margin = new Thickness(2, 0, 0, 2) };
        watchHead.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        SetDock(watchHead, Dock.Top);
        SetDock(watchBox, Dock.Top);
        watchPanel.Children.Add(watchHead);
        watchPanel.Children.Add(watchBox);
        watchPanel.Children.Add(watchList);
        Grid.SetColumn(watchPanel, 2);
        lists.Children.Add(watchPanel);
        Children.Add(lists);
        ShowIdle(state.Text);
    }

    /// <summary>The person chose how a waiting build goes on.</summary>
    public event Action<DebugResume>? ResumeRequested;

    /// <summary>The person stops debugging.</summary>
    public event Action? StopRequested;

    /// <summary>A row of the call stack was chosen: show its file at its line.</summary>
    public event Action<string, int>? FrameRequested;

    /// <summary>Gets the rows of the call stack shown now.</summary>
    public IReadOnlyList<DebugStackRow> StackRows => [.. stack.Items.OfType<DebugStackRow>()];

    /// <summary>Gets the text of the state line.</summary>
    public string StateText => state.Text;

    /// <summary>A Debug build runs (nothing waits).</summary>
    /// <param name="song">The song file name.</param>
    public void ShowRunning(string song)
    {
        state.Text = "Debug build of " + song + " runs…";
        shown = [];
        ShowWatches();
        stack.Items.Clear();
        variables.Items.Clear();
        Enable(steps: false, stop: true);
    }

    /// <summary>The build waits: its place, its stack (frame 0 chosen) and the variables of frame 0.</summary>
    /// <param name="pause">The pause.</param>
    public void ShowPause(DebugPause pause)
    {
        ArgumentNullException.ThrowIfNull(pause);
        string why = pause.Reason switch { "breakpoint" => "at a breakpoint", "entry" => "at the first statement", _ => "after a step" };
        state.Text = $"Waiting {why}: line {pause.Line} of {Path.GetFileName(pause.File)}." + StepKeys(all: true);
        stack.Items.Clear();
        foreach (DebugFrame frame in pause.Frames)
        {
            stack.Items.Add(new DebugStackRow($"{frame.Name}  ({Path.GetFileName(frame.File)}, line {frame.Line})", frame.File, frame.Line, frame.Variables));
        }

        ShowVariables(pause.Frames.Count > 0 ? pause.Frames[0].Variables : []);
        Enable(steps: true, stop: true);
    }

    /// <summary>The build ended with an error of helper code: the error and its stack (no values: the build has gone on).</summary>
    /// <param name="message">The error.</param>
    /// <param name="frames">Its stack, innermost first, each with its file and line.</param>
    public void ShowError(string message, IReadOnlyList<DebugStackRow> frames)
    {
        state.Text = "The build stopped with an error: " + message;
        stack.Items.Clear();
        foreach (DebugStackRow row in frames ?? []) stack.Items.Add(row);
        variables.Items.Clear();
        Enable(steps: false, stop: false);
    }

    /// <summary>No Debug build runs.</summary>
    /// <param name="text">What the state line says.</param>
    public void ShowIdle(string text)
    {
        state.Text = text;
        stack.Items.Clear();
        variables.Items.Clear();
        Enable(steps: false, stop: false);
    }

    /// <summary>The names being watched.</summary>
    public IReadOnlyList<string> Watches => [.. watches];

    /// <summary>The rows of the watch list as shown (the name, then its value at the chosen frame).</summary>
    public IReadOnlyList<string> WatchRows => [.. watchList.Items.OfType<string>()];

    /// <summary>Adds a variable name to the watch list (a name that is already there, or empty text, changes nothing).</summary>
    /// <param name="expression">The name.</param>
    public void AddWatch(string? expression)
    {
        string name = (expression ?? string.Empty).Trim();
        if (name.Length == 0 || name.Length > 200 || watches.Contains(name, StringComparer.Ordinal) || watches.Count >= 50) return;
        watches.Add(name);
        ShowWatches();
    }

    private void ShowWatches()
    {
        watchList.Items.Clear();
        foreach (string name in watches) watchList.Items.Add($"{name} = {WatchExpression.Evaluate(name, shown)}");
    }

    private void ShowVariables(IReadOnlyList<NotePipeline.DebugVariable> list)
    {
        shown = list;
        ShowWatches();
        variables.Items.Clear();
        foreach (NotePipeline.DebugVariable v in list) variables.Items.Add($"{v.Name} = {v.Value}  ({v.Type})");
        if (variables.Items.Count == 0) variables.Items.Add("(no variables)");
    }

    private void Enable(bool steps, bool stop)
    {
        foreach (Button b in stepButtons) b.IsEnabled = steps;
        stopButton.IsEnabled = stop;
    }

    private Button StepButton(string text, DebugResume how)
    {
        Button b = Make(text, () => ResumeRequested?.Invoke(how));
        stepButtons.Add(b);
        return b;
    }

    private static Button Make(string text, Action run)
    {
        Button b = new() { Content = text, Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(8, 1, 8, 1) };
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => run();
        return b;
    }

    private static DockPanel Captioned(string caption, ListBox list, int column)
    {
        DockPanel panel = new() { Margin = new Thickness(4) };
        TextBlock head = new() { Text = caption, Margin = new Thickness(2, 0, 0, 2) };
        head.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        SetDock(head, Dock.Top);
        panel.Children.Add(head);
        panel.Children.Add(list);
        Grid.SetColumn(panel, column);
        return panel;
    }
}
