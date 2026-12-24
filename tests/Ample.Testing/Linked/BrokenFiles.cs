#nullable enable
namespace Ample.Tests.Common;

/// <summary>
/// Reads a good file damaged in every way that matters to a reader of a format (SA-14): a number at every place of its head set to the values that overflow, go back or
/// point past the end, and the file cut off at every length. A reader answers with its own refusal or with a result, never with another exception and never without end.
/// Deterministic: the same files every run. Linked into the test projects by tests/Directory.Build.props.
/// </summary>
internal static class BrokenFiles
{
    private static readonly byte[][] Numbers =
    [
        [0, 0], [1, 0], [0xFF, 0xFF], [0xFF, 0x7F], [0, 0x80],
        [0, 0, 0, 0], [0xFF, 0xFF, 0xFF, 0xFF], [0xFF, 0xFF, 0xFF, 0x7F], [0, 0, 0, 0x80], [0xF8, 0xFF, 0xFF, 0xFF], [0xFD, 0xFF, 0xFF, 0x7F],
        [0xD7, 0xD6, 0xA3, 0],   // 10737367: times 400 it wraps around in 32 bits
    ];

    /// <summary>The damaged versions of a file.</summary>
    /// <param name="good">The good file.</param>
    /// <param name="from">The first byte that is damaged.</param>
    /// <param name="to">The byte after the last one that is damaged.</param>
    /// <returns>What was done, and the file.</returns>
    public static System.Collections.Generic.IEnumerable<(string What, byte[] File)> Of(byte[] good, int from, int to)
    {
        for (int at = from; at < System.Math.Min(to, good.Length); at++)
        {
            foreach (byte[] number in Numbers)
            {
                if (at + number.Length > good.Length) continue;
                byte[] bad = (byte[])good.Clone();
                number.CopyTo(bad, at);
                yield return ($"{System.Convert.ToHexString(number)} at {at}", bad);
            }
        }

        for (int length = 0; length < System.Math.Min(to, good.Length); length++) yield return ($"cut at {length}", good[..length]);
    }

    /// <summary>Reads every damaged file; fails on the first answer that is no result and no refusal of the reader.</summary>
    /// <param name="files">The files.</param>
    /// <param name="read">The reader.</param>
    /// <param name="refusals">The exceptions the reader may answer with.</param>
    /// <returns>How many files were refused.</returns>
    public static async System.Threading.Tasks.Task<int> ReadAll(System.Collections.Generic.IEnumerable<(string What, byte[] File)> files, System.Action<byte[]> read, params System.Type[] refusals)
    {
        string now = "nothing yet";
        int refused = 0;
        System.Collections.Generic.List<string> wrong = [];
        System.Threading.Tasks.Task work = System.Threading.Tasks.Task.Run(() =>
        {
            foreach ((string what, byte[] file) in files)
            {
                System.Threading.Volatile.Write(ref now, what);
                try
                {
                    read(file);
                }
                catch (System.Exception ex) when (System.Array.IndexOf(refusals, ex.GetType()) >= 0)
                {
                    refused++;
                }
                catch (System.Exception ex)
                {
                    wrong.Add($"{what}: {ex.GetType().Name}: {ex.Message}");
                    if (wrong.Count > 9) return;
                }
            }
        });
        await System.Threading.Tasks.Task.WhenAny(work, System.Threading.Tasks.Task.Delay(System.TimeSpan.FromSeconds(90)));
        Assert.True(work.IsCompleted, $"The reader does not end on: {System.Threading.Volatile.Read(ref now)}");
        await work;
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        return refused;
    }
}
