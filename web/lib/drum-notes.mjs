// The voice a note plays in a drum-voice block (twin of Ample.Language.DrumNoteMap; the corpus is spec-tests/drum-voice/notes.json).
const GM = new Map([[35, 'kick'], [36, 'kick'], [38, 'snare'], [40, 'snare'], [37, 'rim'], [39, 'clap'], [41, 'tom-low'], [43, 'tom-low'], [45, 'tom-low'], [47, 'tom'], [48, 'tom'],
  [50, 'tom-hi'], [46, 'open'], [49, 'crash'], [52, 'crash'], [55, 'crash'], [57, 'crash'], [51, 'ride'], [53, 'ride'], [59, 'ride']]);

/** The General MIDI drum voice of a note (everything else is a hat). */
export const gmDrumVoice = (pitch) => GM.get(pitch) ?? 'hat';

/** Reads the text of a `map` parameter (note=voice; note=voice): { entries: Map(note -> voice) } or { error }. */
export function parseNoteMap(text) {
  const entries = new Map();
  const body = String(text ?? '').trim().replace(/^"|"$/g, '').trim();
  if (!body) return { entries };
  for (const part of body.split(/[;,]/).map((p) => p.trim()).filter(Boolean)) {
    const m = /^(\d{1,3})\s*=\s*([A-Za-z0-9_-]+)$/.exec(part);
    if (!m || Number(m[1]) > 127) return { error: `"${part}" is not note=voice (a note 0 to 127 and a voice name)` };
    if (entries.has(Number(m[1]))) return { error: `the note ${m[1]} is mapped twice` };
    entries.set(Number(m[1]), m[2].toLowerCase());
  }
  return { entries };
}

/** The voice a note plays: the map first, then the General MIDI number. */
export const voiceOfNote = (pitch, map) => map?.get(pitch) ?? gmDrumVoice(pitch);

/** The level of a note of velocity 127: that of an x step of a pattern (twin of DrumVoiceRenderer.NoteLevel). */
export const NOTE_LEVEL = 26000 / 32768;

const roundEven = (x) => { const f = Math.floor(x), d = x - f; return d < 0.5 ? f : d > 0.5 ? f + 1 : (f % 2 === 0 ? f : f + 1); };
const clip16 = (x) => Math.max(-32768, Math.min(32767, x));

/**
 * Adds the notes of a drum-voice block to `into` (Int16-valued numbers), as the build does (twin of DrumVoiceRenderer.AddNotes): each note plays the voice of its pitch
 * (the map first, then General MIDI) at its place, as loud as its velocity says. sounds: voice name -> samples of the voice at full level (Int16-valued numbers);
 * notes: { bar, beat, pitch, velocity }; bars count from firstBar (block-local bars, a placed block counts from 1). Returns `into`.
 */
export function addNotes({ notes, map, sounds, samplesPerBar, beatsPerBar, firstBar = 1 }, into) {
  const samplesPerBeat = samplesPerBar / beatsPerBar;
  const sum = new Int32Array(into.length);   // all hits first, one clip at the end: the level does not depend on the order of the notes
  for (const n of notes) {
    const sound = sounds[voiceOfNote(n.pitch, map)];
    if (!sound) continue;
    const velocity = (n.velocity === undefined ? 1 : Math.max(0, Math.min(127, n.velocity)) / 127) * NOTE_LEVEL;
    const start = roundEven(((n.bar - firstBar) * beatsPerBar + (n.beat ?? 0)) * samplesPerBeat);
    for (let i = 0; i < sound.length; i++) {
      const at = start + i;
      if (at < 0 || at >= into.length) continue;
      sum[at] += roundEven(sound[i] * velocity);
    }
  }
  for (let at = 0; at < sum.length; at++) if (sum[at] !== 0) into[at] = clip16(into[at] + sum[at]);
  return into;
}
