using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using Ample.Testing;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Every meter is read from FuseChainHost.Shared. A test class that puts its own chain there takes the meters away from each test that runs beside it, so it runs alone.
/// </summary>
public sealed class SharedChainAloneTests
{
    [Fact]
    public void A_test_class_that_sets_the_shared_chain_runs_alone()
    {
        Type[] all = typeof(SharedChainAloneTests).Assembly.GetTypes();
        static string NameOf(CustomAttributeData a) => a.ConstructorArguments is [{ Value: string name }, ..] ? name : string.Empty;
        HashSet<string> alone = [.. all.SelectMany(t => t.GetCustomAttributesData())
            .Where(a => a.AttributeType == typeof(CollectionDefinitionAttribute)
                && a.NamedArguments.Any(n => n.MemberName == nameof(CollectionDefinitionAttribute.DisableParallelization) && n.TypedValue.Value is true))
            .Select(NameOf)];
        string folder = Path.Combine(RepoRoot.Folder, "tests", "Ample.Serendipity.Tests");
        string[] setters = [.. Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(f => !Path.GetRelativePath(folder, f).Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj"))
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"\bFuseChainHost\.Shared\s*=[^=]"))
            .Select(f => Path.GetFileNameWithoutExtension(f)!)];
        Assert.NotEmpty(setters);
        // a file is named after its test class
        Assert.DoesNotContain(setters, name => all.FirstOrDefault(t => t.Name == name) is not { } type
            || !type.GetCustomAttributesData().Any(a => a.AttributeType == typeof(CollectionAttribute) && alone.Contains(NameOf(a))));
    }
}
