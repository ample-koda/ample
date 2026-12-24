using System.Text.Json;
using Ample.Audio.IO;
using Ample.Audio.Midi;
using Ample.Core.Abstractions;
using Ample.Engine.Midi;
using Ample.Language;
using Ample.Storage.BlackBox;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// Brings a song from another program in (issue 65): what a MIDI file holds, and the song that is made from it and from exported audio tracks. The rules are those of
/// <see cref="SongMigration"/>, the same as in the native Studio. No project file of another program is read.
/// </summary>
internal static class MigrationApi
{
    /// <summary>Reads what a MIDI file would bring; nothing is kept. (POST /api/migrate/midi)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request: the bytes of the file, and audio (a name per WAV) in the query.</param>
    /// <returns>The tracks with what each becomes at first, the tempo, the meter and the instruments.</returns>
    internal static async Task<IResult> Midi(ProjectSession s, HttpContext c)
    {
        long most = SmfLimits.Standard.MaxFileBytes;
        Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature? limit = c.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
        if (limit is { IsReadOnly: false }) limit.MaxRequestBodySize = most;
        if (c.Request.ContentLength > most) throw new AmpleException("AMP5501", "The MIDI file exceeds the supported size limit.");
        await using MemoryStream buffer = new();
        byte[] chunk = new byte[81920];
        int read;
        while ((read = await c.Request.Body.ReadAsync(chunk, c.RequestAborted)) > 0)
        {
            if (buffer.Length + read > most) throw new AmpleException("AMP5501", "The MIDI file exceeds the supported size limit.");
            await buffer.WriteAsync(chunk.AsMemory(0, read), c.RequestAborted);
        }

        MigrationMidi midi = Read(buffer.ToArray(), s.Spec);
        IReadOnlyList<MigrationChoice> first = SongMigration.FirstChoices(midi, c.Request.Query["audio"].OfType<string>().Take(SongMigration.MaxLines));
        return Ok(new
        {
            tracks = midi.Tracks.Select((t, i) => new { t.Index, t.Name, t.Notes, t.Drums, becomes = first[i].Instrument }),
            tempo = midi.Timeline.Tempo,
            meter = $"{midi.Timeline.Meter.Top}/{midi.Timeline.Meter.Bottom}",
            changes = midi.Timeline.Entries.Count,
            instruments = SongMigration.Instruments.Select(i => new { i.Id, i.Label }),
        });
    }

    /// <summary>Makes a new song from files that are in the project. (POST /api/migrate/song)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio.</param>
    /// <param name="c">The request: name, midi (a path or null), choices (track, instrument) and audio (name, path).</param>
    /// <returns>The path of the song, its lines and what the person should know.</returns>
    internal static async Task<IResult> Song(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement b = await Body(c);
        string name = Str(b, "name").Trim();
        if (name.Length is 0 or > 80 || name.Any(ch => !(char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-'))) throw new AmpleException("AMP5285", "A song name is letters, digits, _ and - only.");
        string rel = name + ".amplet";
        if (File.Exists(ProjectPath.Resolve(s.Fs, s.Root, rel))) throw new AmpleException("AMP5285", $"There is already a song called {rel}.");
        string? midiPath = Opt(b, "midi");
        MigrationMidi? midi = null;
        if (midiPath is not null)
        {
            string file = SourceFile(s, midiPath, ".mid", ".midi");
            if (new FileInfo(file).Length > SmfLimits.Standard.MaxFileBytes) throw new AmpleException("AMP5501", "The MIDI file exceeds the supported size limit.");
            midi = Read(await File.ReadAllBytesAsync(file, c.RequestAborted), s.Spec);
        }

        List<MigrationChoice> choices = [];
        foreach (JsonElement choice in List(b, "choices"))
        {
            if (!choice.TryGetProperty("track", out JsonElement track) || !track.TryGetInt32(out int index)) throw new AmpleException("AMP5285", "A choice names the number of its track.");
            choices.Add(new MigrationChoice(index, Str(choice, "instrument")));
        }

        List<MigrationAudio> audio = [];
        foreach (JsonElement sound in List(b, "audio"))
        {
            string path = Str(sound, "path");
            await using FileStream wav = File.OpenRead(SourceFile(s, path, ".wav"));
            (double seconds, _) = SongMigration.LengthOf(wav) ?? throw new AmpleException("AMP5285", $"{Path.GetFileName(path)} is not a WAV file that can be read.");
            audio.Add(new MigrationAudio(Str(sound, "name"), path.Replace('\\', '/').Trim('/'), seconds));
        }

        MigrationResult made = SongMigration.Make(name, s.Manifest.MasterSeed, midi, midiPath?.Replace('\\', '/').Trim('/'), choices, audio, s.ParseWritten, s.Spec);
        if (made.Song is null) throw new AmpleException("AMP5285", made.Problem ?? "The song could not be made.");
        await s.Bus.ExecuteAsync(new WriteFileCommand(rel, made.Song), c.RequestAborted);
        events?.Publish("files.changed", new { paths = new[] { rel } });
        return Ok(new { path = rel, lines = made.Lines, notes = made.Notes });
    }

    private static JsonElement[] List(JsonElement body, string name)
    {
        if (!body.TryGetProperty(name, out JsonElement list) || list.ValueKind != JsonValueKind.Array) return [];
        if (list.GetArrayLength() > SongMigration.MaxLines) throw new AmpleException("AMP5285", $"A song gets at most {SongMigration.MaxLines} tracks at once.");
        return [.. list.EnumerateArray()];
    }

    // a file the page put in the project: inside it, not in the private folder, not through a link, and of the kind that is asked for
    private static string SourceFile(ProjectSession s, string path, params string[] extensions)
    {
        string full = ProjectPath.Resolve(s.Fs, s.Root, path);
        if (ProjectPath.IsPrivate(path, anyDepth: true) || HasProjectLink(s.Fs, s.Root, path)) throw new AmpleException("AMP5285", "That file cannot be used.");
        if (!extensions.Contains(Path.GetExtension(path).ToLowerInvariant(), StringComparer.Ordinal) || !File.Exists(full))
            throw new AmpleException("AMP5243", $"There is no {extensions[0]} file {Path.GetFileName(path)} in the project.");
        return full;
    }

    private static MigrationMidi Read(byte[] bytes, SpecData spec)
    {
        try
        {
            return SongMigration.Read(bytes, spec);
        }
        catch (SmfFormatException ex)
        {
            throw new AmpleException("AMP5501", ex.Message);
        }
    }
}
