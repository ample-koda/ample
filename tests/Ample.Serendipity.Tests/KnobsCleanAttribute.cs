using System.Reflection;
using Xunit.Sdk;

namespace Ample.Serendipity.Tests;

/// <summary>
/// On every class that asks what the knobs hold: each test starts and ends with nothing held, heard or on its way, and no take open. A value that another test wrote and no
/// keys looked at stays otherwise: it is one for the process.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class KnobsCleanAttribute : BeforeAfterTestAttribute
{
    /// <inheritdoc/>
    public override void Before(MethodInfo methodUnderTest) => Clean();

    /// <inheritdoc/>
    public override void After(MethodInfo methodUnderTest) => Clean();

    private static void Clean()
    {
        KnobTape.Close();
        CurveTurns.Reset();
    }
}
