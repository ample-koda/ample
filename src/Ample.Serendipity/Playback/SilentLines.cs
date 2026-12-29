using System.Collections.Concurrent;
using Ample.Language;

namespace Ample.Serendipity.Playback;

/// <summary>
/// The inputs of a mixer, bus or send that are silent, as a set that never changes: one bit per input (bit 0 is input 1), up to <see cref="MixChannels.Most"/> inputs. A new set is made for
/// a new mark, and the audio thread reads the reference once per pull, so it never sees a set that is half written and nothing is allocated there. Two sets with the same inputs are equal.
/// </summary>
public sealed class SilentSet : IEquatable<SilentSet>
{
    private readonly ulong[] words;

    private SilentSet(ulong[] words) => this.words = words;

    /// <summary>Gets the set without a silent input.</summary>
    public static SilentSet None { get; } = new([]);

    /// <summary>Gets a value indicating whether no input is silent.</summary>
    public bool IsEmpty => words.Length == 0;

    /// <summary>Makes a set from a mask of the first 32 inputs (bit 0 is input 1).</summary>
    /// <param name="mask">The mask.</param>
    public static implicit operator SilentSet(uint mask) => mask == 0 ? None : new([mask]);

    /// <summary>Whether an input is silent.</summary>
    /// <param name="port">The input, 1 for audio1; any other number is no input and is not silent.</param>
    /// <returns>True when it is silent.</returns>
    public bool Has(int port)
    {
        int bit = port - 1, word = bit >> 6;
        return bit >= 0 && word < words.Length && ((words[word] >> (bit & 63)) & 1UL) != 0;
    }

    /// <summary>The set with one more silent input.</summary>
    /// <param name="port">The input, 1 for audio1.</param>
    /// <returns>The new set; this one when the input is silent already or is no input.</returns>
    public SilentSet With(int port)
    {
        if (port is < 1 or > MixChannels.Most || Has(port)) return this;
        int bit = port - 1, word = bit >> 6;
        ulong[] made = new ulong[Math.Max(words.Length, word + 1)];
        words.CopyTo(made, 0);
        made[word] |= 1UL << (bit & 63);
        return new SilentSet(made);
    }

    /// <summary>The silent inputs, the first first.</summary>
    /// <returns>The inputs, 1 for audio1.</returns>
    public IEnumerable<int> Ports()
    {
        for (int word = 0; word < words.Length; word++)
        {
            for (int bit = 0; bit < 64; bit++)
            {
                if (((words[word] >> bit) & 1UL) != 0) yield return (word * 64) + bit + 1;
            }
        }
    }

    /// <inheritdoc/>
    public bool Equals(SilentSet? other) => other is not null && words.AsSpan().SequenceEqual(other.words);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is SilentSet other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        HashCode hash = new();
        foreach (ulong word in words) hash.Add(word);
        return hash.ToHashCode();
    }
}

/// <summary>The inputs of one playing mixer or send that are silent now. Read by the audio thread (one read per pull), written by the window.</summary>
public sealed class SilentPorts
{
    private SilentSet ports = SilentSet.None;

    /// <summary>Gets or sets the inputs that are silent.</summary>
    public SilentSet Now
    {
        get => Volatile.Read(ref ports);
        set => Volatile.Write(ref ports, value ?? SilentSet.None);
    }
}

/// <summary>
/// The lines of the Playlist that are silent while a song plays live (its M and S). Every mixer and send of the tree reads its own place here, so a mark is heard in the next buffer, and a branch
/// or a tree that is made later has it too. Nothing is built, and the song, its plans and its takes do not know of it. Per song: a song inside a song can have a mixer with the same name.
/// </summary>
public sealed class SilentLines
{
    private readonly ConcurrentDictionary<(string Song, string Block), SilentPorts> places = new();

    /// <summary>Gets the marks of the Studio.</summary>
    public static SilentLines Shared { get; } = new();

    /// <summary>The place of a mixer or send.</summary>
    /// <param name="song">The path of the song.</param>
    /// <param name="block">The block.</param>
    /// <returns>Its place, the same one at every call.</returns>
    public SilentPorts At(string song, string block) => places.GetOrAdd((song, block), _ => new SilentPorts());

    /// <summary>Says which inputs of a song are silent; every other input of that song is heard.</summary>
    /// <param name="song">The path of the song.</param>
    /// <param name="ports">The silent inputs per block.</param>
    public void Set(string song, IReadOnlyDictionary<string, SilentSet> ports)
    {
        ArgumentNullException.ThrowIfNull(ports);
        foreach ((string block, SilentSet silent) in ports) At(song, block).Now = silent;
        foreach (((string of, string block), SilentPorts place) in places)
        {
            if (of == song && !ports.ContainsKey(block)) place.Now = SilentSet.None;
        }
    }

    /// <summary>The inputs that are silent with these marks. A muted line is silent, also when it is soloed; with a solo only the soloed lines are heard.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="layout">Its lines.</param>
    /// <param name="muted">The ids of the muted lines.</param>
    /// <param name="solo">The ids of the soloed lines.</param>
    /// <returns>Per bus the inputs that are silent; empty when every line is heard.</returns>
    public static IReadOnlyDictionary<string, SilentSet> PortsOf(AmpleDocument doc, PlaylistLayout layout, IReadOnlySet<string> muted, IReadOnlySet<string> solo)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(muted);
        ArgumentNullException.ThrowIfNull(solo);
        Dictionary<string, SilentSet> silent = new(StringComparer.Ordinal);
        if (muted.Count == 0 && solo.Count == 0) return silent;
        foreach (BlockNode bus in doc.Blocks.Where(b => layout.Terminals.Contains(b.Name)))
        {
            foreach (FromLine from in bus.Froms.Where(f => !f.Disabled))
            {
                int port = LaneLevels.LaneOf(from.Input) + 1;   // 0: a control or a key
                if (port is < 1 or > MixChannels.Most) continue;
                // an input whose block is on the line of another input (a send that comes back beside it) goes with that line
                PlaylistLine? line = layout.Lines.FirstOrDefault(l => l.Terminal == bus.Name && l.Port == port) ?? layout.Lines.FirstOrDefault(l => l.Blocks.Contains(from.Block));
                bool heard = line is null ? solo.Count == 0 : !muted.Contains(line.Id) && (solo.Count == 0 || solo.Contains(line.Id));
                if (!heard) silent[bus.Name] = (silent.GetValueOrDefault(bus.Name) ?? SilentSet.None).With(port);
            }
        }

        return silent;
    }
}
