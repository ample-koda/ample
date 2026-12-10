namespace Ample.Serendipity.Playback;

/// <summary>
/// The mixer as a live sum (W60, plan/pulse): the take of every line of the song plays at once and is added with a gain per line, so mute and solo of the Playlist
/// are heard at once, without a build per combination (L1.6). A change of a gain is a ramp over one buffer (no click). The UI thread sets the gains with
/// <see cref="SetLineGains"/>; the audio thread only reads them. What comes after the mixer (bus effects, the master chain) is not applied here: the sum is an
/// approximation of the song, and the caller says so (Approximations are acceptable, silent ones are not).
/// </summary>
public sealed class LineMixVoice : IAudioVoice, IDisposable
{
    private readonly TakeStream[] streams;
    private readonly float[] current;
    private readonly float[] target;
    private readonly Dictionary<string, int> indexOf;

    /// <summary>Initializes a new instance of the <see cref="LineMixVoice"/> class.</summary>
    /// <param name="lines">The lines: a name and the take stream of what the line sends into the mixer.</param>
    /// <param name="name">A name for diagnostics.</param>
    public LineMixVoice(IReadOnlyList<(string Line, TakeStream Stream)> lines, string name = "lines")
    {
        ArgumentNullException.ThrowIfNull(lines);
        streams = [.. lines.Select(l => l.Stream)];
        current = [.. lines.Select(_ => 1f)];
        target = [.. lines.Select(_ => 1f)];
        indexOf = new(StringComparer.Ordinal);
        for (int i = 0; i < lines.Count; i++) indexOf[lines[i].Line] = i;
        Name = name;
    }

    /// <inheritdoc/>
    public string Name { get; }

    private long played;

    /// <summary>Gets the frame the lines stand at (the playhead of the preview); any thread.</summary>
    public long Frame => Interlocked.Read(ref played);

    /// <summary>Gets the lines in their order.</summary>
    public IReadOnlyCollection<string> Lines => indexOf.Keys;

    /// <summary>
    /// Sets the gain of lines (0 = silent, 1 = as built); a line that is not named keeps its gain. Any thread but the audio thread; heard at the next buffer.
    /// </summary>
    /// <param name="gains">Line name and gain.</param>
    public void SetLineGains(IReadOnlyDictionary<string, float> gains)
    {
        ArgumentNullException.ThrowIfNull(gains);
        foreach ((string line, float gain) in gains)
        {
            if (indexOf.TryGetValue(line, out int i)) Volatile.Write(ref target[i], Math.Clamp(float.IsFinite(gain) ? gain : 0f, 0f, 4f));
        }
    }

    /// <summary>Seeks every line to the same frame.</summary>
    /// <param name="frame">The frame.</param>
    public void Seek(long frame)
    {
        foreach (TakeStream s in streams) s.Seek(frame);
        Interlocked.Exchange(ref played, frame);
    }

    /// <summary>Loops every line over the same frames (0, 0 ends the loop).</summary>
    /// <param name="start">The first frame of the loop.</param>
    /// <param name="end">The frame after the loop.</param>
    public void SetLoop(long start, long end)
    {
        foreach (TakeStream s in streams) s.SetLoop(start, end);
    }

    /// <inheritdoc/>
    public bool Render(Span<float> interleaved, int frames)
    {
        bool any = false;
        for (int i = 0; i < streams.Length; i++)
        {
            TakeStream s = streams[i];
            float to = Volatile.Read(ref target[i]);
            float from = current[i];
            if (!s.Ended) any = true;
            if (from == 0f && to == 0f)
            {
                s.Skip(frames);   // a silent line keeps its place, so it comes back in time
            }
            else
            {
                s.ReadAdd(interleaved, frames, from, to);
            }

            current[i] = to;
        }

        if (any) Interlocked.Add(ref played, frames);
        return any;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (TakeStream s in streams) s.Dispose();
    }

    /// <summary>The gains of mute and solo as the Playlist means them: while any line is soloed only soloed lines play; a muted line is silent, also when it is
    /// soloed; the rest play as built.</summary>
    /// <param name="lines">Every line.</param>
    /// <param name="muted">The muted lines.</param>
    /// <param name="soloed">The soloed lines.</param>
    /// <returns>Line name and gain (0 or 1).</returns>
    public static IReadOnlyDictionary<string, float> GainsOf(IEnumerable<string> lines, IReadOnlySet<string> muted, IReadOnlySet<string> soloed)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(muted);
        ArgumentNullException.ThrowIfNull(soloed);
        bool anySolo = soloed.Count > 0;
        return lines.Distinct(StringComparer.Ordinal).ToDictionary(l => l, l => !muted.Contains(l) && (!anySolo || soloed.Contains(l)) ? 1f : 0f, StringComparer.Ordinal);
    }
}
