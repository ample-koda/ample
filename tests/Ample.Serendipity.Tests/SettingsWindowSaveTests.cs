using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Ample.Audio.IO;

namespace Ample.Serendipity.Tests;

/// <summary>The choices about Codex, made and saved through the real controls of the settings window and the project settings window.</summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class SettingsWindowSaveTests : IAsyncLifetime
{
    private const string OwnTools = "Tools of my own Codex";

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-settingswindow-" + Guid.NewGuid().ToString("N"));
    private readonly string home;
    private readonly string studio;
    private readonly string? homeBefore = Environment.GetEnvironmentVariable("AMPLE_HOME");
    private readonly string? studioBefore = Environment.GetEnvironmentVariable("AMPLE_STUDIO_SETTINGS");
    private StudioSession? session;

    public SettingsWindowSaveTests()
    {
        home = Path.Combine(folder, "home");
        studio = Path.Combine(folder, "studio.json");
    }

    public async Task InitializeAsync()
    {
        // the settings of the person who runs the tests are never read or written
        Environment.SetEnvironmentVariable("AMPLE_HOME", home);
        Environment.SetEnvironmentVariable("AMPLE_STUDIO_SETTINGS", studio);
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        Environment.SetEnvironmentVariable("AMPLE_HOME", homeBefore);
        Environment.SetEnvironmentVariable("AMPLE_STUDIO_SETTINGS", studioBefore);
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        return Task.CompletedTask;
    }

    [Fact]
    public void A_choice_in_the_project_settings_is_kept_by_Save_shown_again_and_never_written_into_the_project()
    {
        string project = session!.ProjectRoot;
        WpfThread.Run(() =>
        {
            Assert.Equal((0, true), Answer("On", "Save"));
            Assert.True(IsOn(project));
            Assert.False(IsOn(Path.Combine(folder, "other")));   // the choice is of this project only
            Assert.Equal((1, true), Answer("Off", "Save"));   // the window opens with what was saved
            Assert.False(IsOn(project));
            Assert.Equal((2, true), Answer("My default (off)", "Save"));
            Assert.Null(SystemUserSettings.ChoiceFor(home, SystemUserSettings.CodexOwnTools, project));
        });
        string[] inProject = [.. Directory.EnumerateFiles(project, "*.json", SearchOption.AllDirectories)];
        Assert.NotEmpty(inProject);
        Assert.DoesNotContain(inProject, f => File.ReadAllText(f).Contains("codexOwnTools", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Cancel_in_the_project_settings_keeps_nothing()
    {
        WpfThread.Run(() => Assert.Equal((0, false), Answer("On", "Cancel")));
        Assert.False(IsOn(session!.ProjectRoot));
        Assert.False(File.Exists(AmpleHome.SettingsPath(home)));
    }

    [Fact]
    public void The_choices_in_the_settings_window_are_kept_at_once_and_shown_again()
    {
        WpfThread.Run(() =>
        {
            StudioSettings settings = new();
            SettingsWindow window = Open(settings);
            Box(window, OwnTools).SelectedItem = "On";
            Box(window, "More than one Codex task").SelectedItem = "Wait for each other";
            window.Close();

            Assert.True(IsOn(null));
            Assert.Equal(AssistantSettings.SessionsWait, StudioSettings.Load(studio).Assistant.Sessions);

            SettingsWindow again = Open(StudioSettings.Load(studio));
            Assert.Equal("On", Box(again, OwnTools).SelectedItem);
            Assert.Equal("Wait for each other", Box(again, "More than one Codex task").SelectedItem);
            again.Close();
        });
    }

    [Fact]
    public void A_default_that_cannot_be_written_says_so_in_the_window()
    {
        File.WriteAllText(home, "a file where the folder of AMPLE should be");
        WpfThread.Run(() =>
        {
            SettingsWindow window = Open(new StudioSettings());
            Box(window, OwnTools).SelectedItem = "On";
            Assert.Contains(All<TextBlock>(window), t => t.IsVisible && t.Text.StartsWith("Not saved: ", StringComparison.Ordinal));
            window.Close();
        });
    }

    private bool IsOn(string? project) => SystemUserSettings.Resolve(home, SystemUserSettings.CodexOwnTools, project).IsOn;

    // as MainWindow does it: every change is applied and saved
    private SettingsWindow Open(StudioSettings settings)
    {
        SettingsWindow window = new(settings) { ShowInTaskbar = false, ShowActivated = false };
        window.Changed += () => settings.Save(studio);
        window.Show();
        WpfThread.PumpUntil(() => window.IsLoaded, leastMs: 100);
        return window;
    }

    // opens the dialog, waits until it has read the project, picks a choice and presses a button; gives the choice it opened with and its answer
    private (int Opened, bool Saved) Answer(string choice, string button)
    {
        ProjectSettingsWindow window = new(session!) { WindowStartupLocation = WindowStartupLocation.CenterScreen, ShowActivated = false };
        int opened = -1;
        bool pressed = false;
        DateTime end = DateTime.UtcNow.AddSeconds(60);
        DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (_, _) =>
        {
            if (DateTime.UtcNow > end)
            {
                timer.Stop();
                window.Close();
                return;
            }

            if (pressed || All<TextBox>(window).First(b => AutomationProperties.GetName(b) == "Keep full detail for (days)").Text.Length == 0) return;
            pressed = true;
            ComboBox box = Box(window, OwnTools);
            opened = box.SelectedIndex;
            box.SelectedItem = choice;
            Button press = All<Button>(window).Single(b => b.Content as string == button);
            ((IInvokeProvider)new ButtonAutomationPeer(press).GetPattern(PatternInterface.Invoke)!).Invoke();
        };
        timer.Start();
        try
        {
            bool saved = window.ShowDialog() == true;
            return (opened, saved);
        }
        finally
        {
            timer.Stop();
        }
    }

    private static ComboBox Box(Window window, string name) => All<ComboBox>(window).Single(b => AutomationProperties.GetName(b) == name);

    private static IEnumerable<T> All<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (T below in All<T>(child)) yield return below;
        }
    }
}
