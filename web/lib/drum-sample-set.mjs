// The sets of sounds a drums block plays from: a kit made of voices, or a sample folder of the project or of an installed pack. The twin of SampleSet, Instrument.FromFiles
// and RegionResolver.PickVoice of the engine (Sampler.cs, Instrument.cs) for the hits of a drums block. @ample:drum-sample-set
import { readWav, gainOfCentiDb } from './voice-sampler.mjs';

/** The Big Rusty kit is a folder of the installed packs. */
export const RUSTY = 'pack:big-rusty', RUSTY_FOLDER = 'pack:free/big-rusty-drums/kit', RUSTY_GAIN_CENTI_DB = 1300;
export const MAX_SET_BYTES = 128 * 1024 * 1024;
const ONE = 32768;

/** DrumKits.PackGainCentiDb. */
export const packGainCentiDb = (folder) => (folder === RUSTY_FOLDER ? RUSTY_GAIN_CENTI_DB : 0);

/** The note a file name stands for (SampleSet.NoteOf), or null. */
export function noteOf(name) {
  const base = parseName(name).name;
  if (base.length < 2) return null;
  const index = 'c d ef g a b'.indexOf(base[0]);
  if (index < 0 || base[0] === ' ') return null;
  let i = 1, accidental = 0;
  if (base[i] === '#') { accidental = 1; i++; } else if (base[i] === 'b' && base.length > i + 1) { accidental = -1; i++; }
  const rest = base.slice(i);
  return /^[+-]?\d+$/.test(rest) ? (Number(rest) + 1) * 12 + index + accidental : null;
}

/** Instrument.ParseName (SampleName.Parse): the name, the layer and the round robin of a file: name_v2_r3, name_v2 or name_r3. */
export function parseName(file) {
  const number = (text) => (/^\d{1,3}$/.test(text) && Number(text) >= 1 ? Number(text) : null);
  let rest = file.toLowerCase(), layer = 1, rr = 1;
  let cut = rest.lastIndexOf('_r');
  if (cut > 0 && number(rest.slice(cut + 2)) !== null) {
    rr = number(rest.slice(cut + 2));
    rest = rest.slice(0, cut);
  }
  cut = rest.lastIndexOf('_v');
  if (cut > 0 && number(rest.slice(cut + 2)) !== null) {
    layer = number(rest.slice(cut + 2));
    rest = rest.slice(0, cut);
  }
  return { name: rest, layer, rr };
}

/** Instrument.FromFiles: the regions of a list of files [{ name, samples }] in the order given. */
function regionsOf(files, gainQ15, tune, envelope) {
  const parsed = files.map((f) => {
    const p = parseName(f.name);
    const isRelease = p.name.length > 4 && p.name.endsWith('_rel');
    return { file: f, name: isRelease ? p.name.slice(0, -4) : p.name, layer: p.layer, rr: p.rr, isRelease };
  });
  const groups = new Map();
  for (const p of parsed) {
    const key = `${p.isRelease ? 1 : 0}|${p.name}`;
    if (!groups.has(key)) groups.set(key, []);
    groups.get(key).push(p);
  }
  const regions = [];
  for (const group of groups.values()) {
    const n = Math.max(...group.map((p) => p.layer)), present = [...new Set(group.map((p) => p.layer))].sort((a, b) => a - b);
    const owner = Array.from({ length: n }, (_, idx) => [...present].sort((a, b) => Math.abs(a - 1 - idx) - Math.abs(b - 1 - idx) || a - b)[0]);
    const root = noteOf(group[0].name), isRelease = group[0].isRelease;
    for (const p of group) {
      const idxs = owner.map((o, i) => (o === p.layer ? i : -1)).filter((i) => i >= 0);
      const lo = idxs[0] === 0 ? 0 : Math.trunc((idxs[0] * 32769 + n - 1) / n);
      const hi = idxs[idxs.length - 1] === n - 1 ? ONE : Math.trunc(((idxs[idxs.length - 1] + 1) * 32769 + n - 1) / n) - 1;
      const key = root ?? -1;
      const headroom = p.file.headroom ?? 0;   // how many times a loud drum voice was halved to fit (voiceSound)
      regions.push({ name: p.name, root: key, velLo: lo, velHi: hi, tune, gainQ15: gainQ15 * (1 << headroom), wide: headroom > 0,
        sequence: p.rr, samples: p.file.samples, envelope: isRelease ? null : envelope, isRelease });
    }
  }
  return regions;
}

/** The round robin stream of RoundRobins: one stream per voice, a function counter(voice) that gives the next number. */
export function roundRobins(seed, makeRng) {
  const streams = new Map(), MASK = (1n << 64n) - 1n;
  return (voice) => {
    if (!streams.has(voice)) {
      let h = 14695981039346656037n;
      for (const ch of voice) h = ((h ^ BigInt(ch.charCodeAt(0))) * 1099511628211n) & MASK;
      streams.set(voice, makeRng(BigInt(seed) ^ 0x524F554E44524F42n ^ h));
    }
    return Number(streams.get(voice).next() >> 33n);
  };
}

function makeSet(folder, files, gainQ15, tune, envelope, stereo) {
  return setOfRegions(folder, regionsOf(files, gainQ15, tune, envelope), new Set(files.map((f) => f.name)), stereo);
}

// the set of a list of regions: hasVoice, hasFile and pick (RegionResolver.PickVoice: a region with trigger=legato is never picked for a hit)
function setOfRegions(folder, regions, names, stereo, chokeFadeMs = null) {
  const choose = (group, velocity, counter) => {
    if (!group.length) return null;
    const hit = group.filter((r) => velocity >= r.velLo && velocity <= r.velHi).sort((a, b) => a.sequence - b.sequence);
    return hit.length === 0 ? group[0] : hit[Math.max(0, counter) % hit.length];
  };
  return {
    folder, stereo, chokeFadeMs,
    hasVoice: (name) => regions.some((r) => r.root < 0 && r.name === name),
    hasFile: (name) => names.has(name),
    /** RegionResolver.PickVoice, then the region of that name whatever its kind (a file named like a note plays as it is). */
    pick: (name, velocity, counter) => choose(regions.filter((r) => r.root < 0 && !r.isRelease && r.trigger !== 'legato' && r.name === name), velocity, counter)
      ?? regions.find((r) => !r.isRelease && r.name === name) ?? null,
  };
}

/** A set made in memory (the voices of a kit): sounds is a Map of name to 16-bit samples, or to { samples, headroom } as voiceSound gives them. */
export const voiceSet = (name, sounds, gainQ15) => makeSet(name, [...sounds].map(([n, s]) => ({ name: n, samples: s.samples ?? s, headroom: s.headroom ?? 0 })), gainQ15, 0, null, false);

/** SampleSet.ReadSettings: gain (dB), tune (semitones), envelope of a set.json; the pack gain when the folder has none. */
export function readSettings(text, folder, sampleRate) {
  const fallbackGain = packGainCentiDb(folder);
  const plain = (centi) => (centi === 0 ? ONE : gainOfCentiDb(Math.max(-2400, centi)));
  if (text === null || text === undefined) return { gainQ15: plain(fallbackGain), tune: 0, envelope: null };
  let doc;
  try { doc = JSON.parse(text); } catch { throw new Error(`The settings of '${folder}' (set.json) cannot be used.`); }
  if (doc === null || typeof doc !== 'object' || Array.isArray(doc)) throw new Error(`The settings of '${folder}' (set.json) cannot be used.`);
  const centi = (v) => { const x = Math.max(-1000, Math.min(1000, Number(v))) * 100; return Math.sign(x) * Math.floor(Math.abs(x) + 0.5); };
  const gain = 'gain' in doc ? centi(doc.gain) : fallbackGain, tune = 'tune' in doc ? centi(doc.tune) : 0;
  let envelope = null;
  if (doc.envelope && typeof doc.envelope === 'object') {
    const e = doc.envelope, n = (v, d) => (v === undefined ? d : Math.trunc(Number(v)));
    const ms = (v) => Math.trunc((Math.max(0, v) * sampleRate) / 1000);
    const sustain = Math.trunc((Math.max(0, Math.min(100, n(e.sustain, 100))) * ONE) / 100);
    envelope = { attack: ms(n(e.attack, 0)), decay: ms(n(e.decay, 0)), sustain, release: ms(n(e.release, 0)), hold: ms(n(e.hold, 0)) };
  }
  return { gainQ15: plain(gain), tune: Math.max(-2400, Math.min(2400, tune)), envelope };
}

/** IntegerEnvelope.HeldGain. */
export function heldGain(env, pos) {
  if (pos < 0) return 0;
  const sustain = Math.max(0, Math.min(ONE, env.sustain));
  if (pos < env.attack) return Math.trunc((ONE * pos) / env.attack);
  const after = pos - env.attack;
  if (after < env.hold) return ONE;
  const p = after - env.hold;
  if (p < env.decay) return ONE - Math.trunc(((ONE - sustain) * p) / env.decay);
  return sustain;
}

/** ShapeHit: a hit played in full with the envelope of its set. */
export function shapeHit(samples, env) {
  const out = new Int16Array(samples.length);
  for (let i = 0; i < samples.length; i++) out[i] = Math.max(-32768, Math.min(32767, Math.floor((samples[i] * heldGain(env, i)) / ONE)));
  return out;
}

/**
 * The data of a sample folder: listing is { settings, names } of the folder (the route gives them), bytesOf(name) the bytes of one file. { data } holds plain values (it can be
 * sent to a worker; setFromData makes the set); { stereo: true } when a file has two channels (the server plays those in two passes).
 */
export async function loadFolderData(folder, listing, bytesOf, sampleRate) {
  const settings = readSettings(listing.settings ?? null, folder, sampleRate), files = [];
  let total = 0, anyStereo = false;
  for (const stem of listing.names) {
    const bytes = await bytesOf(stem);
    total += bytes.length;
    if (total > MAX_SET_BYTES) throw new Error(`The sample folder ${folder} is too large for the browser.`);
    const { samples, stereo } = readWav(bytes, sampleRate, 1);   // the left side of a stereo file: the engine's first pass
    if (stereo) { files.push({ name: stem.toLowerCase(), samples, right: readWav(bytes, sampleRate, 2).samples }); anyStereo = true; total += bytes.length; }
    else files.push({ name: stem.toLowerCase(), samples });
  }
  return { stereo: anyStereo, data: { folder, files, stereo: anyStereo, ...settings } };
}

/**
 * The set of the data loadFolderData (or sfzDrumKit) made: channel 1 is the left side of its stereo files (and the mono ones), channel 2 the right side.
 * version: the ample version of the block; an SFZ kit with a stereo sample is a stereo set from ample 2 on (SampledInstruments.SfzStereo).
 */
export const setFromData = (data, channel = 1, version = 1) => data.regions ? sfzSet(data, channel, version) : makeSet(data.folder, data.files.map((f) => ({ name: f.name, samples: channel === 2 && f.right ? f.right : f.samples })),
  data.gainQ15, data.tune, data.envelope, data.stereo === true);

// an SFZ kit (sfzDrumKit): a pass reads each stereo sample by its side (channel 2: the right side); the set is stereo in ample 2 when a sample is (ample 1: never)
function sfzSet(data, channel, version) {
  const regions = channel === 2 ? data.regions.map((r) => (r.right ? { ...r, samples: r.right } : r)) : data.regions;
  return setOfRegions(data.folder, regions, new Set(), version >= 2 && data.stereoSamples === true, data.chokeFadeMs ?? null);
}
