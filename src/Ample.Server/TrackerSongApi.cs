using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Engine.Engine;
using Ample.Engine.Tracker;
using Ample.Language;
using Ample.Tracker;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// What goes on between a tracker and the song around it, for the editor in the browser: notes of a block that become rows, sound of a block that becomes a sample or an
/// instrument, and an instrument that goes to a block of its own. It only makes things: the answer has the new text of the song or the commands, and the bytes of the files.
/// The page puts them in as one step of its own Undo. The Studio does the same with the same classes of Ample.Engine.Tracker.
/// </summary>
internal static class TrackerSongApi
{
    /// <summary>Makes something of a tracker and a song; nothing is written. (POST /api/tracker/song)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request: <c>action</c> and what it needs.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Make(ProjectSession s, HttpContext c)
    {
        CancellationToken token = c.RequestAborted;
        JsonElement body = await Body(c).ConfigureAwait(false);
        string action = Str(body, "action");
        DocSession song = await s.DocAsync(Str(body, "song"), token).ConfigureAwait(false);
        string text = song.Text;
        return action switch
        {
            "blocks" => Blocks(s, text, body),
            "channels" => Ok(new { channels = TrackerFromSong.Channels(Read(s, text), Str(body, "from"), TrackerApi.FilesOf(s)) }),
            "notes" => await NotesAsync(s, text, body, token).ConfigureAwait(false),
            "bars" => await BarsAsync(s, text, body, token).ConfigureAwait(false),
            "record" => await RecordAsync(s, text, body, token).ConfigureAwait(false),
            "play-with" or "use" or "sampler" or "extract" or "embed" or "editable" or "tempo" => await ActAsync(s, song, text, action, body, token).ConfigureAwait(false),
            _ => throw new AmpleException("AMP5458", "The action is one of blocks, channels, notes, bars, record, play-with, use, sampler, extract, embed, editable, tempo."),
        };
    }

    private static IResult Blocks(ProjectSession s, string text, JsonElement body)
    {
        AmpleDocument doc = Read(s, text);
        TrackerSoundOfSong sound = Sound(s);
        return Ok(new { blocks = Opt(body, "for") == "instrument" ? sound.Playable(doc) : sound.Sounding(doc) });
    }

    // without a place the answer says how many notes there are and over how many channels they go; with one it has the fill lines
    private static async Task<IResult> NotesAsync(ProjectSession s, string text, JsonElement body, CancellationToken token)
    {
        string from = Str(body, "from"), channel = Opt(body, "channel") ?? string.Empty;
        IReadOnlyList<PipeNote> notes = await Task.Run(() => TrackerFromSong.NotesAsync(Read(s, text), from, channel, TrackerApi.FilesOf(s), s.Spec, token), token).ConfigureAwait(false);
        if (notes.Count == 0) throw new AmpleException("AMP5458", $"{from} plays no notes there.");
        int voices = TrackerFromSong.Voices(notes).Count;
        if (!body.TryGetProperty("to", out JsonElement to)) return Ok(new { count = notes.Count, voices });
        (TrackerTarget target, _) = await TrackerApi.TargetAsync(s, Opt(to, "path"), Opt(to, "song"), Opt(to, "block"), token).ConfigureAwait(false);
        NotePipeline.Context? place = target.Block.NoteContext?.Invoke();
        ClipBars bars = place?.Bars ?? ClipBars.Of((double)(place?.BeatsPerBar ?? 4));
        TrackerFillPlan plan = TrackerFromSong.Fill(
            target.Module, notes, Whole(body, "pattern", 0, 3_999), Whole(body, "toChannel", 1, 255), Whole(body, "row", 0, 1_023), Whole(body, "instrument", 1, 255), bars);
        if (plan.Problem is { } problem) throw new AmpleException("AMP5458", problem);
        return Ok(new { count = notes.Count, voices, lines = plan.Lines, said = plan.Said() });
    }

    private static async Task<IResult> BarsAsync(ProjectSession s, string text, JsonElement body, CancellationToken token)
    {
        TrackerSongSound sound = await Sound(s)
            .BarsAsync(text, Str(body, "from"), Whole(body, "first", 1, 100_000), Whole(body, "bars", 1, 256), token).ConfigureAwait(false);
        return Results.File(sound.ToWav(), "audio/wav");
    }

    // the paths are chosen by the page, which knows the folder of the text; the commands name them in the order of the notes
    private static async Task<IResult> RecordAsync(ProjectSession s, string text, JsonElement body, CancellationToken token)
    {
        string from = Str(body, "from"), folder = Opt(body, "folder") ?? string.Empty;
        TrackerRecordOptions options = new(
            Whole(body, "low", 0, 119), Whole(body, "high", 0, 119), Whole(body, "step", 1, 12), Real(body, "hold", 0.05, 30), Real(body, "tail", 0, 30), Whole(body, "velocity", 1, 127));
        if (options.Problem() is { } wrong) throw new AmpleException("AMP5458", wrong);
        JsonElement to = body.TryGetProperty("to", out JsonElement named) ? named : throw new AmpleException("AMP5458", "Name the tracker that gets the instrument in to.");
        (TrackerTarget target, _) = await TrackerApi.TargetAsync(s, Opt(to, "path"), Opt(to, "song"), Opt(to, "block"), token).ConfigureAwait(false);
        (_, string? cannot) = TrackerSoundOfSong.Instrument(target.Module, from, [(60, "a.wav", 44_100)]);   // before a long build, not behind it
        if (cannot is not null) throw new AmpleException("AMP5458", cannot);
        IReadOnlyList<(int Note, TrackerSongSound Sound)> notes = await Sound(s).NotesAsync(text, from, options, token).ConfigureAwait(false);
        string stem = TrackerNewFiles.SafeStem(from), directory = target.InSong ? string.Empty : target.Path[..(target.Path.LastIndexOf('/') + 1)];
        List<(string Path, byte[] Bytes)> files = [];
        List<(int, string, int)> recorded = [];
        List<string> taken = [];
        foreach ((int note, TrackerSongSound sound) in notes)
        {
            string name = $"{stem}-{note.ToString("000", CultureInfo.InvariantCulture)}.wav";
            string wanted = TrackerPaths.Beside(folder, name) ?? throw new AmpleException("AMP5201", "The folder is not in the project.");
            string path = TrackerNewFiles.Free(s.Root, wanted, taken) ?? throw new AmpleException("AMP5243", "There are too many files with this name.");
            taken.Add(path);
            files.Add((path, sound.ToWav()));
            recorded.Add((note, directory.Length > 0 && path.StartsWith(directory, StringComparison.Ordinal) ? path[directory.Length..] : path, sound.Rate));
        }

        (IReadOnlyList<TrackerEditCommand> commands, string? problem) = TrackerSoundOfSong.Instrument(target.Module, from, recorded);
        if (problem is not null) throw new AmpleException("AMP5458", problem);
        return Ok(new { instrument = target.Module.Instruments.Length + 1, commands = commands.Select(x => JsonNode.Parse(x.ToJson())), files = Sent(files) });
    }

    private static async Task<IResult> ActAsync(ProjectSession s, DocSession song, string text, string action, JsonElement body, CancellationToken token)
    {
        Check(song, body);
        string block = Str(body, "block");
        if (action is "extract" or "embed" or "editable" or "tempo") return await MoveAsync(s, text, action, block, token).ConfigureAwait(false);
        int instrument = Whole(body, "instrument", 1, 255);
        TrackerSongActions actions = new(s.ParseWritten, s.Spec);
        TrackerSongAction made;
        if (action == "play-with")
        {
            string type = Str(body, "type");
            if (type is not ("synth" or "sampler")) throw new AmpleException("AMP5458", "The type is synth or sampler.");
            made = actions.PlayWithBlock(text, block, instrument, type);
        }
        else if (action == "use")
        {
            made = actions.UseInSong(text, block, instrument);
        }
        else
        {
            (TrackerTarget target, _) = await TrackerApi.TargetAsync(s, null, Str(body, "song"), block, token).ConfigureAwait(false);
            string folder = TrackerPaths.Beside(Opt(body, "folder") ?? TrackerImporter.Folder + "/" + TrackerNewFiles.SafeStem(block), "a.wav")
                ?? throw new AmpleException("AMP5201", "The folder is not in the project.");
            List<string> taken = [];
            made = actions.MakeSampler(text, block, target.Module, instrument, folder[..folder.LastIndexOf('/')], wanted =>
            {
                string? free = TrackerNewFiles.Free(s.Root, wanted, taken);
                if (free is not null) taken.Add(free);
                return free;
            });
        }

        return Answer(made);
    }

    // where the music of a block is kept: in the song, in a text or in a module
    private static async Task<IResult> MoveAsync(ProjectSession s, string text, string action, string block, CancellationToken token)
    {
        List<string> taken = [];
        TrackerMusicMoves moves = new(TrackerApi.FilesOf(s), s.ParseWritten, s.Spec, wanted =>
        {
            string? free = TrackerNewFiles.Free(s.Root, wanted, taken);
            if (free is not null) taken.Add(free);
            return free;
        });
        return Answer(await Task.Run(
            () => action switch
            {
                "extract" => moves.Extract(text, block),
                "embed" => moves.Embed(text, block, token),
                "editable" => moves.Editable(text, block, inline: false, token),
                _ => moves.Tempo(text, block, token),
            },
            token).ConfigureAwait(false));
    }

    private static IResult Answer(TrackerSongAction made)
    {
        if (made.Problem is { } problem) throw new AmpleException("AMP5458", problem);
        return Ok(new { text = made.Song, made.Block, made.Lost, files = Sent(made.Files) });
    }

    private static IEnumerable<object> Sent(IReadOnlyList<(string Path, byte[] Bytes)> files) => files.Select(f => new { f.Path, data = Convert.ToBase64String(f.Bytes) });

    private static AmpleDocument Read(ProjectSession s, string text) => AmpleVersions.ForBuild(s.Modules().ParseExpanded(text, s.Spec));

    // the build is the project's own, so the takes that it makes are found again by the next build
    private static TrackerSoundOfSong Sound(ProjectSession s) => new(text => Read(s, text), s.Spec, async (doc, options, token) =>
    {
        IReadOnlyList<IBlockRenderer> renderers = await s.RenderersAsync(token).ConfigureAwait(false);
        BuildOptions mine = options with { ExtraRenderers = renderers, Control = s.NewControl(doc, renderers), ModuleSources = s.ModuleSources() };
        return (await s.Engine.BuildAsync(doc, mine, token).ConfigureAwait(false), s.Bank);
    });

    private static int Whole(JsonElement body, string name, int least, int most) =>
        body.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int number) && number >= least && number <= most
            ? number
            : throw new AmpleException("AMP5458", FormattableString.Invariant($"{name} is a whole number from {least} to {most}."));

    private static double Real(JsonElement body, string name, double least, double most) =>
        body.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double number) && number >= least && number <= most
            ? number
            : throw new AmpleException("AMP5458", FormattableString.Invariant($"{name} is a number from {least} to {most}."));
}
