
namespace Ample.Tracker.Text;

/// <summary>A file that belongs to a text.</summary>
internal sealed class TextFile
{
    /// <summary>Makes it.</summary>
    internal TextFile(string path, byte[] bytes)
    {
        Path = path;
        Bytes = bytes;
    }

    /// <summary>The path beside the text.</summary>
    internal string Path { get; }

    /// <summary>What is in it.</summary>
    internal byte[] Bytes { get; }
}

/// <summary>A text with its files.</summary>
internal sealed class TextFiles
{
    /// <summary>Makes it.</summary>
    internal TextFiles(string text, List<TextFile> files)
    {
        Text = text;
        Files = files;
    }

    /// <summary>The text.</summary>
    internal string Text { get; }

    /// <summary>The files.</summary>
    internal List<TextFile> Files { get; }
}

/// <summary>Turns a module into a text and WAV files.</summary>
internal static class Importer
{
    /// <summary>The text and the files; the same module always gives the same bytes. Samples that sound the same share a
    /// file.</summary>
    internal static TextFiles ToText(TrackerModule m, string folder, CancellationToken token)
    {
        List<TextFile> files = [];
        Dictionary<string, string> known = [];
        string[] paths = new string[m.Samples.Length];
        for (int i = 0; i < paths.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            TrackerSample s = m.Samples[i];
            paths[i] = "";
            if (!SoundWriter.HasSound(s)) continue;
            byte[] wav = WavFile.Write(s);
            string hash = Hashing.Hex(wav);
            if (known.TryGetValue(hash, out string? path))
            {
                paths[i] = path;
                continue;
            }

            paths[i] = SamplePaths.Of(folder, i + 1, paths.Length, s.Name);
            known[hash] = paths[i];
            files.Add(new TextFile(paths[i], wav));
        }

        TrackerTextOptions options = new TrackerTextOptions
        {
            SamplePath = n => paths[n - 1],
            FileForChunks = (name, data) => Keep(files, folder, name, data),
        };
        return new TextFiles(Formatter.Format(m, options), files);
    }

    private static string Keep(List<TextFile> files, string folder, string name, ReadOnlyMemory<byte> data)
    {
        string path = (folder.Length > 0 ? folder + "/" : "") + name;
        files.Add(new TextFile(path, data.ToArray()));
        return path;
    }
}
