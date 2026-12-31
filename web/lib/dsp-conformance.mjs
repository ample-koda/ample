// Conformance of the browser implementations against the server's renders (local-preview chunk 6.5). Pure and node-safe: reads web/lib/dsp-vectors/ (made by tools/gen-dsp-vectors.mjs from the
// real engine), renders the same input through the offline JS port, and measures the distance. The live graph is measured the same way in the browser (spec-tests/parity/dsp-conformance.spec.ts).
import { readFileSync, existsSync } from 'node:fs';
import { readVectors, VECTORS_DIR } from './dsp-vectors-store.mjs';
import { setBarBeats, barBeats } from './meter.mjs';
import { PARITY_REFERENCES, OFFLINE_REFERENCES, testSignal, CONFORMANCE_SECONDS, CONFORMANCE_TEMPO, blockOf, ODD_SECONDS, ODD_EFFECT_FIRST_BAR, oddRate, beatsOfMeter, samplesPerBarOf } from './dsp-references.mjs';

/** The vectors file: { cases: { type: { params, tempo, sampleRate, frames, channels: [base64 Int16] } } }. */
export function loadVectors(dir = VECTORS_DIR) { return readVectors(dir); }

/** The sections of a template (spec/templates/<block>.json), for the twins of the 2.0 blocks that read sections; undefined when the block has none. */
export function sectionSpecs(block) {
  const file = new URL(`../../spec/templates/${block}.json`, import.meta.url);
  return existsSync(file) ? JSON.parse(readFileSync(file, 'utf8')).sections : undefined;
}

/** The server's output of one case as Float32 channels (16-bit values / 32768). */
export function serverChannels(entry) {
  return entry.channels.map((text) => { const bytes = Buffer.from(text, 'base64'); return Float32Array.from(new Int16Array(bytes.buffer, bytes.byteOffset, bytes.byteLength / 2), (v) => v / 32768); });
}

/** The test signal as the server reads it: 16-bit quantized. */
export function quantizedInput(seconds = CONFORMANCE_SECONDS, rate = undefined) {
  const signal = testSignal(seconds, rate);
  return { sampleRate: signal.sampleRate, channels: signal.channels.map((channel) => Float32Array.from(channel, (v) => Math.max(-32768, Math.min(32767, Math.round(v * 32768))) / 32768)) };
}

/** Distance of a candidate from the server in dB below the server's energy (more negative is closer), skipping the first `skip` seconds (knob smoothing, filters settling). */
export function deviationDb(server, candidate, rate, skip = 0.05) {
  let difference = 0, energy = 0;
  const first = Math.floor(rate * skip);
  for (let c = 0; c < server.length; c++) {
    const a = candidate[Math.min(c, candidate.length - 1)], b = server[c];
    for (let i = first; i < b.length; i++) { const d = (a[i] ?? 0) - b[i]; difference += d * d; energy += b[i] * b[i]; }
  }
  if (energy > 0) return 10 * Math.log10(Math.max(difference, 1e-20) / energy);
  return difference > 0 ? Infinity : -Infinity;   // a silent server: only silence matches it
}

/**
 * The input of an effect case as the build hands it over: the vectors build `import-audio src at 1 for 1`, so the block gets the signal and silence to the
 * end of the bar. A block that looks ahead (autotune, a frame of 2048) or measures the whole take treats the end of the signal by what follows, so every
 * reference gets this take, never the bare signal; the result is cut back to the frames of the vector.
 */
export function buildTake(input, tempo, meter = [4, 4]) {
  const bar = samplesPerBarOf(input.sampleRate, tempo, meter), length = Math.max(bar, input.channels[0].length);
  return { sampleRate: input.sampleRate, channels: input.channels.map((c) => { const take = new Float32Array(length); take.set(c); return take; }) };
}

/** The references against the server for every odd-context vector (#2517): { 'context:case': deviationDb }, over the stored window of the take. */
export async function oddDeviations(vectors = loadVectors()) {
  const out = {};
  for (const [key, entry] of Object.entries(vectors.oddContext || {})) {
    const type = key.slice(key.indexOf(':') + 1), reference = PARITY_REFERENCES[blockOf(type)] ?? OFFLINE_REFERENCES[blockOf(type)], context = entry.context;
    const audio = buildTake(quantizedInput(ODD_SECONDS, oddRate(context)), context.tempo, context.meter);
    // the twins read the meter of the open song from meter.mjs, as in the app: set it for the case, and put the one that was there back
    const before = barBeats();
    setBarBeats(beatsOfMeter(context.meter));
    let result;
    try {
      result = await reference(audio, entry.params, context.tempo, ODD_EFFECT_FIRST_BAR,
        { specs: sectionSpecs(blockOf(type)), seed: entry.seed, beatsPerBar: beatsOfMeter(context.meter) });
    } finally { setBarBeats(before); }
    const server = serverChannels(entry);
    out[key] = deviationDb(server, result.channels.map((c) => c.subarray(0, server[0].length)), entry.sampleRate);
  }
  return out;
}

/**
 * The limit of an odd-context vector (#2517): the limit of its case in 4/4 at bar 1, so a twin may not do worse in another meter, tempo, start bar or rate.
 * The exceptions below have a reason each and were measured on the vectors of 2026-12-14.
 */
export const ODD_LIMITS_DB = {
  // a case that exists only in the odd set: measured -83.7 and -83.8
  'odd-7-8:delay~synced': -80, 'odd-3-4-preview:delay~synced': -80,
  // at the preview rate the engine reads the response at 44.1 kHz and resamples it band-limited; the app does that with the browser's resampler, this node
  // reference has none and reads the file at 22.05 kHz (measured -48.1; the wet level is right, the highs of the response differ)
  'odd-3-4-preview:convolution~curves': -45,
};
export const oddLimitDb = (key) => ODD_LIMITS_DB[key] ?? OFFLINE_LIMITS_DB[key.slice(key.indexOf(':') + 1)];

/** Offline JS port against the server for every vector: { type: deviationDb }. */
export async function offlineDeviations(vectors = loadVectors()) {
  const out = {};
  for (const [type, entry] of Object.entries(vectors.cases)) {
    const reference = PARITY_REFERENCES[blockOf(type)] ?? OFFLINE_REFERENCES[blockOf(type)];
    if (!reference) continue;
    const audio = buildTake(quantizedInput(), entry.tempo ?? CONFORMANCE_TEMPO);
    const result = await reference(audio, entry.params, entry.tempo, 1, { specs: sectionSpecs(blockOf(type)), seed: entry.seed });
    const server = serverChannels(entry);
    out[type] = deviationDb(server, result.channels.map((c) => c.subarray(0, server[0].length)), entry.sampleRate);
  }
  return out;
}

/**
 * How far each implementation may be from the server, in dB (the measured distance 2026-11-12 plus about 3 dB). A test fails when a port gets worse than this; when one gets better, lower the limit.
 * offline: the JS port of "Build and play preview"; live: the Web Audio graph or worklet of the Fuse chain.
 */
export const OFFLINE_LIMITS_DB = {
  // the plain synth twin (synth-one.mjs) is exact: one bit of 16 is -96 dB
  'synth~one-saw': -150, 'synth~one-sine-detune': -150, 'synth~one-square-release': -150, 'synth~one-triangle-cutoff': -150, 'synth~one-noise': -150,
  'synth~one-cutoff-curve': -150, 'synth~one-cutoff-decimal-curve': -150, 'synth~one-gain-curve': -150, 'synth~one-gain-loud': -150, 'synth~one-off': -150,
  'reverb~decimals': -78, 'reverb~curves': -78, 'delay~curves': -72, 'gate~decimals': -117, 'limiter~decimals': -78, 'deesser~decimals': -56, 'eq~decimals': -56,
  'eq~curve': -56, 'peq~curve': -56, 'peq~q': -56, 'filter~curves': -50, 'filter~vowel': -56, 'filter~depth': -56, 'deesser~curve': -50,   // curves step 5
  'pitch~repsycho': -229.8,   // the mda RePsycho! twin is exact; measured -232.8 + 3 (batch 31)
  'deesser~mda': -150,   // the mda De-ess twin is exact
  'filter~decimals': -57, 'compressor~decimals': -72, 'compressor~curves': -60, 'gate~curves': -60,
  'duck': -78, 'duck~curves': -78, 'trim~curve': -200, 'granular': -80, 'granular~curves': -78, 'distortion~tone-curve': -72,   // curves step 8 (part 3)
  convolution: -82, 'convolution~flat': -82, 'convolution~curves': -84, 'sampler~gain': -150, 'sampler~gain-flat': -150, 'sampler~gain-curve': -150,   // step 4d
  // the felt piano twin is only close (its curve is checked against the build as a level ratio in curves-step4d.test.mjs); the sequencer twin plays the
  // integer tones of the build (review 3 of #2023: before, it was about 41 dB quieter)
  // the macro twin (Plaits) gives the float bits of the build: only the 16-bit rounding of the same numbers
  macro: -230.1, 'macro~chords-curves': -226.1, 'macro~gate-options': -218.1, 'macro~voices-seed': -208.9, 'macro~kick-free': -237.4, 'macro~user-data': -226.4,   // measured + 3 (batch 25)
  'macro~wavetable-bank': -218.1, 'macro~six-op-syx': -226.1, 'macro~off': -150,   // macro~off: zero difference (-Infinity), limit kept
  // the modal twin (Elements) gives the float bits of the build too
  modal: -217.1, 'modal~bow-strings': -220.7, 'modal~blow-string': -240.2, 'modal~strike-options': -210.6, 'modal~ominous': -227.8, 'modal~freeze': -219.2,   // measured + 3 (batch 27)
  'modal~off': -150,   // modal~off: zero difference, limit kept
  // the physical twin plays the samples of the build (one player): measured + 3 dB (batch 30); physical~off has zero difference, limit kept at -150
  physical: -240.9, 'physical~stifkarp': -223.9, 'physical~shakers': -209, 'physical~flute': -236.1, 'physical~saxofony': -242.6, 'physical~brass': -200,
  'physical~recorder': -231.4, 'physical~blowbotl': -234.5, 'physical~blowhole': -239, 'physical~whistle': -236.7, 'physical~bowed': -227.4, 'physical~plucked': -227.3,
  'physical~sitar': -219.5, 'physical~mandolin': -223.8, 'physical~guitar': -219.3, 'physical~pressure-gain': -232.9, 'physical~off': -150,
  'physical~rhodey': -230.9, 'physical~wurley': -226.3, 'physical~tubebell': -231.4, 'physical~beethree': -230.4, 'physical~hevymetl': -233.7, 'physical~percflut': -228.9,
  'physical~fmvoices': -236.9, 'physical~modalbar': -233.7, 'physical~bandedwg': -187.5, 'physical~voicform': -220, 'physical~mesh2d': -209.9, 'physical~resonate': -231.8,
  'physical~modalbar-agogo': -223, 'physical~bandedwg-pluck': -221.1,
  // the mda-epiano twin gives the float bits of the build (zero difference)
  'mda-epiano': -150, 'mda-epiano~tremolo': -150, 'mda-epiano~bright-few-voices': -150, 'mda-epiano~off': -150,
  // the mda-dx10 twin too
  'mda-dx10': -150, 'mda-dx10~organ-vibrato': -150, 'mda-dx10~knobs': -150, 'mda-dx10~off': -150,
  // the opl twin is the chip of the tracker core: zero difference
  opl: -150, 'opl~organ-depths': -150, 'opl~operators': -150, 'opl~bytes-few-voices': -150, 'opl~off': -150, 'opl~bend-notes': -150,
  'piano~gain': -9, 'piano~gain-flat': -9, 'piano~gain-curve': -9, 'sequencer~gain': -200, 'sequencer~gain-flat': -200, 'sequencer~gain-curve': -200,
  // a bend with the notes (#2789): the bend step of the song twins (pitch-bend.mjs) against PitchBend of the build, measured + 3 dB
  'bass~bend': -236.7, 'bass~bend-notes': -235.6, 'macro~bend': -226.9, 'macro~bend-notes': -228.6, 'modal~bend': -211.8, 'mda-epiano~bend': -228.3,
  'mda-dx10~bend-notes': -227.6, 'physical~bend': -238.1, 'sampler~bend': -212.7, 'sequencer~bend': -236.5,
  'delay~decimals': -82, 'distortion~decimals': -71, 'distortion~density3': -92, 'distortion~purestdrive': -87,
  'distortion~desk4': -86,
  // the 4x oversampled distortion of ample 3 and its legacy word (#2486 added the cases without limits; measured -85.9, -84.9, -80.1 dB)
  'distortion~4x-hard': -85, 'distortion~4x-soft-mix': -84, 'distortion~legacy': -79, 'distortion~ample2': -79,
  'distortion~mackity': -95, 'distortion~tube2': -90, 'distortion~peaksonly': -84, 'bitcrusher~bitglitter': -90, 'bitcrusher~derez5': -83, 'bitcrusher~pockey2': -86, 'chorus~decimals': -73,
  'flanger~decimals': -71, 'phaser~decimals': -67, 'pan~decimals': -78, 'width~decimals': -79, 'volume~decimals': -76,
  'pan~decimalcurve': -78, 'volume~decimalcurve': -74, 'width~curve': -80, 'volume~lrcurve': -72, 'distortion~curves': -40, 'tremolo~curves': -80,
  'ringmod~curves': -80, scratch: -90, 'scratch~curves': -90, 'chorus~curves': -75, 'flanger~curves': -72, 'phaser~curves': -55,
  reverb: -70, gate: -60, limiter: -78, deesser: -50, eq: -55, peq: -80, filter: -55, compressor: -70, delay: -75, distortion: -70, chorus: -77, flanger: -70, phaser: -60, pan: -75, width: -75, volume: -70, tremolo: -75,
  ringmod: -81, 'ringmod~alien': -83, 'ringmod~radio': -87,
  // 2026-12-07 audit of the 1.x twins without vectors: the bitcrusher is integer for integer; the bass limit is set from the first measured run
  'mda-subsynth': -150, 'mda-subsynth~divide': -150, 'mda-subsynth~oscillator': -150,   // the engine's float arithmetic: exact
  'mda-loudness': -150, 'mda-loudness~cut': -150, 'mda-loudness~link': -150,   // the engine's float arithmetic: exact
  'mda-leslie': -150, 'mda-leslie~slow': -150, 'mda-leslie~stop': -150,   // the engine's float arithmetic: exact (measured after the first sync)
  tape: -234.3, 'tape~hot-dusty': -234.2,   // measured -237.3 and -237.2 (exact), +3
  galactic: -213.1, 'galactic~small-dark': -218.7,   // measured -216.1 and -221.7, +3 (batch 24)
  basskit: -230.8, 'basskit~inverted': -229.5,   // measured -233.8 and -232.5 dB, +3
  orbitkick: -225.5, 'orbitkick~brief': -229.5,   // measured -228.5 and -232.5 dB, +3
  // the voice of the talkbox and vocoder vectors is tools/dsp-fixtures/hits.wav (passing-car.wav stays private): talkbox~options measured -59.8, +3
  talkbox: -66.5, 'talkbox~options': -56.8, 'talkbox~swap': -62.5, 'talkbox~limit': -63.2,   // measured -69.5, -82.3, -65.5, -66.2, +3 (batch 24)
  bitcrusher: -150, 'bitcrusher~crushed': -150, bass: -237.1, 'bass~gain': -231.1,   // measured -240.1 and -234.1 dB, + 3 (batch 4, 2026-12-08)
  guitar: -53.7, 'guitar~power': -49.5,   // measured -56.7 and -52.5 dB, + 3 (batch 3, 2026-12-08)
  'guitar~gain-curve': -53.3,   // measured -56.3 dB, + 3 (batch 4, 2026-12-08)
  autotune: -85.6, 'autotune~psola': -85.9, chop: -229.9, 'chop~pattern': -86, rewind: -91.2, 'rewind~back': -91.3,   // measured + 3 (batch 4, 2026-12-08)
  pitch: -95.4, 'pitch~granular': -95.1, 'pitch~curve': -82.9, stretch: -95.6, 'stretch~slow': -90.7, 'stretch~curve': -92.8, vocoder: -84.8, 'vocoder~shift': -81.2,   // measured + 3 (batch 4, 2026-12-08)
  click: -216.2, 'click~off-four': -223.2, 'import-audio': -232.2, 'import-audio~crop-offset': -229.7, 'import-audio~stereo-loop': -229.5, 'import-audio~resample': -207.8,
  ambience: -232.2, 'ambience~short': -231.6, 'ambience~stereo': -229.2,   // measured + 3 (batch 6, 2026-12-08)
  'width~image': -80,
  normalize: -80, 'normalize~limit-on': -150, 'normalize~limit-max-gain': -150,
  'gate~ratio-knee': -100, 'gate~hysteresis-ahead': -100, 'gate~rms-link-mix': -100, 'gate~key-curve': -100,
  'limiter~gain-knee': -70, 'limiter~true-peak-clip': -70, 'limiter~true-peak-legacy': -70, 'limiter~true-peak-ample2': -70, 'limiter~auto-link-mix': -70, 'limiter~key-slow': -70,
  'peq~slopes': -87, 'peq~bandpass-tilt': -74, 'peq~bands78-midside': -85, 'peq~dynamic': -85, 'peq~band-curve': -86,
  'peq~linear': -80, 'peq~linear-midside': -80, 'peq~linear-curve': -80, 'peq~linear-dynamic': -80, 'eq~shapes': -80, 'eq~mid-curve': -70,
  'compressor~knee': -79, 'compressor~mode-nectar': -200, 'compressor~reduction-db': -200, 'compressor~knee-db': -200, 'compressor~knee-linear': -200,
  'compressor~mode-nectar-hard': -200, 'compressor~mode-nectar-hard-sections': -74,
  'compressor~mode-nectar-sections': -74, 'compressor~rms-link': -74, 'compressor~ahead-hold': -68, 'compressor~midside-mix': -91, 'compressor~expand-range': -91,
  'chorus~voices': -84, 'chorus~sine-feedback': -82, 'chorus~synced-saw': -82, 'chorus~random-rate': -83, 'chorus~square-negative': -82,
  'chorus~stereo-ensemble': -232.7,
  'reverb~spring': -84, 'reverb~hall-colour': -85, 'reverb~early-width': -86, 'reverb~modulation': -85, 'reverb~freeze': -85, 'reverb~tone': -85,
  'reverb~chamber-mixcurve': -81, 'reverb~nectar': -90, 'reverb~nectar-large': -89, 'reverb~nectar-dark': -90, 'reverb~nectar-moving': -88, 'reverb~nectar-tank': -88,
  'reverb~freeverb': -86.8, 'reverb~freeverb-wide': -87.7, 'reverb~freeverb-stk': -85.3,   // measured -89.8, -90.7, -88.3 dB (16-bit build), + 3
  'reverb~kcybercity': -80,   // measured -83.4 dB (16-bit build), + 3
  'reverb~alien-spaceship': -78.3,   // measured -81.3 dB (16-bit build), + 3
  'synth~tie-off-grid-legacy': -78, 'synth~tie-off-grid-join': -78,
  'synth~fm-algorithm5': -86, 'synth~fm-algorithm4': -83, 'synth~fm-drawn': -86, 'synth~fm-high': -86, 'synth~fm-modulated': -80, 'synth~fm-coarse-fine': -86,
  'synth~osc-wavetable-file': -80, 'synth~osc-sample-file': -76, 'synth~fm-files': -76,
  'synth~osc-sample-file-48k': -76, 'synth~osc-sample-file-22k': -76, 'synth~fm-sample-file-48k': -76,
  'synth~osc-sample-file-96k-high': -76, 'synth~fm-sample-file-22k-high': -76, 'synth~random-sources': -85,
  'synth~fm-link-types': -78, 'synth~fm-waves-keys': -87, 'synth~fm-filters': -83, 'synth~fm-mod-targets': -78, 'synth~filter-curves': -82, 'synth~controllers': -85,
  'sampler~sfz-rand': -150, 'sampler~sfz-stereo': -150, 'sampler~sfz-voice': -90, 'sampler~sfz-controllers': -150,
  'sampler~shaper-soft': -150, 'sampler~shaper-mod': -150,
  'sampler~shaper-fold': -150, 'sampler~shaper-bits': -150, 'sampler~shaper-after': -150, 'sampler~shaper-level': -150, 'sampler~sfz-controllers-shaper': -150,
  'sampler~sfz': -150, 'sampler~sfz-groups': -150, 'sampler~zone-loop': -150, 'sampler~loop': -150, 'sampler~filter': -150, 'sampler~pan': -150, 'sampler~tracking': -150,
  'sampler~formant-keep': -150, 'sampler~formant-keep-loop': -150,
  'sampler~tune': -150, 'sampler~tune-slices': -150, 'sampler~slices-transients': -150, 'sampler~slices-transients-count': -150,
  'synth~nectar-right-phase': -80, 'synth~nectar-right-detune': -80, 'synth~nectar-right-random': -80, 'synth~nectar-quality': -80, 'synth~nectar-am': -80,
  'synth~nectar-dc-block': -80, 'synth~nectar-note-start': -80, 'synth~nectar-curves': -80,
  'synth~nectar-svf': -80, 'synth~nectar-fast': -80,
  'synth~nectar-note-end': -80, 'synth~nectar-env-law': -80,
  // what a new note does, the loop of a held key and a tuning (B26); not measured yet: the first run of vectors-sync shows them
  'synth~new-note-cut': -80, 'synth~new-note-off': -80, 'synth~new-note-fade': -80, 'synth~tuning': -80,
  'sampler~sustain-loop': -150, 'sampler~sustain-loop-alone': -150, 'sampler~new-note-cut': -150, 'sampler~new-note-fade': -150,
  'sampler~duplicate-cut': -150, 'sampler~duplicate-off': -150, 'sampler~tuning': -150,
  'sampler~zones': -150, 'sampler~fit-resample': -150, 'sampler~fit-keep-pitch': -150, 'sampler~region-reverse': -150,
  'sampler~loop-forward': -150, 'sampler~loop-backward': -150, 'sampler~slices': -150, 'sampler~slices-points': -150,
  'sampler~release-sample': -150, 'sampler~choke-self': -150, 'sampler~amp-envelope': -150, 'sampler~mod-targets': -150,
  'sampler~zone-groups': -150, 'sampler~zone-group-names': -150, 'sampler~choke-group-self': -150, 'sampler~nectar-env-law': -150,
  'delay~freeze': -86, 'delay~modes': -84, 'delay~cross-count': -86, 'delay~inverted': -86, 'delay~alternate': -86, 'delay~mono': -87,
  'delay~loop': -86, 'delay~wobble-duck': -85, 'delay~synced': -88, 'delay~taps': -85, 'delay~taps-pitch': -80,
  'chorus~deep': -74, 'volume~auto': -75, 'volume~fader-nectar': -70.8, 'volume~fader-fixed': -58.9,   // measured -73.8 and -61.9 dB, + 3 (batch 12, 2026-12-08)
  // the fader of a bus and a mixer (#2174), measured -73.8, -63.5, -68.0 and -79.0 dB against the CLI of b0bf3779a, + 3
  'bus~fader-nectar': -70.8, 'bus~fader-fixed': -60.5, 'mixer~fader-fixed': -65, 'mixer~fader-linear': -76,
  // the level and pan of one input as a curve, measured -75.9 and -65.4 dB (Nectar, 2026-12-23), + 3
  'mixer~channel-curve': -72.9, 'bus~channel-curve': -62.4,
  'volume~fadeout': -75, 'volume~fadein': -75,
  'volume~lfo': -70, 'volume~fractional': -68, 'delay~odd': -75,
  'filter~highpass': -54, 'filter~sweep': -66, 'filter~resonant': -86, 'filter~slope24': -86, 'pan~lfo': -78, 'pan~auto': -78,
};
