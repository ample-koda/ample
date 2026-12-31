// A drums block played with a kit made of voices, as the server plays it (SampledInstruments.KitHitsOf with a set made in memory): every grid and step feature, the song
// and the named patterns, swing, nudge, humanize, chance, flam, roll, tune, level, pan, mute, choke, map and fallback to another built-in kit. Sample for sample the
// server's take (vectors `drumkit:<kit>:<feature>`). @ample:drum-kit-play
import { parseGrid, levelOf } from './drum-grid.mjs';
import { effectivePattern, linesOf, isVoiceLine, NAMED as NAMED_GRIDS } from './drum-helpers.mjs';
import { playedBar } from './clip-places.mjs';
import { swingOffset } from './swing.mjs';
import { StableRng } from './stable-rng.mjs';
import { chanceHit, explicitKey, forkKey, hash64, hex } from './note-random.mjs';
import { ratchetNote } from './note-pipeline.mjs';
import { gainQ15Wide } from './volume-auto.mjs';
import { hundredths } from './fixed-math.mjs';
import { shiftCents } from './voice-sampler.mjs';
import { roundRobins, shapeHit } from './drum-sample-set.mjs';
import { sumsToFloat } from './instrument-out.mjs';

/** The most steps of a bar, the most bars of a song and the most hits of one take: the limits are checked before the work. */
export const MAX_STEPS_PER_BAR = 64, MAX_SONG_BARS = 10_000, MAX_HITS = 400_000;

const MASK = (1n << 64n) - 1n;
const unquote = (text) => String(text ?? '').trim().replace(/^"+|"+$/g, '').trim();

export { hundredths } from './fixed-math.mjs';

/** DrumKits.Classify: the voice of the kit a lane name means. */
export function classify(lane) {
  if (lane.startsWith('kick') || lane === 'bd') return 'kick';
  if (lane.startsWith('snare') || lane === 'sd') return 'snare';
  if (lane.includes('tom')) return lane.includes('low') ? 'lowtom' : lane.includes('hi') ? 'hightom' : 'tom';
  if (lane.includes('clap')) return 'clap';
  if (lane.includes('rim')) return 'rim';
  if (lane.includes('open') || lane === 'oh') return 'open';
  if (lane.includes('ride')) return 'ride';
  if (lane.includes('crash') || lane.includes('cymbal')) return 'crash';
  return 'hat';
}

const PAN_RANGE = 32;
const panTable = (() => {
  const isqrt = (value) => { let x = 0n; for (let bit = 1n << 30n; bit > 0n; bit >>= 1n) if ((x + bit) * (x + bit) <= value) x += bit; return Number(x); };
  const left = [], right = [];
  for (let i = 0; i <= 2 * PAN_RANGE; i++) { left.push(isqrt(BigInt(2 * PAN_RANGE - i) << 24n)); right.push(isqrt(BigInt(i) << 24n)); }
  return { left, right };
})();
const panGain = (table, centi) => {
  const at = Math.max(-PAN_RANGE * 100, Math.min(PAN_RANGE * 100, centi)) + PAN_RANGE * 100, low = Math.floor(at / 100), part = at % 100;
  return part === 0 ? table[low] : table[low] + Math.trunc(((table[low + 1] - table[low]) * part) / 100);
};

const velocityOf = (c) => (c === 'X' ? 32768 : c === 'x' ? 26000 : c === 'o' ? 14000 : c >= '1' && c <= '9' ? Math.trunc((32768 * (c.charCodeAt(0) - 48)) / 9) : 0);
const clip16 = (v) => (v > 32767 ? 32767 : v < -32768 ? -32768 : v);
const shr15 = (a, b) => Math.floor((a * b) / 32768);   // a * b stays under 2^53: a sample or a velocity times a gain

/** DrumSong.Parse and Expand: the named patterns and the pattern name of every bar of the sequence. */
function readSong(patternsText, songText, builtIn) {
  const patterns = new Map(), p = unquote(patternsText);
  if (p) {
    for (const part of p.split('/').map((x) => x.trim()).filter(Boolean)) {
      const eq = part.indexOf('='), name = eq > 0 ? part.slice(0, eq).trim() : '', grid = eq > 0 ? unquote(part.slice(eq + 1)) : '';
      if (!/^[A-Za-z0-9_-]+$/.test(name) || !grid) throw new Error(`The patterns '${patternsText}' must look like verse=kick:x...x... snare:....x... / fill=kick:xxxxxxxx.`);
      if (name === 'pattern' || builtIn.includes(name)) throw new Error(`The pattern name '${name}' is taken by the engine; choose another name.`);
      if (patterns.has(name)) throw new Error(`The pattern '${name}' is defined twice.`);
      patterns.set(name, grid);
    }
  }
  const known = new Set([...patterns.keys(), ...builtIn, 'pattern', 'rest']), sequence = [], s = unquote(songText);
  let total = 0;
  if (s) {
    for (const token of s.split(/[ \t,]+/).filter(Boolean)) {
      const star = token.indexOf('*'), name = star < 0 ? token : token.slice(0, star);
      let bars = 1;
      if (star >= 0) {
        const text = token.slice(star + 1);
        bars = /^\d+$/.test(text) ? Number(text) : 0;
        if (bars < 1 || bars > 999) throw new Error(`The repeat in '${token}' must be a whole number of bars from 1 to 999, like ${name}*4.`);
      }
      if (!known.has(name)) throw new Error(`The song names '${name}', which is not a pattern.`);
      total += bars;
      if (total > MAX_SONG_BARS) throw new Error('The song is longer than 10000 bars.');
      for (let i = 0; i < bars; i++) sequence.push(name);
    }
  }
  return { patterns, sequence };
}

/**
 * The frames of a choke fade (twin of the kit pass of SampledInstruments.Drums): choke-fade when written (0 to 1000 ms, rounded half to even), else the
 * off_time of an SFZ kit (kitFadeMs, whole ms), else 7 ms.
 */
export function chokeFadeFrames(written, kitFadeMs, sampleRate) {
  const text = String(written ?? '').trim().replace(/^"+|"+$/g, '').trim();
  if (text) {
    const number = /ms$/i.test(text) ? text.slice(0, -2).trimEnd() : text, v = Number(number);
    if (!/^(\d+\.?\d*|\.\d+)$/.test(number) || !Number.isFinite(v) || v > 1000) throw new Error(`choke-fade ${text} is not 0 to 1000 ms`);
    const exact = (v * sampleRate) / 1000, floor = Math.floor(exact), diff = exact - floor;
    return diff > 0.5 || (diff === 0.5 && floor % 2 !== 0) ? floor + 1 : floor;
  }
  return kitFadeMs != null ? Math.trunc((Math.max(1, kitFadeMs) * sampleRate) / 1000) : Math.trunc((sampleRate * 7) / 1000);
}

export function readChoke(text) {
  const rules = new Map();
  for (const rule of String(text).split(';').map((x) => x.trim()).filter(Boolean)) {
    const colon = rule.indexOf(':'), voice = colon <= 0 ? '' : rule.slice(0, colon).trim().toLowerCase();
    // self after the colon names the voice of its rule (DrumChoke.Rules)
    const closers = colon <= 0 ? [] : rule.slice(colon + 1).split(',').map((x) => x.trim().toLowerCase()).filter(Boolean).map((c) => (c === 'self' ? voice : c));
    if (!closers.length) throw new Error(`The choke rule '${rule}' must look like open:hat,pedal.`);
    rules.set(voice, closers);
  }
  return rules;
}

function readVoiceMap(text) {
  const map = new Map();
  for (const rule of String(text).split(';').map((x) => x.trim()).filter(Boolean)) {
    const colon = rule.indexOf(':'), target = colon <= 0 ? '' : rule.slice(colon + 1).trim().replace(/^"+|"+$/g, ''), slash = target.lastIndexOf('/');
    if (slash <= 0 || slash === target.length - 1) throw new Error(`The voice map entry '${rule}' must look like kick:other-kit/kick2.`);
    map.set(rule.slice(0, colon).trim().toLowerCase(), { folder: target.slice(0, slash), sample: target.slice(slash + 1).toLowerCase() });
  }
  return map;
}

/** The voices of a grid text (a named pattern or `kick:x... snare:....x@l-3,p-20`): [{ voice, cells, levelDb, pan, mute, swing, tune }]. */
function readVoices(text, named) {
  const grid = Object.hasOwn(named, text) ? named[text] : text, voices = [];
  for (const part of grid.split(/[ |;]+/).filter(Boolean)) {
    const colon = part.indexOf(':');
    if (colon <= 0) throw new Error(`The drum text '${text}' is not a name (beat-A, beat-B) or voice grids like kick:x...x... snare:....x......`);
    let steps = part.slice(colon + 1), levelDb = 0, pan = 0, swing = -1, tune = 0, mute = false;
    const at = steps.indexOf('@');
    if (at >= 0) {
      for (const option of steps.slice(at + 1).split(',').map((x) => x.trim()).filter(Boolean)) {
        const n = (fallback) => hundredths(option.slice(1), fallback), has = option.length > 1;
        if (option === 'm') mute = true;
        else if (has && option[0] === 'l' && n(null) !== null) levelDb = Math.max(-2400, Math.min(1200, n(null)));
        else if (has && option[0] === 't' && n(null) !== null) tune = Math.max(-2400, Math.min(2400, n(null)));
        else if (has && option[0] === 's' && n(-1) >= 0) swing = Math.max(0, Math.min(6000, n(-1)));
        else if (has && option[0] === 'p' && n(null) !== null) pan = Math.max(-PAN_RANGE * 100, Math.min(PAN_RANGE * 100, n(null)));
        else throw new Error(`The option '${option}' of '${part.slice(0, colon)}' must be m, l<dB>, p<pan>, s<swing> or t<semitones>.`);
      }
      steps = steps.slice(0, at);
    }
    const { steps: cells, error } = parseGrid(steps);
    if (!cells) throw new Error(`The grid of '${part.slice(0, colon)}': ${error} (found '${steps}').`);
    voices.push({ voice: part.slice(0, colon).toLowerCase(), cells, levelDb, pan, mute, swing, tune });
  }
  return voices;
}

/**
 * The hits of a take in the order the server adds them: { left, right, total, samplesPerBar }, a hit being { start, voice, samples, gain, length, fade }; `right` is null
 * unless a voice is panned. setOf(name) gives the set of sounds of a kit or sample folder (drum-sample-set.mjs), or null.
 */
export function playKit({ kit, params, seed, sampleRate, firstBar, bars, activeBars, beatsPerBar = 4, setOf, probe = { seen: false }, overrides = new Map(), overrideSource = null,
  placement = null }) {
  const text = (name) => unquote(params[name]);
  const tempoMilli = Math.round((Number(params.tempo) || 120) * 1000), samplesPerBar = Math.floor((beatsPerBar * 60 * sampleRate * 1000) / tempoMilli);
  const stepsParam = /^\d+$/.test(text('steps')) && Number(text('steps')) >= 1 ? Math.min(Number(text('steps')), MAX_STEPS_PER_BAR) : 0;
  const stepsPerBar = stepsParam || Math.max(1, Math.round(4 * beatsPerBar)), stepLength = Math.trunc(samplesPerBar / stepsPerBar), total = bars * samplesPerBar;
  if (!Number.isSafeInteger(total) || total < 1) throw new Error('The drums are too long.');
  const blockSeed = BigInt(seed) & MASK;
  const lines = Object.entries(params).filter(([, v]) => isVoiceLine(v)).map(([name, value]) => ({ name, value }));
  const written = text('pattern') === '' ? 'beat-A' : text('pattern');
  const pattern = lines.length ? effectivePattern(written, linesOf(lines), stepsPerBar, beatsPerBar).pattern : written;
  const named = NAMED_GRIDS, { patterns, sequence } = readSong(params.patterns, params.song, Object.keys(named));
  const parsed = new Map();
  const voicesOf = (name) => {
    if (!parsed.has(name)) parsed.set(name, readVoices(name === 'pattern' ? pattern : patterns.has(name) ? patterns.get(name) : name, named));
    return parsed.get(name);
  };
  voicesOf('pattern');
  for (const name of patterns.keys()) voicesOf(name);
  const swing = Math.max(0, Math.min(6000, hundredths(text('swing'), 0))), human = Math.max(0, Math.min(10000, hundredths(text('humanize'), 0)));
  const nudge = Math.max(0, Math.min(5000, hundredths(text('nudge'), 1000)));
  const seedText = text('seed'), explicit = /^[+-]?\d+$/.test(seedText) ? BigInt(seedText) : null;
  const rng = new StableRng(blockSeed);
  const choke = readChoke(text('choke')), map = readVoiceMap(text('map')), fallback = text('fallback');

  const sources = new Map(), robin = roundRobins(blockSeed, (n) => new StableRng(n));
  // a set that is not given is a folder that was not found (the loader has said so): its lanes play silence, as in the engine (AMP1129 for a folder of map or fallback)
  const mainSet = setOf(kit), touch = (set) => { if (set?.stereo) probe.seen = true; return set; };   // a set with a stereo file asks for the second pass
  if (!mainSet) throw new Error(`The sample folder '${kit}' cannot be played in the browser.`);
  touch(mainSet);
  const fallbackSet = fallback ? setOf(fallback) : null;
  const sourceOf = (voice) => {
    if (sources.has(voice)) return sources.get(voice);
    let source;
    if (overrides.get(voice)?.source) source = overrideSource(voice, overrides.get(voice));   // the voice section of the block names where the lane's sound comes from
    else if (map.has(voice)) {
      const m = map.get(voice), other = touch(setOf(m.folder));
      if (other && !other.hasVoice(m.sample) && !other.hasFile(m.sample)) throw new Error(`The sample folder '${m.folder}' has no '${m.sample}.wav'.`);
      source = other ? { set: other, name: m.sample } : null;
    } else if (mainSet.hasVoice(voice)) source = { set: mainSet, name: voice };
    else if (touch(fallbackSet)?.hasVoice(voice)) source = { set: fallbackSet, name: voice };
    else if (fallback && !fallbackSet) source = null;
    else if (mainSet.hasFile(voice)) source = { set: mainSet, name: voice };
    else throw new Error(`The sample folder '${kit}' has no '${voice}.wav'.`);
    sources.set(voice, source);
    return source;
  };

  const played = new Map(), hits = [], tuned = new Map(), shaped = new Map(), firstSample = (1 - firstBar) * samplesPerBar, voiceKeys = new Map();
  const voiceKey = (voice) => {
    if (!voiceKeys.has(voice)) voiceKeys.set(voice, forkKey(explicit !== null ? explicitKey(explicit) : hash64('drums', hex(blockSeed)), voice));
    return voiceKeys.get(voice);
  };
  for (const bar of [...activeBars].filter((b) => b <= firstBar + bars).sort((a, b) => a - b)) {
    const barStart = (bar - firstBar) * samplesPerBar, own = playedBar(placement, bar);
    if (placement?.places && own === 1) played.clear();   // placements restart: a grid of several bars begins again too
    const name = sequence.length ? sequence[(((own - 1) % sequence.length) + sequence.length) % sequence.length] : 'pattern';
    if (name === 'rest' && !patterns.has('rest')) continue;   // DrumSong.IsRest
    const count = played.get(name) ?? 0;
    played.set(name, count + 1);
    for (const { voice, cells, levelDb, pan, mute, swing: ownSwing, tune } of voicesOf(name)) {
      if (mute) continue;
      const found = sourceOf(voice);
      if (!found) continue;
      const { set: source, name: sourceName } = found, section = overrides.get(voice);
      const hitLevel = levelDb + (section?.gainCentiDb ?? 0), hitPan = pan !== 0 ? pan : section?.pan ?? 0;
      for (let s = 0; s < stepsPerBar; s++) {
        const cell = cells[(cells.length <= stepsPerBar ? s : count * stepsPerBar + s) % cells.length], level = levelOf(cell);
        if (cell.base === '.' || level === '0') continue;
        if (cell.chance > 0 && !chanceHit(voiceKey(voice), 'chance.note', `step:${(bar - 1) * stepsPerBar + s}`, cell.chance, 100)) continue;
        let at = barStart + s * stepLength + swingOffset(stepLength, s, ownSwing >= 0 ? ownSwing : swing) + (cell.nudge === 0 ? 0 : Math.trunc((stepLength * nudge * cell.nudge) / 10000));
        let velocity = velocityOf(level);
        if (human > 0) {
          const jitter = Number((rng.next() >> 40n) % 2001n) - 1000;
          velocity = Math.max(2000, Math.min(32768, velocity + Math.trunc((velocity * jitter * human) / 50_000_000)));
          at += Math.trunc(((Number((rng.next() >> 40n) % 1001n) - 500) * human * sampleRate) / 1_000_000_000);
        }
        const pieces = [];
        if (cell.base === 'f') pieces.push([Math.max(firstSample, at - Math.trunc(stepLength / 4)), Math.max(1, Math.trunc((velocity * 2) / 5))]);
        if (cell.roll > 1) {
          const note = { at, len: stepLength, pitch: 60, vel: 100, step: '', ext: '' };
          for (const p of ratchetNote(note, cell.roll, cell.rollStep)) pieces.push([p.at, Math.max(1, Math.trunc((velocity * p.vel) / 100))]);
        } else pieces.push([at, velocity]);
        for (const [pieceAt, pieceVelocity] of pieces) {
          const region = source.pick(sourceName, pieceVelocity, robin(voice));
          if (!region) throw new Error(`The lane '${voice}' has no sound in the kit '${source.folder}'.`);
          let samples = region.samples;
          const shift = tune - region.tune;   // cents: the tune of the set moves the sample down, the tune of the voice moves it on top of that
          if (shift !== 0) {
            if (!tuned.has(samples)) tuned.set(samples, new Map());
            if (!tuned.get(samples).has(shift)) tuned.get(samples).set(shift, shiftCents(samples, shift));
            samples = tuned.get(samples).get(shift);
          }
          if (region.envelope) {
            if (!shaped.has(samples)) shaped.set(samples, new Map());
            if (!shaped.get(samples).has(region.envelope)) shaped.get(samples).set(region.envelope, shapeHit(samples, region.envelope));
            samples = shaped.get(samples).get(region.envelope);
          }
          let gain = shr15(Math.trunc((pieceVelocity * 3) / 4), region.gainQ15);
          if (hitLevel !== 0) gain = shr15(gain, gainQ15Wide(hitLevel / 100));
          hits.push({ start: pieceAt, voice, samples, gain, wide: region.wide === true, pan: hitPan, polyphony: region.polyphony ?? 0, group: region.group ?? 0, offBy: region.offBy ?? 0 });
          if (hits.length > MAX_HITS) throw new Error('The drums have too many hits.');
        }
      }
    }
  }
  const kept = hits.filter((h) => h.start < total);
  const order = kept.map((h, id) => ({ ...h, id })).sort((a, b) => a.start - b.start || a.id - b.id);
  // SFZ12: polyphony caps how many hits of one voice sound at once, first come first served (a hit over the cap is not played, it still cuts)
  const skipped = new Set(), endsOf = new Map();
  for (const o of order) {
    if (o.polyphony <= 0) continue;
    const ends = (endsOf.get(o.voice) ?? []).filter((end) => end > o.start);
    endsOf.set(o.voice, ends);
    if (ends.length >= o.polyphony) { skipped.add(o.id); continue; }
    ends.push(o.start + o.samples.length);
  }
  // the fade of a cut: choke-fade written on the block, else the off_time of an .sfz kit (SFZ03), else 7 ms
  const fade = chokeFadeFrames(text('choke-fade'), mainSet.chokeFadeMs ?? null, sampleRate);
  const stereo = kept.some((h) => h.pan !== 0), left = [], right = stereo ? [] : null;
  for (const [id, h] of kept.entries()) {
    if (skipped.has(id)) continue;
    const closers = choke.get(h.voice);
    let cut = -1;
    // a voice that names itself (crash:crash) is cut by its own next hit; hits that start together never cut each other
    const selfCut = closers?.includes(h.voice) ?? false;
    for (const o of order) {
      const same = o.voice === h.voice;
      if (o.start < h.start || o.start >= h.start + h.samples.length || (same && (!selfCut || o.start === h.start))) continue;
      // the choke parameter cuts by voice name; the off_by of an .sfz region cuts a sounding hit whose own region is in that group
      if (closers?.includes(o.voice) || (h.group !== 0 && o.offBy === h.group)) { cut = o.start - h.start; break; }
    }
    const length = cut >= 0 ? cut : h.samples.length, hitFade = cut >= 0 ? Math.min(fade, cut) : 0;
    if (h.start + length <= 0) continue;
    const make = (gain) => ({ start: h.start, voice: h.voice, samples: h.samples, gain, length, fade: hitFade, wide: h.wide });
    if (stereo) {
      left.push(make(shr15(h.gain, panGain(panTable.left, h.pan))));
      right.push(make(shr15(h.gain, panGain(panTable.right, h.pan))));
    } else left.push(make(h.gain));
  }
  return { left, right, total, samplesPerBar };
}

/** One hit as 16-bit samples (MixHit): the first `length` samples at the gain, the last `fade` of them falling to nothing. A wide hit (a loud drum voice) keeps what is over 16 bits. */
export function mixHitSamples(hit) {
  const n = Math.max(0, Math.min(hit.samples.length, hit.length)), out = hit.wide ? new Int32Array(n) : new Int16Array(n);
  for (let step = 0; step < n; step++) {
    let v = shr15(hit.samples[step], hit.gain);
    if (hit.fade > 0 && step > n - hit.fade) v = Math.trunc((v * (n - step)) / hit.fade);
    v = Math.max(-(1 << 20), Math.min(1 << 20, v));
    out[step] = hit.wide ? v : clip16(v);
  }
  return out;
}

/**
 * The hits added up for ample 3 (InstrumentOut.Hits): each step as the server bounds it (plus or minus 2^20), added without a clip, as float samples
 * (the sum divided by 32768).
 */
export function mixHitsFloat(hits, total) {
  const sum = new Float64Array(total);
  for (const hit of hits) {
    const n = Math.max(0, Math.min(hit.samples.length, hit.length));
    for (let step = 0; step < n; step++) {
      const at = hit.start + step;
      if (at >= total) break;
      if (at < 0) continue;
      // ample 3 (MixHit.SampleWide): the sample times the gain over 32768, the fade, no integer step and no bound
      let v = hit.samples[step] * hit.gain / 32768;
      if (hit.fade > 0 && step > n - hit.fade) v = (v * (n - step)) / hit.fade;
      sum[at] += v;
    }
  }
  return sumsToFloat(sum);
}

/** The hits added up into a take of `total` samples, each add clipped as the server does. */
export function mixHits(hits, total) {
  const output = new Int16Array(total);
  for (const hit of hits) {
    const n = Math.max(0, Math.min(hit.samples.length, hit.length));
    for (let step = 0; step < n; step++) {
      const at = hit.start + step;
      if (at >= total) break;
      if (at < 0) continue;
      let v = shr15(hit.samples[step], hit.gain);
      if (hit.fade > 0 && step > n - hit.fade) v = Math.trunc((v * (n - step)) / hit.fade);
      output[at] = clip16(output[at] + Math.max(-(1 << 20), Math.min(1 << 20, v)));
    }
  }
  return output;
}
