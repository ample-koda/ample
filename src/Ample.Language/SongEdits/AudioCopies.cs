using System.Globalization;

namespace Ample.Language;

/// <summary>A sound that plays from an audio file in the place of the block that made it, and the way back.</summary>
public static class AudioCopies
{
    /// <summary>
    /// Adds an <c>import-audio</c> with the rendered sound of a block, gives it the cables of that block and switches the block off. The notes and the settings stay in the song.
    /// </summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The block.</param>
    /// <param name="file">The project path of its sound.</param>
    /// <param name="bars">How many bars the sound lasts.</param>
    /// <returns>The result; the new block is chosen.</returns>
    public static SongEditResult Replace(string text, SongEditContext context, string block, string file, int bars)
    {
        EditSteps steps = new(text, context);
        if (steps.Doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return SongEditResult.Refuse($"There is no block {block}.");
        if (Problem(steps.Doc, block) is { } problem) return SongEditResult.Refuse(problem);
        string[] listeners = [.. Listeners(steps.Doc, block)];
        int first = node.Parts.Count > 0 ? node.Parts.Min(p => p.At) : 1;
        int length = Math.Clamp(Math.Max(bars, node.Parts.Count > 0 ? node.Parts.Max(p => p.At + p.Length) - first : 1), 1, Math.Max(1, ClipEdits.LastBar - first + 1));
        string name = LineEdits.FreshName(steps.Doc, block + "-audio");
        string made = string.Create(
            CultureInfo.InvariantCulture, $"import-audio {Edits.Quote(name)} at {first} for {length} {{\n  file \"{file}\"\n}}");
        steps.Do(d => Edits.InsertBlocks(d, made));
        if (node.Parameters.LastOrDefault(p => p.Name == "tint")?.Value is { } tint) steps.Do(d => Edits.SetParameter(d, name, "tint", tint));
        foreach (string listener in listeners) ClipEdits.Reread(steps, listener, block, name);
        steps.Do(d => Edits.AddFlag(d, block, "disabled"));
        SongEditResult result = steps.Result(new SongSelection("clip", [name], 0));
        return result.Ok ? result with { Summary = $"{name} plays the sound of {block}. {block} is off and keeps its notes." } : result;
    }

    /// <summary>Why a block cannot be replaced by its sound, or null when it can.</summary>
    /// <param name="document">The song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The reason, or null.</returns>
    public static string? Problem(AmpleDocument document, string block)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return $"There is no block {block}.";
        if (node.Type == "import-audio") return $"{block} is audio already.";
        if (node.Flags.Contains("disabled")) return $"{block} is off.";
        FromLine[] cables = [.. document.Blocks.SelectMany(b => b.Froms).Where(f => f.Block == block)];
        if (cables.Length == 0) return $"Nothing plays {block}: connect it first.";
        // one file has one sound: a second output (a lane, a control) would be lost
        return cables.All(f => f.Output == "audio") ? null : $"{block} is read by more than its sound ({cables.First(f => f.Output != "audio").RawOutput}).";
    }

    /// <summary>Takes the audio of <see cref="Replace"/> away again: the block that made it is on and has its cables back. The file stays.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="audio">The block with the audio.</param>
    /// <returns>The result; the block that made the sound is chosen.</returns>
    public static SongEditResult Back(string text, SongEditContext context, string audio)
    {
        EditSteps steps = new(text, context);
        if (SourceOf(steps.Doc, audio) is not { } block) return SongEditResult.Refuse($"The block that made {audio} is not in the song, or it is on.");
        string[] listeners = [.. Listeners(steps.Doc, audio)];
        steps.Do(d => Edits.RemoveFlag(d, block, "disabled"));
        foreach (string listener in listeners) ClipEdits.Reread(steps, listener, audio, block);
        steps.Do(d => Edits.RemoveBlock(d, audio));
        SongEditResult result = steps.Result(new SongSelection("clip", [block], 0));
        return result.Ok ? result with { Summary = $"{block} plays again. The file of {audio} is still in the project." } : result;
    }

    /// <summary>The block that is off and whose sound an audio block plays, or null.</summary>
    /// <param name="document">The song.</param>
    /// <param name="audio">The audio block.</param>
    /// <returns>The name, or null.</returns>
    public static string? SourceOf(AmpleDocument document, string audio)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Blocks.FirstOrDefault(b => b.Name == audio)?.Type != "import-audio") return null;
        return document.Blocks.Where(b => b.Flags.Contains("disabled") && audio.StartsWith(b.Name + "-audio", StringComparison.Ordinal)
            && audio[(b.Name.Length + 6)..].All(c => c == '-' || char.IsAsciiDigit(c))).Select(b => b.Name).MaxBy(n => n.Length);
    }

    private static IEnumerable<string> Listeners(AmpleDocument doc, string block) =>
        doc.Blocks.Where(b => b.Froms.Any(f => f.Block == block)).Select(b => b.Name).Distinct(StringComparer.Ordinal);
}
