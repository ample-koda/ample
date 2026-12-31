using System.Text.RegularExpressions;
using System.Windows.Threading;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>
/// Play and Loop of the hover of a value (owner request 2026-12-08): a note plays through the audition of the piano roll (<see cref="RollAudition"/>: the twin
/// of the instrument the block is routed to, through the note steps on the way) at its own pitch, velocity and length; a drum lane or a whole pattern plays its
/// bar on the twin of the drums block with only those lanes. Both play on the note preview (<see cref="NotePreview"/>), never a new audio path. One audition at
/// a time; it stops on Stop, when the popup closes and when the song starts to play.
/// </summary>
public sealed partial class SongDocument
{
    private DispatcherTimer? valueLoop;
    private long valueTicket;
    private bool valueListening;

    private void WireValuePlay()
    {
        editor.ValuePlayBlocked = ValuePlayBlocked;
        editor.ValuePlayStart = (play, line, loop) => _ = PlayValueAsync(play, line, loop);
        editor.ValuePlayStop = StopValue;
        Checked += _ => editor.Tempo = AsPlayed?.Project?.Tempo is > 0 and { } tempo ? tempo : 120;
    }

    /// <summary>Why Play of a value at a line cannot play, or null when it can.</summary>
    /// <param name="play">What Play plays.</param>
    /// <param name="line">The 1-based line.</param>
    /// <returns>The reason, or null.</returns>
    internal string? ValuePlayBlocked(ValuePlay play, int line)
    {
        ArgumentNullException.ThrowIfNull(play);
        if (AsPlayed is not { } doc || Diagnostics.Any(d => d.Severity == Severity.Error)) return "The song has errors";
        if (Queries.OwnerAt(doc, line) is not { } block) return "Not in a block";
        if (play.Kind == "note") return null;   // a note that no instrument plays sounds as the fallback tone (NotePreview), as in the piano roll
        if (block.Type != "drums") return "Only a drums block plays its lanes";
        return StreamingInstruments.TakeReason(block, ProjectRoot, Ample.Audio.Engine.DrumKitSources.VoiceBlocks(doc.Blocks)) is { } why ? "No live sound: " + why : null;
    }

    /// <summary>Plays a value of the hover once or in a loop at its own length.</summary>
    /// <param name="play">What to play.</param>
    /// <param name="line">The 1-based line.</param>
    /// <param name="loop">Whether it repeats until stopped.</param>
    /// <returns>The task.</returns>
    internal async Task PlayValueAsync(ValuePlay play, int line, bool loop)
    {
        ArgumentNullException.ThrowIfNull(play);
        StopValue();
        long mine = ++valueTicket;
        if (ValuePlayBlocked(play, line) is { } blocked) { StatusChanged?.Invoke(blocked + "."); return; }
        AmpleDocument doc = AsPlayed!;
        BlockNode block = Queries.OwnerAt(doc, line)!;
        string text = checkedText ?? editor.Text, root = ProjectRoot;
        SpecData spec = Spec;
        int rate = BuildEngine.Clock(doc).Rate;
        double tempo = SongPlaces.TempoOf(doc.Project, block) is > 0 and var t ? t : 120, seconds = Math.Max(0.1, play.Beats * 60 / tempo);
        (byte[]? wav, string? why) = await Task.Run(() => play.Kind == "note" ? NoteWav(spec, root, doc, block, play, rate, seconds) : LanesWav(text, block, play, rate, seconds));
        if (mine != valueTicket) return;
        if (wav is null && play.Kind != "note") { StatusChanged?.Invoke($"Cannot play: {why}."); return; }
        WatchSong(true);
        // no instrument (or no live voice of it): the fallback tone of the piano roll's audition, at the note's own length
        Action once = wav is null ? () => NotePreview.Shared.Play(play.Pitch, play.Velocity, seconds) : () => NotePreview.Shared.PlaySound(wav, play.Pitch, 127);
        once();
        if (!loop) return;
        valueLoop = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        valueLoop.Tick += (_, _) => once();
        valueLoop.Start();
    }

    /// <summary>Stops the value that plays.</summary>
    internal void StopValue()
    {
        valueTicket++;
        WatchSong(false);
        valueLoop?.Stop();
        valueLoop = null;
        NotePreview.Shared.StopAll();
    }

    // while a value plays, a song that starts to play stops it (one sound at a time)
    private void WatchSong(bool on)
    {
        if (on == valueListening) return;
        valueListening = on;
        if (on) StudioAudioOutput.Shared.VoiceAdded += OnVoiceAdded;
        else StudioAudioOutput.Shared.VoiceAdded -= OnVoiceAdded;
    }

    private void OnVoiceAdded(IAudioVoice voice)
    {
        if (voice.Name == NotePreview.VoiceName) return;
        Dispatcher.BeginInvoke(() =>
        {
            StopValue();
            editor.CloseTip();
        });
    }

    private static (byte[]? Wav, string? Why) NoteWav(SpecData spec, string root, AmpleDocument doc, BlockNode block, ValuePlay play, int rate, double seconds)
    {
        RollAudition.Voice voice = RollAudition.For(spec, root, doc, block.Name, play.Pitch, play.Velocity, rate, play.Beats);
        return voice.Twin is null ? (null, voice.Why ?? "no live voice") : (RollAudition.Wav(voice.Twin, rate, seconds + 1), null);
    }

    [GeneratedRegex(@"^\s*[A-Za-z][\w-]*\s*=", RegexOptions.None, 1000)]
    private static partial Regex VoiceLine();

    [GeneratedRegex(@"\bat\s+\S+\s+for\s+\S+", RegexOptions.None, 1000)]
    private static partial Regex AtFor();

    // the drums block with only the lanes of Play, placed at bar 1, on the twin the Studio plays drums with
    private (byte[]? Wav, string? Why) LanesWav(string text, BlockNode block, ValuePlay play, int rate, double seconds)
    {
        if (block.CloseLine == block.Line && SpreadText.Of(text, session.Spec) is { } spread)
        {
            // it is made line by line, so a block on one line goes in over several lines
            return session.ParseForPlay(spread.Text).Blocks.FirstOrDefault(b => b.Name == block.Name) is { } several && several.CloseLine > several.Line
                ? LanesWav(spread.Text, several, play, rate, seconds)
                : (null, "the block was not found");
        }

        string[] lines = LineDiff.Lines(text);
        int last = Math.Min(block.CloseLine < 0 ? lines.Length - 1 : block.CloseLine, lines.Length - 1);
        List<string> made = [.. lines.Take(block.Line)];
        made.Add(AtFor().Replace(lines[block.Line], m => "at 1 for " + Math.Max(1, (int)Math.Ceiling(play.Beats / 4)), 1));
        for (int i = block.Line + 1; i <= last; i++)
        {
            string l = lines[i];
            if (l.TrimStart().StartsWith("pattern ", StringComparison.Ordinal)) made.Add(l[..(l.Length - l.TrimStart().Length)] + "pattern " + play.Lanes);
            else if (!VoiceLine().IsMatch(l)) made.Add(l);
        }

        made.AddRange(lines.Skip(last + 1));
        AmpleDocument doc = session.ParseForPlay(string.Join('\n', made));
        if (doc.Blocks.FirstOrDefault(b => b.Name == block.Name) is not { } lanes) return (null, "the block was not found");
        try
        {
            IStreamingInstrument? twin = FuseInstruments.Create(Spec, ProjectRoot, doc, lanes, null, rate);
            return twin is null ? (null, "no live drums for this kit") : (RollAudition.Wav(twin, rate, seconds + 0.6), null);
        }
        catch (Exception ex) when (ex is Ample.Core.Abstractions.AmpleException or System.IO.IOException or InvalidOperationException or ArgumentException)
        {
            return (null, ex.Message);
        }
    }
}
