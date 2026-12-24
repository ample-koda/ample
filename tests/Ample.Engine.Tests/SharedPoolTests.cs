using System.Buffers;
using System.Text.RegularExpressions;
using Ample.Language;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>The tests that empty ArrayPool.Shared for the whole process: every other test that rents from it would rent new arrays while they run.</summary>
[CollectionDefinition("Shared array pools (emptied for the whole process)", DisableParallelization = true)]
public sealed class SharedPoolsRunAloneDefinition;

/// <summary>The audio thread of a twin does not lean on ArrayPool.Shared (plan D step 10, piece 3b): the runtime trims that pool at a gen2 collection
/// under memory pressure, so a rent on the audio thread can allocate at any time.</summary>
[Collection("Shared array pools (emptied for the whole process)")]
public sealed class SharedPoolTests
{
    // the helper the probe below relies on really empties the pool: a returned array comes back without it, and not after it
    [Fact]
    public void Emptying_the_shared_pools_makes_the_next_rent_a_new_array()
    {
        double[] a = ArrayPool<double>.Shared.Rent(256);
        ArrayPool<double>.Shared.Return(a);
        double[] b = ArrayPool<double>.Shared.Rent(256);
        Assert.Same(a, b);
        ArrayPool<double>.Shared.Return(b);
        double[][] many = [.. Enumerable.Range(0, 6).Select(_ => ArrayPool<double>.Shared.Rent(256))];
        foreach (double[] m in many) ArrayPool<double>.Shared.Return(m);
        SharedPoolTrim.EmptyAll();
        double[] c = ArrayPool<double>.Shared.Rent(256);
        Assert.DoesNotContain(many.Append(b), m => ReferenceEquals(m, c));
    }

    // the floats of the synth twin with the shared pools emptied before every buffer: every rent of the twin is in the constructor of a voice, which the
    // preparer makes, so a trimmed pool costs the audio thread nothing
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_synth_twin_allocates_nothing_on_the_audio_thread_when_the_shared_pools_were_trimmed()
    {
        BlockNode block = SynthTwoTwinTests.Block(SynthTwoTwinTests.Patch);
        (float[] left, _) = await SynthTwoTwinTests.FloatTakeOf(block);
        Assert.Null(AudioThreadBytes.Measure(() => SynthTwoTwinTests.FloatPass(block, left, trim: true, 256)));
    }
}

/// <summary>Every rent from ArrayPool.Shared in src, each with the reason it is not on the audio thread (plan D step 10, piece 3b). A new rent fails
/// here until it is listed with its reason; a listed rent that is gone fails too, so the list stays the list.</summary>
public sealed class SharedPoolRentsTests
{
    // file, the rent's line as written (trimmed), and why the audio thread does not run it
    private static readonly (string File, string Line, string Why)[] Allowed =
    [
        ("src/Ample.Audio/Voice/SynthChain.cs", "segAt = ArrayPool<int>.Shared.Rent(capacity);",
            "the ChainVoice constructor: the preparer makes voices ahead, off the audio thread"),
        ("src/Ample.Audio/Voice/SynthChain.cs", "double[] buffer = ArrayPool<double>.Shared.Rent(Math.Max(1, n));",
            "ChainVoice.Rent, called from the constructor and from MakeLanes, which only the constructor calls"),
        ("src/Ample.Audio/Voice/FmRun.cs", "fastOut[c] = ArrayPool<double>.Shared.Rent(capacity);",
            "the FmOperators.Run constructor, made by the ChainVoice constructor"),
        ("src/Ample.Audio/Voice/OscillatorRun.cs", "L = ArrayPool<double>.Shared.Rent(capacity);", "the Osc constructor, made by the ChainVoice constructor"),
        ("src/Ample.Audio/Voice/OscillatorRun.cs", "R = ArrayPool<double>.Shared.Rent(capacity);", "the Osc constructor, made by the ChainVoice constructor"),
        ("src/Ample.Audio/Voice/OscillatorRun.cs", "Centre = ArrayPool<double>.Shared.Rent(capacity);", "the Osc constructor, made by the ChainVoice constructor"),
        ("src/Ample.Audio/Voice/OscillatorRun.cs", "Wrap = ArrayPool<bool>.Shared.Rent(capacity);", "the Osc constructor, made by the ChainVoice constructor"),
        ("src/Ample.Audio/Voice/OscillatorRun.cs", "history = ArrayPool<double>.Shared.Rent(Decimation.Length);",
            "the unison Voice constructor, made with its Osc"),
        ("src/Ample.Audio/Voice/OscillatorRun.cs", "historyR = ArrayPool<double>.Shared.Rent(Decimation.Length);",
            "the unison Voice constructor, made with its Osc"),
        ("src/Ample.Audio/Voice/DrumVoice.cs",
            "double[] left = ArrayPool<double>.Shared.Rent(Math.Max(1, frames)), right = ArrayPool<double>.Shared.Rent(Math.Max(1, frames));",
            "DrumVoice.RenderHit renders a whole hit: the build, the drum-voice window, and a kit twin when it is made (SynthKitOf), never per buffer"),
        ("src/Ample.Plugins/Package/LimitedDownload.cs", "byte[] chunk = ArrayPool<byte>.Shared.Rent(81_920);", "a download to a file, never part of playing"),
    ];

    [Fact]
    public void Every_rent_from_the_shared_pool_in_src_is_listed_with_the_reason_it_is_off_the_audio_thread()
    {
        string root = global::Ample.Testing.RepoRoot.Folder;
        Regex rent = new(@"ArrayPool<[^>]+>\.(Shared\.Rent|Create)\(", RegexOptions.CultureInvariant);
        List<(string File, string Line)> found = [];
        foreach (string path in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (relative.Contains("/bin/", StringComparison.Ordinal) || relative.Contains("/obj/", StringComparison.Ordinal)) continue;
            foreach (string line in File.ReadLines(path))
            {
                if (rent.IsMatch(line)) found.Add((relative, line.Trim()));
            }
        }

        string[] unlisted = [.. found.Where(f => !Allowed.Any(a => a.File == f.File && a.Line == f.Line)).Select(f => $"{f.File}: {f.Line}")];
        string[] gone = [.. Allowed.Where(a => !found.Contains((a.File, a.Line))).Select(a => $"{a.File}: {a.Line}")];
        Assert.True(unlisted.Length == 0, "a rent from ArrayPool.Shared (or a pool of ArrayPool.Create, which trims too) that is not listed: rent it in a "
            + "constructor the preparer runs and list it with that reason, or own the buffer:\n" + string.Join('\n', unlisted));
        Assert.True(gone.Length == 0, "listed rents that are no longer in src:\n" + string.Join('\n', gone));
        Assert.All(Allowed, a => Assert.False(string.IsNullOrWhiteSpace(a.Why)));
    }
}
