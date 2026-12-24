using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Ample.Core.Tests.Serendipity;
using static Ample.Serendipity.Tests.MainWindowRig;

namespace Ample.Serendipity.Tests;

/// <summary>The wizard and the project settings of source control in their real windows.</summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class SourceControlWizardTests
{
    [Fact]
    public void The_wizard_turns_it_on_for_the_open_project_and_turning_off_keeps_the_history() => Check(
        rig =>
        {
            Assert.False(rig.Session.SourceControl.IsOn);
            rig.Expect("Turn on source control", w =>
            {
                Press(w, "Next", "This project");
                Assert.Contains(Texts(w), t => t.Contains("a history already", StringComparison.Ordinal) && t.Contains("garage and studio", StringComparison.Ordinal));
                Assert.Contains("song.amplet", Named<ListBox>(w, "Files that are kept").Items.Cast<string>());
                Press(w, "Next", "Preferences");
                Named<CheckBox>(w, "Make a checkpoint on Save all").IsChecked = false;
                Press(w, "Back", "This project");
                Press(w, "Next", "Preferences");
                Assert.False(Named<CheckBox>(w, "Make a checkpoint on Save all").IsChecked);   // what was chosen stays when one goes back
                Press(w, "Next", "Summary");
                Assert.False(rig.Session.SourceControl.IsOn);
                Click(w, "Turn on");
                WpfThread.PumpUntil(() => !w.IsVisible, 0);
            });
            Do(rig.Window.TurnOnSourceControlAsync());
            Assert.True(rig.Session.SourceControl.IsOn);
            Assert.False(rig.Session.SourceControl.CheckpointOnSaveAll);
            int revisions = Do(rig.Session.ReadHistoryAsync()).Nodes.Count;

            rig.Expect("Turn off source control", w => Click(w, "Cancel"));
            Do(rig.Window.TurnOffSourceControlAsync());
            Assert.True(rig.Session.SourceControl.IsOn);
            rig.Expect("Turn off source control", w => Click(w, "Turn off"));
            Do(rig.Window.TurnOffSourceControlAsync());
            Assert.False(rig.Session.SourceControl.IsOn);
            using StudioSession other = Do(StudioSession.OpenAsync(rig.Session.ProjectRoot, global::Ample.Testing.RepoRoot.Folder)).WithSourceControl(rig.File("../home2"));
            Assert.Equal(revisions, Do(other.ReadHistoryAsync()).Nodes.Count);
        },
        sourceControl: false);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Every_step_fits_in_the_window_without_scrolling(bool history) => Check(
        rig =>
        {
            Theme();
            string part = history ? "wizard-history-" : "wizard-new-";
            rig.Expect("Turn on source control", w =>
            {
                w.UpdateLayout();
                Fits(w, part + "1");
                Press(w, "Next", "This project");
                Fits(w, part + "2");
                Press(w, "Next", "Preferences");
                Fits(w, part + "3");
                Press(w, "Next", "Summary");
                Fits(w, part + "4");
                w.Close();
            });
            Do(rig.Window.TurnOnSourceControlAsync());
            Assert.False(rig.Session.SourceControl.IsOn);
        },
        sourceControl: false,
        history: history);

    [Fact]
    public void One_system_is_shown_as_chosen_and_two_give_a_choice() => WpfThread.Run(() =>
    {
        SourceControlWizard one = new(Model(new AmpleSourceControl()));
        one.Show();
        Assert.Empty(All<RadioButton>(one));
        Assert.Contains("System: AMPLE history", Texts(one));
        Assert.DoesNotContain(Texts(one), t => t.Contains("git", StringComparison.OrdinalIgnoreCase));
        one.Close();
        SourceControlWizardModel model = Model(new AmpleSourceControl(), new FakeSourceControl());
        SourceControlWizard two = new(model);
        two.Show();
        Assert.Equal(["AMPLE history", "Fake system"], All<RadioButton>(two).Select(r => (string)r.Content));
        Named<RadioButton>(two, "Fake system").IsChecked = true;
        Assert.Equal("fake", model.Provider.Id);
        Assert.True(Named<RadioButton>(two, "Fake system").IsChecked);
        two.Close();
    });

    [Fact]
    public void Closing_while_it_works_stops_the_work_first() => WpfThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        TaskCompletionSource going = new();
        bool stopped = false;
        SourceControlWizardModel model = Model(new AmpleSourceControl());
        SourceControlWizardModel slow = new(model.Systems, model.Preferences, model.Root)
        {
            Unavailable = model.Unavailable,
            Plan = model.Plan,
            TurnOn = async (_, _, stop) =>
            {
                using CancellationTokenRegistration told = stop.Register(() => stopped = true);
                await going.Task;   // work that ends a moment after it was told to stop
                stop.ThrowIfCancellationRequested();
            },
        };
        SourceControlWizard wizard = new(slow);
        wizard.Show();
        Press(wizard, "Next", "This project");
        Press(wizard, "Next", "Preferences");
        Press(wizard, "Next", "Summary");
        Click(wizard, "Turn on");
        Assert.True(slow.Busy);
        wizard.Close();
        Assert.True(stopped);
        Assert.True(wizard.IsVisible);
        going.SetResult();
        WpfThread.PumpUntil(() => !wizard.IsVisible, 0);
        Assert.False(slow.Done);
    });

    [Fact]
    public void The_project_settings_show_the_state_and_the_same_preferences() => Check(rig =>
    {
        Theme();
        ProjectSettingsWindow window = new(rig.Session);
        window.Show();
        AtTheEnd(window, "settings-on");
        Assert.True(Named<CheckBox>(window, "Make a checkpoint on Save all").IsChecked);
        Named<Button>(window, "Turn off source control…");
        rig.Session.TurnOffSourceControl();
        window.ShowSourceControl();
        AtTheEnd(window, "settings-off");
        Assert.DoesNotContain(All<CheckBox>(window), c => AutomationProperties.GetName(c) == "Make a checkpoint on Save all");
        Named<Button>(window, "Turn on source control…");
        window.Close();
    });

    private static void Fits(Window window, string picture)
    {
        DialogParts.Picture(window, picture);
        ScrollViewer all = All<ScrollViewer>(window).First(s => s.Content is StackPanel);
        Assert.True(all.ScrollableHeight < 1, $"{picture}: {all.ScrollableHeight} of the step is out of sight");
    }

    // source control is the last part of the project settings
    private static void AtTheEnd(Window window, string picture)
    {
        window.UpdateLayout();
        All<ScrollViewer>(window).First(s => s.Content is StackPanel).ScrollToEnd();
        DialogParts.Picture(window, picture);
    }

    // the theme of the pictures (AMPLE_SHOT_THEME, with AMPLE_HISTORY_SHOTS); without it the tests keep the theme they have
    private static void Theme()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_SHOT_THEME") is { Length: > 0 } theme) StudioTheme.Apply(Application.Current.Resources, theme);
    }

    private static SourceControlWizardModel Model(params ISourceControlProvider[] systems) => new(systems, new(true, null, false), Path.GetTempPath())
    {
        Unavailable = _ => null,
        Plan = (_, _) => Task.FromResult(new SourceControlPlan(["song.amplet"], ["Samples"], "garage", [], 0)),
        TurnOn = (_, _, _) => Task.CompletedTask,
    };

    private static void Press(Window window, string button, string heading)
    {
        Click(window, button);
        WpfThread.PumpUntil(() => Texts(window).Contains(heading), 0);
        window.UpdateLayout();
    }

    private static void Click(Window window, string name)
    {
        Button button = Named<Button>(window, name);
        Assert.True(button.IsEnabled, name + " can be pressed");
        button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    }

    private static T Named<T>(Window window, string name)
        where T : FrameworkElement => All<T>(window).Single(e => AutomationProperties.GetName(e) == name);

    private static IReadOnlyList<string> Texts(Window window) => [.. All<TextBlock>(window).Select(t => t.Text)];

    private static IEnumerable<T> All<T>(DependencyObject of)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(of); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(of, i);
            if (child is T found) yield return found;
            foreach (T below in All<T>(child)) yield return below;
        }
    }
}
