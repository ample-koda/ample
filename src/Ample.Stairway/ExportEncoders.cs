using System.IO;
using Ample.Core.Abstractions;
using NAudio.Lame;
using NAudio.MediaFoundation;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Ample.Stairway;

/// <summary>The programs that can write an MP3.</summary>
public enum Mp3Engine
{
    /// <summary>LAME, through NAudio.Lame and the libmp3lame dll that ships next to the Studio (LGPL, dynamic link, replaceable).</summary>
    Lame,

    /// <summary>The MP3 encoder of Windows (Media Foundation): constant bit rate only, 44.1 or 48 kHz only.</summary>
    MediaFoundation,

    /// <summary>ffmpeg from the PATH (its libmp3lame).</summary>
    Ffmpeg,
}

/// <summary>Whether an engine can be used now, and when not why (shown next to the greyed engine).</summary>
/// <param name="Engine">The engine.</param>
/// <param name="Available">Whether it can be used.</param>
/// <param name="Why">The reason when it cannot, else empty.</param>
public sealed record EngineStatus(Mp3Engine Engine, bool Available, string Why);

/// <summary>What each engine offers, which engines are there, and the default order. The probes are given, so the rules are testable without the machine.</summary>
public static class ExportEngines
{
    /// <summary>The engines in the order of the default: the first available one is chosen when nothing was chosen before.</summary>
    public static readonly Mp3Engine[] Order = [Mp3Engine.Lame, Mp3Engine.MediaFoundation, Mp3Engine.Ffmpeg];

    /// <summary>The name of an engine for the window.</summary>
    /// <param name="engine">The engine.</param>
    /// <returns>The name.</returns>
    public static string NameOf(Mp3Engine engine) => engine switch { Mp3Engine.MediaFoundation => "Windows Media Foundation", Mp3Engine.Ffmpeg => "ffmpeg", _ => "LAME" };

    /// <summary>The bit rate modes an engine can write: cbr, vbr, abr.</summary>
    /// <param name="engine">The engine.</param>
    /// <returns>The modes.</returns>
    public static IReadOnlyList<string> ModesOf(Mp3Engine engine) => engine == Mp3Engine.MediaFoundation ? ["cbr"] : ["cbr", "vbr", "abr"];

    /// <summary>The sample rates an engine can write (0 is the rate of the song).</summary>
    /// <param name="engine">The engine.</param>
    /// <returns>The rates.</returns>
    public static IReadOnlyList<int> RatesOf(Mp3Engine engine) => engine == Mp3Engine.MediaFoundation ? [0, 44100, 48000] : ExportOptions.Rates;

    /// <summary>Gives the state of every engine.</summary>
    /// <param name="lameDll">Whether the LAME dll is next to the Studio.</param>
    /// <param name="mediaFoundation">Whether Windows can encode MP3.</param>
    /// <param name="ffmpegPath">The path of ffmpeg, or null when it is not on the PATH.</param>
    /// <returns>One status per engine, in the default order.</returns>
    public static IReadOnlyList<EngineStatus> Statuses(bool lameDll, bool mediaFoundation, string? ffmpegPath) =>
    [
        new(Mp3Engine.Lame, lameDll, lameDll ? string.Empty : "the LAME library (libmp3lame) is not next to the Studio"),
        new(Mp3Engine.MediaFoundation, mediaFoundation, mediaFoundation ? string.Empty : "this Windows has no MP3 encoder"),
        new(Mp3Engine.Ffmpeg, ffmpegPath is not null, ffmpegPath is not null ? string.Empty : "ffmpeg was not found on the PATH"),
    ];

    /// <summary>The engine that is used: the remembered one when it is there, else the first available one in the default order, else null.</summary>
    /// <param name="statuses">The states.</param>
    /// <param name="remembered">The engine of the last export, or null.</param>
    /// <returns>The engine, or null when none is available.</returns>
    public static Mp3Engine? Choose(IReadOnlyList<EngineStatus> statuses, Mp3Engine? remembered)
    {
        if (remembered is { } r && statuses.Any(s => s.Engine == r && s.Available)) return r;
        return Order.Cast<Mp3Engine?>().FirstOrDefault(e => statuses.Any(s => s.Engine == e && s.Available));
    }

    /// <summary>Whether FLAC can be written (it needs ffmpeg for now).</summary>
    /// <param name="ffmpegPath">The path of ffmpeg, or null.</param>
    /// <returns>Whether it can.</returns>
    public static bool FlacAvailable(string? ffmpegPath) => ffmpegPath is not null;

    /// <summary>The note that goes with a greyed FLAC.</summary>
    public const string FlacNote = "FLAC needs ffmpeg, which was not found on the PATH.";

    private static IReadOnlyList<EngineStatus>? now;

    /// <summary>The states on this machine (looked at once; the Studio is not restarted to see a new ffmpeg, but a new window of the export asks again with <paramref name="fresh"/>).</summary>
    /// <param name="fresh">Look again.</param>
    /// <returns>The states.</returns>
    public static IReadOnlyList<EngineStatus> Here(bool fresh = false)
    {
        if (!fresh && now is not null) return now;
        string dll = Path.Combine(AppContext.BaseDirectory, Environment.Is64BitProcess ? "libmp3lame.64.dll" : "libmp3lame.32.dll");   // security-ok: next to the program, never a project
        return now = Statuses(File.Exists(dll), MediaFoundationHasMp3(), SongExport.FindFfmpeg());
    }

    private static bool MediaFoundationHasMp3()
    {
        try
        {
            MediaFoundationApi.Startup();
            return MediaFoundationEncoder.SelectMediaType(AudioSubtypes.MFAudioFormat_MP3, new WaveFormat(44100, 16, 2), 0) is not null;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or DllNotFoundException or InvalidOperationException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>Writes an MP3 with LAME or Media Foundation from the WAV of the build.</summary>
    /// <param name="engine">Lame or MediaFoundation.</param>
    /// <param name="wavPath">The WAV of the build.</param>
    /// <param name="output">The file to write.</param>
    /// <param name="options">The options.</param>
    /// <param name="progress">Gets 0 to 1 of this step.</param>
    /// <param name="cancellationToken">Stops the encode.</param>
    public static void EncodeNative(Mp3Engine engine, string wavPath, string output, ExportFormatOptions options, Action<double> progress, CancellationToken cancellationToken)
    {
        using WaveFileReader reader = new(wavPath);
        ISampleProvider samples = reader.ToSampleProvider();
        if (options.SampleRate > 0 && options.SampleRate != reader.WaveFormat.SampleRate) samples = new WdlResamplingSampleProvider(samples, options.SampleRate);
        IWaveProvider source = new Watched(new SampleToWaveProvider16(samples), reader, progress, cancellationToken);
        if (engine == Mp3Engine.MediaFoundation)
        {
            MediaFoundationEncoder.EncodeToMp3(source, output, options.Kbps * 1000);
            return;
        }

        LameMP3FileWriter writer = options.Mode switch
        {
            "vbr" => new LameMP3FileWriter(output, source.WaveFormat, (LAMEPreset)Enum.Parse(typeof(LAMEPreset),
                "VBR_" + Math.Clamp(options.VbrQuality, 0, 9).ToString("00", System.Globalization.CultureInfo.InvariantCulture))),
            "abr" => new LameMP3FileWriter(output, source.WaveFormat, (LAMEPreset)Enum.Parse(typeof(LAMEPreset), "ABR_" + options.Kbps.ToString(System.Globalization.CultureInfo.InvariantCulture))),
            _ => new LameMP3FileWriter(output, source.WaveFormat, options.Kbps),
        };
        using (writer)
        {
            byte[] buffer = new byte[16384];
            int read;
            while ((read = source.Read(buffer, 0, buffer.Length)) > 0) writer.Write(buffer, 0, read);
        }
    }

    // reads the audio and, at every read, reports how far the source is and stops when asked (the encoders themselves cannot be stopped)
    private sealed class Watched(IWaveProvider inner, WaveFileReader reader, Action<double> progress, CancellationToken token) : IWaveProvider
    {
        public WaveFormat WaveFormat => inner.WaveFormat;

        public int Read(byte[] buffer, int offset, int count)
        {
            token.ThrowIfCancellationRequested();
            progress(reader.Length > 0 ? (double)reader.Position / reader.Length : 0);
            return inner.Read(buffer, offset, count);
        }
    }

    /// <summary>The ffmpeg arguments of the MP3 part for a mode (CBR, VBR quality, ABR).</summary>
    /// <param name="options">The options.</param>
    /// <returns>The arguments.</returns>
    public static IReadOnlyList<string> FfmpegMp3Rate(ExportFormatOptions options)
    {
        string kbps = options.Kbps.ToString(System.Globalization.CultureInfo.InvariantCulture) + "k";
        return options.Mode switch
        {
            "vbr" => ["-q:a", Math.Clamp(options.VbrQuality, 0, 9).ToString(System.Globalization.CultureInfo.InvariantCulture)],
            "abr" => ["-abr", "1", "-b:a", kbps],
            _ => ["-b:a", kbps],
        };
    }
}
