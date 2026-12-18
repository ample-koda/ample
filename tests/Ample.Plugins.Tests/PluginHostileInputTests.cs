using System.Text;
using Ample.Core.Abstractions;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>What a plugin or a clip can make the host read: a state that is not base64 or too big, a clip with more controller changes than a block takes.</summary>
public sealed class PluginHostileInputTests
{
    // Pins: on main the answer was decoded with Convert.FromBase64String, which throws a FormatException that no caller of the live session catches.
    [Theory]
    [InlineData("not base64!")]
    [InlineData("QUJD=QUJD")]
    [InlineData("QUJ")]
    public void A_state_that_is_not_base64_is_a_failure_of_the_plugin(string text)
    {
        AmpleException failed = Assert.Throws<AmpleException>(() => PluginState.DecodeFromPlugin(text));

        Assert.Equal("AMP5270", failed.DiagnosticCode);
    }

    [Fact]
    public void A_state_over_the_cap_is_refused_before_it_is_decoded()
    {
        string text = new('A', (((PluginState.MaxBytes + 2) / 3) * 4) + 5000);

        AmpleException failed = Assert.Throws<AmpleException>(() => PluginState.DecodeFromPlugin(text));

        Assert.Equal("AMP5270", failed.DiagnosticCode);
        Assert.Contains("too big", failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_state_and_an_empty_answer_decode()
    {
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, PluginState.DecodeFromPlugin(Convert.ToBase64String(new byte[] { 1, 2, 3, 4 })));
        Assert.Null(PluginState.DecodeFromPlugin(null));
        Assert.Null(PluginState.DecodeFromPlugin(string.Empty));
    }

    // Pins: on main a clip had no limit on the controller changes it gave one plugin block (128 controllers every 32 frames of a long take).
    [Fact]
    public void A_clip_with_more_controller_changes_than_the_cap_is_refused()
    {
        byte[] notes = Encoding.UTF8.GetBytes("{\"notes\":[],\"controls\":[{\"cc\":1,\"value\":\"auto(1:0, 2:127)\",\"unit\":\"raw\"}]}");

        Assert.NotEmpty(PluginExpression.Of(notes, 1, 16000, 8000, 32000, 1000));
        AmpleException failed = Assert.Throws<AmpleException>(() => PluginExpression.Of(notes, 1, 16000, 8000, 32000, 50));

        Assert.Equal("AMP5351", failed.DiagnosticCode);
    }
}
