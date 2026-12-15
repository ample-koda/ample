using Xunit.Abstractions;
using Xunit.Sdk;

namespace Ample.Tests.Common;

/// <summary>
/// A theory that reads audio packs of this machine (linked only into Ample.Server.Tests: the discoverer is named with its assembly). Skipped with the reason
/// where one is not installed. Packs the whole theory needs are given to the constructor; packs
/// that depend on the row (a demo names its own) come from the static method named in <see cref="RowPacks"/> (<c>string[] Name(object[] row)</c> on the test class), and only
/// the rows whose packs are missing are Skipped.
/// </summary>
/// <param name="packs">The pack references (free/tr-808/kit, musescore-general) that every row needs.</param>
[AttributeUsage(AttributeTargets.Method)]
[XunitTestCaseDiscoverer("Ample.Tests.Common.PackTheoryDiscoverer", "Ample.Server.Tests")]
public sealed class PackTheoryAttribute(params string[] packs) : TheoryAttribute
{
    /// <summary>Gets or sets the name of a static method of the test class that gives the pack references of one data row.</summary>
    public string? RowPacks { get; set; }

    /// <inheritdoc/>
    public override string? Skip { get => base.Skip ?? InstalledPacks.Missing(packs); set => base.Skip = value; }
}

/// <summary>Finds the rows of a <see cref="PackTheoryAttribute"/> and reports each row whose packs are missing as Skipped with its reason.</summary>
/// <param name="messageSink">The sink for diagnostics.</param>
public sealed class PackTheoryDiscoverer(IMessageSink messageSink) : TheoryDiscoverer(messageSink)
{
    /// <inheritdoc/>
    protected override IEnumerable<IXunitTestCase> CreateTestCasesForDataRow(
        ITestFrameworkDiscoveryOptions discoveryOptions, ITestMethod testMethod, IAttributeInfo theoryAttribute, object[] dataRow)
    {
        string? name = theoryAttribute.GetNamedArgument<string>(nameof(PackTheoryAttribute.RowPacks));
        string? reason = null;
        if (name is not null)
        {
            Type type = ((IReflectionTypeInfo)testMethod.TestClass.Class).Type;
            System.Reflection.MethodInfo method = type.GetMethod(name, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                ?? throw new InvalidOperationException($"{type.Name} has no static method {name} for the packs of a row.");
            reason = InstalledPacks.Missing((string[])method.Invoke(null, [dataRow])!);
        }

        return reason is null
            ? base.CreateTestCasesForDataRow(discoveryOptions, testMethod, theoryAttribute, dataRow)
            : [new XunitSkippedDataRowTestCase(DiagnosticMessageSink, discoveryOptions.MethodDisplayOrDefault(), discoveryOptions.MethodDisplayOptionsOrDefault(), testMethod, reason, dataRow)];
    }
}
