using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Audio.Tests;

/// <summary>Every curve and fade function of the language list is read as an automation value by the engine.</summary>
public sealed class CurveFunctionNamesTests
{
    [Fact]
    public void Every_curve_and_fade_function_is_an_automation_value()
    {
        foreach (string name in NoteCatalog.CurveFunctions.Concat(NoteCatalog.FadeFunctions)) Assert.True(Automation.Is(" " + name + "(1)"), name);
        Assert.Equal(["auto", "lfo", "env"], NoteCatalog.CurveFunctions);
    }
}
