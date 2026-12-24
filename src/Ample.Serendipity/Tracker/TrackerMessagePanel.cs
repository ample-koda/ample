using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>The message of the song, and the names of its samples and instruments, in which many modules have a story.</summary>
public sealed class TrackerMessagePanel : TrackerPanel
{
    private readonly TextBox message = Box(200), names = Box(260);
    private string shown = string.Empty;

    /// <summary>Initializes a new instance of the <see cref="TrackerMessagePanel"/> class.</summary>
    /// <param name="view">The workspace.</param>
    public TrackerMessagePanel(TrackerView view)
        : base(view)
    {
        Title("Message");
        message.AcceptsReturn = true;
        message.MaxLength = 1 << 16;
        AutomationProperties.SetName(message, "Song message");
        message.LostKeyboardFocus += (_, _) => Write();
        message.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Escape || message.Text == shown) return;
            message.Text = shown;
            e.Handled = true;
        };
        Children.Add(message);
        Title("Names");
        names.IsReadOnly = true;
        AutomationProperties.SetName(names, "Names of samples and instruments");
        Children.Add(names);
    }

    /// <inheritdoc/>
    public override void Refresh()
    {
        if (Module is not { } module) return;
        string now = module.Message.ReplaceLineEndings("\n");
        message.IsReadOnly = !Controller.Editable;
        // a message that is being written stays; it is compared with what was shown when it is left
        if (!message.IsKeyboardFocused || message.Text.ReplaceLineEndings("\n") == shown)
        {
            shown = now;
            if (message.Text.ReplaceLineEndings("\n") != now) message.Text = now;
        }

        StringBuilder all = new();
        for (int i = 0; i < module.Instruments.Length; i++) all.Append("Instrument ").Append((i + 1).ToString("00", CultureInfo.InvariantCulture)).Append("  ").AppendLine(module.Instruments[i].Name);
        for (int i = 0; i < module.Samples.Length; i++) all.Append("Sample ").Append((i + 1).ToString("00", CultureInfo.InvariantCulture)).Append("  ").AppendLine(module.Samples[i].Name);
        if (names.Text != all.ToString()) names.Text = all.ToString();
    }

    private static TextBox Box(double height) => new()
    {
        Height = height,
        TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        FontFamily = new System.Windows.Media.FontFamily("Consolas"),
    };

    private async void Write()
    {
        string text = message.Text.ReplaceLineEndings("\n");
        if (text == shown || message.IsReadOnly) return;
        string before = shown;
        shown = text;
        if (!await Controller.Run(new TrackerEditCommand.MessageSet(text), "Changed the message")) (shown, message.Text) = (before, before);
    }
}
