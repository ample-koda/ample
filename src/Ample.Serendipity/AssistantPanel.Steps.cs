using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>The steps in a conversation: a line per tool or command that opens to what was asked and what came back.</summary>
public sealed partial class AssistantPanel
{
    // a line of the conversation: a step gets its end on the row it has, everything else is a row of its own
    private static void Show(AssistantLine line, Panel conversation)
    {
        if (line.Kind == AssistantSteps.Result) conversation.Children.OfType<StepRow>().LastOrDefault(r => r.Step == line.Step)?.End(line);
        else conversation.Children.Add(line.Kind is "tool" or "command" ? new StepRow(line, conversation) : LineView(line, conversation));
    }

    /// <summary>One step: closed it is one line, open it shows the question and the answer.</summary>
    internal sealed class StepRow : Border
    {
        private readonly TextBlock arrow = new() { FontFamily = IconFont, FontSize = 9, Foreground = Muted, Width = 16, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock state = new() { FontFamily = UiFont, FontSize = 11.5, Foreground = Muted, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        private readonly StackPanel inside = new() { Margin = new Thickness(16, 2, 0, 4), Visibility = Visibility.Collapsed };
        private readonly Button face;
        private readonly Panel conversation;
        private readonly string name, asked;
        private string answer = string.Empty;

        public StepRow(AssistantLine line, Panel conversation)
        {
            this.conversation = conversation;
            Step = line.Step;
            (name, asked) = (AssistantSteps.Name(line), line.Detail);
            string first = line.Kind == "tool" && asked.Length > 0 ? asked.Split('\n')[0] : string.Empty;
            TextBlock what = new()
            {
                FontFamily = CodeFont,
                FontSize = 11.5,
                Foreground = Muted,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Text = string.Join(' ', (name + (first.Length > 0 ? "  " + first : string.Empty)).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)),
            };
            DockPanel head = new() { LastChildFill = true };
            DockPanel.SetDock(arrow, Dock.Left);
            DockPanel.SetDock(state, Dock.Right);
            head.Children.Add(arrow);
            head.Children.Add(state);
            head.Children.Add(what);
            face = new Button
            {
                Content = head,
                Background = System.Windows.Media.Brushes.Transparent,
                Padding = new Thickness(0, 2, 6, 2),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Template = FlatTemplate(HoverBack, stretch: true),
            };
            face.Click += (_, _) => Open(!IsOpen);
            StackPanel all = new();
            all.Children.Add(face);
            all.Children.Add(inside);
            Child = all;
            Padding = new Thickness(10, 1, 10, 1);
            Background = System.Windows.Media.Brushes.Transparent;
            if (Step.Length > 0) state.Text = "running";
            Told();
        }

        /// <summary>Gets the id of the step.</summary>
        public string Step { get; }

        /// <summary>Gets whether what was asked and answered is shown.</summary>
        public bool IsOpen => inside.Visibility == Visibility.Visible;

        /// <summary>Gets how it stands.</summary>
        public string State => state.Text;

        /// <summary>Opens or closes it.</summary>
        /// <param name="open">Whether it opens.</param>
        public void Open(bool open)
        {
            inside.Visibility = open && CanOpen ? Visibility.Visible : Visibility.Collapsed;
            Fill();
            Told();
        }

        /// <summary>The step ended.</summary>
        /// <param name="line">How, with the answer.</param>
        public void End(AssistantLine line)
        {
            (state.Text, answer) = (line.Text, line.Detail);
            state.Foreground = line.Text.StartsWith("failed", StringComparison.Ordinal) ? ErrorBrush : Muted;
            Fill();
            Told();
        }

        private bool CanOpen => asked.Length > 0 || answer.Length > 0;

        private void Fill()
        {
            inside.Children.Clear();
            if (!IsOpen) return;
            Part("Asked", asked);
            Part("Answer", answer);
        }

        private void Part(string title, string text)
        {
            if (text.Length == 0) return;
            inside.Children.Add(new TextBlock { Text = title, FontFamily = UiFont, FontSize = 11, Foreground = Muted, Margin = new Thickness(0, inside.Children.Count == 0 ? 0 : 6, 0, 2) });
            TextBox box = new() { Text = text, TextWrapping = TextWrapping.Wrap };
            Readable(box, text, conversation);
            (box.FontFamily, box.FontSize, box.Background, box.Padding) = (CodeFont, 11.5, FieldBack, new Thickness(8, 5, 8, 5));
            box.MaxHeight = 260;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            AutomationProperties.SetName(box, title);
            inside.Children.Add(box);
        }

        private void Told()
        {
            arrow.Text = !CanOpen ? string.Empty : IsOpen ? "\uE70D" : "\uE76C";
            face.IsHitTestVisible = face.IsTabStop = CanOpen;
            Tag = state.Text.Length > 0 ? name + ": " + state.Text : name;
            AutomationProperties.SetName(face, (string)Tag);
            AutomationProperties.SetItemStatus(face, IsOpen ? "open" : "closed");
        }
    }
}
