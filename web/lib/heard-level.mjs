// How loud a sound of the keyboard dock was heard (M25-W1): the gain, in dB above the level of its SoundFont, at which a gm block (level raw) is as loud. The page plays every note as a sound that
// was evened out, through a compressor, so this is measured: the notes as the dock plays them against the same notes as a gm block plays them. Pure. @ample:virtual-keyboard
import { kitGainDb } from './drum-kit-names.mjs';
import { NOTE_LEVEL } from './drum-notes.mjs';

export const HEARD_SECONDS = 4;
const BAR_SECONDS = 2, PPQ = 1000, MOST = 64, LOW = -24, HIGH = 48;   // the bars of an audition: 4 beats of half a second

/** The notes ({ at, length (seconds), pitch, velocity }) that are measured: the first four seconds from the first note on, each cut at the end of its bar as an audition has it. */
export function heardNotes(notes) {
  const first = Math.min(...notes.map((n) => n.at));
  return notes.map((n) => ({ ...n, at: n.at - first })).filter((n) => n.at < HEARD_SECONDS - 0.01).sort((a, b) => a.at - b.at).slice(0, MOST)
    .map((n) => { const bar = Math.floor(n.at / BAR_SECONDS); return { ...n, length: Math.max(0.01, Math.min(n.length, (bar + 1) * BAR_SECONDS - n.at)) }; });
}
/** These notes as an audition asks for them. */
export const auditionNotes = (notes) => notes.map((n) => {
  const bar = Math.floor(n.at / BAR_SECONDS), tick = Math.min(4 * PPQ - 1, Math.round((n.at - bar * BAR_SECONDS) * 2 * PPQ));
  return { bar: bar + 1, tick, ticks: Math.max(1, Math.min(4 * PPQ - tick, Math.round(n.length * 2 * PPQ))), ppq: PPQ, pitch: n.pitch, velocity: n.velocity };
});
const power = (channels) => {
  let sum = 0, count = 0;
  for (const channel of channels) { for (const v of channel) sum += v * v; count += channel.length; }
  return count ? sum / count : 0;
};
/** The gain between two sounds of the same notes, in tenths of a dB; null when one of them is silent. The channels are Float32Arrays of one length. */
export function gainBetween(heard, raw) {
  const a = power(heard), b = power(raw);
  return a > 1e-12 && b > 1e-12 ? Math.max(LOW, Math.min(HIGH, Math.round(100 * Math.log10(a / b)) / 10)) : null;   // sample-math-ok: a level in dB as text in a song
}
/** How much louder a pad plays a kit of voices than a drum-voice block plays the same notes, in dB (LiveKitMaker.NotesGain in the Studio): the gain of the kit, and a full hit over a full note. */
export const kitNotesGain = (kit) => kitGainDb(String(kit ?? '').replace(/"/g, '').trim() || 'ample-circuit') + 20 * Math.log10(0.75 / NOTE_LEVEL);   // sample-math-ok: a level in dB
