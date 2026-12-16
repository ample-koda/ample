using System.Text.RegularExpressions;
using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>
/// The effects make their coefficients and waves with <see cref="EngineMath"/> (src/Ample.Math, #2717; its own tests are
/// tests/Ample.Math.Tests/EngineMathTests.cs), never with the platform's maths library (Studio bug hunt 2026-11-24, bug 30): .NET on
/// Windows and V8 disagreed in the last bit for 842 of 19981 filter tangents, and a glibc or arm64 server can differ again, so the same song could give other bytes.
/// </summary>
public sealed partial class EffectsPlatformMathTests
{
    private static readonly string[] EffectFiles = ["ResonantFilter.cs", "Effects.cs", "ExtraTremolo.cs", "ExtraPeq.cs", "DelayLlama.cs", "ExtraChop.cs"];

    private static string FindRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }

    [GeneratedRegex(@"(?<![A-Za-z.])Math\.(Sin|Cos|Tan|Tanh|Pow|Exp|Log|Log10|Log2|Atan|Atan2|Sinh|Cosh|Asin|Acos|Cbrt)\(")]
    private static partial Regex PlatformMath();

    [Fact]
    public void The_effects_call_no_function_of_the_platform_maths_library()
    {
        string folder = Path.Combine(FindRoot(), "src", "Ample.Audio", "Engine");
        List<string> found = [];
        foreach (string file in EffectFiles)
        {
            string[] lines = File.ReadAllLines(Path.Combine(folder, file));
            for (int i = 0; i < lines.Length; i++)
            {
                if (PlatformMath().IsMatch(lines[i])) found.Add($"{file}:{i + 1}");
            }
        }

        Assert.Empty(found);
    }
}
