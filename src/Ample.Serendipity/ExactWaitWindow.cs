using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>What ended the waiting window; <see cref="Done"/>: there was nothing left to wait for and it closed by itself.</summary>
internal enum ExactWaitAnswer
{
    None,
    Done,
    Live,
    Cancel,
}

/// <summary>
/// The blocking window of a long wait in <c>pulse.mode exact</c>. The three choices are there all the time. Escape and the close button of the title bar mean Cancel,
/// never the live sound.
/// </summary>
internal sealed class ExactWaitWindow : Window
{
    private readonly Func<(bool Over, TimeSpan Waited, long? Remaining, string? Failure)> state;
    private readonly ExactWaitProgress progress;
    private readonly TextBlock status = Words(string.Empty);
    private readonly ProgressBar bar = new() { MinHeight = 8, Maximum = 1, Margin = new Thickness(0, 12, 0, 4), IsIndeterminate = true };
    private readonly TextBlock waiting = Words("Serendipity keeps working. This window closes when the sound starts.");
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly Button wait;

    internal ExactWaitWindow(bool jump, TimeSpan? lastTime, Func<(bool Over, TimeSpan Waited, long? Remaining, string? Failure)> state)
    {
        this.state = state;
        progress = new ExactWaitProgress(lastTime);
        Title = "Getting the exact sound ready";
        Width = 500;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontSize = 13;

        StackPanel root = new() { Margin = new Thickness(18) };
        root.Children.Add(Words(jump
            ? "This song is set to sound exactly as Build does. Everything before the place you jumped to has to be played in first."
            : "This song is set to sound exactly as Build does. The first bars have to be made before it can start."));
        AutomationProperties.SetName(bar, "Waiting for the sound");
        root.Children.Add(bar);
        status.Margin = new Thickness(0, 0, 0, 12);
        root.Children.Add(status);

        wait = Choice(root, "Wait", "It sounds exactly as Build makes it. On a heavy song it can still stop now and then while it plays.");
        wait.IsDefault = true;
        wait.Click += (_, _) => waiting.Visibility = Visibility.Visible;
        waiting.Visibility = Visibility.Collapsed;
        waiting.Margin = new Thickness(2, 0, 0, 8);
        root.Children.Add(waiting);
        Choice(root, "Play it live (jam)", "The knobs work live and it sounds a little different. Only this time: the song's setting stays.")
            .Click += (_, _) => Answer(ExactWaitAnswer.Live);
        Button cancel = Choice(root, "Cancel", jump ? "Go back to where you were." : "Do not play.");
        cancel.IsCancel = true;
        cancel.Click += (_, _) => Answer(ExactWaitAnswer.Cancel);
        Content = root;

        timer.Tick += (_, _) => Tick();
        Loaded += (_, _) =>
        {
            wait.Focus();
            timer.Start();
            Tick();
        };
        Closing += (_, _) =>
        {
            if (Result == ExactWaitAnswer.None) Result = ExactWaitAnswer.Cancel;
        };
        Closed += (_, _) => timer.Stop();
    }

    internal ExactWaitAnswer Result { get; private set; }

    /// <summary>Shows where the wait is; closes the window when it is over.</summary>
    internal void Tick()
    {
        (bool over, TimeSpan waited, long? remaining, string? failure) = state();
        if (over && IsLoaded)
        {
            Answer(ExactWaitAnswer.Done);
            return;
        }

        if (failure is not null)
        {
            bar.Visibility = Visibility.Collapsed;
            wait.Visibility = Visibility.Collapsed;
            waiting.Visibility = Visibility.Collapsed;
            status.Text = "The exact sound cannot be made: " + failure;
            return;
        }

        (double? fraction, string text) = progress.Update(waited, remaining);
        bar.IsIndeterminate = fraction is null;
        bar.Value = fraction ?? 0;
        status.Text = text;
    }

    private void Answer(ExactWaitAnswer answer)
    {
        if (Result != ExactWaitAnswer.None) return;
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
