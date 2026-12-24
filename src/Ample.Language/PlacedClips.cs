using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>Where a clip begins: a bar of the song and a part of it. Everything that reads or writes the place of a clip in the Playlist goes through this and <see cref="PlacedClips"/>.</summary>
/// <param name="Bar">The bar, from 1.</param>
/// <param name="In">How far into the bar, in millionths of a quarter note.</param>
public readonly record struct ClipSpot(int Bar, long In)
{
    /// <summary>The spot of a time in a song whose bars are all as long.</summary>
    /// <param name="at">The time from the start of the song, in millionths of a quarter note.</param>
    /// <param name="bar">The length of a bar.</param>
    /// <returns>The spot.</returns>
    public static ClipSpot Of(long at, long bar)
    {
        long whole = Math.DivRem(at, bar, out long rest);
        return new ClipSpot(checked((int)whole + 1), rest);
    }

    /// <summary>The time from the start of the song.</summary>
    /// <param name="bar">The length of a bar.</param>
    /// <returns>In millionths of a quarter note.</returns>
    public long Time(long bar) => ((Bar - 1L) * bar) + In;
}

/// <summary>A clip that the Playlist placed, in millionths of a quarter note.</summary>
/// <param name="At">Where it begins in the song.</param>
/// <param name="Length">How long it is.</param>
/// <param name="From">Where in the pattern it begins: 0 for the first note, more for the second half of a clip that was cut.</param>
public sealed record PlacedClip(ClipSpot At, long Length, long From);

/// <summary>The clips of one line that do not all lie on whole bars.</summary>
/// <param name="Player">The block that is heard: the instrument, or the block that makes the sound.</param>
/// <param name="Holder">The block that says where they lie: a midi-clip that reads the pattern once for each, or a shift block.</param>
/// <param name="Pattern">The midi-clip with the notes, or the player itself.</param>
/// <param name="Bar">The length of a bar.</param>
/// <param name="Clips">The clips.</param>
public sealed record PlacedLine(string Player, string Holder, string Pattern, long Bar, IReadOnlyList<PlacedClip> Clips);

/// <summary>
/// A clip that begins inside a bar. The language places a block on whole bars, so the Playlist writes such a clip as its whole bar and a shift that says <c>of=clip</c>:
/// <code>notes riff.notes |> bars(1..=4) |> shift(8bars, of=clip) |> shift(2beats, of=clip)</code>
/// in a midi-clip that reads the pattern once for every clip, or a <c>shift</c> block with <c>of clip</c> behind a block that makes sound. The words <c>of clip</c> change no sound. They say that
/// this shift is a place and no idea of the composer, so that a later AMPLE can write <c>at 9.3</c> for it (plan/nectar/followups/clip-places.md). Twin: web/lib/clip-spots.mjs; the
/// cases of both are spec-tests/clip-places/cases.json. @ample:clip-spots
/// </summary>
public static partial class PlacedClips
{
    /// <summary>The argument and the parameter that mark a shift as the place of a clip.</summary>
    public const string Mark = "of";

    /// <summary>The word of the mark.</summary>
    public const string Clip = "clip";

    /// <summary>The clips of a block that is heard, or null when they all lie on whole bars as its header says.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="player">The instrument, or the block that makes the sound.</param>
    /// <returns>The clips.</returns>
    public static PlacedLine? Of(AmpleDocument doc, BlockNode player)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(player);
        ClipBars meter = ClipBars.Of(doc.Project, 1);
        if (!meter.Same) return null;
        if (Edits.NotesOf(doc, player) is { } holder)
        {
            if (Read(holder, meter.First) is not { } read) return null;
            // the instrument says in which bar its first note bar lies: a line that was moved in another view moved all its clips
            int moved = player.Parts.Count > 0 ? player.Parts.Min(p => p.At) - (holder.Parts.Count > 0 ? holder.Parts.Min(p => p.At) : 1) : 0;
            return new PlacedLine(player.Name, holder.Name, read.Pattern, meter.First,
                moved == 0 ? read.Clips : [.. read.Clips.Select(c => c with { At = c.At with { Bar = c.At.Bar + moved } })]);
        }

        if (player.Parts.Count != 1 || Shift(doc, player.Name) is not { } shift) return null;
        long beats = Micros(Value(shift, "beats") ?? "0");
        return new PlacedLine(player.Name, shift.Name, player.Name, meter.First,
            [new PlacedClip(new ClipSpot(player.Parts[0].At, beats), SoundLength(doc, player, meter.First), 0)]);
    }

    /// <summary>The shift block behind a block of sound that says where its clip lies, or null.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="player">The block that makes the sound.</param>
    /// <returns>The shift block.</returns>
    public static BlockNode? Shift(AmpleDocument doc, string player)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return doc.Blocks.FirstOrDefault(b => b.Type == "shift" && Value(b, Mark) == Clip && b.Froms.Any(f => !f.Disabled && f.Block == player));
    }

    /// <summary>The notes of the holder: the pattern once for every clip.</summary>
    /// <param name="pattern">The midi-clip with the notes.</param>
    /// <param name="clips">The clips, in order of time.</param>
    /// <param name="origin">The bar the holder is placed at.</param>
    /// <param name="bar">The length of a bar.</param>
    /// <returns>The pipeline.</returns>
    public static string Write(string pattern, IReadOnlyList<PlacedClip> clips, int origin, long bar)
    {
        ArgumentNullException.ThrowIfNull(clips);
        string One(PlacedClip clip)
        {
            bool whole = clip.From % bar == 0 && clip.Length % bar == 0;
            string window = whole
                ? string.Create(CultureInfo.InvariantCulture, $"bars({(clip.From / bar) + 1}..={(clip.From + clip.Length) / bar})")
                : $"beats({Beats(clip.From + NotePipeline.Beat)}..{Beats(clip.From + clip.Length + NotePipeline.Beat)})";
            string inside = clip.At.In == 0 ? string.Empty : $" |> shift({Beats(clip.At.In)}beats, {Mark}={Clip})";
            return string.Create(CultureInfo.InvariantCulture, $"{Edits.Quote(pattern)}.notes |> {window} |> shift({clip.At.Bar - origin}bars, {Mark}={Clip}){inside}");
        }

        return string.Concat(clips.Select((c, i) => i == 0 ? One(c) : $" |> merge({One(c)})"));
    }

    /// <summary>The clips that a midi-clip holds, or null when a person wrote its notes.</summary>
    /// <param name="holder">The midi-clip.</param>
    /// <param name="bar">The length of a bar.</param>
    /// <returns>The pattern and the clips.</returns>
    public static (string Pattern, IReadOnlyList<PlacedClip> Clips)? Read(BlockNode holder, long bar)
    {
        ArgumentNullException.ThrowIfNull(holder);
        string notes = Value(holder, "notes") ?? string.Empty;
        if (!notes.Contains(Mark + "=" + Clip, StringComparison.Ordinal)) return null;
        int origin = holder.Parts.Count > 0 ? holder.Parts.Min(p => p.At) : 1;
        List<PlacedClip> clips = [];
        string? pattern = null;
        for (int at = 0; at < notes.Length;)
        {
            Match one = Term().Match(notes, at);
            if (!one.Success || one.Index != at || one.Groups["merge"].Success != clips.Count > 0 || one.Groups["merge"].Success != one.Groups["end"].Success) return null;
            string name = one.Groups["name"].Value.Trim('"');
            if (pattern is not null && pattern != name) return null;
            pattern = name;
            long from, length;
            if (one.Groups["first"].Success)
            {
                from = (Whole(one, "first") - 1L) * bar;
                length = (Whole(one, "last") * (long)bar) - from;
            }
            else
            {
                from = Micros(one.Groups["start"].Value) - NotePipeline.Beat;
                length = Micros(one.Groups["stop"].Value) - NotePipeline.Beat - from;
            }

            long inside = one.Groups["beats"].Success ? Micros(one.Groups["beats"].Value) : 0;
            if (from < 0 || length <= 0 || inside >= bar) return null;
            clips.Add(new PlacedClip(new ClipSpot(origin + Whole(one, "bars"), inside), length, from));
            at += one.Length;
        }

        return pattern is null ? null : (pattern, clips);
    }

    /// <summary>A length as a song writes it: quarter notes with six places at most.</summary>
    /// <param name="length">In millionths of a quarter note.</param>
    /// <returns>The number.</returns>
    public static string Beats(long length) => ((decimal)length / NotePipeline.Beat).ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>A number of quarter notes in millionths of one.</summary>
    /// <param name="beats">The number.</param>
    /// <returns>The length; 0 for a text that is no number.</returns>
    public static long Micros(string beats) =>
        decimal.TryParse(beats.Trim().Trim('"'), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal n) && Math.Abs(n) < 1_000_000 ? (long)Math.Round(n * NotePipeline.Beat) : 0;

    // how long a sound is: its bars, or up to the place where the file was cut off inside the last of them
    private static long SoundLength(AmpleDocument doc, BlockNode player, long bar)
    {
        long bars = player.Parts[0].Length * bar;
        // a song whose tempo changes has its sounds cut on whole bars only (ClipRepeats says so)
        if (player.Type != "import-audio" || SongPlaces.Changes(doc.Project) || Seconds(player, "end") is not { } end) return bars;
        double seconds = 60 / (doc.Project?.Tempo ?? 120);   // song-clock-ok: this song has one tempo, asked on the line above
        long cut = (long)Math.Round((end - (Seconds(player, "start") ?? 0)) / seconds * NotePipeline.Beat / 1000) * 1000;   // the seconds are rounded, so the beats are too
        return cut > bars - bar && cut < bars ? cut : bars;
    }

    /// <summary>A parameter that counts seconds.</summary>
    /// <param name="block">The block.</param>
    /// <param name="name">The parameter.</param>
    /// <returns>The seconds, or null when it is empty or no number.</returns>
    internal static double? Seconds(BlockNode block, string name) =>
        double.TryParse((Value(block, name) ?? string.Empty).TrimEnd('s').Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n) ? n : null;

    internal static string? Value(BlockNode block, string name) => block.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"').Trim();

    // security-ok: every group that is read here is at most four digits (Term)
    private static int Whole(Match one, string group) => int.Parse(one.Groups[group].Value, CultureInfo.InvariantCulture);

    [GeneratedRegex(
        @"(?<merge> \|> merge\()?(?<name>[\w-]+|""[^""]+"")\.notes \|> (?:bars\((?<first>[1-9]\d{0,3})\.\.=(?<last>[1-9]\d{0,3})\)"
        + @"|beats\((?<start>\d{1,5}(?:\.\d{1,6})?)\.\.(?<stop>\d{1,5}(?:\.\d{1,6})?)\))"
        + @" \|> shift\((?<bars>\d{1,4})bars, of=clip\)(?: \|> shift\((?<beats>\d{1,5}(?:\.\d{1,6})?)beats, of=clip\))?(?<end>\))?", RegexOptions.CultureInvariant)]
    private static partial Regex Term();
}
