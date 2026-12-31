using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Serendipity.Startup;

/// <summary>What the person did on the page of a project that did not open.</summary>
internal enum AfterFailure
{
    /// <summary>Try it once more.</summary>
    Again,

    /// <summary>Choose another project.</summary>
    Another,

    /// <summary>The window is gone: the main window goes on.</summary>
    Gone,
}

/// <summary>
/// The one window of the start: the word, the recent projects, the steps of the project that loads and why it did not open. It lives on a thread of its own and draws what
/// <see cref="StartFlow"/> says; it decides nothing itself.
/// </summary>
internal sealed class StartWindow : StartFrameWindow
{
    private const double HeadHigh = 36, FootHigh = 38;   // a line of 24 with accents and descenders, and the button

    private readonly StartFlow flow;
    private readonly LoadLook loadLook;
    private readonly Func<double> clock;
    private readonly DispatcherTimer turn;
    private readonly Border body = new() { Padding = new Thickness(28, 22, 28, 22) };
    private readonly TextBlock step = Line(18);
    private ChooserView? chooser;
    private StartPicture? picture;
    private StartPage shown = StartPage.Over;
    private string project = string.Empty;
    private (string Reason, string Folder) failure;
    private Action? cancel;
    private Button? cancelButton;
    private bool follows;
    private bool asked;    // the chosen project loads: the list steps back once
    private double moveUntil;   // a mark draws itself until then; after it nothing is drawn

    /// <summary>Initializes a new instance of the <see cref="StartWindow"/> class.</summary>
    /// <param name="colours">The colours.</param>
    /// <param name="flow">The rules.</param>
    /// <param name="loadLook">What a load shows.</param>
    /// <param name="clock">The time in milliseconds.</param>
    internal StartWindow(StartColours colours, StartFlow flow, LoadLook loadLook, Func<double> clock)
        : base(colours)
    {
        (this.flow, this.loadLook, this.clock) = (flow, loadLook, clock);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        AutomationProperties.SetLiveSetting(step, AutomationLiveSetting.Polite);
        Content = body;
        turn = new DispatcherTimer(DispatcherPriority.Render, Dispatcher) { Interval = TimeSpan.FromMilliseconds(15) };
        turn.Tick += (_, _) => Turn();
        ContentRendered += (_, _) =>
        {
            flow.Seen(clock());
            Turn(stir: true);
            FirstFrame?.Invoke();
        };
        IsVisibleChanged += (_, _) => Beat();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || shown is not (StartPage.Loading or StartPage.Failed)) return;
            e.Handled = true;
            if (shown == StartPage.Failed) Answered?.Invoke(AfterFailure.Another);
            else cancel?.Invoke();
        };
        Closed += (_, _) =>
        {
            turn.Stop();
            Follow(false);
        };
        Turn();
    }

    /// <summary>Raised when the window has its first frame.</summary>
    internal event Action? FirstFrame;

    /// <summary>Raised when the main window takes over.</summary>
    internal event Action? Over;

    /// <summary>Raised when the picture of a load is shown.</summary>
    internal event Action? LoadShown;

    /// <summary>Raised when a project was chosen.</summary>
    internal event Action<ProjectChoice>? Chosen;

    /// <summary>Raised for a project that has to go off the list.</summary>
    internal event Action<string>? Removed;

    /// <summary>Raised when the checkbox changed.</summary>
    internal event Action<bool>? ReopenChanged;

    /// <summary>Raised after a project that did not open.</summary>
    internal event Action<AfterFailure>? Answered;

    /// <summary>Gets the page that is shown.</summary>
    internal StartPage Page => shown;

    /// <summary>Gets the chooser, or null before it is asked for.</summary>
    internal ChooserView? Chooser => chooser;

    /// <summary>Lets the person choose.</summary>
    /// <param name="model">The list.</param>
    /// <param name="exists">Whether a folder is there.</param>
    internal void Ask(ChooserModel model, Func<string, bool> exists)
    {
        chooser = new ChooserView(model, Ink);
        chooser.Chosen += choice => Chosen?.Invoke(choice);
        chooser.Removed += folder => Removed?.Invoke(folder);
        chooser.ReopenChanged += on => ReopenChanged?.Invoke(on);
        chooser.OtherAsked += () =>
        {
            if (FolderQuestion.Ask(this) is { } folder) Chosen?.Invoke(new ProjectChoice(ChoiceKind.Open, folder));
        };
        chooser.Look(exists);
        asked = false;
        flow.Ask();
        shown = StartPage.Over;   // the page is made again
        Turn();
    }

    /// <summary>A project begins to load.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="at">When.</param>
    internal void LoadStarts(string name, double at)
    {
        project = name;
        cancel = null;
        flow.LoadStarts(at);
        if (chooser is not null && !asked) chooser.Wait();
        asked = true;
        Turn();
    }

    /// <summary>What Cancel does from now on; null: it cannot be cancelled any more.</summary>
    /// <param name="stop">Ends the load.</param>
    internal void CancelWith(Action? stop)
    {
        cancel = stop;
        if (cancelButton is not null) cancelButton.Visibility = stop is null ? Visibility.Hidden : Visibility.Visible;
    }

    /// <summary>The project did not open.</summary>
    /// <param name="reason">Why.</param>
    /// <param name="folder">Its folder.</param>
    internal void Fail(string reason, string folder)
    {
        failure = (reason, folder);
        flow.LoadFails();
        Turn();
    }

    /// <summary>Goes to the page of now and draws what moves.</summary>
    /// <param name="stir">Whether something is new: its mark draws itself.</param>
    internal void Turn(bool stir = false)
    {
        double now = clock();
        if (stir) moveUntil = now + StartFlow.DrawMs + 50;
        StartPage page = flow.Turn(now);
        if (page != shown)
        {
            shown = page;
            if (page == StartPage.Over)
            {
                Beat();
                Over?.Invoke();
                return;
            }

            moveUntil = now + StartFlow.DrawMs + 50;
            body.Child = Make(page);
            if (page == StartPage.Loading) LoadShown?.Invoke();
        }

        string words = page == StartPage.Loading ? flow.Load.Text : flow.StepText;
        if (step.Text != words) step.Text = words;
        if (picture is not null && (Lives || now <= moveUntil))
        {
            picture.Now = now;
            if (picture is LoadPicture) AutomationProperties.SetName(picture, flow.Load.Spoken());
            picture.InvalidateVisual();
        }

        Beat();
    }

    // Koda moves also while nothing happens
    private bool Lives => !flow.Still && (picture is LoadPicture { AlwaysMoves: true } || (shown == StartPage.Word && flow.Look == StartLook.Koda));

    private static TextBlock Line(double size) => new() { FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };

    // the word and a load turn on their own; the list and a failure wait for the person
    private void Beat()
    {
        bool runs = IsVisible && shown is StartPage.Word or StartPage.Loading;
        bool moves = runs && (Lives || clock() <= moveUntil);
        Follow(moves);
        if (runs && !moves) turn.Start();
        else turn.Stop();
    }

    private void Follow(bool on)
    {
        if (on == follows) return;
        follows = on;
        if (on) CompositionTarget.Rendering += Frame;
        else CompositionTarget.Rendering -= Frame;
    }

    private void Frame(object? sender, EventArgs e) => Turn();

    private Grid Make(StartPage page)
    {
        cancelButton = null;
        if (step.Parent is Panel before) before.Children.Remove(step);
        return page switch
        {
            StartPage.Chooser when chooser is not null => ChooserPage(),
            StartPage.Loading => Loading(),
            StartPage.Failed => Failed(),
            _ => Word(),
        };
    }

    private ChooserView ChooserPage()
    {
        picture = null;
        if (chooser!.Parent is Border old) old.Child = null;
        return chooser;
    }

    private Grid Word()
    {
        WordPicture word = new(Ink, flow) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(-8, 0, -8, 0) };
        AutomationProperties.SetName(word, "AMPLE");
        picture = word;
        return Framed(Line(24), word, new Border());
    }

    private Grid Loading()
    {
        LoadPicture drawing = new(Ink, loadLook, () => flow.Load, flow.Still) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, From = clock() };
        picture = drawing;
        Button stop = new() { Content = "Cancel", Visibility = cancel is null ? Visibility.Hidden : Visibility.Visible };
        stop.Click += (_, _) => cancel?.Invoke();
        cancelButton = stop;
        TextBlock name = Line(24);
        (name.Text, name.FontWeight, name.ToolTip) = (project, FontWeights.Bold, project);
        return Framed(name, drawing, stop);
    }

    // the word and a load are one picture that changes: the lines above and below stand still
    private Grid Framed(TextBlock head, StartPicture middle, UIElement right)
    {
        DockPanel above = Foot(head, Version()), below = Foot(step, right);
        (above.Height, below.Height) = (HeadHigh, FootHigh);
        Grid page = Rows(GridUnitType.Auto, GridUnitType.Star, GridUnitType.Auto);
        Put(page, above, 0);
        Put(page, middle, 1);
        Put(page, below, 2);
        return page;
    }

    private Grid Failed()
    {
        picture = null;
        TextBlock head = Line(24), why = Line(18), where = Line(15), at = Line(15);
        (head.Text, head.FontWeight, head.ToolTip) = ("Could not open " + project, FontWeights.Bold, project);
        (why.Text, why.TextTrimming, why.TextWrapping, why.Margin) = (UserFolderText.InText(failure.Reason), TextTrimming.None, TextWrapping.Wrap, new Thickness(0, 0, 0, 8));
        (where.Text, where.TextTrimming, where.TextWrapping, where.Foreground) = (UserFolderText.Shown(failure.Folder), TextTrimming.None, TextWrapping.Wrap, Ink.Muted);
        (at.Text, at.Foreground, at.Margin) = ("Step: " + flow.Load.Text, Ink.Muted, new Thickness(0, 14, 0, 0));
        AutomationProperties.SetLiveSetting(why, AutomationLiveSetting.Assertive);
        StackPanel words = new();
        foreach (TextBlock line in new[] { why, where, at }) words.Children.Add(line);
        Button again = new() { Content = "Try again" }, another = new() { Content = "Choose another project" };
        another.SetResourceReference(StyleProperty, "Main");
        again.Click += (_, _) => Answered?.Invoke(AfterFailure.Again);
        another.Click += (_, _) => Answered?.Invoke(AfterFailure.Another);
        another.Loaded += (_, _) => another.Focus();
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(again);
        buttons.Children.Add(another);
        Grid page = Rows(GridUnitType.Auto, GridUnitType.Star, GridUnitType.Auto);
        Put(page, head, 0);
        Put(page, new ScrollViewer { Content = words, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 20, 0, 12), Focusable = false }, 1);
        Put(page, buttons, 2);
        return page;
    }

    private TextBlock Version()
    {
        TextBlock version = Line(15);
        (version.Text, version.Foreground) = ($"Version {Product.Version} ({Product.Stage})", Ink.Muted);
        return version;
    }

    private static DockPanel Foot(TextBlock left, UIElement right)
    {
        DockPanel foot = new();
        DockPanel.SetDock(right, Dock.Right);
        foot.Children.Add(right);
        foot.Children.Add(left);
        return foot;
    }

    private static Grid Rows(params GridUnitType[] heights)
    {
        Grid page = new();
        foreach (GridUnitType one in heights) page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, one) });
        return page;
    }

    private static void Put(Grid page, UIElement part, int row)
    {
        Grid.SetRow(part, row);
        page.Children.Add(part);
    }
}
