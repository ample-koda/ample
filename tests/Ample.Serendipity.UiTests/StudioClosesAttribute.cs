using System.Reflection;
using Xunit.Sdk;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// On every class that starts the Studio: a test whose Studio did not close and had to be killed fails, with what the Studio showed. Not from Dispose: an
/// exception there would take the place of the fault of the test itself, and here xunit reports both.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class StudioClosesAttribute : BeforeAfterTestAttribute
{
    /// <inheritdoc/>
    public override void Before(MethodInfo methodUnderTest) => StudioApp.Killed.Clear();

    /// <inheritdoc/>
    public override void After(MethodInfo methodUnderTest)
    {
        if (StudioApp.Killed.Count > 0) throw new XunitException("The Studio " + string.Join(Environment.NewLine + "The Studio ", StudioApp.Killed));
    }
}

/// <summary>The rule itself, without a window.</summary>
public sealed class StudioClosesTests
{
    [Fact]
    public void Every_class_that_starts_the_Studio_checks_that_it_closed()
    {
        Type[] starts = [.. typeof(StudioApp).Assembly.GetTypes()
            .Where(t => t.GetMethods().Any(m => m.GetCustomAttributes<FactAttribute>().Any(f => f.GetType().Assembly == typeof(StudioApp).Assembly)))];
        Assert.NotEmpty(starts);
        Assert.Empty(starts.Where(t => t.GetCustomAttribute<StudioClosesAttribute>() is null).Select(t => t.Name));
    }

    [Fact]
    public void A_killed_Studio_fails_its_test_with_the_report_and_not_the_next_one()
    {
        MethodInfo test = typeof(StudioClosesTests).GetMethod(nameof(A_killed_Studio_fails_its_test_with_the_report_and_not_the_next_one))!;
        StudioClosesAttribute closes = new();
        closes.Before(test);
        closes.After(test);
        StudioApp.Killed.Add("did not exit");
        Assert.Contains("did not exit", Assert.Throws<XunitException>(() => closes.After(test)).Message, StringComparison.Ordinal);
        closes.Before(test);
        closes.After(test);
    }
}
