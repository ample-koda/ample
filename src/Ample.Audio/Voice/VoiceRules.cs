using Ample.Core.Abstractions;
using Ample.Tracker;
using Ample.Tracker.Foundations;

namespace Ample.Audio.Voice;

/// <summary>
/// What a new note does to the notes that sound before it (<c>voice { new-note  duplicate  duplicate-action  fade-out }</c> of synth and sampler): the rules of a
/// tracker (<see cref="VoiceLifecycle"/>), per MIDI channel. Notes that start together do not touch each other. The browser twin is
/// web/lib/voice-rules.mjs, with the shared table spec-tests/voice-rules/cases.json.
/// </summary>
/// <param name="NewNote">What happens to the notes before it on its channel.</param>
/// <param name="Duplicate">Which notes before it on its channel are the same note again.</param>
/// <param name="Action">What happens to those.</param>
/// <param name="FadeOutMs">How long a fade takes; 0 is a cut.</param>
public sealed record VoiceRules(NewNoteAction NewNote, DuplicateCheck Duplicate, DuplicateAction Action, double FadeOutMs)
{
    /// <summary>The longest fade, in ms.</summary>
    public const double MaxFadeOutMs = 60000;

    /// <summary>Gets a value indicating whether a new note can change a note before it.</summary>
    public bool Active => NewNote != NewNoteAction.Continue || Duplicate != DuplicateCheck.None;

    /// <summary>What the first new note on the channel does.</summary>
    /// <returns>The fate; a fade without a length is a cut.</returns>
    public VoiceFate OnNewNote() => Timed(VoiceLifecycle.OnNewNote(NewNote));

    /// <summary>What a new note does to a note that is the same as it, or not.</summary>
    /// <param name="oldNote">The key of the note that sounds.</param>
    /// <param name="oldSample">The sample it plays (a synth has one sound: 0).</param>
    /// <param name="note">The key of the new note.</param>
    /// <param name="sample">The sample of the new note.</param>
    /// <returns>The fate; a fade without a length is a cut.</returns>
    public VoiceFate OnDuplicate(int oldNote, int oldSample, int note, int sample)
    {
        VoiceView old = new(true, false, false, 0, oldNote, oldSample, 1, 0, 0);
        return Timed(VoiceLifecycle.OnDuplicate(old, note, sample, 1, Duplicate, Action));
    }

    private VoiceFate Timed(VoiceFate fate) => fate == VoiceFate.Fade && FadeOutMs <= 0 ? VoiceFate.Cut : fate;

    /// <summary>Reads the options as their words.</summary>
    /// <param name="block">The name of the block (for the message).</param>
    /// <param name="newNote">cut, continue, off or fade.</param>
    /// <param name="duplicate">off, note, sample or all.</param>
    /// <param name="action">cut, off or fade.</param>
    /// <param name="fadeOutMs">The length of a fade.</param>
    /// <param name="mode">poly, mono or legato.</param>
    /// <param name="written">The options the block writes, of new-note and duplicate.</param>
    /// <returns>The rules, or null when a new note changes nothing.</returns>
    /// <exception cref="AmpleException">A mode that plays one note at a time has its own rule (AMP7135).</exception>
    public static VoiceRules? Of(string block, string newNote, string duplicate, string action, double fadeOutMs, string mode, IReadOnlyList<string> written)
    {
        ArgumentNullException.ThrowIfNull(written);
        if (mode is "mono" or "legato" && written.FirstOrDefault(name => name != "duplicate" || duplicate != "off") is { } word)
        {
            throw new AmpleException("AMP5810", $"{block}: voice: mode {mode} plays one note at a time, so {word} has nothing to say (AMP7135)");
        }

        VoiceRules rules = new(
            newNote switch { "cut" => NewNoteAction.Cut, "off" => NewNoteAction.Off, "fade" => NewNoteAction.Fade, _ => NewNoteAction.Continue },
            duplicate switch { "note" => DuplicateCheck.Note, "sample" => DuplicateCheck.Sample, "all" => DuplicateCheck.Instrument, _ => DuplicateCheck.None },
            action switch { "off" => DuplicateAction.Off, "fade" => DuplicateAction.Fade, _ => DuplicateAction.Cut },
            fadeOutMs);
        return rules.Active ? rules : null;
    }
}

/// <summary>Where a list of notes that is known whole meets the notes that come after each of them, by the rules of a new note (the sampler plays so).</summary>
public sealed class VoiceMeetings
{
    private enum Same
    {
        Channel,
        Note,
        Sample,
    }

    private readonly VoiceRules rules;
    private readonly Dictionary<(int Channel, Same By, int Value), List<long>> starts = [];

    /// <summary>Initializes a new instance of the <see cref="VoiceMeetings"/> class.</summary>
    /// <param name="rules">The rules.</param>
    /// <param name="notes">The notes that sound: channel, key, sample and first frame.</param>
    public VoiceMeetings(VoiceRules rules, IEnumerable<(int Channel, int Note, int Sample, long Start)> notes)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(notes);
        this.rules = rules;
        foreach ((int channel, int note, int sample, long start) in notes)
        {
            Add((channel, Same.Channel, 0), start);
            Add((channel, Same.Note, note), start);
            Add((channel, Same.Sample, sample), start);
        }

        foreach (List<long> list in starts.Values) list.Sort();
    }

    /// <summary>What the later notes do to a note.</summary>
    /// <param name="channel">Its channel.</param>
    /// <param name="note">Its key.</param>
    /// <param name="sample">Its sample.</param>
    /// <param name="start">Its first frame.</param>
    /// <returns>The frame its key is let go at, the frame it is cut at and the frame it fades from; <see cref="long.MaxValue"/> for none.</returns>
    public (long Off, long Cut, long Fade) Of(int channel, int note, int sample, long start)
    {
        long off = long.MaxValue, cut = long.MaxValue, fade = long.MaxValue;
        void Meet(VoiceFate fate, long at)
        {
            if (fate == VoiceFate.Release) off = Math.Min(off, at);
            else if (fate == VoiceFate.Cut) cut = Math.Min(cut, at);
            else if (fate == VoiceFate.Fade) fade = Math.Min(fade, at);
        }

        Meet(rules.OnNewNote(), After((channel, Same.Channel, 0), start));
        (int Channel, Same By, int Value) again = rules.Duplicate switch
        {
            DuplicateCheck.Note => (channel, Same.Note, note),
            DuplicateCheck.Sample => (channel, Same.Sample, sample),
            _ => (channel, Same.Channel, 0),
        };
        Meet(rules.OnDuplicate(note, sample, note, sample), After(again, start));
        return (off, cut, fade);
    }

    private void Add((int Channel, Same By, int Value) key, long start)
    {
        if (!starts.TryGetValue(key, out List<long>? list)) starts[key] = list = [];
        list.Add(start);
    }

    // the first start after a frame, long.MaxValue for none
    private long After((int Channel, Same By, int Value) key, long start)
    {
        if (!starts.TryGetValue(key, out List<long>? list)) return long.MaxValue;
        int low = 0, high = list.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (list[middle] > start) high = middle;
            else low = middle + 1;
        }

        return low < list.Count ? list[low] : long.MaxValue;
    }
}
