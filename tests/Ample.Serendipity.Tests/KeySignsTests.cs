using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ample.Serendipity.Tests;

/// <summary>The signs on the keys are shapes, and the text of the key stays as it is for its name.</summary>
public sealed class KeySignsTests
{
    [Theory]
    [InlineData("▶ Play", '▶', "Play", null)]
    [InlineData("Tools ▾", null, "Tools", '▾')]
    [InlineData("Snap: 1/16 ▾", null, "Snap: 1/16", '▾')]
    [InlineData("● Record set", '●', "Record set", null)]
    [InlineData("■", '■', "", null)]
    [InlineData("▾", '▾', "", null)]
    [InlineData("Lanes", null, "Lanes", null)]
    [InlineData("+ hats", null, "+ hats", null)]
    [InlineData("▶_Play", null, "▶_Play", null)]   // an access key: drawn as before
    [InlineData("", null, "", null)]
    [InlineData(null, null, "", null)]
    public void A_text_is_taken_apart_in_signs_and_words(string? text, char? before, string words, char? after) =>
        Assert.Equal((before, words, after), KeySigns.Parts(text));

    [Fact]
    public void A_key_draws_its_sign_follows_its_text_and_keeps_its_name() => OnSta(() =>
    {
        Button key = new() { Content = "▶ Play", ContentTemplateSelector = KeySigns.Selector };
        Lay(key);
        Assert.Equal(["Play"], Words(key));
        Assert.Equal("▶ Play", new ButtonAutomationPeer(key).GetName());
        key.Content = "■ Stop";
        Lay(key);
        Assert.Equal(["Stop"], Words(key));
        key.Content = "Lanes";
        Lay(key);
        Assert.Equal(["Lanes"], Words(key));
        Assert.Empty(All(key).OfType<KeySigns.Row>());
    });

    private static void Lay(Button key)
    {
        key.Measure(new Size(400, 100));
        key.Arrange(new Rect(key.DesiredSize));
        key.UpdateLayout();
    }

    private static List<string> Words(DependencyObject root) => [.. All(root).OfType<TextBlock>().Select(t => t.Text)];

    private static IEnumerable<DependencyObject> All(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (DependencyObject below in All(child)) yield return below;
        }
    }

    private static void OnSta(Action body)
    {
        ExceptionDispatchInfo? failed = null;
        Thread thread = new(() =>
        {
            try
            {
                body();
            }
            catch (Exception e)
            {
                failed = ExceptionDispatchInfo.Capture(e);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failed?.Throw();
    }
}
