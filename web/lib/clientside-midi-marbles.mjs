// The marbles MIDI effect in the browser: twin of src/Ample.Audio/Engine/MarblesNotes.cs (the random section of Mutable Instruments Marbles,
// MIT, Emilie Gillet; marbles-core.mjs). The same notes as the build, from the block's effective seed.
import { StableRng } from './stable-rng.mjs';
import { MODELS, SCALES, dejaVuOfKnob, runMarbles } from './marbles-core.mjs';

/** Effects.Read of the C# side: the leading digits (with a sign), or the fallback when there are none or the number is past an int. */
export function readInt(value, fallback) {
  const m = /^[-+]?\d+/.exec(String(value ?? '').trim().replace(/^"|"$/g, ''));
  if (!m) return fallback;
  const n = Number(m[0]);
  return n > 2147483647 || n < -2147483648 ? fallback : n;
}

const word = (value, fallback) => { const v = String(value ?? '').trim().replace(/^"|"$/g, ''); return v.length > 0 ? v : fallback; };

/**
 * The notes of a marbles block. `input` is { notes } when a block feeds its notes input (each chord is a window, rooted at its lowest note), or
 * null when nothing does (then `range` { firstBar, bars } says where it plays). seed: the block's effective seed. barBeats: the song's bar.
 */
// a beat value (at most six places) in thousandths, half up, through whole millionths: MarblesNotes.Milli reads the decimal the same way
const milli = (beats) => Math.floor((Math.round(beats * 1e6) + 500) / 1000);

export function marblesMidiEvents(input, params, seed, barBeats = 4, range = null) {
  const root0 = input ? JSON.parse(JSON.stringify(typeof input === 'string' ? JSON.parse(input) : input)) : {};
  const notesIn = root0.notes || [];
  if (word(params.enabled, 'on') === 'off') return input ? root0 : { notes: [] };
  const step = ({ '1/4': 1, '1/16': 0.25, '1/32': 0.125 })[word(params.rate, '1/8')] || 0.5;
  const percent = (name, fallback) => Math.max(0, Math.min(100, readInt(params[name], fallback))) / 100;
  const dejaVuOn = word(params['deja-vu-on'], 'both'), dejaVu = dejaVuOfKnob(percent('deja-vu', 0));
  const model = word(params.model, 'coin');
  const settings = {
    model: MODELS.includes(model) ? model : 'coin',
    tBias: percent('t-bias', 50), jitter: percent('jitter', 0),
    tDejaVu: dejaVuOn === 'x' ? 0 : dejaVu, xDejaVu: dejaVuOn === 't' ? 0 : dejaVu,
    length: Math.max(1, Math.min(16, readInt(params.length, 8))),
    spread: percent('spread', 50), xBias: percent('x-bias', 50), steps: percent('steps', 75),
    scale: SCALES[word(params.scale, 'major')] || SCALES.major,
    range: word(params.range, 'narrow'),
  };
  const channels = ({ t1: [true, false, false], t2: [false, true, false], t3: [false, false, true], all: [true, true, true] })[word(params.voices, 't1+t3')]
    || [true, false, true];
  const root = Math.max(0, Math.min(127, readInt(params.root, 48)));
  const gate = Math.max(10, Math.min(100, readInt(params.gate, 50))), velocity = Math.max(1, Math.min(127, readInt(params.velocity, 90)));

  const barMilli = Math.floor((barBeats * 1000) + 0.5);
  const windows = windowsOf(notesIn, barMilli);
  const firstBar = range ? range.firstBar : 1;
  const lastBar = range ? range.firstBar + range.bars - 1 : Math.max(1, ...windows.map((w) => Math.ceil(w.end / barMilli)));
  const steps = Math.ceil(lastBar * barMilli / 1000 / step);
  const rng = new StableRng(BigInt.asUintN(64, BigInt(seed)) ^ 0x4D4152424C455321n);
  const seeds = [0, 1, 2, 3].map(() => Number(rng.next() >> 32n));
  const made = [];
  for (const e of runMarbles(settings, seeds, steps, channels)) {
    const at = Math.floor((e.position * step * 1000) + 0.5), bar = 1 + Math.floor(at / barMilli);
    if (bar < firstBar || bar > lastBar) continue;
    let here = root;
    if (input) {
      let start = -1;
      for (const w of windows) if (w.start <= at && at < w.end && w.start > start) { start = w.start; here = w.root; }
      if (start < 0) continue;
    }
    const semitones = Math.floor(Math.fround(Math.fround(e.pitch * 12) + 0.5));
    const length = Math.max(10, Math.floor((e.spacing * step * gate * 10) + 0.5));
    made.push({ at, channel: e.channel, note: { bar, pitch: Math.max(0, Math.min(127, here + semitones)), beat: (at % barMilli) / 1000, beats: length / 1000, velocity } });
  }
  made.sort((a, b) => a.at - b.at || a.channel - b.channel);
  return { ...root0, notes: made.map((m) => m.note) };
}

// each group of notes that start together: from its start to its longest end, rooted at its lowest pitch (MarblesNotes.Windows)
function windowsOf(notes, barMilli) {
  const groups = new Map();
  for (const note of notes) {
    const bar = Number.isInteger(Number(note.bar)) ? Number(note.bar) : 1, beat = Number(note.beat ?? 0), beats = Number(note.beats ?? 4);
    const pitch = Number.isInteger(Number(note.pitch)) ? Number(note.pitch) : 60;
    const start = ((bar - 1) * barMilli) + milli(beat), end = start + milli(beats);
    const g = groups.get(start);
    groups.set(start, g ? { end: Math.max(g.end, end), root: Math.min(g.root, pitch) } : { end, root: pitch });
  }
  return [...groups].map(([start, g]) => ({ start, end: g.end, root: g.root }));
}
