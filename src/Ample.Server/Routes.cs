using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Audio.Midi;
using Ample.Core.Abstractions;
using Ample.Engine.Control;
using Ample.Engine.Engine;
using Ample.Engine.Hum;
using Ample.Language;
using Ample.Plugins;
using Ample.Plugins.Analysis;
using Ample.Storage.BlackBox;
using Ample.Storage.Projects;
using Ample.Storage.Takes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Ample.Server;

/// <summary>All API routes. Every route is recorded in <see cref="Catalog"/>, which is the source of the OpenAPI document. A change of a file is journaled (a command);
/// a change of a song's working copy is journaled when it is saved; the dangerous acts are two-step. The flag of a route follows its method (RouteContractTests).</summary>
public static class Routes
{
    // #2543: one upload at a time per file; a gate lives only while someone holds or waits for it
    internal static readonly KeyedGates UploadGates = new();
    private static readonly ConcurrentDictionary<string, object> ProjectPreviewCache = new(StringComparer.Ordinal);
    private static readonly ConcurrentQueue<string> ProjectPreviewCacheOrder = new();
    internal static readonly string[] UploadExtensions =
        [".wav", ".mp3", ".flac", ".ogg", ".m4a", ".mid", ".midi", ".lyr", ".lrc", ".srt", ".txt", ".json", ".amplet", ".module", ".amplec",
            .. Parser.TrackerExtensions, ".sbi", ".s3i", ".scl", ".sf2", ".sf3", ".sfz", ".pdf", ".png", ".jpg", ".jpeg", ".webp"];
    /// <summary>The value of a file parameter as it is written in the song: a path with a space or another character that cannot stand bare is put in double quotes (with \" and \ escaped), so it stays one value.</summary>
    // a baked import-amplet block gets its recipe, an unbaked one loses it (plan 4.7): only after an edit that can change the bake flag
    internal static string AfterBake(ProjectSession s, JsonElement op, string text) =>
        Str(op, "type") is "addFlag" or "removeFlag" or "setFreeze" ? ImportAmpletRecipes.Stamp(text, s.Root, s.Spec) : text;

    /// <summary>One graph edit of the document route, as an edit of the text. Shared by the single edit and by the atomic list of edits.</summary>
    internal static EditResult RunDocEdit(ProjectSession s, AmpleDocument parsed, JsonElement b, JsonElement op)
    {
        if (s.PreviewBuilds.TryGetValue(Str(b, "path"), out bool previewBuild) && previewBuild && (Str(op, "type") == "setFreeze" || (Str(op, "type") == "addFlag" && Str(op, "flag") == "lock") || Str(op, "type") == "bakeCallSite" || Str(op, "type") == "bakeDynamicHelpers"))
        {
            return new EditResult([], "The last build of this song used unsaved text or left out blocks with errors, so its takes are preview takes: save and fix, build again, then freeze or lock.");
        }

        return Str(op, "type") switch
        {
            "setParameter" => Edits.SetParameter(parsed, Str(op, "block"), Str(op, "name"), FileParameterValue(s, parsed, Str(op, "block"), Str(op, "name"), Str(op, "value"))),
            "bakeCallSite" => Edits.BakeCallSite(parsed, op.GetProperty("line").GetInt32(), op.GetProperty("col").GetInt32(), s.LastBuildAt.TryGetValue(Str(b, "path"), out DateTime callAt) ? callAt : parsed.ParsedAt),
            "bakeDynamicHelpers" => Edits.BakeDynamicHelpers(parsed, s.LastBuildAt.TryGetValue(Str(b, "path"), out DateTime builtAt) ? builtAt : parsed.ParsedAt, op.TryGetProperty("block", out JsonElement bakeBlock) && bakeBlock.ValueKind == JsonValueKind.String ? bakeBlock.GetString() : null),
            "setPropertyValue" => Edits.SetPropertyValue(parsed, Str(op, "block"), Str(op, "name"), op.TryGetProperty("value", out JsonElement pv) && pv.ValueKind == JsonValueKind.String ? pv.GetString()! : string.Empty, Str(op, "mode")),
            "removeParameter" => Edits.RemoveParameter(parsed, Str(op, "block"), Str(op, "name")),
            "setSetting" => Edits.SetSetting(parsed, Str(op, "key"), Str(op, "value")),
            "removeSetting" => Edits.RemoveSetting(parsed, Str(op, "key")),
            "addBlock" => Edits.AddBlock(parsed, s.Spec, Str(op, "blockType"), Str(op, "name"), Opt(op, "version"),
                op.TryGetProperty("starter", out JsonElement starter) && starter.ValueKind == JsonValueKind.True),
            "removeBlock" => Edits.RemoveBlock(parsed, Str(op, "block")),
            "connect" => Edits.Connect(parsed, s.Spec, Str(op, "from"), Str(op, "output"), Str(op, "to"), Str(op, "input")),
            "disconnect" => Edits.Disconnect(parsed, Str(op, "to"), Str(op, "input")),
            "setConnectionDisabled" => Edits.SetConnectionDisabled(parsed, Str(op, "to"), Str(op, "input"), op.GetProperty("disabled").GetBoolean()),
            "rename" => Edits.RenameBlock(parsed, Str(op, "block"), Str(op, "newName"), s.Spec),
            "addFlag" => Edits.AddFlag(parsed, Str(op, "block"), Str(op, "flag")),
            "setFreeze" => Edits.SetFreeze(parsed, Str(op, "block"), Str(op, "level")),
            "removeFlag" => Edits.RemoveFlag(parsed, Str(op, "block"), Str(op, "flag")),
            "setLayout" => Edits.SetLayout(parsed, Str(op, "block"), op.GetProperty("x").GetInt32(), op.GetProperty("y").GetInt32()),
            "setParts" => Edits.SetParts(parsed, Str(op, "block"), op.GetProperty("parts").EnumerateArray().Select(p => new Part(p.GetProperty("at").GetInt32(), p.GetProperty("length").GetInt32(), p.TryGetProperty("name", out JsonElement pn) ? pn.GetString() ?? string.Empty : string.Empty)).ToArray()),

            "copyBlock" => Edits.CopyBlock(parsed, Str(op, "block"), Str(op, "newName")),
            "insertEffect" => InsertEffectEdit(s, parsed, op),
            "bypassEffect" => BypassEffectEdit(s, parsed, op),
            _ => new EditResult([], "Unknown edit type."),
        };
    }

    private static EditResult InsertEffectEdit(ProjectSession s, AmpleDocument parsed, JsonElement op)
    {
        List<(string Name, string Value)> parameters = [];
        if (op.TryGetProperty("parameters", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
        {
            parameters = [.. list.EnumerateArray().Select(p => (Str(p, "name"), Str(p, "value")))];
        }

        string? text = Edits.InsertEffectAfter(parsed.Text, s.Spec, Str(op, "block"), Str(op, "blockType"), Str(op, "name"), parameters, out string? error);
        return text is null ? new EditResult([], error ?? "The effect could not be put in.") : Edits.ReplaceText(parsed, text);
    }

    private static EditResult BypassEffectEdit(ProjectSession s, AmpleDocument parsed, JsonElement op)
    {
        string? text = Edits.BypassEffect(parsed.Text, s.Spec, Str(op, "block"), out string? error);
        return text is null ? new EditResult([], error ?? "The effect could not be taken out.") : Edits.ReplaceText(parsed, text);
    }

    private static string FileParameterValue(ProjectSession s, AmpleDocument doc, string block, string name, string value)
    {
        string? type = doc.Blocks.FirstOrDefault(b => b.Name == block)?.Type;
        string kind = type is not null && s.Spec.Templates.TryGetValue(type, out TemplateSpec? template) ? template.ParameterSpecs.GetValueOrDefault(name)?.Kind ?? "text" : "text";
        string trimmed = value.Trim();
        if (kind != "file" || trimmed.Length == 0 || trimmed[0] == '"' || trimmed.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '.' or '/' or ':' or '@' or '+' or '-')) return value;
        return "\"" + trimmed.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    internal static string[] VariantFieldNames(JsonElement body, BlockNode block, TemplateSpec template)
    {
        if (body.TryGetProperty("fields", out JsonElement fields) && fields.ValueKind == JsonValueKind.Array)
            return [.. fields.EnumerateArray().Where(value => value.ValueKind == JsonValueKind.String).Select(value => value.GetString()!).Distinct(StringComparer.Ordinal)];
        return [.. VariantFieldPlanner.Fields(block, template).Where(field => field.Kind is "seed" or "renderer-seed").Select(field => field.Name)];
    }

    internal static readonly string[] CompressedAudioExtensions = [".mp3", ".ogg", ".flac", ".m4a"];

    /// <summary>Decodes a compressed audio file (MP3, Ogg, FLAC) to 16-bit PCM WAV with ffmpeg, keeping the sample rate and channels. FLAC is lossless; MP3 and Ogg were lossy already, so the WAV holds exactly what they decode to and nothing is lost on top of that.</summary>
    internal static async Task<byte[]> DecodeToWavAsync(byte[] data, string extension, CancellationToken cancellationToken)
    {
        // an allow-list, not the caller's text: the extension names a file in our own temp folder and nothing else
        extension = extension.ToLowerInvariant();
        if (!CompressedAudioExtensions.Contains(extension, StringComparer.Ordinal))
        {
            throw new AmpleException("AMP5290", "Only mp3, ogg, flac and m4a files are converted to WAV.");
        }

        string root = Path.Combine(Path.GetTempPath(), "ample-decode-" + Guid.NewGuid().ToString("N"));
        string input = Path.Combine(root, "input" + extension);
        string output = Path.Combine(root, "output.wav");
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllBytesAsync(input, data, cancellationToken).ConfigureAwait(false);
            long most = PackedAudio.MostBytes(data.LongLength);
            string limit = most.ToString(System.Globalization.CultureInfo.InvariantCulture);
            // the arguments one by one, no shell and no command line text: the paths are ours (a new temp folder, a fixed file name, an allowed extension)
            string[] arguments =
            [
                "-y", "-hide_banner", "-loglevel", "error", "-protocol_whitelist", "file", "-i", input,
                "-vn", "-map_metadata", "-1", "-fflags", "+bitexact", "-flags:a", "+bitexact", "-c:a", "pcm_s16le", "-fs", limit,
                output,
            ];
            const string Missing = "Converting this file to WAV needs ffmpeg. Install ffmpeg or set AMPLE_FFMPEG to its executable path.";
            (int exit, _, _) = await Ffmpeg.RunAsync(Ffmpeg.Program(), arguments, Ffmpeg.Limit, "AMP5290", Missing, null, cancellationToken).ConfigureAwait(false);
            if (exit != 0 || !File.Exists(output))
            {
                throw new AmpleException("AMP5290", "ffmpeg could not decode this audio file.");
            }

            if (new FileInfo(output).Length >= most) throw new AmpleException("AMP5290", PackedAudio.TooMuch("input" + extension, data.LongLength));
            return await File.ReadAllBytesAsync(output, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    internal static async Task<(byte[] Data, string Encoder)> EncodeMp3Async(Stream wav, CancellationToken cancellationToken)
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-mp3-" + Guid.NewGuid().ToString("N"));
        string input = Path.Combine(root, "input.wav");
        string output = Path.Combine(root, "output.mp3");
        Directory.CreateDirectory(root);
        try
        {
            await using (FileStream file = File.Create(input))
            {
                await wav.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
            }

            // the same program rule, the same runner (a time limit, killed when the request ends) and the arguments one by one as the decoder (#2542)
            string encoder = Ffmpeg.Program();
            const string Missing = "MP3 export needs ffmpeg. Install ffmpeg or set AMPLE_FFMPEG to its executable path.";
            (int versionExit, string versionText, _) = await Ffmpeg.RunAsync(encoder, ["-version"], Ffmpeg.Limit, "AMP5290", Missing, null, cancellationToken).ConfigureAwait(false);
            if (versionExit != 0)
            {
                throw new AmpleException("AMP5290", "ffmpeg could not report its version for MP3 export.");
            }

            string encoderVersion = versionText.Split('\n', 2)[0].TrimEnd('\r') is { Length: > 0 } first ? first : "ffmpeg";
            string[] arguments = ["-y", "-hide_banner", "-loglevel", "error", "-protocol_whitelist", "file", "-i", input, "-codec:a", "libmp3lame", output];
            (int exit, _, string error) = await Ffmpeg.RunAsync(encoder, arguments, Ffmpeg.Limit, "AMP5290", Missing, null, cancellationToken).ConfigureAwait(false);
            if (exit != 0 || !File.Exists(output))
            {
                throw new AmpleException("AMP5290", "ffmpeg could not encode this WAV as MP3" + (string.IsNullOrWhiteSpace(error) ? "." : ". Check the installed encoder."));
            }

            return (await File.ReadAllBytesAsync(output, cancellationToken).ConfigureAwait(false), encoderVersion);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static readonly Lazy<IReadOnlyList<ApiOperation>> Recorded = new(() =>
    {
        List<ApiOperation> list = [];
        Declare((method, path, tag, summary, mutating, _) => list.Add(new ApiOperation(method, path, tag, summary, mutating, path != "/api/ping")), 512L * 1024 * 1024);
        list.AddRange(Lite.LiteApi.Operations);
        return list;
    });

    /// <summary>Gets the operations of the API (available without a running server).</summary>
    public static IReadOnlyList<ApiOperation> Catalog => Recorded.Value;

    internal static void Map(WebApplication app, ProjectSession s, string token, EventBus events, long maxProjectUploadBytes) => Declare((method, path, tag, summary, mutating, handler) =>
    {
        _ = token;
        if (handler is not null)
        {
            app.MapMethods(path, [method], handler);
        }
    }, maxProjectUploadBytes, app, s, events);

    // The address the assistant's tools call back on. A task started through the public site (nginx and the tunnel) must not send its tool calls that way: nginx answers 405 to them.
    // The connection itself knows where this server listens, so use that (a loopback or the server's own address), over plain http.
    internal static string AssistantBase(HttpContext c)
    {
        System.Net.IPAddress? ip = c.Connection.LocalIpAddress;
        int port = c.Connection.LocalPort;
        if (ip is null || port == 0) return $"{c.Request.Scheme}://{c.Request.Host}";
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        string host = ip.Equals(System.Net.IPAddress.Any) || ip.Equals(System.Net.IPAddress.IPv6Any) ? "127.0.0.1" : ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? $"[{ip}]" : ip.ToString();
        return $"http://{host}:{port}";
    }

    internal static JsonElement Obj(JsonElement? e) => e ?? JsonDocument.Parse("{}").RootElement;

    internal static string? Fail(string message, out string? failure)
    {
        failure = message;
        return null;
    }

    internal static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()!
            : throw new AmpleException("AMP5285", $"The field '{name}' is required.");

    internal static string? Opt(JsonElement e, string name) => e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    internal static bool HasProjectLink(PhysicalFileSystem fs, string root, string relative)
    {
        string current = Path.GetFullPath(root);
        foreach (string segment in relative.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            if (fs.GetLinkTarget(current) is not null) return true;
        }

        return false;
    }

    internal static async Task<JsonElement> Body(HttpContext c) => await c.Request.ReadFromJsonAsync<JsonElement>(c.RequestAborted);

    internal static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase), new UInt64AsStringConverter() },
    };
    // #2543: the peaks of a take per number of points; a key may be any take and any of 3,985 point counts, so the cache is emptied when it reaches its cap
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> PeakCache = new();

    internal const int PeakCacheCap = 512;

    internal static int PeakCacheCount => PeakCache.Count;

    internal static object CachedPeaks(string key, Func<string, object> make)
    {
        if (PeakCache.Count >= PeakCacheCap && !PeakCache.ContainsKey(key)) PeakCache.Clear();
        return PeakCache.GetOrAdd(key, make);
    }

    internal static IResult Ok(object value) => Results.Json(value, Web);

    internal static double Num(HttpContext c, string name) =>
        double.TryParse(c.Request.Query[name].ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) ? v : 0;

    internal static HumOptions HumOptionsOf(HttpContext c) => new(
        Num(c, "tempo") > 0 ? Num(c, "tempo") : 120,
        c.Request.Query.ContainsKey("grid") ? Num(c, "grid") : 0.25,
        c.Request.Query["key"].ToString(),
        Math.Max(1, (int)Num(c, "bar")));

    internal static async Task<byte[]> ReadBodyAsync(HttpContext c, int max)
    {
        Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature? limit = c.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
        if (limit is { IsReadOnly: false })
        {
            limit.MaxRequestBodySize = max;
        }

        await using MemoryStream buffer = new();
        byte[] chunk = new byte[81920];
        while (true)
        {
            int read = await c.Request.Body.ReadAsync(chunk, c.RequestAborted);
            if (read == 0)
            {
                break;
            }

            if (buffer.Length + read > max)
            {
                throw new AmpleException("AMP5470", "The recording is too large.");
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), c.RequestAborted);
        }

        return buffer.ToArray();
    }

    /// <summary>One entry of the project listing. <c>IsLink</c> marks a folder or file that is a link (a junction or symbolic link): the panel draws it with a link badge.</summary>
    internal sealed record ProjectTreeItem(string Name, string Path, string Kind, long SizeBytes, DateTimeOffset Modified, bool IsDir, IReadOnlyList<ProjectTreeItem>? Children, bool IsLink = false);

    /// <summary>The data of a take that is WAV audio (the role is the output port name, so it is found by content).</summary>
    internal static string? AudioDataId(ProjectSession s, TakeRecord take)
    {
        // The main output first (a sequencer block also carries lane outputs, which are not the mix and may be silent).
        string[] preferred = ["master", "mix", "audio", "out"];
        foreach (TakeDataRef d in take.Data.OrderBy(x => { int i = Array.IndexOf(preferred, x.Role); return i < 0 ? preferred.Length : i; }))
        {
            try
            {
                using Stream st = s.Bank.OpenData(d.DataId);
                byte[] head = new byte[4];
                if (st.Read(head, 0, 4) == 4 && head[0] == 'R' && head[1] == 'I' && head[2] == 'F' && head[3] == 'F')
                {
                    return d.DataId;
                }
            }
            catch (AmpleException)
            {
                // Missing data: not audio we can show.
            }
        }

        return null;
    }

    /// <summary>The seeds a block has: its lm_seed and seed parameters, or just "seed".</summary>
    internal static string[] SeedNames(ProjectSession s, BlockNode block)
    {
        string[] names = s.Spec.Templates.TryGetValue(block.Type, out TemplateSpec? t) ? [.. t.Parameters.Keys.Where(n => n is "lm_seed" or "seed")] : [];
        return names.Length > 0 ? names : ["seed"];
    }

    /// <summary>The <c>*.amplet</c> files of a project folder. The <c>.ample</c> folder (the takebank, with thousands of files) is never entered: listing it only to throw its files away took about a second on a big project.</summary>
    internal static IEnumerable<string> SongFiles(string root)
    {
        Stack<string> pending = new([root]);
        while (pending.Count > 0)
        {
            string folder = pending.Pop();
            foreach (string file in Directory.EnumerateFiles(folder, "*.amplet"))
            {
                yield return file;
            }

            foreach (string child in Directory.EnumerateDirectories(folder))
            {
                if (!string.Equals(Path.GetFileName(child), ".ample", StringComparison.Ordinal))
                {
                    pending.Push(child);
                }
            }
        }
    }

    /// <summary>The waveform summary of a take's audio: read from the small file next to the takebank when it was made before, else computed from the (large) WAV and written there. The audio is content-addressed, so the summary can never be out of date; a file that cannot be read or written only costs the computing.</summary>
    internal static object PeaksFromDiskOrCompute(ProjectSession s, string audio, int points)
    {
        string name = new([.. audio.Select(ch => char.IsLetterOrDigit(ch) ? ch : '-')]);
        string file = Path.Combine(s.Root, ProjectLayout.AmpleFolder, "peaks", $"{name}-{points}.json");
        try
        {
            if (File.Exists(file))
            {
                using JsonDocument cached = JsonDocument.Parse(File.ReadAllText(file));
                return cached.RootElement.Clone();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // a damaged or locked summary is simply computed again
        }

        object peaks = Peaks(s.Bank.OpenData(audio), points);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            Ample.Audio.IO.AtomicFile.ReplaceText(file, JsonSerializer.Serialize(peaks));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the summary just is not remembered
        }

        return peaks;
    }

    /// <summary>Computes the waveform summary of 16-bit WAV data in one streaming pass (the file is never held in memory).</summary>
    internal static object Peaks(Stream stream, int points)
    {
        using BinaryReader r = new(stream);
        if (stream.Length < 44 || new string(r.ReadChars(4)) != "RIFF")
        {
            throw new AmpleException("AMP5285", "The data is not a WAV file.");
        }

        r.ReadInt32();
        r.ReadChars(4);
        int format = 0, rate = 0, channels = 1, bits = 16;
        long dataStart = -1, dataLength = 0;
        while (stream.Position + 8 <= stream.Length)
        {
            string id = new(r.ReadChars(4));
            int size = r.ReadInt32();
            if (id == "fmt ")
            {
                if (size < 16 || size > stream.Length - stream.Position) throw new AmpleException("AMP5285", "The WAV format chunk is invalid.");
                format = r.ReadInt16();
                channels = r.ReadInt16();
                rate = r.ReadInt32();
                r.ReadInt32();
                r.ReadInt16();
                bits = r.ReadInt16();
                stream.Position += Math.Max(0, size - 16);
            }
            else if (id == "data")
            {
                dataStart = stream.Position;
                if (size < 0 || size > stream.Length - dataStart) throw new AmpleException("AMP5285", "The WAV data chunk is invalid.");
                dataLength = size;
                break;
            }
            else
            {
                stream.Position += size + (size & 1);
            }
        }

        // 16-bit PCM, or the 32-bit float take of an ample 2 block (read as the 16-bit step a block reads)
        bool isFloat = format == 3 && bits == 32;
        if (dataStart < 0 || !(isFloat || (format == 1 && bits == 16)) || channels is < 1 or > 32 || rate is < 8000 or > 192000)
        {
            throw new AmpleException("AMP5285", "Only 16-bit or 32-bit float WAV data can be shown as a waveform.");
        }

        int width = isFloat ? 4 : 2;
        long frames = dataLength / (width * channels);
        int n = (int)Math.Clamp(points, 1, Math.Max(1, frames));
        double[] pairs = new double[n * 2];
        stream.Position = dataStart;
        int frameBytes = width * channels;
        byte[] buffer = new byte[frameBytes * 8192];
        long perBucket = Math.Max(1, frames / n);
        short min = short.MaxValue, max = short.MinValue;
        int bucket = 0;
        long inBucket = 0;
        double sum = 0;
        double top = 0;
        long done = 0;
        while (done < frames)
        {
            int want = (int)Math.Min(buffer.Length / frameBytes, frames - done) * frameBytes;
            int got = stream.Read(buffer, 0, want);
            if (got < frameBytes)
            {
                break;
            }

            for (int i = 0; i + frameBytes <= got; i += frameBytes)
            {
                short v = isFloat ? Ample.Audio.Engine.FloatTake.Round(BitConverter.ToSingle(buffer, i)) : (short)(buffer[i] | (buffer[i + 1] << 8));
                min = Math.Min(min, v);
                max = Math.Max(max, v);
                double x = v / 32768.0;
                sum += x * x;
                top = Math.Max(top, Math.Abs(x));
                done++;
                if (++inBucket == perBucket && bucket < n)
                {
                    pairs[bucket * 2] = Math.Round(min / 32768.0, 3);
                    pairs[bucket * 2 + 1] = Math.Round(max / 32768.0, 3);
                    bucket++;
                    inBucket = 0;
                    min = short.MaxValue;
                    max = short.MinValue;
                }
            }
        }

        double rms = done == 0 ? 0 : Math.Sqrt(sum / done);
        return new { rate, channels, seconds = frames / (double)rate, points = n, rms = Math.Round(rms, 5), peak = Math.Round(top, 5), peaks = pairs };
    }

    private static T CachedProjectPreview<T>(string key, Func<T> create) where T : notnull
    {
        if (ProjectPreviewCache.TryGetValue(key, out object? saved)) return (T)saved;
        T value = create();
        if (ProjectPreviewCache.TryAdd(key, value))
        {
            ProjectPreviewCacheOrder.Enqueue(key);
            while (ProjectPreviewCache.Count > 64 && ProjectPreviewCacheOrder.TryDequeue(out string? oldest)) ProjectPreviewCache.TryRemove(oldest, out _);
            return value;
        }
        return (T)ProjectPreviewCache[key];
    }

    internal static byte[] ReadProjectPreviewBytes(Stream stream, int maxBytes)
    {
        using (stream)
        {
            if (stream.Length > maxBytes) throw new AmpleException("AMP5285", "This file is too large for a project preview.");
            using MemoryStream buffer = new();
            byte[] chunk = new byte[81920];
            int read;
            while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
            {
                if (buffer.Length + read > maxBytes) throw new AmpleException("AMP5285", "This file is too large for a project preview.");
                buffer.Write(chunk, 0, read);
            }
            return buffer.ToArray();
        }
    }

    internal static object MidiProjectPreview(byte[] bytes)
    {
        SmfFile midi;
        try { midi = SmfReader.Parse(bytes, SmfLimits.Standard); }
        catch (SmfFormatException ex) { throw new AmpleException("AMP5501", ex.Message); }
        List<object> notes = [];
        long totalNotes = 0;
        foreach ((SmfTrack track, int index) in midi.Tracks.Select((track, index) => (track, index)))
        {
            IReadOnlyList<MidiNoteSpan> paired = MidiNotePairer.Pair(track, index).Notes;
            totalNotes += paired.Count;
            foreach (MidiNoteSpan note in paired.Take(Math.Max(0, 512 - notes.Count))) notes.Add(new { track = index, start = note.StartTick, end = note.EndTick, pitch = note.Pitch, velocity = note.Velocity });
        }
        long endTick = midi.Tracks.SelectMany(track => track.Events).Select(item => item.Tick).DefaultIfEmpty(0).Max();
        long barTicks = 4L * midi.TicksPerQuarter;
        return new { kind = "midi", midi.TicksPerQuarter, tracks = midi.Tracks.Count, bars = Math.Max(1, (endTick + barTicks - 1) / barTicks), noteCount = totalNotes, truncated = totalNotes > notes.Count, notes };
    }

    /// <summary>A project path for a working copy: relative, inside the project, never in the private .ample folder.</summary>
    internal static string WorkingPath(string path)
    {
        string clean = path.Replace('\\', '/').Trim('/');
        if (clean.Length == 0 || ProjectPath.IsPrivate(clean, anyDepth: true) || clean.Split('/').Any(part => part == ".."))
        {
            throw new AmpleException("AMP5285", "That path cannot have a working copy.");
        }
        return clean;
    }

    /// <summary>The note that goes with a build error when files with unsaved changes were used: the error may be in them (plan/editor-tabs.md, decision 1).</summary>
    internal static string UnsavedNote(ProjectSession s) => s.Texts.Dirty() is { Count: > 0 } dirty
        ? $" (Built with the unsaved changes of {string.Join(", ", dirty)}, so the error may be in there.)"
        : string.Empty;

    private static object Diags(AmpleDocument d) => d.Diagnostics.Select(x => new { x.Code, severity = x.Severity.ToString().ToLowerInvariant(), x.Line, x.Col, x.EndCol, x.Message, x.Hint, breaksGraph = DiagnosticKinds.BreaksGraph(x.Code), block = DiagnosticKinds.BlockOf(d, x) });

    internal static object DocView(DocSession d, AmpleDocument parsed, ProjectSession session, IReadOnlyList<string>? unsupported = null) =>
        new
        {
            d.Path,
            d.Version,
            d.Text,
            dirty = d.Text != d.Saved,
            diagnostics = Diags(parsed),
            observations = ObservationsView(parsed),
            graphBroken = DiagnosticKinds.GraphBroken(parsed),
            blocks = parsed.Blocks.Where(b => !b.Skipped).Select(b => new
            {
                b.Name,
                b.Type,
                b.Class,
                b.Version,
                b.Line,
                flags = b.Flags,
                b.Freeze,
                parts = b.Parts,
                // from ample 4 a curve call with a space before its bracket is shown as the call, as the build reads it (the editors and the previews of the browser)
                parameters = CurveCalls.Seen(b, parsed).Parameters.Select(p => new { p.Name, p.Value, p.Line }),
                untied = b.Parameters.FirstOrDefault(p => p.Untied is not null)?.Untied,   // the notes with a note over a bar line in one piece, for the chains that read this clip
                froms = b.Froms.Select(f => new { f.Block, f.Output, f.Input, f.Disabled }),
                // the browser reads a block with sections as the current version and plays it with the 2.0 twins (graph.js hasSections, blockVersion)
                sections = b.Sections.Select(x => new { x.Kind, x.Label, x.Path, parameters = x.Parameters.Select(p => new { p.Name, p.Value, p.Line }) }),
                b.AmpleVersion,   // a block written in a module or component file: that file's version
                saturationModel = DistortionVersions.ModelOf(b),   // the 2 -> 3 step leaves a distortion with a model as it is (ample-steps.mjs)
                placesSounds = InputPlaces.Places(b, AmpleVersions.Of(parsed)),   // a block without a placement whose sounds lie on their own bars (range-take.mjs)
                // the inputs whose sound is heard at its own bars of the song beside what the block plays (a key)
                // the sounds it reads at their own bars, each beside another: a key, the a and b of a crossfade, and both sounds of a vocoder
                placesKeys = !InputPlaces.Word.IsNew(b, AmpleVersions.Of(parsed)) ? null
                    : b.Type == "send" || !InputPlaces.Word.Types.Contains(b.Type) ? null
                    : InputPlaces.Keys.GetValueOrDefault(b.Type, []).Concat(InputPlaces.Sums.GetValueOrDefault(b.Type, [])).ToArray(),
                openBars = OpenLength.Word.Types.Contains(b.Type) ? b.AutoBars : null,   // a clip or a drum song that says no length and is longer than 8 bars
                controlRefs = b.ControlRefs.Select(c => new { c.Block, c.Output, c.Parameter }),
                layout = parsed.Layout.TryGetValue(b.Name, out (int X, int Y) pos) ? new { x = pos.X, y = pos.Y } : null,
            }),
            uses = ModuleUsesView(parsed, session),
            project = parsed.Project is null ? null : new
            {
                parsed.Project.Name,
                parsed.Project.Tempo,
                parsed.Project.MasterSeed,
                parsed.Project.MeterNumerator,
                parsed.Project.MeterDenominator,
                parsed.Project.BeatsPerBar,
                parsed.Project.FloatTakes,   // the takes of the song (TakePrecision): the preview of the browser makes its sound in the same precision (web/lib/take-precision.mjs)
                parsed.Project.FloatAll,
                timeline = TimelineView(parsed.Project),   // the later tempos and meters, for the clock of the browser (web/lib/song-clock.mjs)
                timelineBlock = parsed.Project.Timeline?.Block is { } block ? new { open = block.Open, close = block.Close } : null,
                line = parsed.Project.Line,
                ample = AmpleVersions.Of(parsed.Project),   // the version the song is read as (1 when it states none): the browser reads its grids with it
            },
            settings = parsed.Settings,
            helpers = parsed.Helpers.Select(h => new { h.Name, h.Kind, h.Dynamic, h.Baked, h.Effect, h.Returns, h.Line, parameters = h.Params, dependencies = h.Dependencies }),
            properties = parsed.Properties,
            stability = parsed.Stability,
            stabilityNotes = parsed.StabilityNotes,
            capabilities = parsed.Capabilities,
            clockAt = (session.LastBuildAt.TryGetValue(d.Path, out DateTime builtClock) ? builtClock : parsed.ParsedAt)
                .ToString("yyyy-MM-ddTHH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
            builtClock = session.LastBuildAt.ContainsKey(d.Path),
            bakeableClock = parsed.Stability == "dynamic" && Edits.BakeDynamicHelpers(parsed, parsed.ParsedAt).Ok,
            environmentAllow = parsed.CapabilityPolicy.AllowLists("environment"),
            limits = parsed.Limits.Select(l => new { l.Key, l.Effective, l.Source, l.Cap }),
            unsupported = unsupported ?? [],
        };

    /// <summary>The log view of a song: every stored event of log, debug, trace and warn with its place, stack and bounded context.</summary>
    private static object[] ObservationsView(AmpleDocument parsed) => [.. parsed.Observations.Select(e => (object)new
    {
        seq = e.Seq,
        level = e.Level.ToString().ToLowerInvariant(),
        code = e.Code,
        message = e.Message,
        hint = e.Hint,
        context = ObsRedactor.ParseContext(e.ContextJson),   // JSON itself, not a text that holds JSON
        origin = e.Site?.Origin,
        line = e.Site?.Line,
        col = e.Site?.Col,
        stack = e.Stack.Select(f => new { name = f.Name, site = f.Site?.ToString(), instance = f.Instance }),
        @volatile = e.Volatile,
    })];

    internal static object ModuleDocView(ModuleDocState state, ProjectSession session) =>
        DocView(state.Document, session.ParseModule(state.Document), session, Ample.Audio.Midi.MidiModuleFacts.FromSource(state.Source).UnsupportedFeatures);

    // the later tempos and meters as web/lib/song-timeline.mjs reads them from a text: the same names, lines and columns from 0
    private static object[] TimelineView(ProjectInfo project) =>
        [.. (project.Timeline?.Entries ?? []).Select(e => new
        {
            kind = e.IsMeter ? "meter" : "tempo",
            e.Bar,
            beat = new { e.Beat.Numerator, e.Beat.Denominator },
            tempo = e.TempoTenThousandths,
            over = e.OverBars,
            top = e.Numerator,
            bottom = e.Denominator,
            e.Line,
            e.Column,
            e.Length,
        })];

    private static object[] ModuleUsesView(AmpleDocument parsed, ProjectSession session)
    {
        using Ample.Engine.Modules.ModuleService modules = session.Modules();
        return [.. parsed.Uses.Select(u =>
        {
            Ample.Language.ModuleSource? source = modules.Find(u.Module);
            Ample.Language.ModuleDefinition? definition = source is null ? null : Ample.Language.ModuleDefinition.Parse(source.Text);
            AmpleDocument? body = definition is null || definition.Problems.Count > 0 ? null : Parser.Parse(definition.Body, session.Spec);
            object[] inputs = definition is null || body is null ? [] : [.. definition.Inputs.Select(name =>
            {
                string type = body.Blocks.SelectMany(b => b.Froms.Select(f => (Block: b, From: f))).Where(x => x.From.Block == "in" && x.From.Output == name).Select(x => session.Spec.Templates.GetValueOrDefault(x.Block.Type)?.Inputs.FirstOrDefault(i => i.Name == x.From.Input)?.Type).FirstOrDefault(t => t is not null) ?? "data";
                return new { name, type };
            })];
            object[] outputs = definition is null || body is null ? [] : [.. definition.Outputs.Select(o =>
            {
                string type = body.Blocks.FirstOrDefault(b => b.Name == o.Block) is { } block ? session.Spec.Templates.GetValueOrDefault(block.Type)?.Outputs.FirstOrDefault(p => p.Name == o.Port)?.Type ?? "data" : "data";
                return new { name = o.Name, type };
            })];
            return new { u.Module, u.Version, u.Instance, u.Line, isMidi = source?.Text.Contains("# midi-source version=1", StringComparison.Ordinal) ?? false, inputs, outputs, parameters = u.Parameters.Select(p => new { p.Name, p.Value }), froms = u.Froms.Select(f => new { f.Block, f.Output, f.Input, f.Disabled }) };
        })];
    }

    /// <summary>
    /// Opens a song for a request that works from its text (a build) and first brings the working copy in line with its file on disk, like opening it in the page does:
    /// a copy without unsaved changes follows the file (and the page is told through doc.changed), a copy with changes is merged when both sides changed different places;
    /// a real conflict or a deleted file leaves the working copy as it is. Without this a song changed by a script, git or an agent was built as it was when it was first opened.
    /// </summary>
    internal static async Task<DocSession> OpenFreshAsync(ProjectSession s, EventBus events, string path, CancellationToken cancellationToken)
    {
        DocSession d = await s.DocAsync(path, cancellationToken).ConfigureAwait(false);
        ProjectSession.DiskSync sync = await s.SyncDiskAsync(d, cancellationToken).ConfigureAwait(false);
        if (sync.State is "reloaded" or "merged")
        {
            events.Publish("doc.changed", new { d.Path, d.Version });
        }

        return d;
    }

    private static void Declare(Action<string, string, string, string, bool, Delegate?> add, long maxProjectUploadBytes, WebApplication? app = null, ProjectSession? s = null, EventBus? events = null)
    {
        // --- project and health ---
        add("POST", "/api/shutdown", "health", "Stops this server gracefully (the tray hub uses it for Stop and Restart; it needs the same sign-in as any other change).",
            true, app is null ? null : () => HealthApi.Shutdown(app));
        add("GET", "/api/ping", "health", "Minimal unauthenticated instance liveness check.", false, s is null ? null : () => HealthApi.Ping(s));
        add("GET", "/api/about", "health", "About this AMPLE: version, build time, runtime and when this server started (the About dialog shows it).",
            false, s is null ? null : () => HealthApi.About(s));
        add("GET", "/api/project", "project", "The open project: id, name, folder, master seed and last Studio song.", false, s is null ? null : () => ProjectFilesApi.GetProject(s));
        add("POST", "/api/project/last-song", "project", "Remembers the last Studio song in the user's recent-project record.", true,
            s is null ? null : async (HttpContext c) => await ProjectFilesApi.LastSong(s, c));
        add("GET", "/api/health", "health", "Project health: doctor findings, AMPLE Redux check, interrupted commands, open regeneration decisions.",
            false, s is null ? null : async (HttpContext c) => await HealthApi.GetHealth(s, c));
        add("GET", "/api/redux/status", "redux", "Aggregate AMPLE Redux storage use and budget warning thresholds; no record contents are returned.",
            false, s is null ? null : async (HttpContext c) => await ReduxApi.Status(s, c));
        add("GET", "/api/redux/compact-preview", "redux", "Previews the exact records and bytes an explicit AMPLE Redux compaction would affect.",
            false, s is null ? null : async (HttpContext c) => await ReduxApi.CompactPreview(s, c));
        add("POST", "/api/redux/compact", "redux", "Explicitly compacts AMPLE Redux after the caller has reviewed the impact preview.",
            true, s is null ? null : async (HttpContext c) => await ReduxApi.Compact(s, c, events!));
        add("GET", "/api/blackbox/status", "health", "AMPLE Redux journal check and the last records (legacy route name retained for compatibility).",
            false, s is null ? null : async (HttpContext c) => await HealthApi.BlackBoxStatus(s, c));
        add("GET", "/api/redux/records", "redux", "Read-only, bounded search through AMPLE Redux records. Cursor pages stay pinned to the first page's high-water sequence.",
            false, s is null ? null : async (HttpContext c) => Ok(await ReduxApi.ReduxSearchView(s, c, ReduxApi.ReduxQuery(c, "project"), false).ConfigureAwait(false)));
        add("GET", "/api/redux/edit-history", "redux", "Read-only exact-hash lookup of saved song or module states in AMPLE Redux, without exposing journal contents.",
            false, s is null ? null : async (HttpContext c) => await ReduxApi.EditHistory(s, c));
        add("GET", "/api/ai/context/redux-search", "ai", "For an AI task: read-only search of the task's AMPLE Redux archive; scope=project expands to this project's journal.",
            false, s is null ? null : async (HttpContext c) => Ok(await ReduxApi.ReduxSearchView(s, c, ReduxApi.ReduxQuery(c, "task"), true).ConfigureAwait(false)));
        add("GET", "/api/plugins", "plugins", "The plugins that are found and any problems with them.", false, s is null ? null : () => PluginsApi.List(s));
        add("GET", "/api/packs/files", "project", "The WAV files of the installed audio packs as pack:<pack>/<name> values for a file field.",
            false, s is null ? null : () => ProjectFilesApi.PackFiles(s));
        add("GET", "/api/packs/missing", "project", "The sound packs that blocks of a song (path) play and that are not on this computer: name, title, size, the blocks, and whether the "
            + "pack is on AMPLE's own list (known), so that it can be fetched.",
            false, s is null ? null : async (HttpContext c) => await PacksApi.Missing(s, c));
        add("GET", "/api/samples/missing", "project", "The sample files and folders that blocks of a song (path) name and that are not there: the block and the name as written. "
            + "Sound packs are /api/packs/missing.",
            false, s is null ? null : async (HttpContext c) => await PacksApi.MissingFiles(s, c));
        add("POST", "/api/packs/without", "project", "The text of a song (path) with the blocks whose sound pack is missing switched off, to build as a draft (/api/build/text) and hear the "
            + "rest. The song is not changed.",
            false, s is null ? null : async (HttpContext c) => await PacksApi.Without(s, c));
        add("POST", "/api/packs/install", "project", "Starts to fetch a sound pack (pack) into the pack folder of this computer. Only a name from AMPLE's own list is taken, and the SHA-256 "
            + "of the download is checked against the one in the program.",
            true, s is null ? null : async (HttpContext c) => await s.Packs.Install(s, c));
        add("GET", "/api/packs/install", "project", "How the download of a sound pack goes: pack, state (idle, running, ready, failed or cancelled), step and percent.",
            false, s is null ? null : () => s.Packs.Now());
        add("POST", "/api/packs/install/cancel", "project", "Stops the download of a sound pack; nothing is installed.", true, s is null ? null : () => s.Packs.Cancel());
        add("GET", "/api/songs/templates", "project", "The starting points of a new song: id, label, description and tempo.", false, s is null ? null : () => ProjectFilesApi.SongTemplateList());
        add("GET", "/api/project/files", "project", "The files of the project (without .ample): path, size, modified (UTC) and, with hashes=1, sha256.", false,
            s is null ? null : (HttpContext c) => ProjectFilesApi.Files(s, c));
        add("GET", "/api/project/export", "project", "Downloads an original project file without converting it.", false, s is null ? null : (HttpContext c) => ProjectFilesApi.Export(s, c));
        add("POST", "/api/project/export", "project", "Starts a cancellable audio conversion or folder ZIP export in temporary storage.", true,
            s is null ? null : async (HttpContext c) => await ProjectFilesApi.ExportTo(s, c));
        add("GET", "/api/project/export/status", "project", "Progress of a temporary export job.", false, s is null ? null : (HttpContext c) => ProjectFilesApi.ExportStatus(s, c));
        add("POST", "/api/project/export/cancel", "project", "Cancels an export job without changing the source files.",
            true, s is null ? null : async (HttpContext c) => await ProjectFilesApi.ExportCancel(s, c));
        add("GET", "/api/project/export/download", "project", "Downloads a completed temporary export (available for 30 minutes).",
            false, s is null ? null : (HttpContext c) => ProjectFilesApi.ExportDownload(s, c));
        add("GET", "/api/project/audio", "project", "Streams a project audio file with range support for the shared player; as=wav gives a FLAC file as WAV.",
            false, s is null ? null : (HttpContext c) => ProjectFilesApi.Audio(s, c));
        add("GET", "/api/sampleset/list", "project",
            "Lists a sample folder of the project or an installed pack (pack:...): its set.json, the names of its WAV files and, for a set of AMPLE's "
            + "audio packs, a tip on how to use it.", false,
            s is null ? null : (HttpContext c) => ProjectFilesApi.SampleSetList(s, c));
        add("GET", "/api/sampleset/voices", "project", "Reads a .ampledrum file of the project (the voices of a drum kit).",
            false, s is null ? null : (HttpContext c) => ProjectFilesApi.SampleSetVoices(s, c));
        add("GET", "/api/sampleset/file", "project", "Streams one WAV file of a sample folder, found by its name in the folder's own list.", false,
            s is null ? null : (HttpContext c) => ProjectFilesApi.SampleSetFile(s, c));
        add("GET", "/api/project/tree", "project", "Lists one project folder and its immediate contents without following links or entering .ample; names that "
            + "start with a dot (such as .git) are left out unless hidden=1.", false,
            s is null ? null : (HttpContext c) => ProjectFilesApi.Tree(s, c));
        add("GET", "/api/project/hash", "project", "Returns the SHA-256 digest of one project file without entering .ample or following links.", false,
            s is null ? null : async (HttpContext c) => await ProjectFilesApi.Hash(s, c));
        add("GET", "/api/project/peaks", "project", "Returns a bounded, cached waveform summary for a project audio file (WAV as it is; mp3, flac, ogg and aiff are "
            + "decoded by ffmpeg first).", false,
            s is null ? null : async (HttpContext c) => await ProjectFilesApi.WavePeaks(s, c));
        add("GET", "/api/project/preview", "project", "Returns bounded cached song, lyric or MIDI metadata for project-file thumbnails.", false,
            s is null ? null : (HttpContext c) => ProjectFilesApi.Preview(s, c));
        add("GET", "/api/project/usage", "project", "Finds song and module parameters that reference a project file or a file under a project folder.", false,
            s is null ? null : async (HttpContext c) => await ProjectFilesApi.Usage(s, c));
        add("POST", "/api/project/upload", "project", "Imports a project file up to the configured byte limit through the command bus with explicit conflict handling.",
            true, s is null ? null : async (HttpContext c) => await ProjectFilesApi.Upload(s, c, events!, maxProjectUploadBytes));
        add("DELETE", "/api/project/file", "project", "Deletes one project file through the command bus with a recoverable pre-image.", true,
            s is null ? null : async (HttpContext c) => await ProjectFilesApi.DeleteFile(s, events, c));
        add("DELETE", "/api/project/folder", "project", "Deletes one empty project folder through the command bus with a recoverable pre-image.", true,
            s is null ? null : async (HttpContext c) => await ProjectFilesApi.DeleteFolder(s, events, c));
        add("POST", "/api/project/folder", "project", "Creates a project folder through the command bus.", true,
            s is null ? null : async (HttpContext c) => await ProjectFilesApi.NewFolder(s, events, c));
        add("POST", "/api/project/convert-audio", "project", "Decodes an MP3, Ogg or FLAC file of the project to a WAV next to it (ffmpeg, 16-bit PCM, same sample rate) so "
            + "blocks can play it; an existing WAV of the same name is reused.", true,
            s is null ? null : async (HttpContext c) => await ProjectFilesApi.ConvertAudio(s, events, c));
        add("POST", "/api/project/copy", "project", "Copies a project file or folder (with everything in it) to a new path through the command bus; the destination "
            + "must not exist yet.", true,
            s is null ? null : async (HttpContext c) => await ProjectFilesApi.Copy(s, events, c));
        add("GET", "/api/project/kinds", "project", "The kinds of file and folder AMPLE can create in a project (the Add menu of the project panel).",
            false, s is null ? null : () => ProjectFilesApi.Kinds(s));
        add("POST", "/api/project/new", "project", "Creates a file or folder of a kind (song, lyrics, chords, MIDI clip, module, sample folder, note, folder) with "
            + "a valid skeleton through the command bus; the name is checked and an existing path is refused.", true,
            s is null ? null : async (HttpContext c) => await ProjectFilesApi.NewProject(s, events, c));
        foreach (string route in new[] { "/api/project/rename", "/api/project/move" })
        {
            add("POST", route, "project", "Moves a project file or folder to an unused path through the command bus; by default every path in the songs and modules that points at it follows (refactor), refactor false moves only the file, dryRun true returns the edits without moving.", true, s is null ? null : async (HttpContext c) =>
            {
                JsonElement body = await Body(c);
                string source = Str(body, "source").Replace('\\', '/').Trim('/');
                string destination = Str(body, "destination").Replace('\\', '/').Trim('/');
                if (ProjectPath.IsPrivate(source, anyDepth: true) || ProjectPath.IsPrivate(destination, anyDepth: true) ||
                    Path.GetFileName(destination).Length is 0 or > 128)
                {
                    throw new AmpleException("AMP5285", "The source or destination path is invalid or private.");
                }
                string from = ProjectPath.Resolve(s.Fs, s.Root, source), to = ProjectPath.Resolve(s.Fs, s.Root, destination);
                bool directory = s.Fs.DirectoryExists(from);
                if ((!directory && !s.Fs.FileExists(from)) || HasProjectLink(s.Fs, s.Root, source) || HasProjectLink(s.Fs, s.Root, destination)) throw new AmpleException("AMP5243", "The source does not exist or contains a link that cannot be moved.");
                string parent = Path.GetDirectoryName(to)!;
                bool occupied = s.Fs.FileExists(to) || s.Fs.DirectoryExists(to) || (s.Fs.DirectoryExists(parent) && s.Fs.GetFiles(parent).Concat(s.Fs.GetDirectories(parent)).Any(path => string.Equals(Path.GetFileName(path), Path.GetFileName(to), StringComparison.OrdinalIgnoreCase)));
                if (!s.Fs.DirectoryExists(parent) || occupied || (directory && ProjectPath.IsInside(from, to))) throw new AmpleException("AMP5243", "The destination parent must exist and the destination must be unused and outside the source folder.");
                // refactor (the default): every path in the songs and modules that points at it follows; the Advanced way (refactor false) moves only the file
                bool refactor = !body.TryGetProperty("refactor", out JsonElement refactorFlag) || refactorFlag.ValueKind != JsonValueKind.False;
                bool dryRun = body.TryGetProperty("dryRun", out JsonElement dryFlag) && dryFlag.ValueKind == JsonValueKind.True;
                RefactorPlan plan = new([], new Dictionary<string, string>());
                if (refactor)
                {
                    List<(string Path, string Text)> sources = [];
                    foreach (string file in ProjectSourceFiles(s, s.Root))
                    {
                        string extension = Path.GetExtension(file);
                        if (!extension.Equals(".amplet", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".module", StringComparison.OrdinalIgnoreCase)) continue;
                        string relative = Path.GetRelativePath(s.Root, file).Replace('\\', '/');
                        sources.Add((relative, File.ReadAllText(file)));
                    }

                    plan = ProjectRefactor.Plan(sources, source, destination, directory);
                    string? unsaved = plan.Texts.Keys.FirstOrDefault(s.IsDocDirty);
                    if (unsaved is not null && !dryRun) throw new AmpleException("AMP5243", $"{unsaved} has changes that are not saved. Save or revert it before renaming, so the references can follow.");
                }

                object edits = plan.Edits.Select(e => new { file = e.File, line = e.Line, old = e.Old, @new = e.New });
                if (dryRun) return Ok(new { source, destination, directory, refactor, dryRun = true, edits });
                await s.Bus.ExecuteAsync(new MoveProjectPathCommand(source, destination, directory), c.RequestAborted).ConfigureAwait(false);
                foreach ((string path, string text) in plan.Texts)
                {
                    string target = ProjectRefactor.PathAfterMove(path, source, destination, directory);
                    await s.Bus.ExecuteAsync(new WriteFileCommand(target, text), c.RequestAborted).ConfigureAwait(false);
                    s.ForgetDoc(path);
                    s.ForgetDoc(target);
                }

                events!.Publish("files.changed", new { paths = new[] { source, destination }.Concat(plan.Texts.Keys).ToArray() });
                return Ok(new { source, destination, directory, refactor, edits });
            });
        }
        add("POST", "/api/effects/impulse", "effects", "Returns the bounded WAV impulse response selected by a convolution block for approximate local preview.", false,
            s is null ? null : async (HttpContext c) => await EffectsApi.Impulse(s, c));
        add("GET", "/api/macro/tables", "effects",
            "Serves the tables of the macro block (PlaitsTables.bin, built into AMPLE) so the browser preview can play it; the route takes no path.",
            false, s is null ? null : () => EffectsApi.MacroTables(s));
        add("GET", "/api/modal/samples", "effects",
            "Serves the exciter samples of the modal block (ModalSamples.bin, built into AMPLE) so the browser preview can play it; the route takes no path.",
            false, s is null ? null : () => EffectsApi.ModalSamples(s));
        add("GET", "/api/epiano/waves", "effects",
            "Serves the waves of the mda-epiano block (MdaEPianoWaves.bin, built into AMPLE) so the browser can play it; the route takes no path.",
            false, s is null ? null : () => EffectsApi.EpianoWaves(s));
        add("GET", "/api/soundfont/subset", "effects",
            "Serves a small .sf2 with only the presets asked (bank:program, at most 16) of a gm block's SoundFont, so the browser twin of the SoundFont player "
            + "plays them without the whole font; kept in memory by the font's SHA-256 and the presets.",
            false, s is null ? null : (HttpContext c) => EffectsApi.SoundFontSubset(s, c));
        add("GET", "/api/mda-piano/waves", "effects",
            "Serves the piano waves of the mda-piano block (MdaPianoWaves.bin, built into AMPLE) so the browser can play it live; the route takes no path.",
            false, s is null ? null : () => EffectsApi.MdaPianoWaves(s));
        add("GET", "/api/soundfont/general-midi", "effects", "Serves the installed General MIDI pack SoundFont (and only that file) with range support, so the browser can "
            + "play General MIDI notes itself.", false,
            s is null ? null : (HttpContext c) => EffectsApi.GeneralMidiSoundFont(s, c));
        add("POST", "/api/effects/preview", "effects", "Applies a built-in integer effect to a bounded input range without creating a take or changing project state.", false,
            s is null ? null : async (HttpContext c) => await EffectsApi.Preview(s, c));
        add("GET", "/api/samples", "project", "The sample sets of the project: folders (up to three levels deep, outside .ample) that hold WAV files, with "
            + "the base names (lower case, without .wav and without a layer or round robin suffix), how many layers and "
            + "round robins are on disk (layers, roundRobins, and per voice in voices), the set.json numbers when present "
            + "(offered), and how many names are notes (notes).",
            false, s is null ? null : () => ProjectFilesApi.Samples(s));
        add("GET", "/api/file", "project", "Reads a text file of the project (lyrics, chords, notes, data); other files are refused.", false,
            s is null ? null : (HttpContext c) => ProjectFilesApi.GetFile(s, c));
        add("PUT", "/api/file", "project", "Writes a text file of the project through the command bus (AMPLE Redux keeps the previous text).", true,
            s is null ? null : async (HttpContext c) => await ProjectFilesApi.PutFile(s, c));
        add("POST", "/api/file/new", "project", "Makes a text file of the project that is not there, empty (path). A file that is there, also an empty one, or a "
            + "path with unsaved text is refused with AMP5280 and not touched. The answer has the word (created) that POST /api/file/remove-new asks for.", true,
            s is null ? null : async (HttpContext c) => await ProjectFilesApi.NewFile(s, c));
        add("POST", "/api/file/remove-new", "project", "Takes a file away that POST /api/file/new made (path, created), only while it is as it was made: the word "
            + "fits, the file is empty, it has no unsaved text and nobody wrote it since. Otherwise it stays; the answer says removed and why not.", true,
            s is null ? null : async (HttpContext c) => await ProjectFilesApi.RemoveNewFile(s, c));
        add("POST", "/api/songs", "project", "Creates a new song in the project with a settings line holding the project defaults of the plugins (the "
            + "project-level plugin settings are only the starting point for new songs). An optional template (/api/songs/templates) says what it starts from.", true,
            s is null ? null : async (HttpContext c) => await ProjectFilesApi.NewSong(s, c));
        add("POST", "/api/migrate/midi", "project", "Reads which tracks a MIDI file (the body) brings into a new song, with what each becomes at first; nothing is kept. audio in the query "
            + "is the name of a WAV that comes along (once per file).",
            false, s is null ? null : async (HttpContext c) => await MigrationApi.Midi(s, c));
        add("POST", "/api/migrate/song", "project", "Makes a new song from a MIDI file and WAV files of the project: a line per track, connected to a mixer and a master.",
            true, s is null ? null : async (HttpContext c) => await MigrationApi.Song(s, events, c));
        add("POST", "/api/midi/module", "modules", "Converts a project MIDI file into a generated module through the project command bus.", true,
            s is null ? null : async (HttpContext c) => await ModulesApi.MidiModule(s, c));
        add("POST", "/api/midi/upload", "documents", "Validates and imports bounded MIDI bytes into assets/midi through the project command bus.", true,
            s is null ? null : async (HttpContext c) => await MidiApi.Upload(s, c));
        add("POST", "/api/audio/transcriptions", "analysis", "Runs a local analysis plugin on bounded WAV audio and keeps its aligned stems and transcription artifacts in the project analysis cache.",
            true, s is null ? null : async (HttpContext c) => await AnalysisApi.Transcribe(s, c));
        add("GET", "/api/audio/transcriptions/{id}", "analysis", "Returns local transcription provenance and URLs for its aligned audio and MIDI artifacts.",
            false, s is null ? null : (string id) => AnalysisApi.Get(s, id));
        add("GET", "/api/audio/transcriptions/{id}/peaks", "analysis", "Returns a bounded waveform summary for a 16-bit source or stem WAV.",
            false, s is null ? null : (string id, HttpContext c) => AnalysisApi.WaveformOf(s, id, c));
        add("GET", "/api/audio/transcriptions/{id}/{role}", "analysis", "Streams one completed local transcription source, stem or MIDI artifact with byte ranges.",
            false, s is null ? null : (string id, string role) => AnalysisApi.Artifact(s, id, role));
        add("GET", "/api/analysis/analysers", "analysis", "The analysers for a take (tempo, key, loudness, spectrum, pitch, melody), the installed analysis plugins "
            + "with what they ask for and whether they are approved for this project, and the limits of a job.", false, s is null ? null : () => MasterAnalysisApi.Analysers(s));
        add("POST", "/api/analysis/master", "analysis", "Starts one analysis job on the master of the last whole build of a song, or on a chosen take of the project (of any song in it) "
            + "(a second one is refused with AMP5345 while it runs); the results are kept next to the project.", true,
            s is null ? null : async (HttpContext c) => await MasterAnalysisApi.Start(s, c));
        add("GET", "/api/analysis/master", "analysis", "The state, progress and results of an analysis job (the newest without job).",
            false, s is null ? null : (HttpContext c) => MasterAnalysisApi.Status(s, c));
        add("POST", "/api/analysis/cancel", "analysis", "Stops an analysis job; what it had finished stays.",
            true, s is null ? null : async (HttpContext c) => await MasterAnalysisApi.Cancel(s, c));
        add("POST", "/api/analysis/approvals", "analysis", "Approves an installed analysis plugin for this project, on this machine, exactly as it was shown: the plugin and the hash.",
            true, s is null ? null : async (HttpContext c) => await MasterAnalysisApi.Approve(s, c));
        add("GET", "/api/doctor/song", "health", "The Doctor of a song, read-only: its errors and warnings and the files it names that are missing (each with its line), "
            + "the sound packs, the project, the storage and the last backup.", false, s is null ? null : async (HttpContext c) => await DoctorApi.Song(s, c));
        add("GET", "/api/midi/info", "documents", "Returns a bounded, payload-free summary of a project MIDI file.", false, s is null ? null : (HttpContext c) => MidiApi.Info(s, c));
        add("GET", "/api/midi/notes", "documents", "The paired notes of a project MIDI file (all tracks or one), as ticks of the file, for the read-only piano "
            + "roll and for making an editable copy; bounded.", false,
            s is null ? null : (HttpContext c) => MidiApi.Notes(s, c));
        add("POST", "/api/midi/clip-notes", "documents", "The notes a midi-clip block plays (from its chords, melody or notes), written as compact notes text, so the "
            + "piano roll can make a clip with chords or a melody editable (whole: true adds the bars that the clip hides at its start); nothing is changed or built.", false,
            s is null ? null : async (HttpContext c) => await MidiApi.ClipNotes(s, c));
        add("POST", "/api/notes/bake", "documents", "Bakes the note pipeline of a midi-clip up to a stage (or detaches it into plain notes) and returns the new "
            + "text of the song and, for a bake into a file, that file; nothing is written.", false,
            s is null ? null : async (HttpContext c) => await MidiApi.Bake(s, c));
        add("POST", "/api/notes/editable", "documents", "Rewrites one hand-written editable piece of a midi-clip's note pipeline (the roll writes here) and returns the "
            + "new text of the song; nothing is written.", false,
            s is null ? null : async (HttpContext c) => await MidiApi.Editable(s, c));
        add("POST", "/api/notes/random-seed", "documents", "Replaces every random-seed() of the song by a whole number chosen once from OS randomness (so the song stays "
            + "reproducible) and returns the new text; nothing is written.", false,
            s is null ? null : async (HttpContext c) => await MidiApi.RandomSeed(s, c));
        add("POST", "/api/notes/duplicate", "documents", "Copies a midi-clip under a new name and lets the copy reuse, fork or leave the stable random namespaces of the "
            + "original (mode reuse, fork or independent); returns the new text of the song, nothing is written.", false,
            s is null ? null : async (HttpContext c) => await MidiApi.Duplicate(s, c));
        add("POST", "/api/notes/provenance", "documents", "Where the randomness of a midi-clip comes from: every use of a seed with its derived key and the values drawn, "
            + "its random-streams, and the stable names of the song with their use counts.", false,
            s is null ? null : async (HttpContext c) => await MidiApi.Provenance(s, c));
        add("POST", "/api/gm/audition", "documents", "Renders a bounded temporary GM note preview without creating a take; channel -1 auditions all note channels.", false,
            s is null ? null : async (HttpContext c) => await MidiApi.Audition(s, c));
        const string tracker = "The tracker is named by path (a module or an .ampletracker file) or by song and block.";
        add("GET", "/api/tracker/info", "documents", "What is in a tracker: its songs, channels, instruments, samples, what is missing and what the reader found. " + tracker, false,
            s is null ? null : async (HttpContext c) => await TrackerApi.Info(s, c));
        add("GET", "/api/tracker/text", "documents", "The .ampletracker text of a tracker; for a module the text it would become (nothing is written). " + tracker, false,
            s is null ? null : async (HttpContext c) => await TrackerApi.Text(s, c));
        add("GET", "/api/tracker/timeline", "documents", "The rows of a tracker with their frames, in pages of 20,000 (page, rate). " + tracker, false,
            s is null ? null : async (HttpContext c) => await TrackerApi.Timeline(s, c));
        add("GET", "/api/tracker/sample", "documents", "One sample of a tracker as a WAV with its loops, at most 32 MiB (n, from 1). " + tracker, false,
            s is null ? null : async (HttpContext c) => await TrackerApi.Sample(s, c));
        add("GET", "/api/tracker/dependencies", "documents", "The sample files and the plugins a tracker needs, and which are missing. " + tracker, false,
            s is null ? null : async (HttpContext c) => await TrackerApi.Dependencies(s, c));
        add("POST", "/api/tracker/upload", "documents",
            "Puts a MOD, S3M, XM, IT or MPTM module into the folder trackers under a free name; the content is checked before anything is written (name).", true,
            s is null ? null : async (HttpContext c) => await TrackerApi.Upload(s, events, c));
        add("POST", "/api/tracker/import", "documents", "Takes a module of the project into a song (path, mode original|edit|tracks, subsong, lanes none|channels|instruments, "
            + "takeTempo, inline, flac, song and baseVersion; without a song it makes one). New files and the song together, or nothing. "
            + "With keepSong the files are written and the new text of the song only comes back, for a page that keeps its own Undo.", true,
            s is null ? null : async (HttpContext c) => await TrackerApi.Import(s, events, c));
        add("POST", "/api/tracker/edit", "documents", "Changes a tracker text with commands ({op, ...}), all or none, as one step. baseVersion is the version of the song, or the version of the "
            + "file as info gives it. " + tracker, true, s is null ? null : async (HttpContext c) => await TrackerApi.Edit(s, events, c));
        add("POST", "/api/tracker/export/plan", "documents",
            "What an export of a tracker would lose, and the planId that accepts it (target original|ampletracker|mod|s3m|xm|it|mptm, subsong). " + tracker,
            false, s is null ? null : async (HttpContext c) => await TrackerApi.ExportPlan(s, c));
        add("POST", "/api/tracker/export", "documents", "Writes a tracker as a module into the folder trackers, or as a download (target, subsong, acceptedPlanId when something is lost, into "
            + "project|download). It never replaces a file. " + tracker, true, s is null ? null : async (HttpContext c) => await TrackerApi.Export(s, events, c));
        add("POST", "/api/tracker/export/sound", "documents", "The sound of a tracker from its beginning as a download; the parts come as a zip (format wav|flac|mp3, stems none|channels|instruments, "
            + "wholeBars, bits16). " + tracker, false, s is null ? null : async (HttpContext c) => await TrackerSoundApi.Export(s, c));
        add("POST", "/api/tracker/audition", "documents", "A short WAV: one note (instrument, note, seconds) or one pattern (pattern). " + tracker, false,
            s is null ? null : async (HttpContext c) => await TrackerApi.Audition(s, c));
        add("POST", "/api/tracker/samples/resolve", "documents", "Copies a WAV of the project (file) to where a missing sample (sample or name) is looked for. " + tracker, true,
            s is null ? null : async (HttpContext c) => await TrackerApi.Resolve(s, events, c));
        add("POST", "/api/tracker/song", "documents", "What goes on between a tracker and its song; it answers with the new text, the commands and the files, and writes nothing (action blocks|"
            + "channels|notes|bars|record|play-with|use|sampler|extract|embed|editable|tempo, song, from or block, and for notes and record to: the tracker that gets them).", false,
            s is null ? null : async (HttpContext c) => await TrackerSongApi.Make(s, c));
        add("GET", "/api/midi/download", "documents", "Re-encodes a project MIDI source as a downloadable Standard MIDI File while retaining its parsed events.", false,
            s is null ? null : (HttpContext c) => MidiApi.Download(s, c));
        add("POST", "/api/midi/module-activate", "modules", "Saves an edited MIDI module, exports its active MIDI variant through the command bus and updates the "
            + "associated MIDI block working copy.", true,
            s is null ? null : async (HttpContext c) => await ModulesApi.ActivateMidiModule(s, events, c));
        add("POST", "/api/midi/module-download", "documents", "Exports edited notes from a generated MIDI module and merges them with retained source events.", false,
            s is null ? null : async (HttpContext c) => await MidiApi.ModuleDownload(s, c));
        add("GET", "/api/gpu", "plugins", "The free and total GPU memory (totals only) and the plugin processes that are kept warm.", false, s is null ? null : () => PluginsApi.GpuStatus(s));
        add("POST", "/api/gpu/release", "plugins", "Stops the kept-warm plugin processes now so their GPU memory is given back.", true, s is null ? null : () => PluginsApi.GpuRelease(s));
        add("GET", "/api/plugins/approvals", "plugins", "What this project asks of this machine for its plugins (programs, folders, servers) and nobody approved yet.",
            false, s is null ? null : () => PluginsApi.PendingApprovals(s));
        add("POST", "/api/plugins/approvals", "plugins", "Approves, on this machine, exactly what was shown: the plugin and the hash.",
            true, s is null ? null : async (HttpContext c) => await PluginsApi.Approve(s, c));
        add("GET", "/api/plugins/settings", "plugins", "The settings schema of a plugin and the values stored in this project (defaults filled in).",
            false, s is null ? null : (HttpContext c) => PluginsApi.GetSettings(s, c));
        add("PUT", "/api/plugins/settings", "plugins", "Validates and stores the settings of a plugin in the project (secrets only by reference).",
            true, s is null ? null : async (HttpContext c) => await PluginsApi.PutSettings(s, c, events!));
        add("GET", "/api/projects", "projects", "The recent projects with a short health summary each (folder reachable, findings, age of the last backup).",
            false, s is null ? null : async (HttpContext c) => await ProjectsApi.List(s, c));
        add("POST", "/api/projects/new", "projects", "Creates a new project folder (it is not opened).", true, s is null ? null : async (HttpContext c) => await ProjectsApi.Create(s, c));
        add("POST", "/api/projects/open", "projects", "Opens another project in a server of its own and returns its address (this server keeps its project).",
            true, s is null ? null : async (HttpContext c) => await ProjectsApi.Open(s, c));
        add("POST", "/api/projects/forget", "projects", "Removes a project from the recent list (the folder is not touched).",
            true, s is null ? null : async (HttpContext c) => await ProjectsApi.Forget(s, c));
        add("GET", "/api/project/settings", "project", "The project settings: AMPLE Redux budget and retention, default engine, Faer routes, linked folders, master seed (as text), "
            + "the workflow the project prefers for its interface (ample, nectar or null), "
            + "and the layers every check of a song reads (language: capabilities, limits, experimental, strict, observation).",
            false, s is null ? null : () => ProjectSettingsApi.GetSettings(s));
        add("GET", "/api/project/first-run", "project", "The first-time setup wizard of the project: whether it still has to be walked through (pending), where the "
            + "project came from (origin: new or existing), the wizard version of this program and the version that was done.", false,
            s is null ? null : async (HttpContext c) => await ProjectSettingsApi.FirstRun(s, c));
        add("POST", "/api/project/first-run/complete", "project", "Marks the first-time setup wizard as walked through (the same again does nothing more) and says what the "
            + "studio opens: the demo song of a new project (play: true), otherwise the song that was open (play: false). With start: beat a new project gets a song made from the "
            + "Beat template and opens that one instead (play: false).", true,
            s is null ? null : async (HttpContext c) => await ProjectSettingsApi.CompleteFirstRun(s, c));
        add("GET", "/api/beats", "project", "The built-in beats catalogue (no AI): search by text, genre, mood, kind, bpm, energy and novelty (the query "
            + "names of the ample_beats tool), overview=1 for the lists, id=<id> for one entry (parts=<parts>), similar=<id> "
            + "for the entries that look like it.",
            false, (HttpContext c) => ProjectSettingsApi.Beats(c));
        add("GET", "/api/sample-sources", "project", "Where real, legal samples can be found (a DJ scratch, a vinyl crackle, a foley sound) and how they come into "
            + "a project correctly: the rules (CC0 or public domain by default, the source written down next to the file, "
            + "nothing bought without the owner) and the places with their licence. text=words puts the places that fit "
            + "first.",
            false, (HttpContext c) => ProjectSettingsApi.SampleSources(c));
        add("GET", "/api/ace/models", "plugins", "The ACE-Step model files on the local ACE server and on the Faer server, which file is on which, and whether "
            + "the size matches (the same name and size count as the same file).",
            false, s is null ? null : async (HttpContext c) => await PluginsApi.ListAceModels(s, c));
        add("GET", "/api/faer/status", "project", "Machine-local Faer connection, aggregate capability readiness and installed ACE model filenames, roles and "
            + "sizes, without secrets or job content.", false,
            s is null ? null : async (HttpContext c) => await ProjectSettingsApi.FaerStatus(s, c));
        add("POST", "/api/project/settings", "project", "Changes AMPLE Redux retention, the default engine (an empty string or null clears it, leaving it out keeps "
            + "it), independent Faer capability routes and buildParallelism (how many blocks a build renders at once: 1 to "
            + "the limit of the server, or null for the server's number; the master seed is a dangerous act of its own).", true,
            s is null ? null : async (HttpContext c) => await ProjectSettingsApi.SaveSettings(s, c));
        add("POST", "/api/acts/master-seed", "acts", "Dry run of changing the master seed; returns a token and what to type.",
            false, s is null ? null : async (HttpContext c) => await ActsApi.MasterSeed(s, c));
        add("POST", "/api/health/recover", "health", "Deals with an interrupted command: restore what it was about to overwrite (from its pre-image), or accept the file as it is.",
            true, s is null ? null : async (HttpContext c) => await HealthApi.Recover(s, c));
        add("POST", "/api/history/restore-line", "history", "Brings back a branch that was dropped (it was only archived).",
            true, s is null ? null : async (HttpContext c) => await HistoryApi.RestoreLine(s, c, events!));
        add("GET", "/api/backup", "backup", "What the project remembers about its backups (target, last backup, age, whether one is made before dangerous acts) and the backups in that target.",
            false, s is null ? null : () => BackupApi.Status(s));
        add("POST", "/api/backup/create", "backup", "Makes a backup (into the remembered target, or the target given).",
            true, s is null ? null : async (HttpContext c) => await BackupApi.Create(s, c));
        add("POST", "/api/backup/verify", "backup", "Rehashes a backup (default: the latest in the remembered target).",
            true, s is null ? null : async (HttpContext c) => await BackupApi.Verify(s, c));
        add("POST", "/api/backup/policy", "backup", "Chooses the target and whether a backup is made before every dangerous act (takes effect the next time the server starts).",
            true, s is null ? null : async (HttpContext c) => await BackupApi.Policy(s, c));
        add("POST", "/api/export", "backup", "Writes the project into an archive file (no secrets, a consistent copy of the database).",
            true, s is null ? null : async (HttpContext c) => await BackupApi.Export(s, c));
        add("GET", "/api/library", "library", "The user's library: linked folders with their live state, the assets (up to 5000) and groups of duplicates.",
            false, s is null ? null : () => LibraryApi.GetLibrary(s));
        add("POST", "/api/library/mounts", "library", "Links a folder and scans it (read-only unless readOnly is false; scope project makes it visible to this "
            + "project only).", true,
            s is null ? null : async (HttpContext c) => await LibraryApi.Mount(s, events, c));
        add("POST", "/api/library/scan", "library", "Scans a linked folder incrementally.", true, s is null ? null : async (HttpContext c) => await LibraryApi.Scan(s, events, c));
        add("POST", "/api/library/relocate", "library", "Points a linked folder at its new place after an identity check (force skips the check). No song changes.", true,
            s is null ? null : async (HttpContext c) => await LibraryApi.Relocate(s, events, c));
        add("POST", "/api/library/access", "library", "Makes a linked folder read-only or read-write.", true, s is null ? null : async (HttpContext c) => await LibraryApi.Access(s, events, c));
        add("POST", "/api/library/describe", "library", "Sets tags, license and credit of an asset.", true, s is null ? null : async (HttpContext c) => await LibraryApi.Describe(s, events, c));
        add("GET", "/api/library/audio", "library", "Streams the audio file of a library asset (a sample or loop in a linked folder) with range support, so the "
            + "Library view can play it before it is used.", false,
            s is null ? null : (HttpContext c) => LibraryApi.Audio(s, c));
        add("POST", "/api/library/import", "library", "Copies an asset into the project (assets/) with a provenance file; the write is journaled in AMPLE Redux.", true,
            s is null ? null : async (HttpContext c) => await LibraryApi.Import(s, events, c));
        add("GET", "/api/bundles", "library", "The library bundles: blocks saved with their files, seeds and audio, with the slots a user may swap.",
            false, s is null ? null : () => LibraryApi.ListBundles(s));
        add("POST", "/api/bundles/save", "library", "Saves blocks of the open song as a library bundle: their text with the seeds they have, the files they read "
            + "and the audio of their takes.", true,
            s is null ? null : async (HttpContext c) => await LibraryApi.SaveBundle(s, events, c));
        add("POST", "/api/bundles/place", "library", "Adds a library bundle to the open song under new names (a prefix or a name per block), copies the files it "
            + "needs and gives the blocks the audio they were saved with.", true,
            s is null ? null : async (HttpContext c) => await LibraryApi.PlaceBundle(s, events, c));
        add("DELETE", "/api/bundles/{id}", "library", "Removes a bundle from the library (the songs that used it keep their blocks).",
            true, s is null ? null : (string id) => LibraryApi.DeleteBundle(s, id, events!));
        add("GET", "/api/library/uses", "library", "Where the open song uses catalog assets (block and parameter).", false, s is null ? null : async (HttpContext c) => await LibraryApi.Uses(s, c));
        add("GET", "/api/lock", "library", "ample.lock checked against the catalog: ok, changed, missing or offline per entry.", false, s is null ? null : () => LibraryApi.GetLock(s));
        add("POST", "/api/lock/update", "library", "Works out what the songs use and writes ample.lock (accepts changed assets).", true,
            s is null ? null : async (HttpContext c) => await LibraryApi.UpdateLock(s, events, c));

        // --- components ---
        add("GET", "/api/components", "components", "The components a song can see (its own and the imported ones) with every version, its seal and signature, the "
            + "problems of putting them together, and the .amplec files that can be imported.",
            false, s is null ? null : async (HttpContext c) => await ComponentsApi.GetComponents(s, c));
        add("GET", "/api/components/graph", "components", "The internal graph of an instance of an Audio component (path of the song, block): its processors with "
            + "parameters and links, the blocks they become, the latency and whether the browser can preview it.",
            false, s is null ? null : async (HttpContext c) => await ComponentsApi.GetGraph(s, c));
        add("POST", "/api/components/graph-values", "components", "The internal graph of an Audio instance with property values that are not in the song yet (path, block, "
            + "values: name to text): the same answer as the graph route, for a knob that is being moved. Nothing is written "
            + "or built; the live preview sets its real-time chain from it.",
            false, s is null ? null : async (HttpContext c) => await ComponentsApi.PostGraphValues(s, c));
        add("GET", "/api/components/files", "components", "The .amplec files of the project.", false, s is null ? null : () => ComponentsApi.GetFiles(s));
        add("GET", "/api/components/library", "components", "The library of the project (path of the song, refresh=true to read every file again): every component of "
            + "every .amplec file with friendly name, description, tags, kind, versions and seal, whether the song imports "
            + "it, and how many files were read now and how many came from the cache.",
            false, s is null ? null : async (HttpContext c) => await ComponentsApi.GetLibrary(s, c));
        add("POST", "/api/components/import", "components", "What adding a component file to a song does (path of the song, file, name, add): the import line and "
            + "optionally an instance, the new text and the conflicts (AMP2212 to AMP2214). Nothing is written; the client "
            + "applies the text.",
            true, s is null ? null : async (HttpContext c) => await ComponentsApi.PostImport(s, c));
        add("POST", "/api/components/complete", "components", "The suggestions at a place in the text of a component file (text, line and character, 0-based): attributes, "
            + "statements, types, the words of the ui block, processors after |>. Nothing is read or written; used by "
            + "Ctrl+Space in the editor of a .amplec file.",
            false, s is null ? null : async (HttpContext c) => await ComponentsApi.PostComplete(s, c));
        add("POST", "/api/components/check-text", "components", "The problems of the text of a component file (text): the diagnostics of the parser as the language server "
            + "gives them (0-based ranges). Nothing is read or written; used while a .amplec file is typed.",
            false, s is null ? null : async (HttpContext c) => await ComponentsApi.PostCheckText(s, c));
        add("POST", "/api/components/seal", "components", "Seals a version of a component (path of the song or file of the project, name, version): the hashes are "
            + "written as a seal block. A song gets the new text back (nothing is written); a .amplec file is written "
            + "through the command bus.",
            true, s is null ? null : async (HttpContext c) => await ComponentsApi.Seal(s, c));
        add("POST", "/api/components/unseal", "components", "Removes the seal of a version of a component, so that it can be changed again.",
            true, s is null ? null : async (HttpContext c) => await ComponentsApi.Unseal(s, c));
        add("POST", "/api/components/new-version", "components", "Makes a working copy of a version with a new version number (newVersion), without its seal; the original stays as it is.",
            true, s is null ? null : async (HttpContext c) => await ComponentsApi.NewVersion(s, c));
        add("POST", "/api/components/embed-preview", "components", "Says what embedding components in a song would do (path, blocks or components, whole): the closure of "
            + "definitions that would be written, the ones that are there already and the ones with other code.",
            false, s is null ? null : async (HttpContext c) => await ComponentsApi.EmbedPreview(s, c));
        add("POST", "/api/components/embed", "components", "Embeds the dependency closure of some instances (blocks), the named components (components) or whole source "
            + "modules (whole) in the song, inside an embedded module; the song gets the new text back.",
            true, s is null ? null : async (HttpContext c) => await ComponentsApi.Embed(s, c));
        add("POST", "/api/components/use-template", "components", "Uses the template source again for an embedded component, only when id, version and payload are exactly the "
            + "same; otherwise it is refused.",
            true, s is null ? null : async (HttpContext c) => await ComponentsApi.UseTemplate(s, c));
        add("POST", "/api/components/extract", "components", "Extracts an embedded component to a new .amplec file of the project (file) and makes the song import it; "
            + "identity, version and seal are kept.",
            true, s is null ? null : async (HttpContext c) => await ComponentsApi.Extract(s, c));
        add("POST", "/api/components/detach", "components", "Detaches a sealed embedded component for editing: its seal is removed and it builds as a development version.",
            true, s is null ? null : async (HttpContext c) => await ComponentsApi.Detach(s, c));
        add("POST", "/api/components/migrate-preview", "components", "Says what migrating an instance (block) to a version (target: 4.0.0, or id@version for another component) "
            + "would do: the chain, the impact, the changed properties and ports, the notes before and after. Nothing is "
            + "changed.",
            false, s is null ? null : async (HttpContext c) => await ComponentsApi.MigratePreview(s, c));
        add("POST", "/api/components/migrate", "components", "Migrates an instance to a version. A migration with an impact above equivalent is applied only with "
            + "acknowledge true; the song gets the new text back.",
            true, s is null ? null : async (HttpContext c) => await ComponentsApi.Migrate(s, c));

        // --- documents ---
        add("GET", "/api/templates", "documents", "The block templates, port types and classes of the language (the palette is generated from this).",
            false, s is null ? null : () => DocumentsApi.Templates(s));
        add("POST", "/api/doc/parse", "documents", "Parses text that is not open (for example an older state read with peek) and returns the same view as a "
            + "document, without opening or changing anything.", false,
            s is null ? null : async (HttpContext c) => await DocumentsApi.Parse(s, c));
        add("GET", "/api/docs", "documents", "The song files of the project.", false, s is null ? null : () => DocumentsApi.SongList(s));
        add("GET", "/api/doc", "documents", "Opens a song: text, version, diagnostics and blocks.", false, s is null ? null : async (HttpContext c) => await DocumentsApi.Open(s, events!, c));
        add("GET", "/api/wc", "documents", "The working copy of a text file that is not a song (path): its text, the saved text, the version and whether "
            + "it has unsaved changes. Without a path: the files with unsaved changes. A build, check or play of a song reads "
            + "these working copies instead of the disk for the components and modules it uses.", false,
            s is null ? null : async (HttpContext c) => await DocumentsApi.WorkingCopy(s, c));
        const string sessionGet = "The temporary overrides of the logging and assertion options of this session (logging.level, diagnostics.assertions ...): "
            + "they win over the song, are kept in memory only and never change the music.";
        add("GET", "/api/diagnostics/session", "documents", sessionGet, false, s is null ? null : async (HttpContext c) => await DocumentsApi.GetDiagnosticsSession(s, c));
        const string sessionPut = "Sets the temporary overrides (values: an object of option and value; an empty object clears them). "
            + "A value that is not valid for its option is refused.";
        add("PUT", "/api/diagnostics/session", "documents", sessionPut, true, s is null ? null : async (HttpContext c) => await DocumentsApi.PutDiagnosticsSession(s, c));
        add("PUT", "/api/wc", "documents", "Sets the working copy of a text file that is not a song (path, text, baseVersion): it is not saved, but builds of songs "
            + "that use the file read it. The baseVersion is the version of the working copy that the text was made for (GET /api/wc); a write for an older one is refused with AMP5280. "
            + "With a fileText (the text of the file that the new text was made from) it is refused the same way when the file holds another text by now.", true,
            s is null ? null : async (HttpContext c) => await DocumentsApi.SetWorkingCopy(s, c));
        add("POST", "/api/wc/save", "documents", "Writes the working copy of a text file to the file through the command bus (path).", true,
            s is null ? null : async (HttpContext c) => await DocumentsApi.SaveWorkingCopy(s, c));
        add("POST", "/api/wc/revert", "documents", "Throws the unsaved changes of a text file away (path): the working copy is the file again. "
            + "With a baseVersion (GET /api/wc) only that version goes; a newer one stays and is refused with AMP5280.", true,
            s is null ? null : async (HttpContext c) => await DocumentsApi.RevertWorkingCopy(s, c));
        add("GET", "/api/tabs/state", "documents", "The state of open files for the tab row (repeated paths parameters): whether each exists, has unsaved changes, "
            + "and for a song its errors, warnings and whether the text can be read into blocks.", false,
            s is null ? null : async (HttpContext c) => await DocumentsApi.TabsState(s, c));
        add("GET", "/api/doc/saved", "documents", "The saved text of a song (the last text written to its file or read from it), next to the working copy that "
            + "GET /api/doc gives: what a person or Koda needs to see what changed without saving.", false,
            s is null ? null : async (HttpContext c) => await DocumentsApi.Saved(s, c));
        add("GET", "/api/doc/disk", "documents", "Compares the working copy of a song with its file on disk. state: same, reloaded or merged (already dealt "
            + "with), conflict (regions lists the stretches both sides share and the ones to choose from: base, mine, theirs "
            + "= the file) or gone.", false,
            s is null ? null : async (HttpContext c) => await DocumentsApi.Disk(s, events!, c));
        add("POST", "/api/doc/resolve", "documents", "Answers a conflict between the working copy and the file on disk: text is the composed result (per region the "
            + "file's lines, the working copy's, both, or your own), diskSha the one the conflict reported. The file becomes "
            + "the saved base, the working copy the text; save it as usual.", true,
            s is null ? null : async (HttpContext c) => await DocumentsApi.Resolve(s, events!, c));
        add("GET", "/api/doc/expanded", "documents", "Returns the module-expanded graph for nested module navigation without changing the open song.", false,
            s is null ? null : async (HttpContext c) => await DocumentsApi.Expanded(s, c));
        add("GET", "/api/module/doc", "modules", "Opens the editable block body of a project module.", false, s is null ? null : async (HttpContext c) => await ModulesApi.Doc(s, c));
        add("GET", "/api/module/source", "modules", "Opens the complete source text of a project module.", false, s is null ? null : async (HttpContext c) => await ModulesApi.Source(s, c));
        add("PUT", "/api/module/source", "modules", "Updates complete module source in the working copy with optimistic concurrency.", true,
            s is null ? null : async (HttpContext c) => await ModulesApi.SaveSource(s, events, c));
        add("PUT", "/api/module/doc", "modules", "Updates a project module body in its working copy with optimistic concurrency.", true,
            s is null ? null : async (HttpContext c) => await ModulesApi.SaveDoc(s, events, c));
        add("POST", "/api/module/doc/edit", "modules", "Applies one typed graph edit to a project module body.", true,
            s is null ? null : async (HttpContext c) => await ModulesApi.EditDoc(s, events, c));
        add("POST", "/api/module/doc/save", "modules", "Writes the module body through the project command bus.", true, s is null ? null : async (HttpContext c) => await ModulesApi.SaveDocText(s, c));
        add("PUT", "/api/doc", "documents", "Applies new text to the working copy (not saved) with optimistic concurrency by version.", true,
            s is null ? null : async (HttpContext c) => await DocumentsApi.Change(s, events, c));
        add("POST", "/api/doc/edit", "documents", "Applies a graph edit (set parameter, add or remove block, connect, disconnect, rename, flag) as a text edit.", true,
            s is null ? null : async (HttpContext c) => await DocumentsApi.Edit(s, events, c));
        add("POST", "/api/doc/edits", "documents", "Applies a list of graph edits to one version of the text, all of them or none: when one is refused nothing "
            + "changes. One version step.", true,
            s is null ? null : async (HttpContext c) => await DocumentsApi.EditAll(s, events, c));
        add("POST", "/api/doc/song-edits", "documents", "Makes a list of editor edits of the song text (docs/song-edits.md: the view block, chains, sends, templates, "
            + "sequences), all of them or none, as one version step. The answer holds the document and what is chosen after the edit.", true,
            s is null ? null : async (HttpContext c) => await SongEditsApi.Song(s, events, c));
        add("POST", "/api/module/doc/song-edits", "modules", "Makes a list of editor edits of a project module body, as /api/doc/song-edits does for a song.", true,
            s is null ? null : async (HttpContext c) => await SongEditsApi.Module(s, events, c));
        add("POST", "/api/text/song-edits", "documents", "Makes a list of editor edits of a text that the page holds itself (a sequence before it is applied) and gives "
            + "the new text; nothing of the project changes.", false,
            s is null ? null : async (HttpContext c) => await SongEditsApi.Text(s, c));
        add("POST", "/api/text/blocks", "documents", "Copy, cut and paste of blocks with the rules of the block clipboard, on texts the page holds; "
            + "a paste from another project of this computer also copies the sound files the blocks name.", true,
            s is null ? null : async (HttpContext c) => await BlockClipApi.Run(s, c));
        add("POST", "/api/text/take-plan", "documents", "What take.connect (docs/song-edits.md) would do for the parts of a take in a text that the page holds: how each "
            + "clip gets its sound, in words; nothing changes.", false,
            s is null ? null : async (HttpContext c) => await SongEditsApi.TakePlans(s, c));
        add("POST", "/api/doc/layouts", "documents", "Sets the place of many blocks in one request (Auto format, align, distribute): items is a list of block, x, y.", true,
            s is null ? null : async (HttpContext c) => await DocumentsApi.Layouts(s, events, c));
        add("POST", "/api/doc/save", "documents", "Writes the working copy to the file through the command bus (AMPLE Redux keeps the old text).", true,
            s is null ? null : async (HttpContext c) => await DocumentsApi.Save(s, events, c));
        add("GET", "/api/project/ui-state", "project", "Per-project Studio state that travels with the project (MIDI-learn bindings, parameter snapshots): a JSON "
            + "object kept in .ample/ui-state.json, {} when none.", false,
            s is null ? null : async (HttpContext c) => await ProjectSettingsApi.UiState(s, c));
        add("POST", "/api/project/ui-state", "project", "Replaces the per-project Studio state (a JSON object of at most 256 KB; not part of any song or build).", true,
            s is null ? null : async (HttpContext c) => await ProjectSettingsApi.SaveUiState(s, c));
        add("GET", "/api/project/auto-checkpoint", "project", "The autosave setting (in project.json): whether every save gets checkpoints, and the autosave interval in "
            + "minutes (with the allowed steps).",
            false, s is null ? null : () => ProjectSettingsApi.GetAutoCheckpoint(s));
        add("POST", "/api/project/auto-checkpoint", "project", "Turns the checkpoint-on-save and autosave setting on or off and sets its interval (one of the steps).", true,
            s is null ? null : async (HttpContext c) => await ProjectSettingsApi.SaveAutoCheckpoint(s, c));
        add("GET", "/api/tx/export/preview", "package", "What an .ampletx export would do (Full or Derived): the files that go in with their hashes, the Derived "
            + "boundaries and what stays editable, the warnings and the approximate size. Nothing is written. The song must "
            + "be saved and its final result must build.",
            false, s is null ? null : async (HttpContext c) => await PackageApi.ExportPreview(s, c));
        add("POST", "/api/tx/export", "package", "Writes an .ampletx package (Full or Derived) of a saved song into the project; an existing package is never "
            + "overwritten. With compress the same file is also put in a zip.",
            true, s is null ? null : async (HttpContext c) => await PackageApi.Export(s, c));
        add("POST", "/api/tx/flac/preview", "package", "The listening test of the FLAC option of a Derived export: the result built with the original audio inputs "
            + "(before) and with the audio inputs that went through FLAC (after), and how each audio input came back. "
            + "Nothing is written to the project.",
            true, s is null ? null : async (HttpContext c) => await PackageApi.FlacPreview(s, c));
        add("GET", "/api/tx/flac/audio", "package", "Streams one of the two masters of a FLAC listening test (which=before or after).",
            false, s is null ? null : (HttpContext c) => PackageApi.FlacAudio(s, c));
        add("POST", "/api/tx/flac/approve", "package", "Records that the user listened to the FLAC test and accepts the result; the export with FLAC needs it.",
            true, s is null ? null : async (HttpContext c) => await PackageApi.FlacApprove(s, c));
        add("GET", "/api/tx/inspect", "package", "Opens an .ampletx package read-only (a plain package or one in a zip, in the project or at an absolute path): "
            + "what it is, its settings and dependencies, its files with their hashes, the song text and whether a master "
            + "preview is inside. Nothing is changed.",
            false, s is null ? null : (HttpContext c) => PackageApi.Inspect(s, c));
        add("GET", "/api/tx/master", "package", "Streams the master preview of a package (taken out of it into a temporary file, nothing is built).",
            false, s is null ? null : (HttpContext c) => PackageApi.Master(s, c));
        add("POST", "/api/tx/import/plan", "package", "What importing a package would do, before anything is written: the differences with this environment and what "
            + "they can mean, and for every file whether it is already there (same SHA-256), can be relinked, or is "
            + "extracted (and where).",
            true, s is null ? null : async (HttpContext c) => await PackageApi.ImportPlan(s, c));
        add("POST", "/api/tx/import/apply", "package", "Makes an editable project of a package: into a project (anyway or convert) or as a new project with a new "
            + "identity. The package is only read; nothing existing is overwritten.",
            true, s is null ? null : async (HttpContext c) => await PackageApi.ImportApply(s, c));
        add("GET", "/api/tx/import/pending", "package", "The imports of this project that stopped halfway (the program or the computer went down), with whether each can still be finished.",
            false, s is null ? null : () => PackageApi.ImportPending(s));
        add("POST", "/api/tx/import/resolve", "package", "Finishes an import that stopped halfway, or takes it back: the files it put in the project go, unless somebody changed them.",
            true, s is null ? null : async (HttpContext c) => await PackageApi.ImportResolve(s, c));
        add("GET", "/api/ai/context/project", "ai", "Read-only context for an AI task: what the project is, its linked sample-pack catalogs, and a searchable, filterable, paged list of its files.",
            false, s is null ? null : (HttpContext c) => AiApi.ContextProject(s, c));
        add("GET", "/api/ai/context/faer", "ai", "Read-only context for an AI task: independent project Faer routes, aggregate capability "
            + "readiness and installed ACE model filenames, roles and sizes, without credentials or job content.", false,
            s is null ? null : async (HttpContext c) => await AiApi.Faer(s, c));
        add("POST", "/api/ai/context/move", "ai", "For an AI task: proposes moving a project file or folder with the references following. With confirm ask the "
            + "owner is asked now and the call waits for the answer; with propose the move is listed with the proposal and "
            + "ticked at Accept. Nothing is moved before Accept.",
            true, s is null ? null : async (HttpContext c) => await AiApi.ContextMove(s, c));
        add("GET", "/api/ai/context/memory", "ai", "For an AI task: the notes kept for later tasks outside the song, scope=project or scope=song (the song of the task).",
            false, s is null ? null : (HttpContext c) => AiApi.ContextMemory(s, c));
        add("POST", "/api/ai/context/memory", "ai", "For an AI task: adds a dated note to (mode=append, the default) or rewrites "
            + "(mode=replace) the memory of the project or of the song; it is kept in the .ample folder, never in the song.", true,
            s is null ? null : async (HttpContext c) => await AiApi.AddMemory(s, c));
        add("POST", "/api/ai/context/move-file", "ai", "Move a text file within an AI staged proposal without overwriting; workspace/filename recovers a misplaced root song.",
            true, s is null ? null : async (HttpContext c) => await AiApi.ContextMoveFile(s, c));
        add("POST", "/api/ai/context/sample-set-add", "ai", "Add one audio file as a WAV to a sample set folder of an AI staged proposal, optionally with its loop points "
            + "and the set's envelope; never overwrites.",
            true, s is null ? null : async (HttpContext c) => await AiApi.ContextSampleSetAdd(s, c));
        add("POST", "/api/ai/context/copy-file", "ai", "Copy a text file within an AI staged proposal to a new path, without overwriting; the source stays.",
            true, s is null ? null : async (HttpContext c) => await AiApi.ContextCopyFile(s, c));
        add("GET", "/api/ai/context/docs", "ai", "Read-only context for an AI task: the reference documents (list, one, or a search).",
            false, s is null ? null : (HttpContext c) => AiApi.ContextDocs(s, c));
        add("GET", "/api/ai/context/blocktypes", "ai", "Read-only context for an AI task: the block types.", false, s is null ? null : (HttpContext c) => AiApi.ContextBlocktypes(s, c));
        add("GET", "/api/ai/context/song", "ai", "Read-only context for an AI task: a song with its blocks and problems.",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextSong(s, c));
        add("GET", "/api/ai/context/block", "ai", "Read-only context for an AI task: one block with what feeds it and what it feeds.",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextBlock(s, c));
        add("GET", "/api/ai/context/analyze", "ai", "Read-only context for an AI task: one reference analyser on the built audio of a block "
            + "(path=<song file>, block=<block name>, with=tempo|key|loudness|spectrum|pitch|melody; one analyser a call).",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextAnalyze(s, c));
        add("GET", "/api/ai/context/access", "ai", "For an AI task: asks the person to allow writing to a place outside the project (path, why, minutes, kind "
            + "write or passthrough). The call waits for the answer: allow for that long, always for the project, or deny.",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextAccess(s, c));
        add("POST", "/api/ai/context/write-outside", "ai", "For an AI task: AMPLE's own pass-through write to a place outside the project; "
            + "it only works inside a permission the person gave (see access).", true,
            s is null ? null : async (HttpContext c) => await AiApi.WriteOutside(s, c));
        add("POST", "/api/ai/context/findings", "ai", "For an AI task: writes the model's remarks (what is missing, what could be better) "
            + "to notes/ai-findings/ inside the project; no permission is needed.", true,
            s is null ? null : async (HttpContext c) => await AiApi.Findings(s, c));
        add("GET", "/api/ai/context/tracker", "ai", "For an AI task: a part of a tracker block, a .ampletracker text or a module file (what: info, pattern, instrument, sample, "
            + "orders, timeline, effects, dependencies or losses; a pattern in parts of at most 64 rows of 16 channels). Read-only.",
            false, s is null ? null : (HttpContext c) => AiApi.ContextTracker(s, c));
        add("POST", "/api/ai/context/import-tracker", "ai", "For an AI task: brings a module of the project into a song of the proposal as a tracker block, as text or as tracks; "
            + "the answer lists what is lost. Nothing changes in the project before Accept.",
            true, s is null ? null : async (HttpContext c) => await AiApi.ContextImportTracker(s, c));
        add("POST", "/api/ai/context/import-score", "ai", "For an AI task: turns a MIDI or MusicXML score of the project into a new sequence file in the proposal (one "
            + "channel per part, patterns of a number of bars, a playlist).",
            true, s is null ? null : async (HttpContext c) => await AiApi.ContextImportScore(s, c));
        add("GET", "/api/ai/context/project-log", "ai", "For an AI task: the project log, what is missing for the tools of the project and how to put it right.",
            false, s is null ? null : () => AiApi.ContextProjectLog(s));
        add("GET", "/api/ai/grants", "ai", "The permissions that last for the project (writing outside it and visible browser access) and the project log.",
            false, s is null ? null : () => AiApi.Grants(s));
        add("POST", "/api/ai/grants/revoke", "ai", "Takes back a permission that lasts for the project.", true, s is null ? null : async (HttpContext c) => await AiApi.RevokeGrant(s, c));
        add("GET", "/api/ai/context/request-asset", "ai", "For an AI task: asks the user to let Codex read a large or non-text source asset; AMPLE copies it into the "
            + "working folder of the task when it is allowed. The answer comes when the user has decided.",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextRequestAsset(s, c));
        add("GET", "/api/ai/context/fetch", "ai", "For an AI task: AMPLE downloads a public web address for Codex (which has no network). A link from the user's "
            + "request is fetched at once, another link needs the user's approval. Public addresses only, images, text, "
            + "audio, JSON, XML or PDF, at most 10 MB.",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextFetch(s, c));
        add("GET", "/api/ai/context/install-pack", "ai", "For an AI task: downloads a .zip sample-pack archive from a public web address and installs it into the "
            + "user's library (packs/<name>@<version>), available to every project afterward. Always needs the user's "
            + "approval, even when the link was given in the request. At most 200 MB; the archive must contain a pack.json.",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextInstallPack(s, c));
        add("GET", "/api/ai/context/browser-open", "ai", "For an AI task: after explicit task approval, opens a URL in the visible persistent Chromium window. The "
            + "owner enters credentials manually. Purchase actions are unavailable.",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextBrowserOpen(s, c));
        add("GET", "/api/ai/context/browser-show", "ai", "For an AI task: after explicit browser approval, makes its isolated headless Chromium window visible for "
            + "owner inspection or manual interaction.",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextBrowserShow(s, c));
        add("GET", "/api/ai/browser/view", "ai", "The assistant's browser window as a picture (JPEG, base64) while it waits for a person (sign-in, a human check); active=false otherwise.",
            false, s is null ? null : async (HttpContext c) => await AiApi.BrowserView(s, c));
        add("POST", "/api/ai/browser/input", "ai", "A click, scroll, typing or key of the person into the assistant's browser window while it waits for a person "
            + "(type click|move|scroll|type|key, x, y, dy, text).",
            true, s is null ? null : async (HttpContext c) => await AiApi.BrowserInput(s, c));
        add("GET", "/api/ai/context/browser-read", "ai", "For an AI task: reads the visible page title and text, returning visible links, buttons and text fields with "
            + "indexes for browser-click and browser-type.",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextBrowserRead(s, c));
        add("GET", "/api/ai/context/browser-click", "ai", "For an AI task: clicks a numbered element from the latest browser-read result; purchase actions are blocked.",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextBrowserClick(s, c));
        add("GET", "/api/ai/context/web-search", "ai", "For an AI task: calls the selected search provider after task approval; DuckDuckGo is its free official "
            + "Instant Answer API (not full results), Brave is an API-key search plan. Brave usage is a local estimate and "
            + "identical results have a brief in-memory cache. No search-result HTML scraping fallback.",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextWebSearch(s, c));
        add("GET", "/api/ai/context/web-read", "ai", "For an AI task: reads a public HTML URL supplied by the user or returned by this task's approved search, "
            + "without cookies or JavaScript and without another approval; redirects are public-address-only and response "
            + "size is capped at 2 MB.",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextWebRead(s, c));
        add("GET", "/api/ai/context/browser-type", "ai", "For an AI task: fills a numbered non-credential text field from the latest browser-read result; password, "
            + "username and account fields are never filled.",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextBrowserType(s, c));
        add("GET", "/api/ai/context/browser-mouse-move", "ai", "For an AI task: moves the pointer inside the visible page viewport for hovering; does not click.",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextBrowserMouseMove(s, c));
        add("GET", "/api/ai/context/browser-media-mute", "ai", "For an AI task: mutes or unmutes HTML audio and video elements on the current page; does not control browser tab/system audio.",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextBrowserMediaMute(s, c));
        add("GET", "/api/ai/context/browser-screenshot", "ai", "For an AI task: captures the visible page screenshot and returns it for visual inspection, without saving it as a download.",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextBrowserScreenshot(s, c));
        add("GET", "/api/ai/context/browser-network-stats", "ai", "For an AI task: returns aggregate console error and network resource counts without message text, URLs, headers or bodies.",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextBrowserNetworkStats(s, c));
        add("POST", "/api/ai/context/browser-js", "ai", "For an AI task: executes owner-authorized JavaScript in the visible page; may change page state or trigger "
            + "actions and can bypass the numbered-click purchase block.",
            true, s is null ? null : async (HttpContext c) => await AiApi.ContextBrowserJs(s, c));
        add("POST", "/api/ai/context/edit", "ai", "For an AI task: structured edits (replace, insert, delete_lines, set_param, add_block, remove_block, connect, "
            + "disconnect, create) of a file of the temporary copy, all or nothing; the answer lists the new errors and "
            + "warnings and the diff.",
            true, s is null ? null : async (HttpContext c) => await AiApi.ContextEdit(s, c));
        add("GET", "/api/ai/context/listen", "ai", "For an AI task: builds the proposal in a temporary project and measures a block (or the master) with "
            + "analysers (default loudness and spectrum), next to the same block of the real project when it is built.",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextListen(s, c));
        add("GET", "/api/ai/context/lookup", "ai", "For an AI task: more about units, a parameter (unit, range, what a change reaches), the impact of a block "
            + "(what is rendered again) or a word (block types, parameters and documents), for the song as the task has it "
            + "now.",
            false, s is null ? null : (HttpContext c) => AiApi.ContextLookup(s, c));
        add("GET", "/api/ai/context/arrangement", "ai", "For an AI task: the arrangement of the song before the task and now (where the blocks sit in bars and "
            + "seconds, the slice of the master), what changed, and with measure=true the real length, peak and silence of "
            + "the built master of the proposal next to the current project.",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextArrangement(s, c));
        add("GET", "/api/ai/context/hum", "ai", "For an AI task: the melody found in a hummed recording that the user attached (notes, key, the notes text of "
            + "a midi-clip), at the tempo of the song or the one asked for.",
            false, s is null ? null : (HttpContext c) => AiApi.ContextHum(s, c));
        add("POST", "/api/hum/transcribe", "audio", "Finds the melody in a hummed or sung line (WAV bytes in the body, 16 bit PCM): the notes, the key and the "
            + "notes text of a midi-clip, snapped to tempo (default 120), grid (beats, default 0.25), key (auto or like 'A "
            + "minor') and start bar. An attempt: listen to it and correct it.",
            true, s is null ? null : async (HttpContext c) => await AudioApi.HumTranscribe(s, c));
        add("POST", "/api/hum/save-midi", "audio", "Writes the notes found in a hum (notes: start and duration in seconds, pitch, strength) as a .mid file in a "
            + "folder of the project, at the tempo given; the name is made unique. The answer holds the path.",
            true, s is null ? null : async (HttpContext c) => await AudioApi.HumSaveMidi(s, c, events!));
        add("POST", "/api/ai/hum", "ai", "Keeps a hummed recording (WAV bytes) so that it can be attached to an AI task or message (hums: "
            + "[id]); the answer holds its id and the melody found in it (tempo, grid, key and bar as for /api/hum/transcribe).", true,
            s is null ? null : async (HttpContext c) => await AiApi.KeepHum(s, c));
        add("GET", "/api/ai/hum/{id}/audio", "ai", "The kept hummed recording, to play it again.", false, s is null ? null : (string id) => AiApi.HumAudio(s, id));
        add("GET", "/api/ai/context/offered", "ai", "For an AI task: the audio files the user offered (length, level, pitch, the path the song uses for them, whether the proposal uses them).",
            false, s is null ? null : (HttpContext c) => AiApi.ContextOffered(s, c));
        add("POST", "/api/ai/attachment", "ai", "Keeps an audio file the user offers to Codex (WAV bytes in the body, or mp3/ogg/flac with "
            + "?extension=; name= is the file name). Nothing of it is in the project: it is only offered to a task (offered: [id]) and "
            + "comes along into the project only when the user chooses so at Accept.", true,
            s is null ? null : async (HttpContext c) => await AiApi.KeepAttachment(s, c));
        add("GET", "/api/ai/attachment/{id}/audio", "ai", "An offered audio file, to listen to before it is given to Codex or taken along.",
            false, s is null ? null : (string id) => AiApi.AttachmentAudio(s, id));
        add("POST", "/api/ai/context/listen", "ai", "For an AI task: like GET listen, with a trial: edits (the format of the edit tool) "
            + "that are applied only in the temporary project of this call, to hear a variant without changing the proposal.", true,
            s is null ? null : async (HttpContext c) => await AiApi.ListenTrial(s, c));
        add("POST", "/api/ai/context/answer", "ai", "For an AI task that answers a question from Koda: delivers the answer as a title, a short answer and the details (markdown) the user can unfold.",
            true, s is null ? null : async (HttpContext c) => await AiApi.ContextAnswer(s, c));
        add("POST", "/api/ai/context/variants", "ai", "For an AI task: offers 2 to 6 alternatives that are all part of the proposal (name, summary, the blocks that "
            + "belong to each, the block to listen to), so the user can compare, hear and keep one.",
            true, s is null ? null : async (HttpContext c) => await AiApi.ContextVariants(s, c));
        add("POST", "/api/ai/context/skip-build", "ai", "For an AI task: honor the user's explicit no-build or no-render request while still validating source changes.",
            true, s is null ? null : async (HttpContext c) => await AiApi.ContextSkipBuild(s, c));
        add("GET", "/api/ai/context/history", "ai", "For an AI task: what the user asked before in this project and what came out (newest first; id= for one request in full with its changes).",
            false, s is null ? null : (HttpContext c) => AiApi.ContextHistory(s, c));
        add("GET", "/api/ai/history", "ai", "The earlier AI requests of this project (newest first), optionally for one song (song=) or containing a word "
            + "(query=), so a new request can continue one (continueFrom).",
            false, s is null ? null : (HttpContext c) => AiApi.History(s, c));
        add("POST", "/api/ai/context/present", "ai", "Presents a clip with optional temporary structured trial edits; reports rendered "
            + "settings and identical audio.", false,
            s is null ? null : async (HttpContext c) => await AiApi.PresentTrial(s, c));
        add("POST", "/api/ai/context/obsolete", "ai", "For an AI task: marks one previously presented sample obsolete with a reason; it remains in the output until the user dismisses it.",
            true, s is null ? null : async (HttpContext c) => await AiApi.ContextObsolete(s, c));
        add("GET", "/api/ai/context/present", "ai", "For an AI task: shows the user a piece of sound (the render of a block, whole or a slice, from the proposal "
            + "or the current project) in the task window.",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextPresent(s, c));
        add("GET", "/api/ai/tasks/{id}/clip/{clip}", "ai", "A clip of sound that Codex presented to the user, to listen to; ?format=wav or "
            + "?format=mp3 (encoded by ffmpeg) downloads it as a file.", false,
            s is null ? null : async (string id, string clip, HttpContext c) => await AiApi.Clip(s, id, clip, c));
        add("GET", "/api/ai/context/beats", "ai", "The beats catalogue (original CC0 grooves) for an AI task, small by default: overview=true, a search with "
            + "genre, family, mood, form, bpm, novelty, energy, text, limit and offset, similar=<id>, id=<id> with parts, or "
            + "queries=[...] for several searches in one call.",
            false, s is null ? null : (HttpContext c) => AiApi.ContextBeats(s, c));
        add("GET", "/api/ai/context/sample-sources", "ai", "For an AI task: where real, legal samples can be found (a DJ scratch, a vinyl crackle, a foley sound) and how "
            + "they come into a project: the rules (CC0 or public domain by default, the source written down, nothing bought "
            + "or downloaded without the owner) and the places with their licence. text=words puts the places that fit "
            + "first. Read-only, no AI.",
            false, s is null ? null : (HttpContext c) => AiApi.ContextSampleSources(s, c));
        add("GET", "/api/ai/context/find-samples", "ai", "For an AI task: finds real samples by itself. AMPLE reads the CC0 search of Freesound (and the public-domain "
            + "search of the Internet Archive) without a sign-in, reads every candidate page and checks its licence, and "
            + "answers with candidates ready for fetch-sample (page and file). text=words (for example dj scratch), "
            + "source=freesound|archive|all, limit up to 8. Read-only; nothing is downloaded.",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextFindSamples(s, c));
        add("GET", "/api/ai/context/fetch-sample", "ai", "For an AI task: fetches a real sample for the proposal. AMPLE reads the page itself and only a CC0 or "
            + "public-domain licence on freesound.org, archive.org or opengameart.org lets the audio file (wav, mp3, ogg, "
            + "flac, aif) through, at most 25 MB, into assets/web of the working copy; the answer has a ready SOURCE.md "
            + "text. no approval is asked because the licence is checked here. browser=true does the same with the signed-in "
            + "browser of AMPLE for a sound that needs a sign-in (it needs the browser permission of the task).",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextFetchSample(s, c));
        add("GET", "/api/ai/context/analyze-audio", "ai", "For an AI task: a deterministic look at one audio file (a project file or workspace/<path>): length, level, "
            + "brightness, pitch of a single note, likely key, tempo and whether it loops in whole bars. Read-only, no AI.",
            false, s is null ? null : (HttpContext c) => AiApi.ContextAnalyzeAudio(s, c));
        add("GET", "/api/ai/context/generate", "ai", "For an AI task: deterministic pattern generators (euclid, groove, arpeggio, bassline, fill) from a small query with a seed. Read-only, no AI.",
            false, s is null ? null : (HttpContext c) => AiApi.ContextGenerate(s, c));
        add("GET", "/api/ai/context/mix-hints", "ai", "For an AI task: mix starting points (volume, pan, filter, EQ, compression, sends) per instrument and genre as "
            + "AMPLE block parameters. Read-only.",
            false, s is null ? null : (HttpContext c) => AiApi.ContextMixHints(s, c));
        add("POST", "/api/ai/context/resolve-notes", "ai", "For an AI task: the notes of a midi-clip, of a sequencer channel or of a note pipeline (expression) in one "
            + "form (count, bars, signature, first notes), and with compare_block / compare_channel / compare_expression "
            + "whether the two are exactly the same (every note, length and setting). Read-only.",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextResolveNotes(s, c));
        add("POST", "/api/ai/context/find-patterns", "ai", "For an AI task: finds a shorter way to write the notes of a midi-clip or a sequencer channel: a rhythm that "
            + "repeats with pitches, velocities and other settings that cycle, as a note pipeline that was evaluated and "
            + "compared with the original. Read-only.",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextFindPatterns(s, c));
        add("GET", "/api/ai/context/component-library", "ai", "For an AI task: searches the library of the proposal (query words, tag, imported=yes|no): every component of "
            + "every .amplec file with description, tags, kind, seal, whether the song imports it, the import line to write "
            + "and the block type to use (an alias when the name is taken).",
            false, s is null ? null : (HttpContext c) => AiApi.ContextComponentLibrary(s, c));
        add("GET", "/api/ai/context/components", "ai", "For an AI task: the components a song of the proposal can see, every version with its seal, signature and "
            + "deprecation, the contract of the default version and the problems of putting them together.",
            false, s is null ? null : (HttpContext c) => AiApi.ContextComponents(s, c));
        add("GET", "/api/ai/context/arrangement-lint", "ai", "For an AI task: which blocks of a song play in which bars, the density per bar and what looks wrong (silent "
            + "bars, harmony without a bass, nothing that builds). Reads only the placements.",
            false, s is null ? null : (HttpContext c) => AiApi.ContextArrangementLint(s, c));
        add("GET", "/api/ai/context/check", "ai", "For an AI task: the errors and warnings that the proposal introduced (the ones the song did not have before); none means it can be handed in.",
            false, s is null ? null : (HttpContext c) => AiApi.ContextCheck(s, c));
        add("POST", "/api/ai/attachments", "ai", "Keeps a file that the user attaches to a message to Koda or the assistant (the raw body "
            + "of the request, ?name=file.png; at most 40 MB, no programs): the answer has the id that the message carries as one of its "
            + "attachments. Pictures are shown to the model, other files are put in the working copy of the task.", true,
            s is null ? null : async (HttpContext c) => await AiApi.KeepMessageAttachment(s, c));
        add("POST", "/api/ai/tasks/{id}/message", "ai", "Goes on with a proposal before it is accepted: while Codex works the message steers it, afterwards it asks "
            + "for a change on top of the proposal as it is now.",
            true, s is null ? null : async (string id, HttpContext c) => await AiApi.TasksMessage(s, id, c));
        add("GET", "/api/ai/context/thought", "ai", "For an AI task: shows the user what the AI is thinking about right now (a short note that replaces the previous one).",
            false, s is null ? null : (HttpContext c) => AiApi.ContextThought(s, c));
        add("GET", "/api/ai/context/revision", "ai", "For an AI task: what one revision of the project history changed against the one before it, or the diff of one file of it.",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextRevision(s, c));
        add("GET", "/api/ai/context/changes-since", "ai", "For a resumed AI task: how the project changed since the working copy was based on it (overview), the diff of "
            + "one file, or import=true to bring the project's version of a file into the copy.",
            false, s is null ? null : async (HttpContext c) => await AiApi.ContextChangesSince(s, c));
        add("GET", "/api/ai/context/file", "ai", "Read-only context for an AI task: a text file of the project (a PDF: its text), in a "
            + "window; an offset reads on past a truncated one.", false,
            s is null ? null : async (HttpContext c) => await AiApi.ContextFile(s, c));
        add("GET", "/api/ai/status", "ai", "Where the AI assistant stands: what the server allows, what the project chose, whether Codex is installed and (with auth=true) whether it is signed in.",
            false, s is null ? null : async (HttpContext c) => await AiApi.Status(s, c));
        add("GET", "/api/ai/models", "ai", "The models Codex offers and the current account's usage limits.", false,
            s is null ? null : async (HttpContext c) => await AiApi.Models(s, c));
        add("GET", "/api/ai/policy", "ai", "What this server allows projects to use of Codex.", false, s is null ? null : () => AiApi.Policy(s));
        add("POST", "/api/ai/policy", "ai", "Changes what this server allows projects to use of Codex (capabilities only: they say what a "
            + "project MAY choose).", true,
            s is null ? null : async (HttpContext c) => await AiApi.SetPolicy(s, c));
        add("POST", "/api/ai/settings", "ai", "Changes the AI settings of the project: the assistant (none, codex-server, codex-device) and the execution "
            + "mode (manual, auto, unsafe). What the server does not allow cannot be chosen; the first use and the first "
            + "unsafe use need an acknowledgement.",
            true, s is null ? null : async (HttpContext c) => await AiApi.Settings(s, c));
        add("POST", "/api/ai/device/start", "ai", "Starts the Codex device flow for this project (its own Codex home) and returns the address and the code to enter.",
            true, s is null ? null : async (HttpContext c) => await AiApi.DeviceStart(s, c));
        add("GET", "/api/ai/device/status", "ai", "The state of the device flow: waiting, linked, failed or cancelled.", false, s is null ? null : () => AiApi.DeviceStatus(s));
        add("POST", "/api/ai/device/cancel", "ai", "Stops a device flow that is waiting.", true, s is null ? null : async () => await AiApi.DeviceCancel(s));
        add("POST", "/api/ai/unlink", "ai", "Removes the Codex identity of this project (its login and its Codex home); the Codex of the user is not touched.",
            true, s is null ? null : async (HttpContext c) => await AiApi.Unlink(s, c));
        add("GET", "/api/ai/sessions", "ai", "Lists the saved assistant sessions for this project.", false, s is null ? null : () => AiApi.Sessions(s));
        add("POST", "/api/ai/sessions", "ai", "Creates a named assistant session; optional conversation archiving is off by default.",
            true, s is null ? null : async (HttpContext c) => await AiApi.PostSessions(s, c));
        add("PATCH", "/api/ai/sessions/{id}", "ai", "Renames a saved assistant session or changes its optional conversation archive.",
            true, s is null ? null : async (string id, HttpContext c) => await AiApi.PatchSessions(s, id, c));
        add("DELETE", "/api/ai/sessions/{id}", "ai", "Deletes an assistant session that has no active or unapplied proposal.", true, s is null ? null : (string id) => AiApi.DeleteSessions(s, id));
        add("GET", "/api/koda/status", "ai", "Koda, the helper: whether Koda has a login of their own (lane own) or shares the lane of the assistant (lane shared), and a device flow that is waiting.",
            false, s is null ? null : () => AiApi.KodaStatus(s));
        add("POST", "/api/koda/login/start", "ai", "Starts the Codex device flow for Koda's own home: an address and a code to enter. The same account as the assistant may be linked a second time.",
            true, s is null ? null : async (HttpContext c) => await AiApi.KodaLoginStart(s, c));
        add("POST", "/api/koda/login/cancel", "ai", "Stops the device flow of Koda that is waiting.", true, s is null ? null : async () => await AiApi.KodaLoginCancel(s));
        add("POST", "/api/koda/unlink", "ai", "Removes Koda's own login; Koda then shares the lane of the assistant.", true, s is null ? null : async () => await AiApi.KodaUnlink(s));
        add("POST", "/api/ai/tasks", "ai", "Asks Codex for a proposal: it works in a temporary copy of the files in scope; the project is "
            + "not changed.", true,
            s is null ? null : async (HttpContext c) => await AiApi.StartTask(s, c));
        add("POST", "/api/ai/tasks/{id}/resume", "ai", "Resumes an interrupted or ended assistant conversation; with fresh=true a new Codex "
            + "session starts in the same working copy and is told what was asked and what is already changed.", true,
            s is null ? null : async (string id, HttpContext c) => await AiApi.ResumeTask(s, id, c));
        add("GET", "/api/ai/tasks", "ai", "The AI tasks of this project, newest first.", false, s is null ? null : () => AiApi.Tasks(s));
        add("GET", "/api/ai/tasks/{id}", "ai", "One AI task: the log (since=N: only the entries after number N; details=1 adds the input "
            + "and output of every tool call, which is large), the approvals Codex waits for, and the proposal with its diff, diagnostics "
            + "and build status.", false,
            s is null ? null : async (string id, HttpContext c) => await AiApi.GetTask(s, id, c));
        add("POST", "/api/ai/tasks/{id}/answer", "ai", "Answers an approval request of Codex: accept, acceptForSession, accept30, "
            + "acceptForProject, decline or cancel.", true,
            s is null ? null : async (string id, HttpContext c) => await AiApi.AnswerTask(s, id, c));
        add("GET", "/api/ai/tasks/{id}/log/{seq}", "ai", "The input and output of one tool call in the log of a task (the log itself leaves "
            + "them out because they are large).", false,
            s is null ? null : (string id, long seq) => AiApi.LogEntry(s, id, seq));
        add("POST", "/api/ai/tasks/{id}/compact", "ai", "Asks Codex to compact its conversation now (between turns); the task shows that it is compacting while it happens.",
            true, s is null ? null : async (string id) => await AiApi.TasksCompact(s, id));
        add("POST", "/api/ai/tasks/{id}/assistant", "ai", "Changes the model and/or the reasoning effort of a running task (as Codex itself "
            + "can); the next turn uses them and Codex is told.", true,
            s is null ? null : async (string id, HttpContext c) => await AiApi.ChangeAssistant(s, id, c));
        add("POST", "/api/ai/tasks/{id}/cancel", "ai", "Stops a task. Nothing in the project changes.", true, s is null ? null : (string id) => AiApi.TasksCancel(s, id));
        add("POST", "/api/ai/tasks/{id}/archive", "ai", "Archives the conversation of a task: its Codex session ends and nothing in the project changes. While the "
            + "working copy and the thread are kept it can be resumed from the Assistant list (see resume in the session "
            + "list). Stop (interrupt) only stops the turn.",
            true, s is null ? null : (string id) => AiApi.TasksArchive(s, id));
        add("POST", "/api/ai/tasks/{id}/interrupt", "ai", "Stops the turn Codex is working on and keeps the conversation open: the next message goes on in the same "
            + "session (unlike cancel, which ends the task).",
            true, s is null ? null : (string id) => AiApi.TasksInterrupt(s, id));
        add("POST", "/api/ai/tasks/{id}/accept", "ai", "Applies the proposal: a checkpoint first, then the other files; the new text of the song is returned for the "
            + "editor. Refused when the project changed since the task began, and when it does not build unless anyway is "
            + "true.",
            true, s is null ? null : async (string id, HttpContext c) => await AiApi.TasksAccept(s, id, c));
        add("POST", "/api/ai/tasks/{id}/accept-selected-continue", "ai", "Accepts selected proposal files after checking them, then "
            + "continues the same Codex conversation with the remaining proposal.", true,
            s is null ? null : async (string id, HttpContext c) => await AiApi.AcceptSelectedContinue(s, id, c));
        add("POST", "/api/ai/tasks/{id}/accept-selected", "ai", "Accepts selected proposal files without starting another Codex turn.", true,
            s is null ? null : async (string id, HttpContext c) => await AiApi.AcceptSelected(s, id, c));
        add("POST", "/api/ai/tasks/{id}/continue", "ai", "Continues only unfinished work using delivered clips and original quantity limits; rejects duplicate running requests.",
            true, s is null ? null : async (string id, HttpContext c) => await AiApi.TasksContinue(s, id, c));
        add("POST", "/api/ai/tasks/{id}/rebase", "ai", "Brings a proposal up to date with a project that changed in the meantime, where the changes do not overlap.",
            true, s is null ? null : async (string id) => await AiApi.TasksRebase(s, id));
        add("POST", "/api/ai/tasks/{id}/reject", "ai", "Throws the proposal away; the project stays as it is.", true, s is null ? null : (string id) => AiApi.TasksReject(s, id));
        add("POST", "/api/ai/tasks/{id}/undo", "ai", "Puts back the files (other than the open song) that an accepted proposal changed.",
            true, s is null ? null : async (string id, HttpContext c) => await AiApi.TasksUndo(s, id, c));
        add("POST", "/api/ai/tasks/{id}/build", "ai", "Builds the proposal in its temporary project so it can be listened to: the whole song, or with block one block and what it needs.",
            true, s is null ? null : async (string id, HttpContext c) => await AiApi.TasksBuild(s, id, c));
        add("GET", "/api/ai/tasks/{id}/text", "ai", "The proposed text of a file of the proposal (as it would be after Accept).",
            false, s is null ? null : (string id, HttpContext c) => AiApi.TasksText(s, id, c));
        add("GET", "/api/ai/tasks/{id}/audio", "ai", "Proposal audio with byte ranges; peaks=N returns a bounded waveform summary instead "
            + "of audio.", false,
            s is null ? null : (string id, HttpContext c) => AiApi.TaskAudio(s, id, c));
        add("POST", "/api/ai/tasks/{id}/clips/{clipId}/obsolete", "ai", "Marks one presented sample obsolete with a reason. It stays visible until the user dismisses it.",
            true, s is null ? null : async (string id, string clipId, HttpContext c) => await AiApi.TasksClipsObsolete(s, id, clipId, c));
        add("POST", "/api/tx/mark", "package", "Sets or clears the Derived export marker of a block in the song text (bake: use the rendered output of this "
            + "block as a boundary; as-is: always include this source as it is; none: clear). It changes the working copy of "
            + "the song like any edit.",
            true, s is null ? null : async (HttpContext c) => await PackageApi.Mark(s, c, events!));
        add("POST", "/api/doc/revert", "documents", "Throws the changes of the working copy away: the song goes back to the text of the saved file.", true,
            s is null ? null : async (HttpContext c) => await DocumentsApi.Revert(s, events, c));
        add("POST", "/api/doc/save-as", "documents", "Writes the working copy of a song to a new song file of the project (an existing name is refused); the open "
            + "song stays as it is.", true,
            s is null ? null : async (HttpContext c) => await DocumentsApi.SaveAs(s, events, c));
        add("POST", "/api/doc/bake-clock-as", "documents", "Bakes the clock values of the last build of a song (or of one block: block) into a NEW song file of the "
            + "project and leaves the open song as it is: the open song stays dynamic and can be the seed of several baked "
            + "songs. An existing name is refused.", true,
            s is null ? null : async (HttpContext c) => await DocumentsApi.BakeClockAs(s, events, c));
        add("GET", "/api/doc/inputs", "documents", "The files each block reads while it builds (sample folders, lyrics, MIDI and audio files, SoundFonts, modules) "
            + "as one stamp per block, a hash of all of them, and the blocks whose seed follows the master seed. The web UI "
            + "compares it to know that a build is out of date after such a file changed, although the song text did not.", false,
            s is null ? null : async (HttpContext c) => await DocumentsApi.Inputs(s, c));
        add("GET", "/api/doc/symbols", "documents", "The outline of a song.", false, s is null ? null : async (HttpContext c) => await DocumentsApi.Symbols(s, c));
        add("GET", "/api/doc/hover", "documents", "Hover text at a position.", false, s is null ? null : async (HttpContext c) => await DocumentsApi.Hover(s, c));
        add("GET", "/api/doc/complete", "documents", "Completions at a position.", false,
            s is null ? null : async (HttpContext c) => await DocumentsApi.Complete(s, c));

        // --- build and takes ---
        add("POST", "/api/build", "build", "Builds a song (the cache decides what is rendered); progress goes to the event stream. An optional override { "
            + "block, name, value } builds with that one parameter replaced, without changing the song, and without events (a "
            + "draft, for listening to an edit before it is applied).", true,
            s is null ? null : async (HttpContext c) => await BuildApi.Build(s, events, c));
        const string BuildTextAbout = "Builds song text that is not a file of the project (the source of a template, to listen to it) as a draft: "
            + "nothing in the project is changed or announced. only builds up to one block and gives its take; intent bake builds at the full rate "
            + "(the takes a remote Studio plays) and stores its takes in the takebank, anything else is a preview.";
        add("POST", "/api/build/text", "build", BuildTextAbout, true, s is null ? null : async (HttpContext c) => await BuildApi.BuildText(s, c));
        // --- storage: overview, clean-up with dry run and progress, soft limit and options ---
        add("GET", "/api/storage", "storage", "What the takebank and the working folders use, what is protected and what could be given back, the options and the state of a clean-up.",
            false, s is null ? null : () => StorageApi.GetOverview(s));
        add("POST", "/api/storage/plan", "storage", "The dry run of a clean-up: takes and data that would go, per reason and per block, what stays protected, free space before and after. "
            + "With song (and withImported) the dry run of Clear the takes of this song.",
            false, s is null ? null : async (HttpContext c) => await StorageApi.PlanClean(s, c));
        add("POST", "/api/storage/clean", "storage", "Starts the clean-up of a dry run in the background (its fingerprint must still match); progress goes to the event stream. "
            + "With song (and withImported) it clears the takes of that song; no build runs meanwhile.",
            true, s is null ? null : async (HttpContext c) => await StorageApi.StartClean(s, c, events!));
        add("POST", "/api/storage/compress", "storage", "Compresses the plain WAV takes of the project in place, losslessly (the takes and their ids do not change), in the background with progress.",
            true, s is null ? null : () => StorageApi.Compress(s, events!));
        add("POST", "/api/storage/move", "storage", "Moves the take data to another folder or drive in the background, with progress (an empty path "
            + "moves it back into the project); a stopped move continues when run again.",
            true, s is null ? null : async (HttpContext c) => await StorageApi.Move(s, c, events!));
        add("GET", "/api/storage/folders", "storage", "The folders outside the project that its storage options name, and what the person decided about each on this computer.",
            false, s is null ? null : () => StorageApi.Folders(s));
        add("POST", "/api/storage/folders", "storage", "Keeps, on this computer, what the person decided about those folders: use it, use another folder, or stay inside the project.",
            true, s is null ? null : async (HttpContext c) => await StorageApi.DecideFolders(s, c));
        add("GET", "/api/storage/status", "storage", "The state and progress of the clean-up.", false, s is null ? null : () => StorageApi.GetStatus(s));
        add("POST", "/api/storage/cancel", "storage", "Stops a running clean-up between items.", true, s is null ? null : () => StorageApi.CancelClean(s));
        add("POST", "/api/storage/settings", "storage", "Changes the storage options of the project (soft limit, how many older takes stay, keep window, archive folder, intermediates).",
            true, s is null ? null : async (HttpContext c) => await StorageApi.SaveSettings(s, c));
        add("GET", "/api/build/estimate", "build", "How big and how long the build of a song would be (an educated guess that learns from earlier builds), and "
            + "whether it fits on the drive of the takebank. Nothing is rendered or stored.", false,
            s is null ? null : async (HttpContext c) => await BuildApi.Estimate(s, c));
        add("GET", "/api/finals", "finals", "The finals of a song (a song without any has one implicit final, full) and what their last render made.",
            false, s is null ? null : (HttpContext c) => FinalsApi.GetFinals(s, c));
        add("POST", "/api/finals", "finals", "Adds a final to a song or changes its definition: the first bar, how many bars, a fade in (beats), a fade out (bars) and the format.",
            true, s is null ? null : async (HttpContext c) => await FinalsApi.SaveFinal(s, c));
        add("POST", "/api/finals/delete", "finals", "Removes a final from a song (an exported file stays).", true, s is null ? null : async (HttpContext c) => await FinalsApi.DeleteFinal(s, c));
        add("POST", "/api/finals/render", "finals", "Renders one final on purpose: the estimate and the disk check, the build, then the kept bars with their fades exported to renders/.",
            true, s is null ? null : async (HttpContext c) => await FinalsApi.RenderFinal(s, c, events!));
        add("GET", "/api/build/status", "build", "Which blocks of a song already have a take (a dry run of the build: nothing is rendered or stored). A block is "
            + "cached (with its take), stale (no take yet), waiting (an input has none) or disabled.", false,
            s is null ? null : async (HttpContext c) => await BuildApi.Status(s, c));
        add("GET", "/api/sound-check", "build", "The sound of the built takes of a song: silent, very quiet, clipping and unheard blocks, the master loudness "
            + "and values that are cut, each with a fix when there is one (nothing is rendered).", false,
            s is null ? null : async (HttpContext c) => await BuildApi.SoundCheck(s, c));
        add("POST", "/api/sound-check/fix", "build", "Puts the fix of a sound finding into the song: a normalize block (fix normalize) or a volume block with a "
            + "lower gain (fix volume:-3) after the block; what read the block now reads the effect.", true,
            s is null ? null : async (HttpContext c) => await BuildApi.SoundCheckFix(s, events, c));
        add("GET", "/api/takes", "takes", "Lists takes, newest first (optionally of one block).", false, s is null ? null : () => TakesApi.List(s));
        add("GET", "/api/takes/{id}", "takes", "One take with its plan and any missing data.", false, s is null ? null : (string id) => TakesApi.Get(s, id));
        add("GET", "/api/takes/{id}/verify", "takes", "Rehashes the data of a take.", false, s is null ? null : async (string id, HttpContext c) => await TakesApi.Verify(s, id, c));
        add("GET", "/api/data/{id}", "takes", "A stored blob (supports range requests for audio; WAV data is served as audio/wav).", false, s is null ? null : (string id) => TakesApi.Data(s, id));
        add("GET", "/api/takes/{id}/download", "takes", "Downloads a take as its original WAV or as a real MP3 encoded by ffmpeg (format=wav|mp3 is required; role=<output name> picks "
            + "one output of the take, such as body or loop-region).",
            false, s is null ? null : async (string id, HttpContext c) => await TakesApi.Download(s, id, c));
        add("POST", "/api/takes/{id}/export", "takes", "Writes the audio of a take to a file in the project (WAV as it is, or MP3 encoded by ffmpeg) through the command bus; "
            + "an existing name is refused. "
            + "With tailOf (the master take of a song with tail on) a longer take ends where that master take ends. "
            + "With download true nothing is written: the file comes back as a download.",
            true,
            s is null ? null : async (string id, HttpContext c) => await TakesApi.Export(s, id, c, events!));
        add("GET", "/api/takes/{id}/peaks", "takes", "Min and max pairs of the audio of a take (points pairs, values -1 to 1; role=<output name> picks "
            + "one output, such as loop-region) for drawing a waveform; computed in one pass over the file and cached.",
            false, s is null ? null : (string id, HttpContext c) => TakesApi.Peaks(s, id, c));
        add("GET", "/api/takes/{id}/control", "takes", "The curve of a control take (a follow, curve or map block), cut down to at most points values for "
            + "drawing a lane: the first bar it belongs to, its unit and the values (a general control from 0 to "
            + "1000, a typed one in its unit times 1000). role=<output name> picks one output (level or gate).",
            false, s is null ? null : (string id, HttpContext c) => TakesApi.Control(s, id, c));
        add("GET", "/api/plans/{id}", "takes", "A stored plan (the complete recipe).", false, s is null ? null : (string id) => TakesApi.Plan(s, id));

        // --- history ---
        add("GET", "/api/history", "history",
            "Branches, tags and the newest checkpoints of the current branch; cutOff names a merge or promote that an earlier run stopped in the middle of.",
            false, s is null ? null : async (HttpContext c) => await HistoryApi.GetHistory(s, c));
        add("POST", "/api/history/checkpoint", "history", "Makes a checkpoint (nothing happens when nothing changed).",
            true, s is null ? null : async (HttpContext c) => await HistoryApi.Checkpoint(s, c, events!));
        add("POST", "/api/history/fork", "history", "Creates a new branch.", true, s is null ? null : async (HttpContext c) => await HistoryApi.Fork(s, c, events!));
        add("POST", "/api/history/go", "history", "Switches the working files to a branch (work without a checkpoint gets one first). Open documents are reloaded.",
            true, s is null ? null : async (HttpContext c) => await HistoryApi.Go(s, c, events!));
        add("GET", "/api/history/graph", "history",
            "Every checkpoint of every branch with its parent, plus branches, tags, the current branch and cutOff as GET /api/history (the history view draws this).",
            false, s is null ? null : async (HttpContext c) => await HistoryApi.Graph(s, c));
        add("GET", "/api/history/diff", "history", "Which files differ between two checkpoints (branch, tag or checkpoint).", false, s is null ? null : (HttpContext c) => HistoryApi.Diff(s, c));
        add("GET", "/api/history/peek", "history", "Reads another checkpoint without changing anything.", false, s is null ? null : async (HttpContext c) => await HistoryApi.Peek(s, c));
        add("POST", "/api/history/tag", "history", "Creates a locked tag.", true, s is null ? null : async (HttpContext c) => await HistoryApi.Tag(s, c, events!));
        add("GET", "/api/history/promote-preview", "history", "What making a branch the main branch would change (from: the branch, garage when left out).",
            false, s is null ? null : (HttpContext c) => HistoryApi.PromotePreview(s, c));
        add("GET", "/api/history/promote-lost", "history", "The checkpoints of studio whose work a branch does not have (from: the branch, garage when left out).",
            false, s is null ? null : (HttpContext c) => HistoryApi.PromoteLost(s, c));
        add("POST", "/api/history/promote", "history", "Replaces studio with a branch (from: the branch, garage when left out). The old studio stays in the history.",
            true, s is null ? null : async (HttpContext c) => await HistoryApi.Promote(s, c, events!));

        // --- control: seeds, variants, regeneration ---
        add("GET", "/api/control/seed", "control", "A seed with its lock state and history.", false, s is null ? null : async (HttpContext c) => await ControlApi.GetSeed(s, c));
        add("POST", "/api/control/seed", "control", "Unlocks, locks, sets or randomizes a seed (a locked seed refuses changes).", true,
            s is null ? null : async (HttpContext c) => await ControlApi.SetSeed(s, c));
        add("GET", "/api/control/block", "control", "Everything the controls need for one block: freeze level, seed with its history, "
            + "selected take, variants, the explainer and open regeneration decisions.", false,
            s is null ? null : async (HttpContext c) => await ControlApi.Block(s, c));
        add("POST", "/api/control/variants/keep", "control", "Keeps a variant (it stays selectable).", true, s is null ? null : async (HttpContext c) => await ControlApi.KeepVariant(s, c));
        add("POST", "/api/control/variants/discard", "control", "Discards a variant (the take stays in the bank until cleanup).", true,
            s is null ? null : async (HttpContext c) => await ControlApi.DiscardVariant(s, c));
        add("POST", "/api/control/variants/preview", "control", "Previews the deterministic field changes for a variant request without "
            + "rendering.", true,
            s is null ? null : async (HttpContext c) => await ControlApi.PreviewVariants(s, c));
        add("POST", "/api/control/variants", "control", "Makes one or more individually indexable takes of a block.", true,
            s is null ? null : async (HttpContext c) => await ControlApi.MakeVariants(s, c));
        add("POST", "/api/control/select", "control", "Selects a take for a block.", true, s is null ? null : async (HttpContext c) => await ControlApi.Select(s, c));
        add("POST", "/api/control/regenerate", "control", "Regenerates a block safely: the selected take stays; a different result becomes "
            + "an open decision (default: restore).", true,
            s is null ? null : async (HttpContext c) => await ControlApi.Regenerate(s, c));
        add("POST", "/api/control/verify-reproduction", "control", "Renders with the reference take's seed and current software/settings, "
            + "compares output bytes and warns on recipe or version changes. Keeps the reference take selected.", true,
            s is null ? null : async (HttpContext c) => await ControlApi.VerifyReproduction(s, c));
        add("POST", "/api/control/decide", "control", "Answers an open regeneration decision: restore (default) or keep-variant. Replacing "
            + "needs the two-step act.", true,
            s is null ? null : async (HttpContext c) => await ControlApi.Decide(s, c));

        // --- dangerous acts: always two steps ---
        add("POST", "/api/acts/drop-line", "acts", "Dry run of dropping a line; returns a token and what to type.",
            false, s is null ? null : async (HttpContext c) => await ActsApi.DropLine(s, c));
        add("POST", "/api/acts/cleanup", "acts", "Dry run of the history cleanup; returns a token and what to type.",
            false, s is null ? null : async (HttpContext c) => await ActsApi.Cleanup(s, c));
        add("POST", "/api/acts/retag", "acts", "Dry run of moving or removing a tag.", false, s is null ? null : async (HttpContext c) => await ActsApi.Retag(s, c));
        add("POST", "/api/acts/replace-take", "acts", "Dry run of replacing the selected take with a regenerated one.",
            false, s is null ? null : async (HttpContext c) => await ActsApi.ReplaceTake(s, c));
        add("POST", "/api/acts/prune-backups", "acts", "Dry run of pruning old backups (the last good one stays); returns a token and what to type.",
            false, s is null ? null : async (HttpContext c) => await ActsApi.PruneBackups(s, c));
        add("POST", "/api/acts/restore-in-place", "acts", "Dry run of restoring a backup into this project; returns a token and what to type.",
            false, s is null ? null : async (HttpContext c) => await ActsApi.RestoreInPlace(s, c));
        add("POST", "/api/acts/unlink-mount", "acts", "Dry run of unlinking a folder from the library (no file is touched); returns a token and what to type.",
            false, s is null ? null : async (HttpContext c) => await ActsApi.UnlinkMount(s, c));
        add("POST", "/api/acts/confirm", "acts", "Second step: confirm a dry run with the token, the typed acceptance and a reason.",
            true, s is null ? null : async (HttpContext c) => await ActsApi.Confirm(s, c, events!));

        // --- game score (adaptive music for a game) ---
        GameRoutes.Declare(add, s, events);

        // --- events and shutdown ---
        add("GET", "/api/events", "events", "Server-sent events: build.progress, build.done, doc.changed, history.changed, files.changed.",
            false, s is null ? null : async (HttpContext c) => await EventsApi.Stream(s, c, events!));
        add("POST", "/api/server/shutdown", "server", "Stops the server and releases the project.", true,
            s is null ? null : () => HealthApi.ServerShutdown(app));
    }

    // a number in a request that does not fit is a FormatException (a 400 for the person), not an OverflowException (a 500)
    internal static ulong ParseUlong(string text, IFormatProvider provider) =>
        ulong.TryParse(text, System.Globalization.NumberStyles.None, provider, out ulong value) ? value : throw new FormatException("a number is not a whole number that fits");

    internal static int ParseInt(string text, IFormatProvider provider) =>
        int.TryParse(text, System.Globalization.NumberStyles.None, provider, out int value) ? value : throw new FormatException("a number is not a whole number that fits");

    internal static int Pos(HttpContext c, string name) => ParseInt(c.Request.Query[name].ToString(), System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Reads a default ACE model of the project settings: the old one when the request does not mention it, empty to clear it, otherwise a family keyword or a .gguf file name.</summary>
    internal static string DefaultModel(JsonElement faer, string name, string blockType, string old)
    {
        if (!faer.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.String)
        {
            return old;
        }

        string model = value.GetString()!.Trim();
        if (model.Length > 0)
        {
            _ = EngineChoice.Parse("local:" + model, blockType);
        }

        return model;
    }

    /// <summary>Replaces (or adds) one parameter of a block in a document that was just parsed. Used by a draft build, which must not touch the song.</summary>
    internal static void ApplyDraftParameter(AmpleDocument doc, string block, string name, string value)
    {
        BlockNode target = doc.Blocks.FirstOrDefault(x => !x.Skipped && x.Name == block) ?? throw new AmpleException("AMP5243", $"There is no block named '{block}'.");
        int index = target.Parameters.FindIndex(p => p.Name == name);
        if (index >= 0)
        {
            target.Parameters[index] = target.Parameters[index] with { Value = value };
        }
        else
        {
            target.Parameters.Add(new Parameter(name, value, -1));
        }
    }

    /// <summary>A seam for tests (null in production): runs after the version was checked and before the lock is taken, so a test can hold two writers
    /// that both passed the first check until both are there (#2725). It gets the document being changed; a test acts on its own document only.</summary>
    internal static Action<DocSession>? AfterPreLockCheck { get; set; }

    /// <summary>
    /// The one way a route changes the working copy of a song (#2533): the version the change was made for is checked (always when
    /// <paramref name="versionRequired"/>, else when the request names one), before and again under the lock of the document; when the change was computed
    /// from a text (<paramref name="basis"/>), that text must still be the working copy; then the new text, the next version, and doc.changed for the other tabs.
    /// </summary>
    /// <returns>The new version.</returns>
    internal static int ChangeDoc(DocSession d, JsonElement body, bool versionRequired, string? basis, Func<string, string> next, EventBus? events)
    {
        bool check = versionRequired || (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("baseVersion", out _));
        if (check) Check(d, body);
        AfterPreLockCheck?.Invoke(d);
        int version;
        lock (d)
        {
            if (check) Check(d, body);
            if (basis is not null && !string.Equals(d.Text, basis, StringComparison.Ordinal))
            {
                throw new AmpleException("AMP5280", "The document changed while the change was prepared; try again.");
            }

            d.Text = next(d.Text);
            version = ++d.Version;
        }

        events?.Publish("doc.changed", new { d.Path, Version = version });
        return version;
    }

    internal static void Check(DocSession d, JsonElement body)
    {
        if (!body.TryGetProperty("baseVersion", out JsonElement v) || v.GetInt32() != d.Version)
        {
            throw new AmpleException("AMP5280", $"The document changed (it is at version {d.Version.ToString(System.Globalization.CultureInfo.InvariantCulture)}); reload it and try again.");
        }
    }

    internal static async Task<ControlService> ControlFor(ProjectSession s, HttpContext c, string? path = null)
    {
        string p = path ?? c.Request.Query["path"].ToString();
        AmpleDocument doc = p.Length == 0 ? Parser.Parse(string.Empty, s.Spec) : s.Parse(await s.DocAsync(p, c.RequestAborted));
        return s.NewControl(doc, await s.RenderersAsync(c.RequestAborted));
    }

    internal static async Task<ProjectManifest> ReadManifest(ProjectSession session, CancellationToken cancellationToken) =>
        await ProjectFile.LoadAsync(Path.Combine(session.Root, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile), cancellationToken).ConfigureAwait(false);

    internal static ProjectManifest ReadManifestSync(ProjectSession session) =>
        ProjectFile.Load(Path.Combine(session.Root, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile));

    internal static ProjectTreeItem[] ProjectTree(ProjectSession session, string folder, int depth, bool showHidden = false)
    {
        List<ProjectTreeItem> children = [];
        foreach (string directory in session.Fs.GetDirectories(folder))
        {
            string name = Path.GetFileName(directory);
            if (name.Equals(".ample", StringComparison.OrdinalIgnoreCase) || (!showHidden && name.StartsWith('.'))) continue;
            // a link (such as a junction to a sample library) is shown, marked as a link, and never entered here: what it holds is not listed
            bool link = session.Fs.GetLinkTarget(directory) is not null;
            string relative = Path.GetRelativePath(session.Root, directory).Replace('\\', '/');
            DateTimeOffset modified = Directory.GetLastWriteTimeUtc(directory);
            children.Add(new ProjectTreeItem(name, relative, "folder", 0, modified, true, depth > 0 && !link ? ProjectTree(session, directory, depth - 1, showHidden) : null, link));
        }

        foreach (string file in session.Fs.GetFiles(folder))
        {
            string name = Path.GetFileName(file);
            if ((!showHidden && (name.StartsWith('.') || (name.Equals("ample.lock", StringComparison.Ordinal) && Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar).Equals(Path.GetFullPath(session.Root).TrimEnd(Path.DirectorySeparatorChar), StringComparison.Ordinal)))) || session.Fs.GetLinkTarget(file) is not null) continue;   // ample.lock is kept by the program: it is shown only with hidden=1
            string relative = Path.GetRelativePath(session.Root, file).Replace('\\', '/');
            string extension = Path.GetExtension(name).ToLowerInvariant();
            string kind = extension switch { ".amplet" => "song", ".module" => "module", ".wav" or ".mp3" or ".flac" or ".ogg" or ".m4a" => "audio", ".mid" or ".midi" => "midi", ".lyr" or ".lrc" or ".srt" => "lyrics", _ => "file" };
            FileInfo info = new(file);
            children.Add(new ProjectTreeItem(name, relative, kind, info.Length, info.LastWriteTimeUtc, false, null, session.Fs.GetLinkTarget(file) is not null));
        }

        return children.OrderBy(item => item.IsDir ? 0 : 1).ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static IEnumerable<string> ProjectSourceFiles(ProjectSession session, string folder)
    {
        foreach (string file in session.Fs.GetFiles(folder))
        {
            if (session.Fs.GetLinkTarget(file) is null) yield return file;
        }

        foreach (string directory in session.Fs.GetDirectories(folder))
        {
            if (Path.GetFileName(directory).Equals(".ample", StringComparison.OrdinalIgnoreCase) || session.Fs.GetLinkTarget(directory) is not null) continue;
            foreach (string file in ProjectSourceFiles(session, directory)) yield return file;
        }
    }

    private static readonly string[] TextExtensions = [".lyr", ".amplelrc", ".lrc", ".chords", ".txt", ".md", ".csv", ".json", ".seq", ".ampleseq", ".amplec", ".ampletracker"];

    /// <summary>The optional set.json next to the WAVs (layersOffered, layersTaken, roundRobinsTaken); null when absent or unreadable.</summary>
    internal static object? SetMeta(string dir)
    {
        string file = Path.Combine(dir, "set.json");
        if (!File.Exists(file))
        {
            return null;
        }

        try
        {
            using JsonDocument d = JsonDocument.Parse(File.ReadAllText(file));
            int Num(string n) => d.RootElement.TryGetProperty(n, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i) ? i : 0;
            return new { layersOffered = Num("layersOffered"), layersTaken = Num("layersTaken"), roundRobinsTaken = Num("roundRobinsTaken") };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Creates a new song with the project defaults of the plugin settings on a settings line (shared by the songs route and the new-file route).</summary>
    internal static async Task<(string Path, int Settings)> CreateSongAsync(ProjectSession s, string name, string? template, CancellationToken ct)
    {
        name = name.Trim();
        if (name.Length == 0 || name.Any(ch => !(char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-')))
        {
            throw new AmpleException("AMP5285", "A song name is letters, digits, _ and - only.");
        }

        string rel = name + ".amplet";
        if (File.Exists(ProjectPath.Resolve(s.Fs, s.Root, rel)))
        {
            throw new AmpleException("AMP5285", $"There is already a song called {rel}.");
        }

        List<string> pairs = [];
        string defaults = Path.Combine(s.Root, ".ample", "plugin-settings.json");
        JsonObject? all = null;
        try { all = File.Exists(defaults) ? StrictJson.Parse(File.ReadAllText(defaults)) as JsonObject : null; }
        catch (JsonException) { /* a damaged file: no defaults, as for every other reader */ }
        if (all is not null)
        {
            foreach ((string plugin, JsonNode? values) in all.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (values is JsonObject o)
                {
                    pairs.AddRange(o.OrderBy(p => p.Key, StringComparer.Ordinal).Where(p => p.Value is not null).Select(p => $"{plugin}.{p.Key} {Ample.Language.Edits.Quote(p.Value is JsonValue jv && jv.TryGetValue(out string? text) ? text : p.Value!.ToJsonString())}"));
                }
            }
        }

        // the starter song (a pad, a bass and a beat through a mixer to the master); the settings line with the project defaults sits between the composition line and the rest
        // another template only when it is asked for by name: without one a new song is the one it has always been
        if (template is not null && !SongTemplates.All.Any(t => t.Id == template)) throw new AmpleException("AMP5285", "There is no song template with that name.");
        SongTemplate from = SongTemplates.Find(template);
        string starter = SongTemplates.Text(from.Id, name, from.Tempo, s.Manifest.MasterSeed);
        int afterComposition = starter.IndexOf('\n', StringComparison.Ordinal) + 1;
        string text2 = starter[..afterComposition] + (pairs.Count > 0 ? $"settings {{ {string.Join("  ", pairs)} }}\n" : string.Empty) + starter[afterComposition..];
        await s.Bus.ExecuteAsync(new WriteFileCommand(rel, text2), ct);
        return (rel, pairs.Count);
    }

    /// <summary>
    /// The folders plugins are started from: the ones that come with AMPLE and the ones the person installed. Never a folder inside the project: a plugin
    /// names the program to run, and a project can hold any file (it can be written through the text-file API or arrive with a project someone else made).
    /// </summary>
    internal static string[] InstalledPluginFolders(string ampleRoot) => AudioTranscriptionJob.InstalledPluginFolders(ampleRoot);   // one list of the machine's plugin folders

    internal static bool TextFile(string rel) => !ProjectPath.IsPrivate(rel) && TextExtensions.Contains(Path.GetExtension(rel).ToLowerInvariant());

    internal static object LibraryView(ProjectSession s)
    {
        IReadOnlyList<Ample.Storage.Library.AssetRecord> assets = s.Library.Assets();
        return new
        {
            home = s.Library.Home,
            mounts = s.Library.Mounts(s.Manifest.Id.ToString("D")),
            assets = assets.Take(5000),
            truncated = assets.Count > 5000,
            duplicates = s.Library.Duplicates().Select(g => g.Select(a => a.Uuid)),
        };
    }

    internal static async Task AddProjectMount(ProjectSession s, string mountId, CancellationToken ct)
    {
        string file = Path.Combine(s.Root, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile);
        ProjectManifest m = await ProjectFile.LoadAsync(file, ct);
        if (!m.Settings.Mounts.Contains(mountId))
        {
            await s.Bus.ExecuteAsync(new SetSettingsCommand(m.Settings with { Mounts = [.. m.Settings.Mounts, mountId] }), ct);
        }
    }

}
