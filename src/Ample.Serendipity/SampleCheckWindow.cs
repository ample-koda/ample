using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>What the person did with the sample check window; <see cref="Done"/>: the check finished and the window closed by itself.</summary>
internal enum SampleAnswer
{
    None,
    Done,
    SizeAndDate,
    CloseProject,
}

/// <summary>
/// The blocking window shown when the sample check takes longer than a moment, or Play is pressed before it is done. Its choices work while the check runs.
/// Escape and the close button of the title bar do nothing, so less checking is never chosen by accident.
/// </summary>
internal sealed class SampleCheckWindow : Window
{
    private readonly Func<(int Done, int Total, bool Finished)> state;
    private readonly TextBlock count = Words(string.Empty);
    private readonly ProgressBar bar = new() { MinHeight = 8, Margin = new Thickness(0, 4, 0, 12), IsIndeterminate = true };
    private readonly TextBlock waiting = Words("Every file is checked by its content. This window closes when the check is done.");
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };

    internal SampleCheckWindow(Func<(int Done, int Total, bool Finished)> state)
    {
        this.state = state;
        Title = "Checking samples";
        Width = 500;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontSize = 13;

        StackPanel root = new() { Margin = new Thickness(18) };
        root.Children.Add(Words("Serendipity is checking that your sample files are still the ones it knows, so you do not hear an old sound."));
        count.FontWeight = FontWeights.SemiBold;
        count.Margin = new Thickness(0, 12, 0, 0);
        root.Children.Add(count);
        AutomationProperties.SetName(bar, "Sample check progress");
        root.Children.Add(bar);

        Button wait = Choice(root, "Wait", "Check every file by its content.");
        wait.IsDefault = true;
        wait.Click += (_, _) => waiting.Visibility = Visibility.Visible;
        waiting.Visibility = Visibility.Collapsed;
        waiting.Margin = new Thickness(2, 0, 0, 8);
        root.Children.Add(waiting);
        Choice(root, "Size and date only (low risk)", "A sample replaced by one with the same size and date is not noticed.")
            .Click += (_, _) => Answer(SampleAnswer.SizeAndDate);
        Choice(root, "Close project", "Stop checking and close this project.").Click += (_, _) => Answer(SampleAnswer.CloseProject);
        TextBlock after = Words("Your choice is remembered for this project. You can change it in Project settings.");
        after.Opacity = 0.75;
        after.Margin = new Thickness(0, 4, 0, 0);
        root.Children.Add(after);
        Content = root;

        timer.Tick += (_, _) => Tick();
        Loaded += (_, _) =>
        {
            wait.Focus();
            timer.Start();
            Tick();
        };
        Closing += (_, e) => e.Cancel = Result == SampleAnswer.None;
        Closed += (_, _) => timer.Stop();
    }

    internal SampleAnswer Result { get; private set; }

    /// <summary>Shows where the check is; closes the window when it is done.</summary>
    internal void Tick()
    {
        (int done, int total, bool finished) = state();
        bar.IsIndeterminate = total <= 0;
        if (total > 0)
        {
            bar.Maximum = total;
            bar.Value = done;
        }

        count.Text = total < 0 ? "Looking for samples…" : string.Create(CultureInfo.InvariantCulture, $"Checking samples, {done} of {total}");
        if (finished && IsLoaded) Answer(SampleAnswer.Done);
    }

    private void Answer(SampleAnswer answer)
    {
        if (Result != SampleAnswer.None) return;
        Result = answer;
        Close();
    }

    private static TextBlock Words(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 20, Padding = new Thickness(0, 1, 0, 2) };

    // a button with its name and what it means under it; no height is fixed, so no text is cut
    private static Button Choice(StackPanel root, string name, string about)
    {
        StackPanel words = new();
        TextBlock title = Words(name);
        title.FontWeight = FontWeights.SemiBold;
        words.Children.Add(title);
        words.Children.Add(Words(about));
        Button button = new() { Content = words, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 0, 8) };
        AutomationProperties.SetName(button, name);
        AutomationProperties.SetHelpText(button, about);
        root.Children.Add(button);
        return button;
    }
}
