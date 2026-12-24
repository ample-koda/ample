// What a new note does to the notes that sound before it (voice { new-note  duplicate  duplicate-action  fade-out } of synth and sampler): the rules of a tracker,
// per MIDI channel. Notes that start together do not touch each other. The twin of VoiceRules and VoiceMeetings in src/Ample.Audio/Voice/VoiceRules.cs, with the
// shared table spec-tests/voice-rules/cases.json. @ample:voice-rules
import { VoiceFate, voiceLifecycleOnDuplicate, voiceLifecycleOnNewNote, voiceView } from './tracker/foundations/voice-lifecycle.mjs';
import { DuplicateAction, DuplicateCheck, NewNoteAction } from './tracker/model/instrument.mjs';

export { VoiceFate };

/** The longest fade, in ms. */
export const MAX_FADE_OUT_MS = 60000;

const NEW_NOTE = { cut: NewNoteAction.Cut, off: NewNoteAction.Off, fade: NewNoteAction.Fade };
const DUPLICATE = { note: DuplicateCheck.Note, sample: DuplicateCheck.Sample, all: DuplicateCheck.Instrument };
const ACTION = { off: DuplicateAction.Off, fade: DuplicateAction.Fade };

/** Why a mode that plays one note at a time refuses the options that say what a new note does (AMP7135), or null. written: of new-note and duplicate. */
export function voiceRulesProblem(mode, duplicate, written) {
  if (mode !== 'mono' && mode !== 'legato') return null;
  const word = written.find((name) => name !== 'duplicate' || duplicate !== 'off');
  return word ? `voice: mode ${mode} plays one note at a time, so ${word} has nothing to say (AMP7135)` : null;
}

/** The rules from the words of the options, or null when a new note changes nothing. */
export function voiceRulesOf(newNote, duplicate, action, fadeOutMs) {
  const rules = {
    newNote: NEW_NOTE[newNote] ?? NewNoteAction.Continue, duplicate: DUPLICATE[duplicate] ?? DuplicateCheck.None, action: ACTION[action] ?? DuplicateAction.Cut, fadeOutMs,
  };
  return rules.newNote !== NewNoteAction.Continue || rules.duplicate !== DuplicateCheck.None ? rules : null;
}

// a fade without a length is a cut
const timed = (rules, fate) => (fate === VoiceFate.Fade && rules.fadeOutMs <= 0 ? VoiceFate.Cut : fate);

/** What the first new note on the channel does. */
export const fateOnNewNote = (rules) => timed(rules, voiceLifecycleOnNewNote(rules.newNote));

/** What a new note does to a note that is the same as it, or not: the key and the sample of the note that sounds, then those of the new one. */
export const fateOnDuplicate = (rules, oldNote, oldSample, note, sample) => timed(rules,
  voiceLifecycleOnDuplicate(voiceView(true, false, false, 0, oldNote, oldSample, 1, 0, 0), note, sample, 1, rules.duplicate, rules.action));

const NEVER = Number.MAX_SAFE_INTEGER;   // long.MaxValue in C#

// the first start after a frame in a sorted list, NEVER for none
function after(list, start) {
  let low = 0, high = list?.length ?? 0;
  while (low < high) {
    const middle = Math.trunc((low + high) / 2);
    if (list[middle] > start) high = middle; else low = middle + 1;
  }
  return low < (list?.length ?? 0) ? list[low] : NEVER;
}

/**
 * Where a list of notes that is known whole meets the notes that come after each of them (twin of VoiceMeetings; the sampler plays so). notes: [{ channel, note,
 * sample, start }]. Returns of(channel, note, sample, start) -> { off, cut, fade }: the frame its key is let go at, it is cut at and it fades from (NEVER for none).
 */
export function voiceMeetings(rules, notes) {
  const starts = new Map();
  const add = (key, start) => { const list = starts.get(key); if (list) list.push(start); else starts.set(key, [start]); };
  for (const n of notes) {
    add(`${n.channel}`, n.start);
    add(`${n.channel}/note/${n.note}`, n.start);
    add(`${n.channel}/sample/${n.sample}`, n.start);
  }
  for (const list of starts.values()) list.sort((a, b) => a - b);
  return (channel, note, sample, start) => {
    const found = { off: NEVER, cut: NEVER, fade: NEVER };
    const meet = (fate, at) => {
      if (fate === VoiceFate.Release) found.off = Math.min(found.off, at);
      else if (fate === VoiceFate.Cut) found.cut = Math.min(found.cut, at);
      else if (fate === VoiceFate.Fade) found.fade = Math.min(found.fade, at);
    };
    meet(fateOnNewNote(rules), after(starts.get(`${channel}`), start));
    const again = rules.duplicate === DuplicateCheck.Note ? `${channel}/note/${note}` : rules.duplicate === DuplicateCheck.Sample ? `${channel}/sample/${sample}` : `${channel}`;
    meet(fateOnDuplicate(rules, note, sample, note, sample), after(starts.get(again), start));
    return found;
  };
}
