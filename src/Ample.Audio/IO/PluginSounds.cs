using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Audio.Engine;

// This file is in the IO folder on purpose: it reads and names files of the project, and only the infrastructure folders do that (BlackBoxTests).

/// <summary>What a package says of one sound of a plugin block, checked.</summary>
/// <param name="Key">What the sound depends on.</param>
/// <param name="Role">The output.</param>
/// <param name="PrintName">The name the toolprint is stored under.</param>
/// <param name="Print">What the sound was made with.</param>
public sealed record PluginSoundEntry(string Key, string Role, string PrintName, StoredToolprint Print);

/// <summary>
/// The sounds of plugin blocks that came with a package, in <c>.ample/plugin-sounds</c>. A take belongs to the project it was made in; a sound here belongs to what the block is
/// told (its lines, its input, its place in the song), so a build on a computer without the plugin finds it, and a block that was changed does not.
/// </summary>
public static class PluginSounds
{
    /// <summary>The folder in the private folder of a project.</summary>
    public const string Folder = "plugin-sounds";

    private const long MaxPrint = 64 * 1024;

    /// <summary>What a render depends on without the plugin, or null when a sound of it cannot be carried.</summary>
    /// <param name="request">The render.</param>
    /// <returns>64 hex characters.</returns>
    public static string? KeyOf(RenderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.PerformanceEvents is { Count: > 0 }) return null;   // the curves of a module are in no file
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(string text) => AddBytes(Encoding.UTF8.GetBytes(text));
        void AddBytes(ReadOnlySpan<byte> bytes)
        {
            hash.AppendData(BitConverter.GetBytes(bytes.Length));
            hash.AppendData(bytes);
        }

        Add("ample-plugin-sound/1");
        Add(request.Block.Type);
        void Lines(IReadOnlyList<Ample.Language.Parameter> lines, IReadOnlyList<Ample.Language.SectionNode> sections)
        {
            Add(FormattableString.Invariant($"{lines.Count},{sections.Count}"));
            foreach (Ample.Language.Parameter p in lines)
            {
                Add(p.Name);
                Add(p.Value.Trim());
            }

            foreach (Ample.Language.SectionNode s in sections)
            {
                Add(s.Path);
                Lines(s.Parameters, s.Sections);
            }
        }

        Lines(request.Block.Parameters, request.Block.Sections);

        Add(FormattableString.Invariant($"{request.SampleRate},{request.BarCount},{request.SongOrigin},{FloatTake.Makes(request.Block.Type, false, request.FloatMode)}"));
        if (request.Span is { } span)
        {
            // the clock of a song with more tempos: where every sixteenth part of a bar falls
            for (int bar = 1; bar <= span.Bars; bar++)
            {
                long start = span.Clock.BarStart(bar), next = span.Clock.BarStart(bar + 1);
                for (int part = 0; part < 16; part++) Add(span.Clock.QuartersAt(start + ((next - start) * part / 16)).ToString("R", CultureInfo.InvariantCulture));
                Add(start.ToString(CultureInfo.InvariantCulture));
            }
        }
        else
        {
            Add(FormattableString.Invariant($"{request.SamplesPerBar},{request.BeatsPerBar:R},{request.FirstBar}"));
        }

        foreach ((string port, byte[] data) in request.Inputs.OrderBy(i => i.Key, StringComparer.Ordinal))
        {
            Add(port);
            AddBytes(data);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>Notes with the first output of a render what it depends on, and the hash of every sound, so an export can tell that a take still is what the plugin gave.</summary>
    /// <param name="request">The render.</param>
    /// <param name="outputs">What the plugin gave.</param>
    /// <returns>The same outputs.</returns>
    public static IReadOnlyList<RenderOutput> Noted(RenderRequest request, IReadOnlyList<RenderOutput> outputs)
    {
        ArgumentNullException.ThrowIfNull(outputs);
        if (outputs.Count == 0 || KeyOf(request) is not { } key) return outputs;
        Dictionary<string, string> sounds = outputs.Where(o => IsRole(o.Role)).ToDictionary(o => o.Role, o => "sha256:" + Convert.ToHexStringLower(SHA256.HashData(o.Data)));
        return [outputs[0] with { MetadataJson = JsonSerializer.Serialize(new { pluginSound = new { key, sounds } }) }, .. outputs.Skip(1)];
    }

    /// <summary>Whether a text is a key as <see cref="KeyOf"/> makes it.</summary>
    /// <param name="key">The text.</param>
    /// <returns>True when it is.</returns>
    public static bool IsKey(string? key) => key is { Length: 64 } && key.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    /// <summary>Whether a text is an output of a plugin block that is a sound: <c>audio</c>, <c>out2</c> to <c>out99</c>.</summary>
    /// <param name="role">The text.</param>
    /// <returns>True when it is.</returns>
    public static bool IsRole(string? role) =>
        role == "audio" || (role is { Length: 4 or 5 } && role.StartsWith("out", StringComparison.Ordinal) && role[3] is >= '1' and <= '9' && (role.Length == 4 || char.IsAsciiDigit(role[4])));

    /// <summary>The place of a sound in a project.</summary>
    /// <param name="key">The key.</param>
    /// <param name="role">The output.</param>
    /// <returns>The path from the project folder.</returns>
    /// <exception cref="ArgumentException">One of the two is not what it should be.</exception>
    public static string PathOf(string key, string role) =>
        IsKey(key) && IsRole(role) ? $".ample/{Folder}/{key}.{role}.wav" : throw new ArgumentException("Not the name of a plugin sound.", nameof(key));

    /// <summary>The place of what the sounds of a plugin were made with.</summary>
    /// <param name="plugin">The name as <see cref="Ample.Language.Vst3Host.PrintName"/> gives it.</param>
    /// <returns>The path from the project folder.</returns>
    /// <exception cref="ArgumentException">It is no name of a plugin.</exception>
    public static string PrintPathOf(string plugin) =>
        PluginToolprints.IsName(plugin) ? $".ample/{Folder}/{plugin}.json" : throw new ArgumentException("Not the name of a plugin.", nameof(plugin));

    /// <summary>Whether a path from the project folder is exactly one that <see cref="PathOf"/> or <see cref="PrintPathOf"/> makes.</summary>
    /// <param name="place">The path.</param>
    /// <returns>True when it is.</returns>
    public static bool IsPlace(string place)
    {
        ArgumentNullException.ThrowIfNull(place);
        const string Start = ".ample/" + Folder + "/";
        if (!place.StartsWith(Start, StringComparison.Ordinal)) return false;
        string name = place[Start.Length..];
        if (name.EndsWith(".json", StringComparison.Ordinal)) return PluginToolprints.IsName(name[..^5]);
        return name.EndsWith(".wav", StringComparison.Ordinal) && name.Length > 69 && name[64] == '.' && IsKey(name[..64]) && IsRole(name[65..^4]);
    }

    /// <summary>
    /// Reads what a package says of a plugin sound: the one check for the import and for a player. Anyone can make a package, and the words go into places, plans and sentences.
    /// </summary>
    /// <param name="info">The facts of the entry.</param>
    /// <returns>The facts, or null when it is no plugin sound as AMPLE writes one.</returns>
    public static PluginSoundEntry? Entry(JsonObject? info)
    {
        try
        {
            if (info is null || Word("key") is not { } key || Word("output") is not { } role || Word("printName") is not { } name) return null;
            if (!IsKey(key) || !IsRole(role) || !PluginToolprints.IsName(name) || info["print"]?.Deserialize<StoredToolprint>() is not { } print) return null;
            if (print.Toolprint is not { Length: > 0 and <= (int)MaxPrint } || !PluginToolprints.IsName(print.Plugin)) return null;
            if (print.RendererId != "plugin." + print.Plugin || !PluginVersions.IsVersion(print.Version ?? string.Empty)) return null;
            if (name != print.Plugin && name != Vst3Host.PrintName(print.Plugin, legacy: false)) return null;
            using JsonDocument toolprint = JsonDocument.Parse(print.Toolprint);
            if (toolprint.RootElement.ValueKind != JsonValueKind.Object) return null;
            return new(key, role, name, print with { Determinism = "unverified", Name = Plain(print.Name), VersionText = Plain(print.VersionText) });
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            return null;
        }

        string? Word(string field) => info[field] is JsonValue value && value.TryGetValue(out string? text) ? text : null;
    }

    private static string Plain(string? text) => new([.. (text ?? string.Empty).Where(c => !char.IsControl(c)).Take(100)]);

    /// <summary>What the sounds of a plugin were made with.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="plugin">The name of the plugin.</param>
    /// <returns>The toolprint, or null when no sound of it came with a package.</returns>
    public static StoredToolprint? Print(string projectRoot, string plugin)
    {
        if (string.IsNullOrEmpty(projectRoot) || !PluginToolprints.IsName(plugin)) return null;
        try
        {
            string file = Path.Combine(projectRoot, ".ample", Folder, plugin + ".json");
            return File.Exists(file) && new FileInfo(file).Length <= MaxPrint ? JsonSerializer.Deserialize<StoredToolprint>(File.ReadAllText(file)) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The sounds for a render, when they came with a package.</summary>
    /// <param name="request">The render.</param>
    /// <returns>The outputs, or null.</returns>
    public static IReadOnlyList<RenderOutput>? Find(RenderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        string folder = Path.Combine(request.ProjectRoot, ".ample", Folder);
        if (request.ProjectRoot.Length == 0 || !Directory.Exists(folder) || KeyOf(request) is not { } key || !File.Exists(Path.Combine(folder, key + ".audio.wav"))) return null;
        List<RenderOutput> outputs = [];
        for (int bus = 1; bus < 100; bus++)
        {
            string role = bus == 1 ? "audio" : "out" + bus.ToString(CultureInfo.InvariantCulture), file = Path.Combine(folder, key + "." + role + ".wav");
            if (!File.Exists(file)) continue;
            if (SoundOf(file, request) is not { } sound) return null;
            outputs.Add(new RenderOutput(role, sound));
        }

        return Noted(request, outputs);
    }

    // the file came from somebody else: only a sound of this rate and exactly this length is one of the block
    private static byte[]? SoundOf(string file, RenderRequest request)
    {
        const int Header = 44, Most = 8;   // two channels of 4 bytes
        long frames = request.Span is { } span ? span.Frames : (long)request.BarCount * request.SamplesPerBar;
        if (new FileInfo(file).Length > (frames * Most) + 4096) return null;
        byte[] bytes = File.ReadAllBytes(file);
        try
        {
            if (Wav.SampleRate(bytes) != request.SampleRate || Wav.Frames(bytes) != frames) return null;
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
        {
            return null;
        }

        if (!FloatTake.Is(bytes)) return bytes;
        for (int at = Header; at + 4 <= bytes.Length; at += 4)
        {
            if (!float.IsFinite(BitConverter.ToSingle(bytes, at))) return null;
        }

        return bytes;
    }
}
