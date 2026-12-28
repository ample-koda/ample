// The seed model of AMPLE (docs/language/13-randomness.md), JavaScript twin of src/Ample.Language/NoteRandom.cs. A seed is a 64-bit key in a tree of keys derived by hashing (SHA-256), never by
// adding offsets; a draw is addressed by what is drawn and where, never by "the n-th call so far". Everything is stateless and exact: keys are BigInt. @ample:note-pipeline

import { sha256 } from './sha256.mjs';

// made when first used: an AudioWorklet scope has no TextEncoder, and a module that throws while it loads never registers its processor (fx-worklet.mjs imports this one)
let encoder = null;
const DOMAIN = 'ample-seed/1';

/** The first 8 bytes (big endian) of the SHA-256 of the domain and the parts, one per line, as a BigInt. */
export function hash64(...parts) {
  const h = sha256((encoder ??= new TextEncoder()).encode(`${DOMAIN}\n${parts.join('\n')}`));
  let value = 0n;
  for (let i = 0; i < 8; i++) value = (value << 8n) | BigInt(h[i]);
  return value;
}

/** A key as 16 hexadecimal digits. */
export const hex = (key) => key.toString(16).padStart(16, '0');
/** The root of the song, from the master-seed. */
export const rootKey = (master) => hash64('root', String(BigInt(master)));
/** An explicit, pinned seed: it depends only on the number. */
export const explicitKey = (number) => hash64('explicit', String(BigInt(number)));
/** The key of a song-global stable namespace: it follows the master-seed. */
export const stableKey = (master, name) => hash64('stable', hex(rootKey(master)), name);
/** A child key (a path step, not a cursor); whole-number labels are written with a leading #. */
export const forkKey = (key, label) => hash64('fork', hex(key), label);
/** One draw: what is drawn (the purpose) and where (the address) are part of the derivation, nothing else is. */
export const drawBits = (key, purpose, address) => hash64('draw', hex(key), purpose, address);
/** The one keep-or-drop decision (twin of NoteRandom.ChanceHit): true when the draw falls inside the chance num/den (0 never, 1 always). */
export const chanceHit = (key, purpose, address, num, den) => drawBits(key, purpose, address) * BigInt(den) < BigInt(num) * (1n << 64n);
/** A whole number below n from 64 random bits. */
export const below = (bits, n) => bits % BigInt(n);
/** The one seeded step generator (twin of NoteRandom.Step): the whole number below count of step index of a stream. */
export const seededStep = (key, purpose, index, count) => Number(below(drawBits(key, purpose, String(index)), count));
/** The top 53 bits as the numerator of a fraction of 2^53. */
export const unitNumerator = (bits) => bits >> 11n;
export const UNIT_DENOMINATOR = 1n << 53n;

// ---------- scales and chords (the same tables as src/Ample.Language/NoteRandom.cs NoteTheory and web/lib/scales.mjs)

export const SCALES = {
  major: [0, 2, 4, 5, 7, 9, 11],
  minor: [0, 2, 3, 5, 7, 8, 10],
  'harmonic-minor': [0, 2, 3, 5, 7, 8, 11],
  'melodic-minor': [0, 2, 3, 5, 7, 9, 11],
  dorian: [0, 2, 3, 5, 7, 9, 10],
  phrygian: [0, 1, 3, 5, 7, 8, 10],
  lydian: [0, 2, 4, 6, 7, 9, 11],
  mixolydian: [0, 2, 4, 5, 7, 9, 10],
  locrian: [0, 1, 3, 5, 6, 8, 10],
  'pentatonic-major': [0, 2, 4, 7, 9],
  'pentatonic-minor': [0, 3, 5, 7, 10],
  blues: [0, 3, 5, 6, 7, 10],
  'whole-tone': [0, 2, 4, 6, 8, 10],
  'diminished-wh': [0, 2, 3, 5, 6, 8, 9, 11],
  'diminished-hw': [0, 1, 3, 4, 6, 7, 9, 10],
  chromatic: [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11],
};

/**
 * The one rule that puts a pitch on a scale (twin of NoteTheory.SnapDelta): the semitone move to the tone chosen by direction.
 * nearest takes the closest tone (a tie goes down), up the first tone at or above the pitch, down the first at or below.
 */
export const snapDelta = (pitch, root, degrees, direction) => {
  const rel = (((pitch - root) % 12) + 12) % 12;
  let best = 0, bestDistance = Infinity;
  for (const d of degrees) {
    let delta = d - rel;
    if (direction === 'up') { if (delta < 0) delta += 12; }
    else if (direction === 'down') { if (delta > 0) delta -= 12; }
    else {
      if (delta > 6) delta -= 12;
      if (delta <= -6) delta += 12;
    }
    if (Math.abs(delta) < bestDistance || (Math.abs(delta) === bestDistance && delta < best)) { best = delta; bestDistance = Math.abs(delta); }
  }
  return best;
};

/**
 * Moves a pitch by whole steps of a scale (twin of NoteTheory.StepPitch): the pitch first goes to the nearest tone (a tie goes down), then up or down by the number of
 * tones; the octave follows. The result may pass 0..127: the caller clamps it.
 */
export const stepPitch = (pitch, root, degrees, steps) => {
  const base = pitch + snapDelta(pitch, root, degrees, 'nearest');
  const octave = Math.floor((base - root) / 12), index = degrees.indexOf((((base - root) % 12) + 12) % 12);
  const total = octave * degrees.length + index + steps;
  return root + 12 * Math.floor(total / degrees.length) + degrees[((total % degrees.length) + degrees.length) % degrees.length];
};

// the qualities after the root, matched exactly (twin of NoteTheory.Qualities); up to 0.3.1 the list stopped at 9
export const QUALITIES = [
  ['', [0, 4, 7]], ['maj', [0, 4, 7]], ['M', [0, 4, 7]], ['m', [0, 3, 7]], ['min', [0, 3, 7]], ['-', [0, 3, 7]],
  ['dim', [0, 3, 6]], ['aug', [0, 4, 8]], ['+', [0, 4, 8]], ['5', [0, 7]],
  ['sus2', [0, 2, 7]], ['sus4', [0, 5, 7]], ['sus', [0, 5, 7]], ['7sus4', [0, 5, 7, 10]], ['9sus4', [0, 5, 7, 10, 14]],
  ['6', [0, 4, 7, 9]], ['m6', [0, 3, 7, 9]], ['69', [0, 4, 7, 9, 14]], ['m69', [0, 3, 7, 9, 14]],
  ['add9', [0, 4, 7, 14]], ['madd9', [0, 3, 7, 14]], ['add11', [0, 4, 7, 17]],
  ['7', [0, 4, 7, 10]], ['maj7', [0, 4, 7, 11]], ['M7', [0, 4, 7, 11]], ['m7', [0, 3, 7, 10]], ['min7', [0, 3, 7, 10]],
  ['mMaj7', [0, 3, 7, 11]], ['m7b5', [0, 3, 6, 10]], ['dim7', [0, 3, 6, 9]], ['7b5', [0, 4, 6, 10]], ['7#5', [0, 4, 8, 10]], ['aug7', [0, 4, 8, 10]],
  ['9', [0, 4, 7, 10, 14]], ['maj9', [0, 4, 7, 11, 14]], ['m9', [0, 3, 7, 10, 14]], ['7b9', [0, 4, 7, 10, 13]], ['7#9', [0, 4, 7, 10, 15]],
  ['maj7#11', [0, 4, 7, 11, 18]], ['11', [0, 4, 7, 10, 14, 17]], ['m11', [0, 3, 7, 10, 14, 17]],
  ['13', [0, 4, 7, 10, 14, 21]], ['maj13', [0, 4, 7, 11, 14, 21]], ['m13', [0, 3, 7, 10, 14, 21]],
];
const NATURAL = [9, 11, 0, 2, 4, 5, 7];   // A B C D E F G

/** A root name (C, c#, Db, bb) as a pitch class 0-11, or null. */
export function tryRoot(text) {
  const t = String(text).trim();
  if (t.length < 1 || t.length > 2 || t[0].toLowerCase() < 'a' || t[0].toLowerCase() > 'g') return null;
  let pc = NATURAL[t[0].toLowerCase().charCodeAt(0) - 97];
  if (t.length === 2) { if (t[1] === '#') pc++; else if (t[1] === 'b') pc--; else return null; }
  return ((pc % 12) + 12) % 12;
}

/**
 * The tones of one chord symbol as MIDI notes above octaveBase (the C of the octave, for example 48), the one rule for slash chords (mirror of
 * NoteTheory.TryChordTones): `C/E` puts the named bass note lowest, an inversion when it is a tone of the chord, else an extra bass note below the root.
 * Returns { tones, badBass }, or null when the part before the slash is not a chord.
 */
export function chordTones(symbol, octaveBase) {
  const slash = symbol.indexOf('/');
  const main = slash > 0 ? symbol.slice(0, slash) : symbol;
  const chord = tryChord(main);
  if (!chord) return null;
  const root = octaveBase + chord.root;
  let tones = chord.intervals.map((i) => root + i);
  if (slash <= 0) return { tones, badBass: false };
  const bassClass = tryRoot(symbol.slice(slash + 1));
  if (bassClass === null) return { tones, badBass: true };
  const at = tones.findIndex((x) => (((x % 12) + 12) % 12) === bassClass);
  if (at >= 0) return { tones: tones.map((x, i) => (i < at ? x + 12 : x)).sort((a, b) => a - b), badBass: false };
  let low = octaveBase + bassClass;
  while (low >= Math.min(...tones)) low -= 12;
  return { tones: [low, ...tones], badBass: false };
}

/** A chord symbol (Am, F, G7, C#m7, Bbmaj7) as { root, intervals }, or null. */
export function tryChord(symbol) {
  if (!symbol) return null;
  const rootLength = symbol.length > 1 && (symbol[1] === '#' || symbol[1] === 'b') ? 2 : 1;
  const root = tryRoot(symbol.slice(0, rootLength));
  if (root === null) return null;
  const rest = symbol.slice(rootLength);
  const found = QUALITIES.find(([suffix]) => suffix === rest);
  return found ? { root, intervals: found[1] } : null;
}
