using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Storage.Projects;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// Copy, cut, paste and duplicate of blocks for the web Studio, with the rules of <see cref="BlockCopy"/> and <see cref="BlockPaste"/> that Serendipity has
/// (plan/block-clipboard/PLAN.md). It works on the texts the page sends: the page writes the answer as one change, which Undo takes back. Only a paste from another project
/// brings something into the project, the sound files the blocks name, written when the song takes the text; they stay after an Undo, as in Serendipity.
/// </summary>
internal static class BlockClipApi
{
    // the most the files of one paste from another project may hold together
    private const long MostBytes = 512L * 1024 * 1024;

    /// <summary>Makes a copy, a cut or a paste of blocks. (POST /api/text/blocks)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Run(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        string action = Str(b, "action"), song = Str(b, "song");
        bool module = b.TryGetProperty("module", out JsonElement m) && m.ValueKind == JsonValueKind.True;
        AmpleDocument Parse(string text) =>
            module ? s.ParseModule(new DocSession("text", text)) : s.Parse(new DocSession("text", text), c.RequestAborted);
        // a component file that a paste from another project is about to write: the song is read with its components already
        AmpleDocument WithComing(string text, ComingComponents coming)
        {
            using Ample.Engine.Modules.ModuleService modules = s.Modules();
            return Parser.Parse(text, s.Spec, modules.EditorOptions(text, s.Spec, coming));
        }

        return action switch
        {
            "copy" => Copy(s, b, song, Parse, cut: false),
            "cut" => Copy(s, b, song, Parse, cut: true),
            "paste" or "special" => Paste(s, b, song, new SongEditContext(s.Spec, Parse) { Cancellation = c.RequestAborted, ParseWith = WithComing }),
            _ => throw new AmpleException("AMP5285", "The field 'action' is 'copy', 'cut', 'paste' or 'special'."),
        };
    }

    private static IResult Copy(ProjectSession s, JsonElement b, string song, Func<string, AmpleDocument> parse, bool cut)
    {
        AmpleDocument doc = parse(song);
        IReadOnlyList<string> blocks = Names(b);
        Dictionary<string, (double X, double Y)> places = Places(b);
        string clipboard = BlockCopy.Copy(doc, blocks, name => places.TryGetValue(name, out (double X, double Y) at) ? at : null);
        if (clipboard.Length == 0) throw new AmpleException("AMP5286", "There are no blocks to copy.");
        // the text carries only the id of the copy: a paste in another project of this computer asks the record for the rest
        clipboard = BlockCopyRecords.Keep(s.Library.Home, s.Root, s.Manifest.Id.ToString("D"), clipboard, song, blocks, s.Clock.UtcNow) + clipboard;
        if (!cut) return Ok(new { clipboard, text = (string?)null, message = BlockCopy.Copied(doc, s.Spec, blocks) });
        (string? text, string? error) = BlockCopy.DeleteAndDisconnect(doc, song, blocks, parse);
        if (text is null) throw new AmpleException("AMP5286", error!);
        return Ok(new { clipboard, text = (string?)text, message = $"Cut {BlockCopy.Count(blocks)}." });
    }

    // With 'from' it is a copy of this page: the song as it was is beside it. Otherwise the id on the text may name a copy that a server of this computer kept (with its
    // project, whose files then come along); without that the text is from outside and the rules for that hold.
    private static IResult Paste(ProjectSession s, JsonElement b, string song, SongEditContext context)
    {
        bool duplicate = false;
        BlockPasteWork work;
        BlockPasteChoices? choices = null;
        string? said = null, project = null;
        if (b.TryGetProperty("from", out JsonElement from) && from.ValueKind == JsonValueKind.Object)
        {
            AmpleDocument copied = context.Parse(Str(from, "song"));
            BlockPasteSource source = new(copied, Names(from)) { Places = Places(from), AfterCut = Opt(from, "afterCut") };
            bool same = from.TryGetProperty("same", out JsonElement one) && one.ValueKind == JsonValueKind.True;
            duplicate = from.TryGetProperty("duplicate", out JsonElement twice) && twice.ValueKind == JsonValueKind.True;
            work = new(song, context, source, same ? BlockPasteSort.SameSong : BlockPasteSort.OtherSong, null);
        }
        else
        {
            (string? id, string text) = BlockCopyRecords.Split(Str(b, "text"));
            BlockCopyRecord? record = id is null ? null : BlockCopyRecords.Find(s.Library.Home, id, text, s.Clock.UtcNow);
            RecentProject? known = record is null ? null : Known(s, record);
            if (record is not null && known is not null)
            {
                (work, project) = (OfCopy(s, record, song, context), known.Name);
            }
            else
            {
                (BlockPasteSource? outside, string? refused) = BlockPasteOutside.Read(text, s.Spec, context.Parse(song), (path, set) => PastedFiles.StateOf(s.Root, path, set));
                work = new(song, context, outside ?? throw new AmpleException("AMP5286", refused!), BlockPasteSort.Outside, null);
                choices = BlockPasteChoices.OtherSong;
                if (id is not null) said = " The copy behind this text is not known here (any more): only the text was pasted, no files of another project.";
            }
        }

        // the window Paste special: what it shows is the paste itself, and what it was asked for is written
        bool window = Str(b, "action") == "special";
        PasteSpecialModel? model = window || b.TryGetProperty("choices", out _) ? Chosen(work, b) : null;
        if (window) return Shown(model!);
        BlockPasteResult result = model?.Now().Result ?? work.Plan(choices ?? work.Usual);
        BlockPastePlan plan = result.Plan;
        if (!plan.Ok) throw new AmpleException("AMP5286", plan.Error ?? "Nothing was pasted.");

        // as in Serendipity, code and a new sound are shown before they are written: the page opens its window
        if (model is null && (plan.Code.Count > 0 || plan.SoundChoices.Count > 0)) return Ok(new { special = true });

        if (result.Copies.Count > 0 || result.Uses.Count > 0)
        {
            // the edit that brings this text into the song writes them (PendingPasteFiles)
            s.PasteFiles.Hold(plan.Text!, result.Copies, result.Uses, s.Clock.UtcNow);
            string names = string.Join(", ", result.Copies.Select(c => c.Destination).Take(5)) + (result.Copies.Count > 5 ? ", …" : string.Empty);
            if (result.Copies.Count > 0) said = $" From the project {project}: {names}.";
        }

        return Ok(new
        {
            text = plan.Text,
            names = plan.Names.Select(n => n.To).ToArray(),
            message = BlockCopy.Pasted(duplicate ? "Duplicated" : "Pasted", plan) + said,
        });
    }

    // the choices of the window as the page sends them: only what a person changed, the rest is the usual
    private static PasteSpecialModel Chosen(BlockPasteWork work, JsonElement b)
    {
        JsonElement c = b.TryGetProperty("choices", out JsonElement given) && given.ValueKind == JsonValueKind.Object ? given : default;
        bool Flag(string name) => c.ValueKind == JsonValueKind.Object && c.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.True;
        IEnumerable<(string Id, bool On)> Ticks(string name) => c.ValueKind == JsonValueKind.Object && c.TryGetProperty(name, out JsonElement all) && all.ValueKind == JsonValueKind.Object
            ? all.EnumerateObject().Take(BlockPasteOutside.MaxBlocks).Where(p => p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False).Select(p => (p.Name, p.Value.GetBoolean()))
            : [];
        PasteSpecialModel model = new(work, Opt(b, "onto"));
        foreach ((string id, bool on) in Ticks("blocks")) model.Set(id, on);
        foreach ((string block, bool on) in Ticks("sounds")) model.SetNewSound(block, on);
        if (c.ValueKind == JsonValueKind.Object && c.TryGetProperty("at", out JsonElement at) && at.ValueKind == JsonValueKind.Number
            && at.TryGetInt32(out int bar) && bar is >= 1 and <= 100_000)
        {
            model.At = bar;
        }

        if (!Flag("only") || model.Onto is null) return model;
        model.OnlySettings = true;
        foreach ((string name, bool on) in Ticks("settings")) model.Set(name, on);
        return model;
    }

    private static IResult Shown(PasteSpecialModel model)
    {
        PasteView view = model.Now();
        BlockPastePlan plan = view.Result.Plan;
        return Ok(new
        {
            onto = model.Onto,
            only = model.OnlySettings,
            rows = model.Rows().Select(r => new { id = r.Id, title = r.Title, detail = r.Detail, on = r.On }),
            sounds = model.OnlySettings ? [] : plan.SoundChoices.Select(block => new { block, on = model.TakesNewSound(block) }).ToArray(),
            notes = plan.Notes.Select(n => n.Text),
            error = plan.Ok ? null : plan.Error ?? "Nothing was pasted.",
            joined = view.Joined,
            preview = view.Preview,
            made = plan.Names.Where(n => n.From != n.To).Select(n => n.To),
            count = view.Count,
        });
    }

    // the project of a kept copy, when it still is in this computer's list of projects, at the same place
    private static RecentProject? Known(ProjectSession s, BlockCopyRecord record) => RecentProjects.List(s.Library.Home).FirstOrDefault(
        r => r.Id == record.Project && string.Equals(Path.GetFullPath(r.Path), record.Folder, StringComparison.OrdinalIgnoreCase) && Directory.Exists(Path.Combine(r.Path, ".ample")));

    // the paste as Serendipity makes it from another project: the song as it was at the copy, and the files compared by content
    private static BlockPasteWork OfCopy(ProjectSession s, BlockCopyRecord record, string song, SongEditContext context)
    {
        AmpleDocument copied;
        using (Ample.Engine.Modules.ModuleService theirs = s.Modules(record.Folder))
        {
            copied = Parser.Parse(record.Song, s.Spec, theirs.WrittenOptions(record.Song, s.Spec));
        }

        (BlockPasteWork? work, string? error) = BlockPasteWork.FromProject(
            song, context, new(copied, record.Blocks), record.Folder, s.Root, s.AmpleRoot, context.Cancellation, MostBytes);
        return work ?? throw new AmpleException("AMP5286", error!);
    }

    // counted before anything is read
    private static IReadOnlyList<string> Names(JsonElement e)
    {
        if (!e.TryGetProperty("blocks", out JsonElement blocks) || blocks.ValueKind != JsonValueKind.Array
            || blocks.GetArrayLength() is 0 or > BlockPasteOutside.MaxBlocks || blocks.EnumerateArray().Any(n => n.ValueKind != JsonValueKind.String))
        {
            throw new AmpleException("AMP5285", $"The field 'blocks' is required: the names of 1 to {BlockPasteOutside.MaxBlocks} blocks.");
        }

        return [.. blocks.EnumerateArray().Select(n => n.GetString()!).Distinct(StringComparer.Ordinal)];
    }

    private static Dictionary<string, (double X, double Y)> Places(JsonElement e)
    {
        Dictionary<string, (double X, double Y)> places = new(StringComparer.Ordinal);
        if (!e.TryGetProperty("places", out JsonElement all) || all.ValueKind != JsonValueKind.Object) return places;
        foreach (JsonProperty p in all.EnumerateObject().Take(BlockPasteOutside.MaxBlocks))
        {
            if (p.Value.ValueKind == JsonValueKind.Array && p.Value.GetArrayLength() == 2
                && p.Value[0].ValueKind == JsonValueKind.Number && p.Value[1].ValueKind == JsonValueKind.Number)
            {
                places[p.Name] = (Math.Clamp(p.Value[0].GetDouble(), -1e7, 1e7), Math.Clamp(p.Value[1].GetDouble(), -1e7, 1e7));
            }
        }

        return places;
    }
}
