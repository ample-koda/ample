using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Ample.Storage.Projects;
using static Ample.Serendipity.Tests.DialogParts;
using Path = System.IO.Path;

namespace Ample.Serendipity.Tests;

/// <summary>The project settings window: Save always in view, the folded Advanced part, plain names, and every setting still read and saved as before.</summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class ProjectSettingsLayoutTests : IAsyncLifetime
{
    private const string TailName = "Run-up for echo and reverb (bars, 0 to 16)";
    private const string ModeName = "Play mode";

    private static readonly string[] Themes = [StudioTheme.Dark, StudioTheme.Neon];
    private static readonly double[] Scales = [1.0, 1.5];
    private static readonly bool[] OpenOrFolded = [false, true];
    private static readonly string[] OldNames = ["AMPLE Redux budget", "Full detail (days)", "Thinned until", "Remove archived lines after", "Default engine", "pulse."];

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-psettings-" + Guid.NewGuid().ToString("N"));
    private readonly string? homeBefore = Environment.GetEnvironmentVariable("AMPLE_HOME");
    private readonly string? studioBefore = Environment.GetEnvironmentVariable("AMPLE_STUDIO_SETTINGS");
    private StudioSession? session;

    public async Task InitializeAsync()
    {
        // the settings of the person who runs the tests are never read or written
        Environment.SetEnvironmentVariable("AMPLE_HOME", Path.Combine(folder, "home"));
        Environment.SetEnvironmentVariable("AMPLE_STUDIO_SETTINGS", Path.Combine(folder, "studio.json"));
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
    public void Every_setting_of_pulse_has_a_plain_name()
    {
        Assert.Empty(PulseTitles.Missing());
        foreach (Ample.Language.PulseSetting setting in Ample.Language.PulseOptions.Settings)
        {
            Assert.DoesNotContain("pulse", PulseTitles.Of(setting.Name), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(".", PulseTitles.Of(setting.Name), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_refused_value_names_the_field_the_person_sees_and_which_field_it_is()
    {
        ProjectSettingsForm form = ProjectSettingsRules.ToForm(ProjectSettings.Default);
        (ProjectSettings? none, string? error, string? field) = ProjectSettingsRules.Check(ProjectSettings.Default, form with { Pulse = new Dictionary<string, string> { ["tail"] = "99" } });
        Assert.Null(none);
        Assert.Equal(ProjectSettingsField.Pulse("tail"), field);
        Assert.StartsWith("Run-up for echo and reverb is a number of bars", error, StringComparison.Ordinal);
        Assert.DoesNotContain("pulse.", error, StringComparison.Ordinal);
        (ProjectSettings? notKnown, string? lateError, _) = ProjectSettingsRules.Check(ProjectSettings.Default, form with { LiveNotReady = "later" });
        Assert.Null(notKnown);   // a value that is not one of the choices is never written
        Assert.StartsWith(ProjectLiveNotReady.Label, lateError, StringComparison.Ordinal);
        Assert.Equal(ProjectLiveNotReady.Wait, ProjectSettingsRules.Check(ProjectSettings.Default, form with { LiveNotReady = "wait" }).Item1!.LiveNotReady);
        Assert.Equal(ProjectLiveNotReady.Dry, ProjectSettingsRules.Check(ProjectSettings.Default, form).Item1!.LiveNotReady);   // a project without it
        (_, string? budget, string? budgetField) = ProjectSettingsRules.Check(ProjectSettings.Default, form with { BudgetGb = "x" });
        Assert.Equal((ProjectSettingsField.Budget, ProjectSettingsText.Budget + ": enter a number of GB."), (budgetField, budget));
        (_, string? thin, string? thinField) = ProjectSettingsRules.Check(ProjectSettings.Default, form with { ThinnedDays = "30" });
        Assert.Equal(ProjectSettingsField.Summaries, thinField);
        Assert.Equal("Keep summaries for: at least as many days as \"Keep full detail for\".", thin);
        (_, string? id, string? idField) = ProjectSettingsRules.Check(ProjectSettings.Default, form with { DefaultEngine = "bad name!" });
        Assert.Equal(ProjectSettingsField.Instrument, idField);
        Assert.DoesNotContain("engine", id, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Save_and_Cancel_stay_inside_the_window_at_its_smallest_size_with_everything_unfolded() => WpfThread.Run(() =>
    {
        ProjectSettingsWindow window = Opened(small: true);
        try
        {
            window.AdvancedPart.IsExpanded = true;
            window.UpdateLayout();
            Button save = Named<Button>(window, "Save");
            Button cancel = Named<Button>(window, "Cancel");
            Assert.True(save.IsDefault);
            Assert.True(cancel.IsCancel);
            Assert.True(window.SettingsScroll.ScrollableHeight > 100, $"with everything open the settings must scroll, not the bar ({window.SettingsScroll.ScrollableHeight})");
            Assert.False(window.SettingsScroll.IsAncestorOf(save));   // the bar is not part of what scrolls
            Assert.False(window.SettingsScroll.IsAncestorOf(window.ButtonBar));
            FrameworkElement page = window.Page;
            foreach (Button button in new[] { save, cancel })
            {
                Rect at = button.TransformToAncestor(page).TransformBounds(new Rect(button.RenderSize));
                Assert.True(at.Top >= 0 && at.Bottom <= page.ActualHeight + 0.5 && at.Left >= 0 && at.Right <= page.ActualWidth + 0.5, $"{button.Content} at {at} in {page.ActualWidth}x{page.ActualHeight}");
                Assert.True(button.IsVisible);
            }

            Assert.True(window.SettingsScroll.ActualHeight > 60, "the settings keep a usable height above the bar");
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void The_window_has_the_colour_of_its_theme_and_follows_a_change_of_theme_while_it_is_open() => WpfThread.Run(() =>
    {
        // a change goes from Dark to Neon only: Neon is made from Dark in place
        ProjectSettingsWindow window = Opened(small: false);
        try
        {
            Assert.Equal(ChromeOf(StudioTheme.Current), ColourOf(window.Background));
            Assert.Equal(ChromeOf(StudioTheme.Current), ColourOf(window.ButtonBar is Border bar ? bar.Background : null));
            Assert.Equal(ColourOf(window.Background), ColourOf((Brush)Application.Current.Resources["Chrome"]));
            if (StudioTheme.Current != StudioTheme.Dark) return;
            using InTheme neon = new(StudioTheme.Neon);   // and back to the dark colours for the checks after this one
            window.UpdateLayout();
            Assert.Equal(ChromeOf(StudioTheme.Neon), ColourOf(window.Background));   // the open window took the new colour
            Assert.Equal(ChromeOf(StudioTheme.Neon), ColourOf(((Border)window.ButtonBar).Background));
            Assert.Equal(ColourOf((Brush)Application.Current.Resources["Text"]), ColourOf(window.Foreground));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void The_smallest_window_fits_a_1280_by_720_screen_at_150_percent()
    {
        WpfThread.Run(() =>
        {
            ProjectSettingsWindow window = new(session!);
            double width = 1280 / 1.5, height = 720 / 1.5 - 48;   // the work area in device independent pixels, less a taskbar
            Assert.True(window.MinWidth <= width && window.MinHeight <= height, $"{window.MinWidth}x{window.MinHeight} in {width}x{height}");
            Assert.True(window.MaxHeight <= SystemParameters.WorkArea.Height && window.MaxWidth <= SystemParameters.WorkArea.Width);
            window.MaxWidth = width;
            window.MaxHeight = height;
            window.Show();
            try
            {
                window.AdvancedPart.IsExpanded = true;
                window.UpdateLayout();
                Assert.True(window.ActualHeight <= height + 0.5 && window.ActualWidth <= width + 0.5, $"{window.ActualWidth}x{window.ActualHeight}");
                Assert.True(Named<Button>(window, "Save").IsVisible);
                FrameworkElement page = window.Page;
                Rect at = Named<Button>(window, "Save").TransformToAncestor(page).TransformBounds(new Rect(Named<Button>(window, "Save").RenderSize));
                Assert.True(at.Bottom <= page.ActualHeight + 0.5);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Advanced_is_closed_at_first_opens_with_the_mouse_the_keys_and_a_screen_reader_and_counts_what_differs() => WpfThread.Run(() =>
    {
        ProjectSettingsWindow window = Opened(small: false);
        try
        {
            Expander fold = window.AdvancedPart;
            Assert.False(fold.IsExpanded);
            Assert.Equal("Advanced", AutomationProperties.GetName(fold));
            Assert.False(Named<ComboBox>(window, ModeName).IsVisible);   // folded: not on the screen, not in the tab order
            Assert.True(fold.Focusable);

            Assert.True(((ProjectSettingsWindow.Fold)fold).Press(Key.Space));   // the keys
            Assert.True(fold.IsExpanded);
            Assert.True(((ProjectSettingsWindow.Fold)fold).Press(Key.Enter));
            Assert.False(fold.IsExpanded);
            Assert.False(((ProjectSettingsWindow.Fold)fold).Press(Key.A));

            IExpandCollapseProvider reader = (IExpandCollapseProvider)UIElementAutomationPeer.CreatePeerForElement(fold)!.GetPattern(PatternInterface.ExpandCollapse)!;   // a screen reader
            Assert.Equal(ExpandCollapseState.Collapsed, reader.ExpandCollapseState);
            reader.Expand();
            Assert.Equal(ExpandCollapseState.Expanded, reader.ExpandCollapseState);
            Assert.True(fold.IsExpanded);
            reader.Collapse();
            Assert.False(fold.IsExpanded);

            fold.IsExpanded = true;   // the mouse sets the same property through the arrow
            window.UpdateLayout();
            Assert.True(Named<ComboBox>(window, ModeName).IsVisible);

            // what differs from the default is told in the heading; the default value itself is not a difference
            ComboBox mode = Named<ComboBox>(window, ModeName);
            mode.SelectedIndex = 2;   // exact
            Assert.Equal("Advanced (1 changed)", AutomationProperties.GetName(fold));
            Named<TextBox>(window, TailName).Text = "8";
            Assert.Equal("Advanced (2 changed)", AutomationProperties.GetName(fold));
            Named<TextBox>(window, TailName).Text = "4";   // the default is 4
            mode.SelectedIndex = 1;   // jam, the default
            Assert.Equal("Advanced", AutomationProperties.GetName(fold));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void A_refused_value_inside_the_folded_part_opens_it_and_puts_the_focus_there()
    {
        WpfThread.Run(() =>
        {
            ProjectSettingsWindow window = Opened(small: false);
            try
            {
                Assert.False(window.AdvancedPart.IsExpanded);
                TextBox tail = Named<TextBox>(window, TailName);
                tail.Text = "99";
                Invoke(Named<Button>(window, "Save"));
                WpfThread.PumpUntil(() => window.AdvancedPart.IsExpanded, leastMs: 50);
                Assert.True(window.AdvancedPart.IsExpanded);
                Assert.Same(tail, System.Windows.Input.FocusManager.GetFocusedElement(window));
                TextBlock said = All<TextBlock>(window).First(t => AutomationProperties.GetName(t) == "Problem");
                Assert.StartsWith("Run-up for echo and reverb is a number of bars", said.Text, StringComparison.Ordinal);
                Assert.Equal("Advanced (1 changed)", AutomationProperties.GetName(window.AdvancedPart));

                // a refused value in the ordinary part leaves the fold alone
                window.AdvancedPart.IsExpanded = false;
                tail.Text = string.Empty;
                Named<TextBox>(window, "Keep full detail for (days)").Text = "0";
                Invoke(Named<Button>(window, "Save"));
                Assert.False(window.AdvancedPart.IsExpanded);
                Assert.Same(Named<TextBox>(window, "Keep full detail for (days)"), System.Windows.Input.FocusManager.GetFocusedElement(window));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Every_field_has_a_name_and_the_tab_order_runs_from_top_to_bottom() => WpfThread.Run(() =>
    {
        ProjectSettingsWindow window = Opened(small: false);
        try
        {
            window.AdvancedPart.IsExpanded = true;
            window.UpdateLayout();
            FrameworkElement[] fields = [.. All<Control>(window).Where(c => c is TextBox or ComboBox or CheckBox or ProjectSettingsWindow.Fold && c.IsVisible)];
            Assert.True(fields.Length > 15);
            Assert.All(fields, f => Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(f)), f.GetType().Name + " without a name"));
            Assert.All(fields, f => Assert.Equal(int.MaxValue, KeyboardNavigation.GetTabIndex(f)));   // no number is forced: the order is the order on the screen
            double last = double.MinValue;
            foreach (FrameworkElement f in fields.Where(f => f.IsVisible))
            {
                double top = f.TransformToAncestor(window.SettingsScroll).TransformBounds(new Rect(f.RenderSize)).Top + window.SettingsScroll.VerticalOffset;
                Assert.True(top >= last - 0.5, $"{AutomationProperties.GetName(f)} lies above the field before it");
                last = top;
            }

            Assert.Contains(fields, f => AutomationProperties.GetName(f).StartsWith("Disk space for the project history", StringComparison.Ordinal));
            Assert.DoesNotContain(All<Control>(window).Select(AutomationProperties.GetName).Concat(All<TextBlock>(window).Select(t => t.Text)), t => OldNames.Any(o => t.Contains(o, StringComparison.Ordinal)));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public async Task Every_setting_is_still_read_into_the_window_and_saved_as_it_was()
    {
        // the project holds these settings; the window must show them and Save must write them back (Save with the project's own settings as the basis)
        ProjectSettings start = ProjectSettings.Default with
        {
            BlackBox = new BlackBoxSettings(3L << 30, 30, 60),
            Cleanup = new CleanupSettings(120),
            DefaultEngine = "ace-step",
            Look = ProjectLooks.Metal,
            Workflow = Workflow.Nectar,
            SafePluginMode = true,
            PluginKeys = ProjectPluginKeys.Own,
            Pulse = new Dictionary<string, string> { ["mode"] = "exact", ["tail"] = "8", ["cache"] = "512", ["keep"] = "on", ["extra"] = "stays" },
        };
        await session!.SaveProjectSettingsAsync(start, ProjectSettings.Default);
        Assert.Equal(start.BlackBox, (await session.ReadProjectSettingsAsync()).BlackBox);   // seeded
        (string, string, string, string, string, string?, string?) shown = default;
        Assert.True(SaveThrough(window =>
        {
            shown = (
                Named<TextBox>(window, "Disk space for the project history (GB)").Text,
                Named<TextBox>(window, "Keep full detail for (days)").Text,
                Named<TextBox>(window, "Keep summaries for (days, at least as many as full detail)").Text,
                Named<TextBox>(window, "Age of archived lines (not used yet) (days; empty: not set)").Text,
                Named<TextBox>(window, "Default instrument or plugin (empty: none)").Text,
                Named<ComboBox>(window, "Look of the editor buttons").SelectedItem as string,
                (Named<ComboBox>(window, ModeName).SelectedItem as ComboBoxItem)?.Content as string);
        }));
        Assert.Equal(("3", "30", "60", "120", "ace-step", ProjectLooks.Metal, "exact"), shown);
        ProjectSettings read = await session.ReadProjectSettingsAsync();
        Assert.Equal(start.BlackBox, read.BlackBox);
        Assert.Equal(120, read.Cleanup.ArchivedLeafDays);
        Assert.Equal(("ace-step", ProjectLooks.Metal, Workflow.Nectar, true), (read.DefaultEngine, read.Look, read.Workflow, read.SafePluginMode));
        Assert.Equal(ProjectPluginKeys.Own, read.PluginKeys);
        Assert.Equal(start.Pulse.OrderBy(p => p.Key), read.Pulse.OrderBy(p => p.Key));   // also the key the window does not ask

        // a change through the controls is saved, and only that change
        Assert.True(SaveThrough(window => Named<TextBox>(window, "Keep full detail for (days)").Text = "31"));
        ProjectSettings changed = await session.ReadProjectSettingsAsync();
        Assert.Equal(new BlackBoxSettings(3L << 30, 31, 60), changed.BlackBox);
        Assert.Equal("exact", changed.Pulse["mode"]);
        Assert.Equal(ProjectPluginKeys.Own, changed.PluginKeys);
        Assert.True(SaveThrough(window => Named<ComboBox>(window, Ample.Serendipity.MidiLive.PluginKeysChoice.Title).SelectedIndex = 0));
        Assert.Equal(ProjectPluginKeys.Shared, (await session.ReadProjectSettingsAsync()).PluginKeys);
    }

    [Fact]
    public void Save_waits_until_the_project_is_read_and_no_choice_is_ever_empty() => WpfThread.Run(() =>
    {
        ProjectSettingsWindow window = new(session!) { ShowActivated = false };
        Assert.False(Named<Button>(window, "Save").IsEnabled);   // nothing to save before the settings are read
        Assert.All(All<ComboBox>(window).Where(c => c.Items.Count > 0 && AutomationProperties.GetName(c) is not "Tools of my own Codex" and not "Check samples when a song opens"), c => Assert.NotNull(c.SelectedItem));
        Assert.Equal(ProjectLooks.Default, Named<ComboBox>(window, "Look of the editor buttons").SelectedItem);
        window.Show();
        try
        {
            WpfThread.PumpUntil(() => Named<Button>(window, "Save").IsEnabled, leastMs: 50);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void The_window_keeps_its_width_when_Advanced_opens_and_shows_what_it_holds() => WpfThread.Run(() =>
    {
        ProjectSettingsWindow window = Opened(small: false);
        try
        {
            double folded = window.ActualWidth;
            window.AdvancedPart.IsExpanded = true;
            window.UpdateLayout();
            Assert.True(Math.Abs(window.ActualWidth - folded) < 0.5, $"{folded} -> {window.ActualWidth}");
            // the scroll brings the fold to the top of what is in view when it lies below it
            double top = window.AdvancedPart.TransformToAncestor(window.SettingsScroll).Transform(new Point(0, 0)).Y;
            Assert.True(top >= -0.5 && top < window.SettingsScroll.ViewportHeight, $"the fold starts {top} from the top of the view");
        }
        finally
        {
            window.Close();
        }
    });

    [ShotFact]
    public void The_window_is_drawn_in_each_theme_scale_and_state() => WpfThread.Run(() =>
    {
        string dir = Environment.GetEnvironmentVariable("AMPLE_SHOTS_DIR")!;   // ShotFact skips the test when it is not set
        Directory.CreateDirectory(dir);
        foreach (string theme in Themes)
        {
            using (new InTheme(theme))   // Apply alone does not go back from another theme
            {
                foreach (double scale in Scales)
                {
                    foreach (bool open in OpenOrFolded)
                    {
                        // a 1280 x 720 screen at this scale: the window may not be taller than what is left of it
                        ProjectSettingsWindow window = new(session!) { MaxHeight = 720 / scale - 48, MaxWidth = 1280 / scale - 20 };
                        window.Show();
                        try
                        {
                            WpfThread.PumpUntil(() => Named<TextBox>(window, "Keep full detail for (days)").Text.Length > 0, leastMs: 50);   // the project is read
                            window.AdvancedPart.IsExpanded = open;   // an opened fold is scrolled into view by the window itself
                            window.UpdateLayout();
                            FrameworkElement content = (FrameworkElement)window.Content;
                            Rect all = new(0, 0, content.ActualWidth + 32, content.ActualHeight + 32);
                            DrawingVisual drawing = new();
                            using (DrawingContext context = drawing.RenderOpen())
                            {
                                context.DrawRectangle(window.Background, null, all);
                                context.DrawRectangle(new VisualBrush(content), null, new Rect(16, 16, content.ActualWidth, content.ActualHeight));
                            }

                            RenderTargetBitmap picture = new((int)Math.Ceiling(all.Width * scale), (int)Math.Ceiling(all.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                            picture.Render(drawing);
                            PngBitmapEncoder png = new();
                            png.Frames.Add(BitmapFrame.Create(picture));
                            using FileStream file = File.Create(Path.Combine(dir, $"project-settings-{theme}-{scale * 100:0}-{(open ? "advanced-open" : "advanced-folded")}.png"));
                            png.Save(file);
                        }
                        finally
                        {
                            window.Close();
                        }
                    }
                }
            }
        }
    });

    private static Color ChromeOf(string theme)
    {
        uint rgb = theme == StudioTheme.Dark ? 0x2D2D30 : StudioTheme.NeonTable[0x2D2D30];
        return Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }

    private static Color ColourOf(Brush? brush) => brush is SolidColorBrush solid ? solid.Color : throw new InvalidOperationException("The brush is " + (brush?.GetType().Name ?? "missing"));

    // the window at its smallest size (or as it comes), shown and with the project read
    private ProjectSettingsWindow Opened(bool small)
    {
        ProjectSettingsWindow window = new(session!) { ShowActivated = false, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        if (small)
        {
            window.SizeToContent = SizeToContent.Manual;
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
        }

        window.Show();
        WpfThread.PumpUntil(() => Named<TextBox>(window, "Keep full detail for (days)").Text.Length > 0, leastMs: 50);   // the project is read
        window.UpdateLayout();
        return window;
    }

    // as a person does it: the dialog opens, the project is read, the edit is made through the controls, Save is pressed; gives the answer of the dialog
    private bool SaveThrough(Action<ProjectSettingsWindow> edit)
    {
        bool saved = false;
        WpfThread.Run(() =>
        {
            ProjectSettingsWindow window = new(session!) { ShowActivated = false, WindowStartupLocation = WindowStartupLocation.CenterScreen };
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

                if (pressed || Named<TextBox>(window, "Keep full detail for (days)").Text.Length == 0) return;
                pressed = true;
                edit(window);
                ((IInvokeProvider)new ButtonAutomationPeer(Named<Button>(window, "Save")).GetPattern(PatternInterface.Invoke)!).Invoke();
            };
            timer.Start();
            try { saved = window.ShowDialog() == true; }
            finally { timer.Stop(); }
        });
        return saved;
    }
}
