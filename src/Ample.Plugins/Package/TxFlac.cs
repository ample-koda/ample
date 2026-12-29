using System.Collections.Concurrent;
using System.Security.Cryptography;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;


namespace Ample.Plugins.Package;

/// <summary>What the FLAC option of a Derived export found out about one rendered audio input.</summary>
internal sealed class FlacStem
{
    /// <summary>Gets or sets the file of the audio input in the package (derived/name.wav).</summary>
    public string File { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the audio can be stored as FLAC at all (16 or 24 bit integer PCM).</summary>
    public bool Supported { get; set; }

    /// <summary>Gets or sets a value indicating whether the decoded file is byte for byte the original.</summary>
    public bool IdenticalFile { get; set; }

    /// <summary>Gets or sets a value indicating whether the samples (the data chunk) are the same, even if the file header differs.</summary>
    public bool IdenticalSamples { get; set; }

    /// <summary>Gets or sets the size of the WAV.</summary>
    public long WavSize { get; set; }

    /// <summary>Gets or sets the size of the FLAC.</summary>
    public long FlacSize { get; set; }

    /// <summary>Gets or sets the FLAC file kept for the export.</summary>
    public string FlacFile { get; set; } = string.Empty;

    /// <summary>Gets or sets the SHA-256 of the WAV that was heard.</summary>
    public string WavSha256 { get; set; } = string.Empty;

    /// <summary>Gets or sets the SHA-256 of the FLAC that was made of it.</summary>
    public string FlacSha256 { get; set; } = string.Empty;
}

/// <summary>A listening test of the FLAC option: the final result built once with the original audio inputs and once with the audio inputs that went through FLAC.</summary>
internal sealed class FlacPreview
{
    /// <summary>Gets the id.</summary>
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..16];

    /// <summary>Gets the project folder the test was made in.</summary>
    public string Root { get; init; } = string.Empty;

    /// <summary>Gets the turn of the test (<see cref="TxFlac.Ask"/>): of two, the one with the higher number was asked last.</summary>
    public long Asked { get; init; }

    /// <summary>Gets when the test was made: it ends after <see cref="TxFlac.Lasts"/>.</summary>
    public DateTimeOffset Made { get; init; }

    /// <summary>Gets or sets what the test belongs to (the project, the song, every file and sound of the package, the options and the encoder); an approval is only valid for it.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Gets or sets the folder of the test files.</summary>
    public string Folder { get; set; } = string.Empty;

    /// <summary>Gets or sets the master built with the original audio inputs.</summary>
    public string Before { get; set; } = string.Empty;

    /// <summary>Gets or sets the master built with the audio inputs that went through FLAC.</summary>
    public string After { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the two masters are byte for byte the same.</summary>
    public bool MastersIdentical { get; set; }

    /// <summary>Gets the stems.</summary>
    public List<FlacStem> Stems { get; } = [];

    /// <summary>Gets or sets a value indicating whether the user listened and approved.</summary>
    public bool Approved { get; set; }
}

/// <summary>FLAC for the rendered audio inputs of a Derived export, with ffmpeg. FLAC is lossless in principle, but nothing here promises that the decoded audio is the same file, so the user listens first.</summary>
internal static class TxFlac
{
    private static readonly ConcurrentDictionary<string, FlacPreview> Previews = new(StringComparer.Ordinal);

    // the last turn that was given when a project closed: a test of that turn or before is over
    private static readonly ConcurrentDictionary<string, long> Closed = new(StringComparer.Ordinal);
    private static long lastAsked;

    internal static string Exe => Ffmpeg.Program();

    /// <summary>Gets what a test does when a listening test is made and not kept yet.</summary>
    internal static AsyncLocal<Func<Task>?> Made { get; } = new();

    /// <summary>How long a listening test can be used.</summary>
    internal static readonly TimeSpan Lasts = TimeSpan.FromHours(2);

    /// <summary>Gets a test of this project by id.</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <returns>The test.</returns>
    /// <exception cref="AmpleException">AMP5460: there is none, it is too old, or it belongs to another project.</exception>
    public static FlacPreview Get(ITxProject s, string id)
    {
        End(t => s.Clock.UtcNow - t.Made > Lasts);
        return Previews.TryGetValue(id, out FlacPreview? p) && p.Root == s.Root ? p : throw new AmpleException("AMP5460", "This FLAC listening test does not exist (anymore). Listen again.");
    }

    /// <summary>The turn of a listening test, taken when the person asks for it: what is prepared for it can take longer than for the next one.</summary>
    /// <returns>The turn.</returns>
    public static long Ask() => Interlocked.Increment(ref lastAsked);

    /// <summary>Ends the tests of a project that closes and removes their files; one that is still made ends when it is ready.</summary>
    /// <param name="root">The project folder.</param>
    public static void EndProject(string root)
    {
        lock (Previews)
        {
            Closed[root] = Interlocked.Read(ref lastAsked);
            End(t => t.Root == root);
        }
    }

    // under the lock of Previews: a test makes way for one that was asked later, never the other way round
    private static void TakeTurn(string root, long asked)
    {
        if (asked <= Closed.GetValueOrDefault(root)) throw new AmpleException("AMP5460", "The project was closed while this FLAC listening test was made.");
        if (Previews.Values.Any(t => t.Root == root && t.Asked > asked))
        {
            throw new AmpleException("AMP5460", "Another FLAC listening test was asked after this one. Listen to that one.");
        }

        End(t => t.Root == root);
    }

    private static void End(Func<FlacPreview, bool> which)
    {
        foreach (FlacPreview test in Previews.Values.Where(which).ToArray())
        {
            if (Previews.TryRemove(test.Id, out _)) Drop(test);
        }
    }

    private static void Drop(FlacPreview test)
    {
        try
        {
            if (Directory.Exists(test.Folder)) LinkWalk.DeleteTree(test.Folder);   // the two builds in it can hold links to the folders of the project
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // somebody still listens: it is removed with .ample/tmp later
        }
    }

    // what an approval belongs to: everything that makes the sound, so another recording, module, project or encoder asks for a new one
    private static async Task<string> KeyOfAsync(ITxProject s, TxPrepared p, CancellationToken ct) =>
        string.Join('|', s.Root, s.Manifest.Id.ToString("D"), p.Request.Path, TxExport.StateHash(p), p.Request.WholeSets, await EncoderAsync(ct).ConfigureAwait(false));

    /// <summary>The approved test for an export, or an error when there is none for exactly this state.</summary>
    /// <param name="id">The id of the test.</param>
    /// <param name="s">The project.</param>
    /// <param name="p">The export.</param>
    /// <param name="ct">Stops it.</param>
    /// <returns>The test.</returns>
    /// <exception cref="AmpleException">AMP5460: listen first.</exception>
    public static async Task<FlacPreview> ApprovedAsync(string? id, ITxProject s, TxPrepared p, CancellationToken ct)
    {
        FlacPreview test = id is null ? throw Needed() : Get(s, id);
        if (!test.Approved || test.Key != await KeyOfAsync(s, p, ct).ConfigureAwait(false)) throw Needed();
        foreach (TxDerivedAsset a in p.DerivedAssets)
        {
            // the files themselves, right before they are packed: what was heard is what goes in
            FlacStem? stem = test.Stems.FirstOrDefault(x => x.File == a.File);
            if (stem is null || stem.WavSha256 != a.Sha256 || (stem.Supported && (!File.Exists(stem.FlacFile) || TxFiles.Sha(stem.FlacFile) != stem.FlacSha256))) throw Needed();
        }

        return test;
    }

    private static AmpleException Needed() => new("AMP5460",
        "FLAC needs your approval first: listen to the result before (WAV) and after (FLAC) and approve it. The song or one of its files changed "
        + "since the last listening test if you did that already.");

    /// <summary>Whether the audio is something FLAC can hold: integer PCM of 16 or 24 bits.</summary>
    public static bool Supports(string wav)
    {
        (int format, int bits) = Format(wav);
        return format == 1 && bits is 16 or 24;
    }

    private static (int Format, int Bits) Format(string wav)
    {
        using FileStream f = new(wav, FileMode.Open, FileAccess.Read, FileShare.Read);
        byte[] head = new byte[64];
        int n = f.Read(head, 0, head.Length);
        return n >= 36 ? (head[20] | (head[21] << 8), BitConverter.ToInt16(head, 34)) : (0, 0);
    }

    /// <summary>The SHA-256 of the samples only (the data chunk), so a different header does not count as different audio.</summary>
    public static string DataSha(string wav)
    {
        using FileStream f = new(wav, FileMode.Open, FileAccess.Read, FileShare.Read);
        byte[] id = new byte[8];
        f.Seek(12, SeekOrigin.Begin);
        while (f.Read(id, 0, 8) == 8)
        {
            long size = BitConverter.ToUInt32(id, 4);
            if (id[0] == 'd' && id[1] == 'a' && id[2] == 't' && id[3] == 'a')
            {
                using SHA256 sha = SHA256.Create();
                byte[] buffer = new byte[1 << 20];
                long left = size;
                while (left > 0)
                {
                    int got = f.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
                    if (got <= 0)
                    {
                        break;
                    }

                    sha.TransformBlock(buffer, 0, got, null, 0);
                    left -= got;
                }

                sha.TransformFinalBlock([], 0, 0);
                return Convert.ToHexStringLower(sha.Hash!);
            }

            f.Seek(size + (size & 1), SeekOrigin.Current);
        }

        return string.Empty;
    }

    /// <summary>Checks that ffmpeg can be started.</summary>
    public static Task EnsureAvailableAsync(CancellationToken ct) => RunAsync(["-hide_banner", "-version"], ct);

    // the version of ffmpeg: another one may write another file
    private static async Task<string> EncoderAsync(CancellationToken ct) => (await RunAsync(["-hide_banner", "-version"], ct).ConfigureAwait(false)).Split('\n')[0].Trim();

    /// <summary>Encodes a WAV to FLAC.</summary>
    public static Task EncodeAsync(string wav, string flac, CancellationToken ct) => RunAsync(
        [
            "-v", "error", "-y",
            "-protocol_whitelist", "file", "-i", wav,
            "-map_metadata", "-1", "-fflags", "+bitexact", "-c:a", "flac", "-compression_level", "8", flac,
        ], ct);

    /// <summary>Decodes a FLAC that this program just made back to a WAV with the bit depth of the original.</summary>
    public static Task DecodeAsync(string flac, string wav, int bits, CancellationToken ct) => DecodeAsync(flac, wav, bits, [], ct);

    /// <summary>Decodes a FLAC of a package, which can come from anyone, to no more than <see cref="PackedAudio.MostBytes"/> of WAV.</summary>
    /// <param name="flac">The FLAC file.</param>
    /// <param name="wav">The WAV file that is written.</param>
    /// <param name="bits">The bit depth.</param>
    /// <param name="name">The name of the sound, for a message.</param>
    /// <param name="ct">Stops it.</param>
    /// <returns>The task.</returns>
    /// <exception cref="AmpleException">AMP5461: it cannot be decoded, or unpacks to more.</exception>
    public static async Task DecodeFromPackageAsync(string flac, string wav, int bits, string name, CancellationToken ct)
    {
        long packed = new FileInfo(flac).Length, most = PackedAudio.MostBytes(packed);
        await DecodeAsync(flac, wav, bits, ["-fs", most.ToString(System.Globalization.CultureInfo.InvariantCulture)], ct).ConfigureAwait(false);
        if (new FileInfo(wav).Length >= most) throw new AmpleException("AMP5461", PackedAudio.TooMuch(name, packed));
    }

    private static Task<string> DecodeAsync(string flac, string wav, int bits, string[] limit, CancellationToken ct) => RunAsync(
        [
            "-v", "error", "-y",
            "-protocol_whitelist", "file", "-i", flac,
            "-map_metadata", "-1", "-fflags", "+bitexact", "-c:a", bits == 24 ? "pcm_s24le" : "pcm_s16le", .. limit, "-f", "wav", wav,
        ], ct);

    /// <summary>The bit depth of a WAV.</summary>
    public static int BitsOf(string wav) => Format(wav).Bits;

    private static async Task<string> RunAsync(string[] arguments, CancellationToken ct)
    {
        // the one runner (#2542): a cancel or a run past the limit kills ffmpeg with its children
        const string Missing = "FLAC needs ffmpeg. Install ffmpeg or set AMPLE_FFMPEG to its executable path.";
        (int exit, string output, string error) = await Ffmpeg.RunAsync(Exe, arguments, Ffmpeg.Limit, "AMP5461", Missing, null, ct).ConfigureAwait(false);
        if (exit != 0)
        {
            throw new AmpleException("AMP5461", "ffmpeg could not convert the audio: " + error.Trim().Split('\n').FirstOrDefault());
        }

        return output;
    }

    /// <summary>
    /// Makes the listening test: every audio input goes through FLAC and back, and the final result is built with the originals ("before") and with what came back ("after").
    /// When every file came back byte for byte the same there is nothing to hear and "after" is "before".
    /// </summary>
    /// <param name="s">The project.</param>
    /// <param name="p">The export.</param>
    /// <param name="asked">The turn of <see cref="Ask"/>. A project has one test: the one that was asked last of those that are ready.</param>
    /// <param name="ct">Stops it.</param>
    /// <returns>The test.</returns>
    /// <exception cref="AmpleException">AMP5460: a test that was asked later is ready, or the project closed.</exception>
    public static async Task<FlacPreview> PreviewAsync(ITxProject s, TxPrepared p, long asked, CancellationToken ct)
    {
        FlacPreview test = new() { Key = await KeyOfAsync(s, p, ct).ConfigureAwait(false), Root = s.Root, Asked = asked, Made = s.Clock.UtcNow };
        lock (Previews) TakeTurn(s.Root, asked);   // the one before is over
        test.Folder = Path.Combine(s.Root, ProjectLayout.AmpleFolder, "tmp", "flac-" + test.Id);
        Directory.CreateDirectory(test.Folder);
        try
        {
            await FillAsync(s, p, test, ct).ConfigureAwait(false);
            if (Made.Value is { } made) await made().ConfigureAwait(false);
            lock (Previews)
            {
                TakeTurn(s.Root, asked);
                Previews[test.Id] = test;
            }

            return test;
        }
        catch
        {
            Drop(test);
            throw;
        }
    }

    private static async Task FillAsync(ITxProject s, TxPrepared p, FlacPreview test, CancellationToken ct)
    {
        string decoded = Path.Combine(test.Folder, "decoded");
        Directory.CreateDirectory(decoded);
        Dictionary<string, string> original = new(StringComparer.Ordinal);
        Dictionary<string, string> back = new(StringComparer.Ordinal);
        foreach (TxDerivedAsset a in p.DerivedAssets)
        {
            FlacStem stem = new() { File = a.File, WavSha256 = a.Sha256, WavSize = new FileInfo(a.TempFile).Length, Supported = Supports(a.TempFile) };
            original[a.File] = a.TempFile;
            if (!stem.Supported)
            {
                back[a.File] = a.TempFile;
                test.Stems.Add(stem);
                continue;
            }

            string name = Path.GetFileNameWithoutExtension(a.File);
            stem.FlacFile = Path.Combine(test.Folder, name + ".flac");
            string wav = Path.Combine(decoded, name + ".wav");
            await EncodeAsync(a.TempFile, stem.FlacFile, ct).ConfigureAwait(false);
            await DecodeAsync(stem.FlacFile, wav, BitsOf(a.TempFile), ct).ConfigureAwait(false);
            stem.FlacSize = new FileInfo(stem.FlacFile).Length;
            stem.FlacSha256 = TxFiles.Sha(stem.FlacFile);
            stem.IdenticalFile = TxFiles.Sha(a.TempFile) == TxFiles.Sha(wav);
            stem.IdenticalSamples = stem.IdenticalFile || DataSha(a.TempFile) == DataSha(wav);
            back[a.File] = wav;
            test.Stems.Add(stem);
        }

        test.Before = await s.BuildStagedMasterAsync(Path.Combine(test.Folder, "before"), p.Request.Path, p.SongText, original, Path.Combine(test.Folder, "before.wav"), ct).ConfigureAwait(false);
        if (test.Stems.All(x => !x.Supported || x.IdenticalFile))
        {
            test.After = test.Before;
            test.MastersIdentical = true;
        }
        else
        {
            test.After = await s.BuildStagedMasterAsync(Path.Combine(test.Folder, "after"), p.Request.Path, p.SongText, back, Path.Combine(test.Folder, "after.wav"), ct).ConfigureAwait(false);
            test.MastersIdentical = TxFiles.Sha(test.Before) == TxFiles.Sha(test.After);
        }
    }

    /// <summary>Marks a test as listened to and approved.</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <returns>The test.</returns>
    public static FlacPreview Approve(ITxProject s, string id)
    {
        FlacPreview test = Get(s, id);
        test.Approved = true;
        return test;
    }
}
