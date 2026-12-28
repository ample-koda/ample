using System.Reflection;

namespace Ample.Plugins.Tests;

/// <summary>A collection of process-wide tests without a definition only runs its own classes one after the other, and beside every other class (PLA-1).</summary>
public sealed class ProcessWideCollectionTests
{
    [Fact]
    public void Every_collection_of_process_wide_tests_runs_alone()
    {
        Type[] all = typeof(ProcessWideCollectionTests).Assembly.GetTypes();
        static string NameOf(CustomAttributeData a) => a.ConstructorArguments is [{ Value: string name }, ..] ? name : string.Empty;
        HashSet<string> alone = [.. all.SelectMany(t => t.GetCustomAttributesData())
            .Where(a => a.AttributeType == typeof(CollectionDefinitionAttribute)
                && a.NamedArguments.Any(n => n.MemberName == nameof(CollectionDefinitionAttribute.DisableParallelization) && n.TypedValue.Value is true))
            .Select(NameOf)];
        string[] used = [.. all.SelectMany(t => t.GetCustomAttributesData()).Where(a => a.AttributeType == typeof(CollectionAttribute)).Select(NameOf).Distinct()];
        Assert.NotEmpty(used);
        Assert.DoesNotContain(used, name => !alone.Contains(name));
    }
}
