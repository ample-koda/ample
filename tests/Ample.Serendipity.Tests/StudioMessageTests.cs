using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Ample.Serendipity.Tests;

public sealed class StudioMessageTests
{
    private static T OnSta<T>(Func<T> work)
    {
        T result = default!;
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try { result = work(); }
            catch (Exception ex) { failure = ex; }
        });
        if (failure is not null) throw new InvalidOperationException("The STA work failed.", failure);
        return result;
    }

    private static IEnumerable<Button> Buttons(DependencyObject root)
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is Button button) yield return button;
            if (child is DependencyObject next)
                foreach (Button inner in Buttons(next)) yield return inner;
        }
    }

    [Fact]
    public void Every_answer_is_a_button_with_its_name_and_the_default_and_cancel_are_kept()
    {
        (string[] names, int defaultIndex, int cancelIndex) = OnSta(() =>
        {
            ChoiceDialog dialog = new("Studio", "Save the changes?", ["Save all", "Keep drafts", "Cancel"], null, null, StudioMessageKind.Question, 1);
            List<Button> buttons = [.. Buttons(dialog)];
            return (
                buttons.Select(b => AutomationProperties.GetName(b)).ToArray(),
                buttons.FindIndex(b => b.IsDefault),
                buttons.FindIndex(b => b.IsCancel));
        });
        Assert.Equal(["Save all", "Keep drafts", "Cancel"], names);
        Assert.Equal(1, defaultIndex);
        Assert.Equal(2, cancelIndex);
    }

    [Fact]
    public void Without_a_kind_the_dialog_keeps_the_first_answer_as_default()
    {
        int defaultIndex = OnSta(() =>
        {
            ChoiceDialog dialog = new("Studio", "Keep?", ["Keep", "Drop"], null, null);
            return Buttons(dialog).ToList().FindIndex(b => b.IsDefault);
        });
        Assert.Equal(0, defaultIndex);
    }

    [Fact]
    public void A_message_without_answers_is_refused()
    {
        Assert.Throws<ArgumentException>(() => StudioMessage.Ask(null, "t", "m", []));
    }
}
