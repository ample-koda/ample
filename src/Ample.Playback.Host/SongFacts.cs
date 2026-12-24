using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using Ample.Docs;
using Ample.Language;
using Ample.Playback.Host.Protocol;

namespace Ample.Playback.Host;

/// <summary>
/// What a player shows about a song without building it: the title, an estimate of the length and a line of facts, read from the parsed text only
/// (no import, no file of the project, no engine). A playlist scan gets this; a play gets the same facts next to the real length.
/// </summary>
/// <param name="Title">The composition's name, else the file name.</param>
/// <param name="Frames">The estimated length in frames at <see cref="Rate"/>, or 0 when the song places nothing.</param>
/// <param name="Meta">The META lines (title, description, encoded-by).</param>
public sealed record SongFacts(string Title, long Frames, IReadOnlyList<KeyValuePair<string, string>> Meta)
{
    /// <summary>The rate the build renders at.</summary>
    public const int Rate = 44100;

    /// <summary>The largest song text the host reads (a song of many minutes is far below it).</summary>
    public const long MaxSongBytes = 16L << 20;

    private static readonly ConcurrentDictionary<string, Lazy<SpecData>> Specs = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the AMPLE version of this host, without the source revision.</summary>
    public static string AmpleVersion { get; } =
        (typeof(SongFacts).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];

    /// <summary>The facts of a parsed song.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="fallbackTitle">The title when the song names no composition (the file name).</param>
    /// <returns>The facts.</returns>
    public static SongFacts Of(AmpleDocument doc, string fallbackTitle)
    {
        ArgumentNullException.ThrowIfNull(doc);
        string title = doc.Project?.Name is { Length: > 0 } name ? name : fallbackTitle;
        double tempo = doc.Project?.Tempo is > 0 and var t ? t : 120;
        int numerator = doc.Project?.MeterNumerator ?? 4, denominator = doc.Project?.MeterDenominator ?? 4;
        int bars = 0;
        foreach (BlockNode b in doc.Blocks)
        {
            // where a block ends: its last placement, or a bars parameter; a block that only follows notes adds nothing here
            int end = b.Parts.Count > 0 ? b.Parts.Max(p => p.At + p.Length - 1) : b.Parameters.FirstOrDefault(p => p.Name == "bars") is { Number: double n } ? (int)n : 0;
            bars = Math.Max(bars, end);
        }

        double beatsPerBar = numerator * 4.0 / Math.Max(1, denominator);
        bool changes = SongPlaces.Changes(doc.Project);
        long frames = bars <= 0 ? 0
            : changes ? SongClock.Of(doc.Project, Rate).Frames(1, bars)
            : (long)Math.Round(bars * beatsPerBar * 60.0 / tempo * Rate);
        string tempoText = tempo.ToString("0.##", CultureInfo.InvariantCulture);
        if (changes)
        {
            // the slowest and the fastest tempo, as a sheet writes it
            double[] tempos = [tempo, .. doc.Project!.Timeline!.Entries.Where(e => !e.IsMeter).Select(e => e.TempoTenThousandths / 10000.0)];
            if (tempos.Min() < tempos.Max())
                tempoText = tempos.Min().ToString("0.##", CultureInfo.InvariantCulture) + "-" + tempos.Max().ToString("0.##", CultureInfo.InvariantCulture);
        }

        string facts = $"AMPLE composition, {tempoText} BPM, {numerator}/{denominator}, ample {AmpleVersions.Of(doc)}";
        List<KeyValuePair<string, string>> meta =
        [
            new("title", title),
            new("description", facts),
            new("encoded-by", "AMPLE " + AmpleVersion),
        ];
        return new SongFacts(title, frames, meta);
    }

    /// <summary>Reads a song's text, refusing a file over <see cref="MaxSongBytes"/> before it is read.</summary>
    /// <param name="path">The file.</param>
    /// <param name="token">Stops the read.</param>
    /// <returns>The text.</returns>
    public static async Task<string> ReadTextAsync(string path, CancellationToken token)
    {
        FileInfo file = new(path);
        if (file.Length > MaxSongBytes) throw new PlaybackException(WireError.OpenFailed, $"the song is larger than {MaxSongBytes >> 20} MB");
        return await File.ReadAllTextAsync(path, token).ConfigureAwait(false);
    }

    /// <summary>The language data of a folder, read once per host (a host plays many songs).</summary>
    /// <param name="specFolder">The AMPLE folder that holds spec/, or null for the one next to the program.</param>
    /// <returns>The data.</returns>
    public static SpecData Spec(string? specFolder)
    {
        string key = specFolder ?? string.Empty;
        return Specs.GetOrAdd(key, k => new Lazy<SpecData>(() => (k.Length == 0 ? SpecRoot.Find() : SpecRoot.At(k)).LoadSpecData())).Value;
    }

    /// <summary>
    /// A session that only describes a song (a playlist scan): the text is read and parsed, nothing is copied, imported, built or played
    /// (security finding 133). So no rule, limit or component of its project counts here: opening the song reads them. A package is described by its file name only:
    /// describing it would mean unpacking it.
    /// </summary>
    /// <param name="request">What to describe.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>A session that holds the facts and plays silence of no length.</returns>
    public static async Task<PlaybackSession> DescribeAsync(PlaybackOpenRequest request, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Path) || request.Path.Contains('\0', StringComparison.Ordinal)) throw new PlaybackException(WireError.OpenFailed, "no file name");
        string full = Path.GetFullPath(request.Path);
        if (!File.Exists(full)) throw new PlaybackException(WireError.OpenFailed, "the file does not exist");
        string name = Path.GetFileName(full);
        string fileTitle = name.EndsWith(".ampletx.zip", StringComparison.OrdinalIgnoreCase) ? name[..^".ampletx.zip".Length] : Path.GetFileNameWithoutExtension(full);
        SongFacts facts;
        if (full.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase))
        {
            string text = await ReadTextAsync(full, token).ConfigureAwait(false);
            facts = Of(Parser.Parse(text, Spec(request.SpecFolder)), fileTitle);
        }
        else
        {
            facts = new SongFacts(fileTitle, 0, [new("title", fileTitle), new("encoded-by", "AMPLE " + AmpleVersion)]);
        }

        PlaybackInfo info = new(Rate, 2, facts.Frames, facts.Title, request.Mode, false, []) { Meta = facts.Meta };
        return PlaybackSession.FromSource(new DescribedSource(), info);
    }

    /// <summary>The source of a described song: it is never played.</summary>
    private sealed class DescribedSource : IPcmSource
    {
        public int SampleRate => Rate;

        public long Length => 0;

        public long Position => 0;

        public long Underruns => 0;

        public bool Finished => true;

        public string? Failure => null;

        public void Seek(long frame)
        {
        }

        public int PullFloat(Span<float> left, Span<float> right) => 0;

        public void Dispose()
        {
        }
    }
}
