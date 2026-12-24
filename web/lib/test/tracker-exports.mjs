// The files that AMPLE writes, held to what libopenmpt makes of them: spec-tests/tracker/exports.json. ExportTests.cs does the same in C#.
import path from 'node:path';
import { readFileSync } from 'node:fs';
import { TrackerPlayer, trackerFormats } from '../tracker/index.mjs';
import { TrackerFormat } from '../tracker/model/enums.mjs';
import { TrackerLimitsK } from '../tracker/model/limits.mjs';
import { TrackerInterpolation, TrackerRamping, TrackerTail, TrackerTicks, trackerPlayOptions } from '../tracker/playing/options.mjs';
import { trackerText } from '../tracker/text/facade.mjs';
import { songs } from './tracker-play.mjs';

export const EXPORT_RATE = 48000;
export const EXPORT_FORMATS = ['Mod', 'S3m', 'Xm', 'It', 'Mptm'];
const demos = new URL('../../../demo-projects/', import.meta.url);

function lamp() {
  const file = new URL('tracker-signal-lamp/trackers/signal-lamp.ampletracker', demos);
  const read = trackerText.parse(readFileSync(file, 'utf8'), (name) => ({ wav: new Uint8Array(readFileSync(new URL(name, file))), sha256: '' }));
  if (!read.module) throw new Error(read.issues.map((i) => i.message).join('; '));
  return read.module;
}

// The demo with a sample of 176400 Hz, the tune of every format, and the full songs.
export function exportSource(name) {
  if (name === 'signal-lamp') return lamp();
  if (songs.has(name)) return songs.get(name);
  return trackerFormats.read(new Uint8Array(readFileSync(new URL(`tracker-five-formats/trackers/${name}`, demos)))).module;
}

export const exportNames = ['signal-lamp', ...['mod', 's3m', 'xm', 'it', 'mptm'].map((x) => path.posix.join(`tune.${x}`)), ...songs.keys()];

// The file, or null with the reason when the format cannot hold the song.
export function exportFile(module, format) {
  const options = { target: TrackerFormat[format] }, plan = trackerFormats.planWrite(module, options);
  if (plan.refusals.length > 0) return { bytes: null, why: plan.refusals[0].message };
  return { bytes: trackerFormats.write(module, options, plan.planId), why: null };
}

// The glides that both players make: the own ones of each program, because OpenMPT also spreads every change of a volume or a pan over the whole tick, whatever its
// setting is (Sndmix.cpp 2003-2015), and we do so with our own ones only. A MOD has none here, as an Amiga has none, so there OpenMPT gets none either.
export const exportRamping = (format) => (format === 'Mod' ? TrackerRamping.Off : TrackerRamping.Song);

// Our own sound of a file, with nothing between the points of a sample and with the ticks of OpenMPT, or the two would be apart in time after a minute (TA-05).
export function exportSound(bytes, format, init = {}, module = trackerFormats.read(bytes).module) {
  const options = trackerPlayOptions({
    sampleRate: EXPORT_RATE, tail: TrackerTail.Cut, interpolation: TrackerInterpolation.None, ramping: exportRamping(format), ticks: TrackerTicks.OpenMpt, ...init,
  });
  const plan = TrackerPlayer.prepare(module, options, TrackerLimitsK.Default, null), sound = new Float32Array(plan.lengthFrames * 2);
  new TrackerPlayer(plan).render(sound, null, plan.lengthFrames);
  return sound;
}

// How fast a signal goes up and down: the frequency of a sine whose steps are as large against its level.
const speed = (steps, power) => (power < 1e-12 ? 0 : EXPORT_RATE / Math.PI * Math.asin(Math.min(1, Math.sqrt(steps / power) / 2)));

// For each half second: the level in dB, and the pitch in Hz of what is left of the mix under about 230 Hz.
export function exportMeasure(sound) {
  const all = [], count = EXPORT_RATE / 2, keep = 0.03;
  for (let at = 0; at + count <= sound.length / 2; at += count) {
    let power = 0, lowPower = 0, steps = 0, once = 0, twice = 0, before = 0;
    for (let i = at; i < at + count; i++) {
      const x = (sound[i * 2] + sound[i * 2 + 1]) / 2;
      once += (x - once) * keep;
      twice += (once - twice) * keep;
      if (i > at) steps += (twice - before) ** 2;
      power += x * x;
      lowPower += twice * twice;
      before = twice;
    }
    all.push([10 * Math.log10(power / count + 1e-12), speed(steps, lowPower)]);
  }
  return all;
}

// The largest differences: of the level in dB, and of the pitch in cents where there is something to hear.
export function exportApart(own, other) {
  let level = 0, cents = 0;
  for (let i = 0; i < Math.min(own.length, other.length); i++) {
    if (Math.max(own[i][0], other[i][0]) < -50) continue;
    level = Math.max(level, Math.abs(own[i][0] - other[i][0]));
    cents = Math.max(cents, own[i][1] === 0 || other[i][1] === 0 ? 9999 : Math.abs(1200 * Math.log2(own[i][1] / other[i][1])));
  }
  return [level, cents];
}
