using System.IO;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// Hearing one voice of a drums block (issue 37), also of a built-in kit, a pack or an .sfz kit, which have no file to play: the engine renders one hit of the voice from a copy of the
/// song that is never saved, so it sounds as it does in the song. A voice that was heard before plays at once.
/// </summary>
public sealed partial class SongDocument
{
    private const int MostVoices = 24;
    private readonly Dictionary<string, byte[]> heardVoices = new(StringComparer.Ordinal);
    private CancellationTokenSource? voiceBuild;

    /// <summary>Plays one voice of a drums block: its file when it has one, else one hit that the engine renders. The newest click wins.</summary>
    /// <param name="block">The drums block.</param>
    /// <param name="voice">The voice.</param>
    public void ListenToVoice(string block, string voice) => _ = ListenToVoiceAsync(block, voice);

    /// <summary>The song with one block that plays one hit of one voice in one bar, or null when the block is not a drums block. Nothing of it is written.</summary>
    /// <param name="text">The song.</param>
    /// <param name="parse">The parser.</param>
    /// <param name="block">The drums block.</param>
    /// <param name="voice">The voice.</param>
    /// <param name="shown">The pattern of the block that is open, or null.</param>
    /// <returns>The text, and what the sound depends on (the same key sounds the same).</returns>
    internal static (string Text, string Key)? OneHit(string text, Func<string, AmpleDocument> parse, string block, string voice, string? shown = null)
    {
        AmpleDocument doc = parse(text);
        if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { Type: "drums" } node) return null;
        // the first hit of the voice as the pattern has it: its strength, and the level, the pan and the tuning of the row
        int version = AmpleVersions.OfBlock(node, AmpleVersions.Of(doc.Project)), steps = DrumPatternBlock.StepsPerBar(node, SongPlaces.BeatsOf(doc.Project, node));
        string grid = ChannelRackSong.DrumPattern(node, shown).Grid;
        DrumVoice row = StepPatterns.ParseDrums(grid, StepPatterns.GridWidth(grid, steps, version), version).Voices.FirstOrDefault(v => v.Name == voice) ?? new DrumVoice(voice, "x", 1);
        char first = row.Steps.FirstOrDefault(SequenceSteps.IsHit) is var hit && hit != default ? hit : 'x';
        string one = StepPatterns.FormatDrums([row with { Steps = first + new string('.', Math.Max(0, steps - 1)), Length = steps, Tokens = null, Rest = string.Empty, Mute = false }], version);
        // what orders or varies the hits goes; the kit, the map, the tuning and the level stay
        HashSet<string> gone = ["pattern", "patterns", "song", "placements", "swing", "steps", "bars", "humanize", "nudge", "feel"];
        foreach (string name in node.Parameters.Where(p => gone.Contains(p.Name) || DrumHelpers.IsVoiceLine(p.Value)).Select(p => p.Name).Distinct(StringComparer.Ordinal).ToList())
        {
            EditResult without = Edits.RemoveParameter(doc, block, name);
            if (!without.Ok) return null;
            text = Edits.Apply(text, without.Edits);
            doc = parse(text);
        }

        EditResult pattern = Edits.SetParameter(doc, block, "pattern", one);
        if (!pattern.Ok) return null;
        text = Edits.Apply(text, pattern.Edits);
        EditResult placed = Edits.SetParts(parse(text), block, [new Part(1, 1, string.Empty)]);
        if (!placed.Ok) return null;
        text = Edits.Apply(text, placed.Edits);
        BlockNode made = parse(text).Blocks.First(b => b.Name == block);
        // song-clock-ok: the piece is one bar at bar 1
        return (text, string.Join('\n', made.Parameters.Select(p => p.Name + " " + p.Value)) + "\n" + (doc.Project?.Tempo ?? 120) + " " + AmpleVersions.Of(doc.Project));
    }

    private async Task ListenToVoiceAsync(string block, string voice)
    {
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is not { Type: "drums" }) return;
        string sample = StepPatterns.VoiceSamplePath(voice, StepPatterns.ParseVoiceMap(WrittenValue(block, "map")), WrittenValue(block, "kit"));
        voiceBuild?.Cancel();
        if (sample.Length > 0 && DrumKitVoices.ReadSample(ProjectRoot, sample) is { } wav)
        {
            NotePreview.Shared.PlaySound(wav, 60, 100);
            Say("Listening to " + sample + ".");
            return;
        }

        string text = editor.Text, path = Path;
        string? shown = RackPattern(block);
        CancellationTokenSource mine = new();
        voiceBuild = mine;
        try
        {
            (string Text, string Key)? hit = await Task.Run(() => OneHit(text, session.Parse, block, voice, shown), mine.Token);
            if (mine.IsCancellationRequested) return;
            if (hit is not { } one)
            {
                Say($"{voice} cannot be played on its own.");
                return;
            }

            if (!heardVoices.TryGetValue(one.Key, out byte[]? sound))
            {
                Say($"Making the sound of {voice}…");
                (WaveSource? source, string message) = await Task.Run(() => session.BuildBlockAsync(path, one.Text, block, mine.Token), mine.Token);
                if (mine.IsCancellationRequested) return;
                if (source is null)
                {
                    Say($"{voice} cannot be played: {message}");   // the reason in the status line, never a silence
                    return;
                }

                sound = await Task.Run(() => Whole(source, mine.Token), mine.Token);
                if (mine.IsCancellationRequested) return;
                if (heardVoices.Count >= MostVoices) heardVoices.Clear();
                heardVoices[one.Key] = sound;
            }

            NotePreview.Shared.PlaySound(sound, 60, 100);
            Say($"Listening to {voice} of {block}.");
        }
        catch (OperationCanceledException)
        {
            // another voice was clicked
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or AmpleException or InvalidDataException or FormatException
            or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            if (!mine.IsCancellationRequested) Say($"{voice} cannot be played: {ex.Message}");
        }
        finally
        {
            if (ReferenceEquals(voiceBuild, mine)) voiceBuild = null;
            mine.Dispose();
        }
    }

    private byte[] Whole(WaveSource source, CancellationToken stop)
    {
        using Stream read = session.OpenBlockSound(source, stop);
        using MemoryStream all = new();
        read.CopyTo(all);
        return all.ToArray();
    }
}
