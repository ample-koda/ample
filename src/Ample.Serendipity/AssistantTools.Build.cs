using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Storage.Takes;

namespace Ample.Serendipity;

/// <summary>
/// <c>ample_build</c> (todo R1, the web's build and listen): builds a song of the copy in a temporary project of its own and says how its master measures. The tool runs
/// outside Codex's sandbox, so it builds with the built-in renderers only (no plugins, no remote engine: a block that needs one fails with its reason), never in the
/// real project, and takes no link from the copy or the project. The audio files the copy leaves out are taken from the real project, read only and capped.
/// </summary>
public sealed partial class AssistantTools
{
    /// <summary>The most files a build is staged with.</summary>
    public const int MaxStagedFiles = 4000;

    /// <summary>The most bytes a build is staged with.</summary>
    public const long MaxStagedBytes = 1024L * 1024 * 1024;

    private static readonly HashSet<string> AssetExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".wav", ".mp3", ".flac", ".ogg", ".aif", ".aiff", ".sf2", ".sfz", ".mid", ".midi", ".mod", ".nst", ".m15", ".stk", ".wow", ".s3m", ".xm", ".it", ".mptm",
    };

    private static JsonObject BuildTool() => Editing(Tool(
        "ample_build",
        "Build a song, or one block, and measure it: length, loudness (LUFS), peaks, brightness, likely key and tempo. You cannot hear, so use this to check your change."
            + " It can take a while; call it once after your edits.",
        ("path", "string", "The song, relative to the project, for example song.amplet.", true),
        ("block", "string", "Only this block, to hear one part by itself. Leave out for the master.", false)));

    private static JsonObject PresentTool() => Editing(Tool(
        "ample_present",
        "Let the person HEAR a song of your copy, or one block of it: they get a play button with your label. Use it once for what you made, and once per variant.",
        ("path", "string", "The song, relative to the project.", true),
        ("block", "string", "Only this block. Leave out for the whole song.", false),
        ("label", "string", "A short name the person sees.", false)));

    private string Present(string path, string block, string label)
    {
        byte[]? sound = null;
        string measured = Build(path, block, wav => sound = wav);
        if (sound is null) return measured;
        int number = AssistantClips.Add(Path.GetDirectoryName(root)!, label.Length > 0 ? label : block.Length > 0 ? block : path, sound);
        return number == 0 ? "There are too many presented sounds already." : "The person can now play it (sound " + number + ").\n" + measured;
    }

    private string Build(string path, string block, Action<byte[]>? heard = null)
    {
        (_, string text) = Song(path);
        string stage = Path.Combine(Path.GetDirectoryName(root)!, "listen-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Stage(stage, text);
            // on the thread pool: the caller waits, and no UI context is involved
            return Task.Run(() => BuildStagedAsync(stage, path, text, block, heard)).GetAwaiter().GetResult();
        }
        finally
        {
            try
            {
                if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);   // our own new folder; only plain files were put in it
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // still held by a program: it goes with the task's work folder
            }
        }
    }

    private async Task<string> BuildStagedAsync(string stage, string path, string text, string block, Action<byte[]>? heard)
    {
        using StudioSession session = await StudioSession.OpenAsync(stage, ampleRoot).ConfigureAwait(false);
        string song = ProjectPath.Resolve(new PhysicalFileSystem(), stage, path);
        if (block.Length > 0)
        {
            (WaveSource? sound, string message) = await session.BuildBlockAsync(song, text, block).ConfigureAwait(false);
            if (sound is null) return message;
            Stream data = Takebank.Open(new PhysicalFileSystem(), new SystemClock(), stage).OpenData(sound.DataId);
            await using (data.ConfigureAwait(false))
            {
                return message + "\n" + await MeasuredAsync(block, data, heard).ConfigureAwait(false);
            }
        }

        BuildOutcome outcome = await session.BuildAsync(song, text).ConfigureAwait(false);
        if (outcome.Audio is not { } audio) return outcome.Message;
        await using (audio.ConfigureAwait(false))
        {
            return outcome.Message + "\n" + await MeasuredAsync("Master", audio, heard).ConfigureAwait(false);
        }
    }

    private static async Task<string> MeasuredAsync(string what, Stream audio, Action<byte[]>? heard)
    {
        using MemoryStream bytes = new();
        await audio.CopyToAsync(bytes).ConfigureAwait(false);
        byte[] wav = bytes.ToArray();
        heard?.Invoke(wav);
        MasterMeasure measure = MasterMeasure.Measure(wav);
        double seconds = wav.Length > 44 ? (wav.Length - 44) / (double)Math.Max(1, BitConverter.ToInt32(wav, 28)) : 0;
        string peak = double.IsFinite(measure.PeakDb) ? measure.PeakDb.ToString("0.0", CultureInfo.InvariantCulture) + " dBFS" : "silent";
        string analysis = Ample.Audio.Engine.AudioAnalyzer.Analyze(Ample.Audio.Engine.SampleSet.ReadWav(wav, 44100), 44100).ToJsonString();
        return $"{what}: {seconds.ToString("0.0", CultureInfo.InvariantCulture)} s, {measure.LufsText}, sample peak {peak}, {measure.TruePeakText}."
            + "\nAnalysis: " + analysis;
    }

    // the temporary project: the text files of the copy, then the audio files of the real project that the copy does not hold
    private void Stage(string stage, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Directory.CreateDirectory(stage);
        int files = 0;
        long bytes = 0;
        Take(root, all: true);
        if (assetRoot is not null) Take(assetRoot, all: false);

        void Take(string from, bool all)
        {
            Stack<string> folders = new();
            folders.Push(from);
            while (folders.Count > 0)
            {
                foreach (FileSystemInfo entry in new DirectoryInfo(folders.Pop()).EnumerateFileSystemInfos())
                {
                    if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;   // never through a link
                    string relative = Path.GetRelativePath(from, entry.FullName).Replace('\\', '/');
                    if (ProjectPath.IsPrivate(relative) || entry.Name is ".git" or "bin" or "obj" or "node_modules" or ".vs") continue;
                    if (entry is DirectoryInfo)
                    {
                        folders.Push(entry.FullName);
                        continue;
                    }

                    if (entry is not FileInfo file || (!all && !AssetExtensions.Contains(file.Extension))) continue;
                    string target = Path.Combine(stage, relative.Replace('/', Path.DirectorySeparatorChar));
                    if (File.Exists(target)) continue;
                    if (++files > MaxStagedFiles || (bytes += file.Length) > MaxStagedBytes) throw new ArgumentException("The project is too big to build in a temporary copy.");
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(file.FullName, target);
                }
            }
        }
    }
}
