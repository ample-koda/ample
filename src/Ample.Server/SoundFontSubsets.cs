using System.Buffers.Binary;
using System.Globalization;
using Ample.Audio.Engine;
using Ample.Audio.Instruments;
using Ample.Core.Abstractions;

namespace Ample.Server;

/// <summary>
/// The lazy loading of a SoundFont for the browser twin of the SoundFont player (web/lib/sf2-twin-*.mjs): GET /api/soundfont/subset sends a small .sf2
/// with only the presets a song plays (and the General MIDI fallbacks the build would take for a preset the font lacks), made by <see cref="Sf2Subset"/>,
/// so a 215 MB pack is never sent whole. The font is named as a gm block names it (a project file through <see cref="SoundFontAsset.Resolve(string, string?, string)"/>,
/// which keeps it inside the project, or <c>pack:musescore-general</c>); no other path from the request is read. Subsets are kept in memory by the font's
/// SHA-256 and the preset list, up to <see cref="CacheBytes"/> in all. A 24-bit font (sm24) or an SF3 font is refused: the subset would not be the same
/// sound, so the browser plays the built take for it.
/// </summary>
public static class SoundFontSubsets
{
    /// <summary>The most presets one request may name.</summary>
    public const int MaxPresets = 16;

    /// <summary>The largest subset that is sent.</summary>
    public const long MaxSubsetBytes = 160L * 1024 * 1024;

    /// <summary>The most bytes of subsets kept in memory.</summary>
    public const long CacheBytes = 320L * 1024 * 1024;

    private static readonly object Gate = new();
    private static readonly object MakeGate = new();   // one subset is made at a time: each reads the whole font
    private static readonly LinkedList<(string Key, byte[] Bytes)> Cache = new();
    private static long cachedBytes;

    /// <summary>A subset that was made or found: its bytes, its key (the ETag) and the presets it holds as <c>bank:program</c>.</summary>
    /// <param name="Bytes">The .sf2 file.</param>
    /// <param name="Key">The font's SHA-256 and the presets.</param>
    /// <param name="Presets">The presets kept.</param>
    public sealed record Subset(byte[] Bytes, string Key, IReadOnlyList<string> Presets);

    /// <summary>Reads the preset list of a request: <c>bank:program</c> pairs separated by commas, at most <see cref="MaxPresets"/>.</summary>
    /// <exception cref="AmpleException">AMP5612 for a list that is empty, too long or not in that form.</exception>
    public static IReadOnlyList<(int Bank, int Program)> ParsePresets(string? text)
    {
        string[] parts = (text ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length is 0 or > MaxPresets) throw new AmpleException("AMP5612", $"A SoundFont subset names 1 to {MaxPresets} presets as bank:program.");
        List<(int, int)> presets = [];
        foreach (string part in parts)
        {
            string[] pair = part.Split(':');
            bool ok = pair.Length == 2
                && int.TryParse(pair[0], NumberStyles.None, CultureInfo.InvariantCulture, out int bank) && bank is >= 0 and <= 16383
                && int.TryParse(pair[1], NumberStyles.None, CultureInfo.InvariantCulture, out int program) && program is >= 0 and <= 127;
            if (!ok) throw new AmpleException("AMP5612", "A SoundFont subset preset must be bank:program (bank 0-16383, program 0-127).");
            presets.Add((int.Parse(pair[0], CultureInfo.InvariantCulture), int.Parse(pair[1], CultureInfo.InvariantCulture)));
        }

        return presets;
    }

    /// <summary>Makes (or finds) the subset of a font for the presets asked.</summary>
    /// <param name="projectRoot">The open project.</param>
    /// <param name="ampleRoot">The AMPLE root of the server, for the installed pack.</param>
    /// <param name="file">The font as a gm block names it.</param>
    /// <param name="asked">The presets asked.</param>
    /// <exception cref="AmpleException">AMP5612 when the font is missing, unreadable, 24-bit, SF3, or the subset is too large.</exception>
    public static Subset Get(string projectRoot, string? ampleRoot, string file, IReadOnlyList<(int Bank, int Program)> asked)
    {
        if (file.Length == 0) throw new AmpleException("AMP5612", "Name the SoundFont of the subset.");
        string path = SoundFontAsset.Resolve(projectRoot, ampleRoot, file);
        if (!File.Exists(path) && string.Equals(file, SoundFontAsset.TemplateDefault, StringComparison.Ordinal))
        {
            path = SoundFontAsset.Resolve(projectRoot, ampleRoot, SoundFontAsset.GeneralMidi);   // as the build: the template default plays the installed pack
        }

        if (!File.Exists(path)) throw new AmpleException("AMP5612", "The SoundFont of the subset is missing.");
        if (!path.EndsWith(".sf2", StringComparison.OrdinalIgnoreCase)) throw new AmpleException("AMP5612", "Only an .sf2 SoundFont is sent to the browser.");
        Sf2Overview overview = Sf2Overview.Read(path);
        if (overview.Samples.Any(sample => sample.Kind.Contains("compressed", StringComparison.Ordinal)) || Has24Bit(path))
        {
            throw new AmpleException("AMP5612", "This SoundFont (24-bit or SF3) is not sent to the browser; the browser plays its built take.");
        }

        HashSet<(int, int)> present = [.. overview.Presets.Select(p => (p.Bank, p.Program))];
        SortedSet<(int Bank, int Program)> wanted = [];
        foreach ((int bank, int program) in asked)
        {
            if (present.Contains((bank, program))) { wanted.Add((bank, program)); continue; }

            // the fallbacks of the build (SamplerRenderers.Gm.PlanOf) for a preset the font lacks: the drum kit 128:0, the program in bank 0, then 0:0
            foreach ((int, int) fallback in new[] { (128, 0), (0, program), (0, 0) }) if (present.Contains(fallback)) wanted.Add(fallback);
        }

        if (wanted.Count == 0) throw new AmpleException("AMP5612", "The SoundFont has none of the presets asked and no General MIDI fallback.");
        string key = FileHashCache.Sha256Hex(path) + "/" + string.Join(',', wanted.Select(p => p.Bank.ToString(CultureInfo.InvariantCulture) + ":" + p.Program.ToString(CultureInfo.InvariantCulture)));
        IReadOnlyList<string> names = [.. wanted.Select(p => p.Bank.ToString(CultureInfo.InvariantCulture) + ":" + p.Program.ToString(CultureInfo.InvariantCulture))];
        lock (Gate)
        {
            for (LinkedListNode<(string Key, byte[] Bytes)>? node = Cache.First; node is not null; node = node.Next)
            {
                if (node.Value.Key != key) continue;
                Cache.Remove(node);
                Cache.AddFirst(node);   // the most recent first
                return new Subset(node.Value.Bytes, key, names);
            }
        }

        lock (MakeGate)
        {
            return Make(path, key, wanted, names);
        }
    }

    private static Subset Make(string path, string key, SortedSet<(int Bank, int Program)> wanted, IReadOnlyList<string> names)
    {
        lock (Gate)
        {
            foreach ((string Key, byte[] Bytes) entry in Cache) if (entry.Key == key) return new Subset(entry.Bytes, key, names);   // made while this one waited
        }

        DirectoryInfo scratch = Directory.CreateTempSubdirectory("ample-sf2-subset-");   // a new folder with a random name: nothing else writes there
        byte[] bytes;
        try
        {
            string output = Path.Combine(scratch.FullName, "subset.sf2");
            Sf2Subset.Write(path, wanted, output, "A subset of a SoundFont with the presets a song plays, made by AMPLE for the browser.");
            if (new FileInfo(output).Length > MaxSubsetBytes) throw new AmpleException("AMP5612", "The SoundFont subset is too large for the browser.");
            bytes = File.ReadAllBytes(output);
        }
        finally
        {
            try { scratch.Delete(true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        lock (Gate)
        {
            Cache.AddFirst((key, bytes));
            cachedBytes += bytes.Length;
            while (cachedBytes > CacheBytes && Cache.Last is { } oldest && oldest != Cache.First)
            {
                cachedBytes -= oldest.Value.Bytes.Length;
                Cache.RemoveLast();
            }
        }

        return new Subset(bytes, key, names);
    }

    /// <summary>Whether the font has 24-bit samples (an sm24 chunk in its sdta list); the subset keeps 16 bits only.</summary>
    internal static bool Has24Bit(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        Span<byte> head = stackalloc byte[12];
        if (stream.Read(head) < 12) return false;
        long end = Math.Min(stream.Length, 8L + BinaryPrimitives.ReadUInt32LittleEndian(head[4..]));
        for (long at = 12; at + 12 <= end;)
        {
            stream.Seek(at, SeekOrigin.Begin);
            if (stream.Read(head) < 12) return false;
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(head[4..]);
            if (head[..4].SequenceEqual("LIST"u8) && head[8..12].SequenceEqual("sdta"u8))
            {
                for (long inner = at + 12; inner + 8 <= at + 8 + size;)
                {
                    stream.Seek(inner, SeekOrigin.Begin);
                    if (stream.Read(head[..8]) < 8) return false;
                    uint chunk = BinaryPrimitives.ReadUInt32LittleEndian(head[4..8]);
                    if (head[..4].SequenceEqual("sm24"u8)) return chunk > 0;
                    inner += 8 + chunk + (chunk & 1);
                }
            }

            at += 8 + size + (size & 1);
        }

        return false;
    }
}
