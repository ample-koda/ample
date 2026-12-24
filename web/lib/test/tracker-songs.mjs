// The tracker texts of the product tests (spec-tests/tracker-block/fixtures; tests/Ample.Testing/Linked/TrackerSongs.cs has the same).
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { trackerText } from '../tracker/index.mjs';
import { TrackerLimitsK } from '../tracker/model/limits.mjs';
import { namesOf } from '../tracker-host/settings.mjs';

const folder = new URL('../../../spec-tests/tracker-block/', import.meta.url);
export const ROW = 5292;
export const BAR = 16 * ROW;
export const corpus = (file) => JSON.parse(readFileSync(new URL(file, folder), 'utf8'));
export const songText = (name) => readFileSync(new URL(`fixtures/${name}.ampletracker`, folder), 'utf8').replaceAll('\r\n', '\n');

/** The clock of a song: 125 bpm in 4/4 unless said otherwise. */
export const clockOf = (tempoMilli = 125_000, beatsPerBar = 4, rate = 44_100) => (
  { rate, beatsPerBar, tempoMilli, samplesPerBar: Math.trunc(rate * beatsPerBar * 60_000 / tempoMilli) });

/** The samples of the fixtures by the path a text writes; null when there is none. */
export function fixtureSample(path) {
  try {
    const wav = new Uint8Array(readFileSync(new URL(`fixtures/${path}`, folder)));
    return { wav, sha256: createHash('sha256').update(wav).digest('hex') };
  } catch { return null; }
}

/** A text as a module with its names (what the loader of the page gives). */
export function moduleOfText(text, sounds = fixtureSample) {
  const parse = trackerText.parse(text, sounds, TrackerLimitsK.Default, null);
  assert.ok(parse.module, parse.issues.map((i) => `${i.code} ${i.message}`).join('; '));
  return { module: parse.module, names: namesOf(parse.module), parse };
}

export const loadSong = (name) => moduleOfText(songText(name));

/** The numbers whose bit is set, from 1 (words of 64 bits). */
export const numbersOf = (words) => words.flatMap((w, i) => Array.from({ length: 64 }, (_, b) => ((w >> BigInt(b)) & 1n ? i * 64 + b + 1 : 0)).filter((n) => n > 0));
