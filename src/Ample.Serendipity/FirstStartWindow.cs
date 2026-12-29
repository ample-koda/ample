using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Ample.Serendipity;

/// <summary>
/// The one question of the first start: how do you like to work, AMPLE or Nectar. No card is chosen beforehand; the arrows choose one, Enter starts, Esc is "Not now", which
/// keeps AMPLE. The choice stays in the AMPLE menu and in Settings, Workflow.
/// </summary>
public sealed class FirstStartWindow : Window
{
    private static readonly string[] Order = [Workflow.Ample, Workflow.Nectar];
    private readonly List<RadioButton> cards = [];
    private readonly Button start = new() { Content = "Start", MinWidth = 110, Padding = new Thickness(14, 5, 14, 5), IsEnabled = false };

    /// <summary>Initializes a new instance of the <see cref="FirstStartWindow"/> class.</summary>
    public FirstStartWindow()
    {
        Title = "Welcome to AMPLE";
        Width = 720;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;
        StackPanel root = new() { Margin = new Thickness(26, 20, 26, 20) };
        root.Children.Add(new TextBlock { Text = "How do you like to work?", FontSize = 24, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 16) });
        System.Windows.Controls.Primitives.UniformGrid row = new() { Rows = 1 };
        foreach (string id in Order) row.Children.Add(Card(id));
        root.Children.Add(row);
        root.Children.Add(Muted(WorkflowTexts.Note, new Thickness(0, 14, 0, 0)));
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        Button later = new() { Content = "Not now", MinWidth = 90, Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
        AutomationProperties.SetName(later, "Not now");
        AutomationProperties.SetName(start, "Start");
        start.Click += (_, _) => Finish();
        buttons.Children.Add(later);
        buttons.Children.Add(start);
        root.Children.Add(buttons);
        Content = root;
        Loaded += (_, _) => cards[0].Focus();
        PreviewKeyDown += CardKeys;
    }

    /// <summary>Gets the workflow that was chosen, or null for none.</summary>
    public string? Chosen => cards.FirstOrDefault(c => c.IsChecked == true)?.Tag as string;

    /// <summary>Asks the question.</summary>
    /// <param name="owner">The main window, or null while it is not seen.</param>
    /// <returns>The workflow, or null for "Not now".</returns>
    public static string? Ask(Window? owner)
    {
        FirstStartWindow window = new() { Owner = owner };
        return window.ShowDialog() == true ? window.Chosen : null;
    }

    private void Finish()
    {
        if (Chosen is not null) DialogResult = true;
    }

    private void CardKeys(object sender, KeyEventArgs e)
    {
        int step = e.Key switch { Key.Right or Key.Down => 1, Key.Left or Key.Up => -1, _ => 0 };
        if (step != 0)
        {
            int at = cards.FindIndex(c => c.IsChecked == true);
            RadioButton next = cards[at < 0 ? (step > 0 ? 0 : cards.Count - 1) : (at + step + cards.Count) % cards.Count];
            next.IsChecked = true;
            next.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && Chosen is not null && Keyboard.FocusedElement is not Button { IsCancel: true })
        {
            Finish();
            e.Handled = true;
        }
    }

    private RadioButton Card(string id)
    {
        string title = WorkflowTexts.Title(id), line = WorkflowTexts.Line(id);
        StackPanel inside = new() { Margin = new Thickness(18) };
        inside.Children.Add(Picture(id));
        inside.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 6) });
        inside.Children.Add(Muted(line, default));
        Border face = new() { Child = inside, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(8), MinHeight = 220 };
        face.SetResourceReference(Border.BackgroundProperty, "Panel");
        RadioButton card = new() { Tag = id, GroupName = "workflow", Margin = new Thickness(id == Order[0] ? 0 : 8, 0, id == Order[0] ? 8 : 0, 0), Template = Bare(), Content = face };
        AutomationProperties.SetName(card, title);
        AutomationProperties.SetHelpText(card, line);
        void Paint() => face.SetResourceReference(Border.BorderBrushProperty, card.IsChecked == true ? (id == Workflow.Nectar ? "NectarLine" : "Accent") : "Line");
        Paint();
        card.Checked += (_, _) => { Paint(); start.IsEnabled = true; start.IsDefault = true; };
        card.Unchecked += (_, _) => Paint();
        card.MouseDoubleClick += (_, _) => { card.IsChecked = true; Finish(); };
        cards.Add(card);
        return card;
    }

    // only the content of the card: the border says what is chosen, not a round button
    private static ControlTemplate Bare() => new(typeof(RadioButton)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };

    private static TextBlock Muted(string text, Thickness margin)
    {
        TextBlock block = new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = margin };
        block.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return block;
    }

    // a small picture: blocks with a wire, or a rack with four rows of steps
    private static Canvas Picture(string id)
    {
        Canvas canvas = new() { Width = 260, Height = 76, HorizontalAlignment = HorizontalAlignment.Left };
        void Box(double x, double y, double w, double h, string fill)
        {
            Rectangle box = new() { Width = w, Height = h, RadiusX = 3, RadiusY = 3 };
            box.SetResourceReference(Shape.FillProperty, fill);
            Canvas.SetLeft(box, x);
            Canvas.SetTop(box, y);
            canvas.Children.Add(box);
        }

        if (id == Workflow.Nectar)
        {
            int[][] steps = [[0, 4, 8, 12], [4, 12], [2, 6, 10, 14], [4, 12]];
            for (int r = 0; r < steps.Length; r++)
            {
                for (int s = 0; s < 16; s++) Box(s * 16, r * 19, 13, 15, steps[r].Contains(s) ? "NectarLine" : "Line");
            }

            return canvas;
        }

        foreach ((double x1, double y1, double x2, double y2) in new[] { (60d, 14d, 100d, 38d), (60d, 62d, 100d, 38d), (160d, 38d, 200d, 38d) })
        {
            Line wire = new() { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, StrokeThickness = 2 };
            wire.SetResourceReference(Shape.StrokeProperty, "Accent");
            canvas.Children.Add(wire);
        }

        foreach ((double x, double y) in new[] { (0d, 2d), (0d, 50d), (100d, 26d), (200d, 26d) }) Box(x, y, 60, 24, "Line");
        return canvas;
    }
}
