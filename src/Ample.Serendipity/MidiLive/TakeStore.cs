using System.Globalization;
using System.IO;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// The kept takes of a project with the timing they were played with, in <c>.ample/played-takes.json</c>. They have a file of their own: the state of the
/// interface (<c>ui-state.json</c>) is written whole by the web Studio at every change and is limited to 256 KB, and a take is larger than what belongs there.
/// It is no part of a song or a build. What is read back is text from disk: every number is held to its range and every list to its length.
/// </summary>
internal static class TakeStore
{
    /// <summary>The most takes that are kept.</summary>
    public const int MostTakes = 8;

    /// <summary>The largest file that is written or read.</summary>
    public const int MaxBytes = 2 * 1024 * 1024;

    /// <summary>The song of a take that belongs to none in the project (no file can have this name).</summary>
    public const string NoSong = "?";

    /// <summary>The file inside the project.</summary>
    public const string FilePath = ".ample/played-takes.json";

    /// <summary>The most blocks that are remembered as brought along.</summary>
    public const int MostBrought = 200;

    private const int MostParts = 32;
    private const int MostNotes = 20_000;
    private const int MostPoints = 50_000;
    private const int MostEntries = 40_000;
    private const int LongestText = 600;

    /// <summary>The song of a sound set whose path in the file cannot be one.</summary>
    internal const string UnknownSet = "a song that is not known";
    private const int MostKnobs = 256;
    private const int LongestCurve = 200_000;
    private const double MostValue = 1e9;
    private const double LastBeat = 100_000;

    /// <summary>Reads the takes of a project; what cannot be read is left out.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The takes, the last one last.</returns>
    public static IReadOnlyList<KeptTake> Load(string projectRoot) => Load(projectRoot, Read);

    /// <summary>Reads which blocks came along with the takes of a project.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The blocks, the last one last.</returns>
    public static IReadOnlyList<BroughtBlock> LoadBrought(string projectRoot) => Load(projectRoot, ReadBrought);

    private static List<T> Load<T>(string projectRoot, Func<JsonElement, List<T>> read)
    {
        try
        {
            string path = PathOf(projectRoot);
            FileInfo info = new(path);
            if (!info.Exists || info.Length > MaxBytes) return [];
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(path), new JsonDocumentOptions { MaxDepth = 12 });
            return read(doc.RootElement);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or AmpleException)
        {
            return [];
        }
    }

    /// <summary>Writes the takes of a project; the oldest ones are left out when they do not fit.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="takes">The takes, the last one last.</param>
    /// <param name="brought">The blocks that came along.</param>
    /// <returns>Why the last take could not be kept, or null.</returns>
    public static string? Save(string projectRoot, IReadOnlyList<KeptTake> takes, IReadOnlyList<BroughtBlock>? brought = null)
    {
        try
        {
            List<KeptTake> kept = [.. takes.Where(t => t.Path is not null).TakeLast(MostTakes)];
            byte[] bytes = Write(kept, brought ?? []);
            while (bytes.Length > MaxBytes && kept.Count > 1)
            {
                kept.RemoveAt(0);
                bytes = Write(kept, brought ?? []);
            }

            if (bytes.Length > MaxBytes) return $"The take is larger than {MaxBytes / 1024 / 1024} MB.";
            string path = PathOf(projectRoot);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            SafeFile.Replace(path, bytes);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or AmpleException)
        {
            return ex.Message;
        }
    }

    // the file, resolved inside the project (a link that leads out is refused)
    private static string PathOf(string projectRoot) => ProjectPath.Resolve(new PhysicalFileSystem(), projectRoot, FilePath);

    private static byte[] Write(IReadOnlyList<KeptTake> takes, IReadOnlyList<BroughtBlock> brought)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter json = new(stream))
        {
            json.WriteStartObject();
            json.WriteNumber("version", 1);
            json.WriteStartArray("takes");
            foreach (KeptTake take in takes) Write(json, take);
            json.WriteEndArray();
            json.WriteStartArray("brought");
            foreach (BroughtBlock block in brought)
            {
                json.WriteStartObject();
                json.WriteString("from", block.From);
                json.WriteString("block", block.Block);
                json.WriteString("into", block.Into);
                json.WriteString("name", block.Name);
                json.WriteString("type", block.Type);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        return stream.ToArray();
    }

    private static void Write(Utf8JsonWriter json, KeptTake kept)
    {
        Take take = kept.Take;
        json.WriteStartObject();
        json.WriteString("song", kept.Path);
        json.WriteBoolean("inSong", take.InSong);
        if (take.Made is { } made) json.WriteString("made", made.ToString("O", CultureInfo.InvariantCulture));
        foreach ((string name, double value) in new[]
        {
            ("from", take.From), ("to", take.To), ("beatsPerBar", take.BeatsPerBar), ("loopFrom", take.LoopFrom), ("loopTo", take.LoopTo), ("laps", take.Laps),
        })
        {
            json.WriteNumber(name, Round(value));
        }

        json.WriteStartArray("clips");
        foreach (WrittenClip clip in kept.Clips)
        {
            json.WriteStartObject();
            json.WriteString("target", Word(clip.Target));
            json.WriteString("clip", clip.Clip);
            if (clip.Own) json.WriteBoolean("own", true);
            if (clip.Sound is { } key) json.WriteString("sound", key);
            json.WriteStartArray("notes");
            foreach (string entry in clip.Entries) json.WriteStringValue(entry);
            json.WriteEndArray();
            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteStartArray("knobs");   // points: beat, value and lap in turn
        foreach (KnobLane lane in take.Knobs)
        {
            json.WriteStartObject();
            json.WriteString("block", lane.Block);
            json.WriteString("parameter", lane.Parameter);
            if (lane.From is { } from) json.WriteNumber("from", from);
            json.WriteStartArray("points");
            foreach (KnobPoint p in lane.Points)
            {
                json.WriteNumberValue(Round(p.Beat));
                json.WriteNumberValue(p.Value);
                json.WriteNumberValue(p.Lap);
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteStartArray("curves");
        foreach (WrittenCurve curve in kept.Curves)
        {
            json.WriteStartObject();
            json.WriteString("block", curve.Block);
            json.WriteString("parameter", curve.Parameter);
            if (curve.Before is { } old) json.WriteString("before", old);
            json.WriteString("written", curve.Written);
            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteStartArray("parts");
        foreach (TakePart part in take.Parts) Write(json, part);
        json.WriteEndArray();
        json.WriteEndObject();
    }

    private static void Write(Utf8JsonWriter json, TakePart part)
    {
        json.WriteStartObject();
        json.WriteString("target", Word(part.Target));
        if (part.Block is { } block) json.WriteString("block", block);
        if (part.Sound is { } sound)
        {
            json.WriteStartObject("sound");
            json.WriteString("name", sound.Name);
            if (sound.Block is { } played) json.WriteString("block", played);
            if (sound.Block is not null && sound.SetSong is { } setPath) json.WriteString("set", setPath);
            if (sound.Font is { } font)
            {
                json.WriteString("file", font.File);
                json.WriteNumber("bank", font.Bank);
                json.WriteNumber("program", font.Program);
                json.WriteBoolean("drum", font.Drum);
                if (font.Even) json.WriteBoolean("even", true);
            }

            json.WriteEndObject();
        }

        json.WriteStartArray("notes");   // [start, length, pitch, velocity, lap, then beat and pressure in turn]
        foreach (TakeNote n in part.Notes)
        {
            json.WriteStartArray();
            json.WriteNumberValue(Round(n.Start));
            json.WriteNumberValue(Round(n.Length));
            json.WriteNumberValue(n.Pitch);
            json.WriteNumberValue(n.Velocity);
            json.WriteNumberValue(n.Lap);
            foreach (TakePress p in n.Press)
            {
                json.WriteNumberValue(Round(p.Beat));
                json.WriteNumberValue(p.Value);
            }

            json.WriteEndArray();
        }

        json.WriteEndArray();
        json.WriteStartArray("controllers");
        foreach (TakeLane lane in part.Lanes)
        {
            json.WriteStartObject();
            json.WriteNumber("number", lane.Number);
            json.WriteNumber("initial", lane.Initial);
            json.WriteStartArray("points");   // beat, value and lap in turn
            foreach (TakePoint p in lane.Points)
            {
                json.WriteNumberValue(Round(p.Beat));
                json.WriteNumberValue(p.Value);
                json.WriteNumberValue(p.Lap);
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteEndObject();
    }

    // names only: they are compared with the blocks of a song and never written into one
    private static List<BroughtBlock> ReadBrought(JsonElement root)
    {
        List<BroughtBlock> blocks = [];
        foreach (JsonElement item in Items(root, "brought", MostBrought))
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            if (Word(item, "from") is not { } from || Word(item, "block") is not { } block || Word(item, "into") is not { } into) continue;
            if (Word(item, "name") is { } name && Word(item, "type") is { } type) blocks.Add(new BroughtBlock(from, block, into, name, type));
        }

        return blocks;
    }

    private static List<KeptTake> Read(JsonElement root)
    {
        List<KeptTake> takes = [];
        foreach (JsonElement item in Items(root, "takes", MostTakes))
        {
            if (Text(item, "song") is not { } song || song.Length == 0) continue;
            double from = Number(item, "from", 0, LastBeat, 0), to = Number(item, "to", from, LastBeat, from);
            double loopFrom = Number(item, "loopFrom", 0, LastBeat, 0), loopTo = Number(item, "loopTo", 0, LastBeat, 0);
            int laps = (int)Number(item, "laps", 1, 10_000, 1), points = MostPoints;
            bool inSong = item.TryGetProperty("inSong", out JsonElement flag) && flag.ValueKind == JsonValueKind.True;
            List<TakePart> parts = [.. Items(item, "parts", MostParts).Select(p => ReadPart(p, laps, ref points)).OfType<TakePart>()];
            List<KnobLane> knobs = [.. Items(item, "knobs", MostKnobs).Select(k => ReadKnob(k, laps, ref points)).OfType<KnobLane>()];
            if (parts.Sum(p => p.Notes.Count) == 0 && knobs.Count == 0) continue;
            Take take = new(parts, from, to, Number(item, "beatsPerBar", 0.25, 64, 4), loopTo > loopFrom ? loopFrom : 0, loopTo > loopFrom ? loopTo : 0, laps, inSong)
            {
                Knobs = knobs,
                Made = DateTimeOffset.TryParseExact(Text(item, "made"), "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset made) ? made : null,
            };
            takes.Add(new KeptTake(take, ReadClips(item), song, song) { Curves = [.. Items(item, "curves", MostKnobs).Select(ReadCurve).OfType<WrittenCurve>()] });
        }

        return takes;
    }

    private static TakePart? ReadPart(JsonElement item, int laps, ref int points)
    {
        if (Target(item) is not { } target) return null;
        List<TakeNote> notes = [];
        foreach (JsonElement row in Items(item, "notes", MostNotes))
        {
            List<double> n = Numbers(row, Math.Min(5 + (2 * points), 5 + (2 * MostPoints)));
            if (n.Count < 5) continue;
            List<TakePress> press = [];
            for (int i = 5; i + 1 < n.Count; i += 2) press.Add(new TakePress(Math.Clamp(n[i], 0, LastBeat), Whole(n[i + 1], 0, 127)));
            points -= press.Count;
            double start = Math.Clamp(n[0], 0, LastBeat), length = Math.Clamp(n[1], 0.001, LastBeat);
            notes.Add(new TakeNote(start, length, Whole(n[2], 0, 127), Whole(n[3], 1, 127), Whole(n[4], 0, laps - 1), press));
        }

        List<TakeLane> lanes = [];
        foreach (JsonElement row in Items(item, "controllers", 129))
        {
            int number = (int)Number(row, "number", -1000, 1000, -2), most = number == TakeLane.Bend ? 16383 : 127;
            if (number is < TakeLane.Bend or > 119 || lanes.Any(l => l.Number == number) || !row.TryGetProperty("points", out JsonElement list)) continue;
            List<double> n = Numbers(list, 3 * points);
            List<TakePoint> made = [];
            for (int i = 0; i + 2 < n.Count; i += 3) made.Add(new TakePoint(Math.Clamp(n[i], 0, LastBeat), Whole(n[i + 1], 0, most), Whole(n[i + 2], 0, laps - 1)));
            points -= made.Count;
            lanes.Add(new TakeLane(number, (int)Number(row, "initial", 0, most, TakeLane.Rest(number) ?? 0), made));
        }

        string? block = Text(item, "block");
        return new TakePart(target, block, notes, lanes) { Sound = ReadSound(item) };
    }

    private static KnobLane? ReadKnob(JsonElement row, int laps, ref int points)
    {
        if (row.ValueKind != JsonValueKind.Object || Word(row, "block") is not { } block || Parameter(row) is not { } parameter || !row.TryGetProperty("points", out JsonElement list)) return null;
        List<double> n = Numbers(list, 3 * points);
        List<KnobPoint> made = [];
        for (int i = 0; i + 2 < n.Count; i += 3) made.Add(new KnobPoint(Math.Clamp(n[i], 0, LastBeat), Math.Clamp(n[i + 1], -MostValue, MostValue), Whole(n[i + 2], 0, laps - 1)));
        points -= made.Count;
        double? from = row.TryGetProperty("from", out JsonElement stood) && stood.ValueKind == JsonValueKind.Number && stood.TryGetDouble(out double value) && double.IsFinite(value)
            ? Math.Clamp(value, -MostValue, MostValue) : null;
        return made.Count > 0 ? new KnobLane(block, parameter, made) { From = from } : null;
    }

    private static WrittenCurve? ReadCurve(JsonElement row)
    {
        if (row.ValueKind != JsonValueKind.Object || Word(row, "block") is not { } block || Parameter(row) is not { } parameter) return null;
        string? before = Text(row, "before"), written = Text(row, "written");
        // it goes into the song when the take is kept again: one value of a parameter, never a line or a block
        bool IsValue(string text) => text.Length is > 0 and <= LongestCurve && !text.AsSpan().ContainsAny("{}#") && !text.Any(char.IsControl) && text.Count(c => c == '"') % 2 == 0;
        return written is not null && IsValue(written) && (before is null || IsValue(before)) ? new WrittenCurve(block, parameter, before, written) : null;
    }

    // a parameter is a word, with the section it is in: filter1.cutoff
    private static string? Parameter(JsonElement row) =>
        row.ValueKind == JsonValueKind.Object && Text(row, "parameter") is { Length: > 0 and < 128 } text && text.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.') ? text : null;

    private static TakenSound? ReadSound(JsonElement part)
    {
        if (!part.TryGetProperty("sound", out JsonElement item) || item.ValueKind != JsonValueKind.Object || Word(item, "name") is not { } name) return null;
        string? block = Word(item, "block"), file = Word(item, "file");
        if (item.TryGetProperty("file", out _) && file is null) return null;
        bool drum = item.TryGetProperty("drum", out JsonElement flag) && flag.ValueKind == JsonValueKind.True;
        bool even = item.TryGetProperty("even", out JsonElement level) && level.ValueKind == JsonValueKind.True;   // a take of before 2026-12-24 keeps the level it was played at
        int bank = (int)Number(item, "bank", 0, 16383, 0), program = (int)Number(item, "program", 0, 127, 0);
        Ample.Audio.Live.LiveSoundFontChoice? font = file is null ? null : new(file, bank, program, drum, Even: even);
        // the song of a sound set; an old file has none and reads as before. A text that is no song path stays a set that cannot be found: the block is never one of the song
        string? set = !item.TryGetProperty("set", out _) ? null : Text(item, "set") is { } path && SoundSets.IsSongPath(path) ? path : UnknownSet;
        return new TakenSound(block, name, font) { SetPath = set };
    }

    // a name from the file can come in a song: one word or one line of words, never a quote, a brace or a line break
    private static string? Word(JsonElement item, string name) =>
        Text(item, name) is { Length: > 0 and <= LongestText } text && !text.AsSpan().ContainsAny("\r\n{}\"#") ? text : null;

    private static List<WrittenClip> ReadClips(JsonElement item)
    {
        List<WrittenClip> clips = [];
        foreach (JsonElement row in Items(item, "clips", MostParts))
        {
            if (Target(row) is not { } target || Text(row, "clip") is not { } clip) continue;
            IEnumerable<string?> entries = Items(row, "notes", MostEntries).Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() : null);
            string? sound = Text(row, "sound") is { Length: > 0 and <= LongestText } key ? key : null;
            clips.Add(new WrittenClip(target, clip, [.. entries.OfType<string>().Where(e => e.Length <= LongestText)])
            {
                Sound = sound,
                Own = row.TryGetProperty("own", out JsonElement own) && own.ValueKind == JsonValueKind.True,
            });
        }

        return clips;
    }

    private static IEnumerable<JsonElement> Items(JsonElement of, string name, int most) =>
        of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out JsonElement list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().Take(most) : [];

    private static List<double> Numbers(JsonElement list, int most)
    {
        List<double> numbers = [];
        if (list.ValueKind != JsonValueKind.Array) return numbers;
        foreach (JsonElement e in list.EnumerateArray())
        {
            if (numbers.Count >= most || e.ValueKind != JsonValueKind.Number || !e.TryGetDouble(out double n) || !double.IsFinite(n)) break;
            numbers.Add(n);
        }

        return numbers;
    }

    private static double Number(JsonElement of, string name, double min, double max, double missing)
    {
        if (of.ValueKind != JsonValueKind.Object || !of.TryGetProperty(name, out JsonElement e) || e.ValueKind != JsonValueKind.Number) return missing;
        return e.TryGetDouble(out double n) && double.IsFinite(n) ? Math.Clamp(n, min, max) : missing;
    }

    private static string? Text(JsonElement of, string name) =>
        of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out JsonElement e) && e.ValueKind == JsonValueKind.String && e.GetString() is { Length: <= LongestText } text ? text : null;

    private static LiveTarget? Target(JsonElement of) =>
        of.ValueKind != JsonValueKind.Object ? null : Text(of, "target") switch { "melody" => LiveTarget.Melody, "drums" => LiveTarget.Drums, _ => null };

    private static string Word(LiveTarget target) => target == LiveTarget.Drums ? "drums" : "melody";

    private static int Whole(double value, int min, int max) => (int)Math.Clamp(Math.Round(value), min, max);

    private static double Round(double value) => Math.Round(value, 5);
}
