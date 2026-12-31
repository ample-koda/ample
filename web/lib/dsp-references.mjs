// The browser (offline JS) renders of the blocks that have a live graph, and the deterministic test signal, in one node-safe module (local-preview chunk 6.5). The live-parity check,
// the conformance vectors of the server (tools/gen-dsp-vectors.mjs) and their tests all use it. @ample:dsp-references
import { saturationAudio } from './clientside-saturation.mjs';
import { CURRENT_AMPLE } from './drum-kit-names.mjs';
import { mathIsExact, stepParams } from './ample-steps.mjs';
import { sampleMath } from './sample-math.mjs';
import { lofiAudio } from './clientside-lofi.mjs';
import { processReverbBuffer } from './clientside-reverb.mjs';
import { gateAudio } from './clientside-gate.mjs';
import { limiterAudio } from './clientside-limiter.mjs';
import { normalizeAudio } from './clientside-normalize.mjs';
import { deesserAudio } from './clientside-deesser.mjs';
import { eqAudio } from './clientside-eq.mjs';
import { peqAudio } from './clientside-peq.mjs';
import { filterAudio } from './clientside-filter.mjs';
import { compressorAudio } from './clientside-compressor.mjs';
import { delayAudio } from './clientside-delay.mjs';
import { distortionAudio } from './clientside-distortion.mjs';
import { chorusAudio } from './clientside-chorus.mjs';
import { flangerAudio } from './clientside-flanger.mjs';
import { phaserAudio } from './clientside-phaser.mjs';
import { panAudio } from './clientside-pan.mjs';
import { widthAudio } from './clientside-width.mjs';
import { barBeats } from './meter.mjs';
import { processScratchBuffer } from './clientside-scratch.mjs';
import { tremoloAudio } from './clientside-tremolo.mjs';
import { ringmodAudio } from './clientside-ringmod.mjs';
import { volumeAudio } from './clientside-volume.mjs';
import { masterAudioBuffer, mixAudioBuffers } from './clientside-mix.mjs';
import { renderSongSynth, renderSongSampler, renderSongPiano, renderSongSequencer, renderSongBass, renderSongGuitar, renderSongVocoder, renderSongTalkbox } from './dsp-song-render.mjs';
import { orbitkickAudio } from './clientside-orbitkick.mjs';
import { bitcrusherAudio } from './clientside-bitcrusher.mjs';
import { galacticAudio } from './clientside-galactic.mjs';
import { basskitAudio } from './clientside-basskit.mjs';
import { leslieAudio } from './clientside-mda-leslie.mjs';
import { tapeAudio } from './clientside-tape.mjs';
import { loudnessAudio } from './clientside-mda-loudness.mjs';
import { subsynthAudio } from './clientside-mda-subsynth.mjs';
import { autotuneAudio } from './clientside-autotune.mjs';
import { chopAudio } from './clientside-chop.mjs';
import { rewindAudio } from './clientside-rewind.mjs';
import { pitchChannelsHere, processPitchChannels } from './clientside-pitch.mjs';
import { stretchChannelsHere, processStretchChannels } from './clientside-stretch.mjs';
import { isAutomation } from './automation-model.mjs';
import { processConvolutionBuffer, mapConvolutionImpulse } from './clientside-convolution.mjs';
import { songFiles } from './dsp-song-files.mjs';
import { renderSongMacro } from './macro-song.mjs';
import { renderSongModal } from './modal-song.mjs';
import { renderSongPhysical } from './physical-song.mjs';
import { renderSongEPiano } from './mda-epiano-song.mjs';
import { renderSongDX10 } from './mda-dx10-song.mjs';
import { renderSongOpl } from './opl-song.mjs';
import { renderSongClick, renderSongImportAudio, renderSongAmbience } from './dsp-song-sources.mjs';
import { duckAudio } from './clientside-duck.mjs';
import { trimAudio } from './clientside-trim.mjs';
import { bendSongTake } from './song-bend.mjs';
import { processGranularBuffer } from './clientside-granular.mjs';

/** The input padded with silence to one bar, as the server sees the vector's input (an import-audio `for 1`); fn makes channels, cut back to the input length. */
/** The beats (quarter notes) of a bar of the case: extra.beatsPerBar of an odd-context vector (#2517), else 4. */
const beatsOf = (extra) => extra?.beatsPerBar ?? 4;

/** The samples of a bar as the engine has them (FixedAudio.SamplesPerBar: rounded down, tempo in thousandths); Math.round was one sample long in 7/8 at 173 (#2517). */
const barSamples = (rate, tempo, beats) => Math.floor(beats * 60 * rate * 1000 / Math.round(tempo * 1000));

async function inBar(audio, tempo, fn, beats = 4) {
  const length = audio.channels[0].length, bar = barSamples(audio.sampleRate, tempo, beats), padded = Math.max(length, bar);
  const wide = audio.channels.map((channel) => { const copy = new Float32Array(padded); copy.set(channel); return copy; });
  return { sampleRate: audio.sampleRate, channels: (await fn(wide)).map((channel) => channel.slice(0, length)) };
}

export const RATE = 44100;
/** The impulse response of the convolution cases (written by gen-dsp-vectors.mjs as recordings/ir.wav): 50 ms of decaying noise, mono, 16 bit, deterministic. */
export const IMPULSE_FILE = 'recordings/ir.wav';
export function impulseFixture(rate = RATE) {
  const length = Math.round(rate / 20), out = new Int16Array(length);
  let seed = 4242;
  for (let i = 0; i < length; i++) { seed = (seed * 1664525 + 1013904223) >>> 0; out[i] = Math.round(((seed / 2 ** 32) * 2 - 1) * 20000 * Math.exp(-6 * i / length)); }
  return out;
}
/** Blocks that have an offline render and no live graph: checked against the server vectors like the others, left out of the live parity check. */
/**
 * normalize measures the whole block: the vector's input (0.4 s) sits in a block of one bar (an import-audio `for 1`), so the server sees it followed by silence up to the end of the bar
 * and that silence counts in the loudness. The reference pads the same way, and the result is cut back to the length of the vector.
 */
/** The input a vector case connects the test signal to: `audio`, or the first lane of a summing block (tools/gen-dsp-vectors.mjs). */
export const CASE_INPUTS = { bus: 'audio1', mixer: 'audio1' };

/** A bus or mixer with the signal on its first lane: the browser mix (clientside-mix.mjs) with the bus gain and fader, on the song's bars. */
const mixReference = (type) => (audio, params, tempo, firstBar, extra) => {
  const samplesPerBar = Math.floor(beatsOf(extra) * 60 * audio.sampleRate * 1000 / Math.round(tempo * 1000));
  return mixAudioBuffers([{ audio, index: 0 }], { ...params, mute: params.mute === 'on', busGain: type === 'bus' ? params.gain ?? '0' : '0', timing: { samplesPerBar, firstBar: firstBar || 1 } });
};

export const OFFLINE_REFERENCES = {
  bus: mixReference('bus'),
  mixer: mixReference('mixer'),
  normalize: async (audio, params, tempo, firstBar, extra) => {
    const length = audio.channels[0].length, bar = barSamples(audio.sampleRate, tempo, beatsOf(extra)), padded = Math.max(length, bar);
    const wide = { sampleRate: audio.sampleRate, channels: audio.channels.map((channel) => { const copy = new Float32Array(padded); copy.set(channel); return copy; }) };
    const result = await normalizeAudio(wide, params);
    return { sampleRate: audio.sampleRate, channels: result.channels.map((channel) => channel.slice(0, length)) };
  },
  // curves step 8 (no live graph: duck follows the playing take, trim and granular need the whole input)
  duck: (audio, params, tempo, firstBar) => duckAudio(audio, params, tempo, undefined, firstBar || 1),
  trim: (audio, params, tempo, firstBar, extra) => inBar(audio, tempo,
    (channels) => trimAudio({ sampleRate: audio.sampleRate, channels }, params, tempo, firstBar || 1).audio.channels, beatsOf(extra)),
  // curves step 4d: the live graph needs the impulse as an audio buffer, so the conformance check is the offline render (the live one: dsp-conformance.spec.ts)
  convolution: (audio, params, tempo, firstBar, extra) => inBar(audio, tempo, (channels) => {
    const impulse = mapConvolutionImpulse([Float32Array.from(impulseFixture(audio.sampleRate), (v) => v / 32768)], audio.sampleRate, audio.sampleRate, params);
    return processConvolutionBuffer(channels, impulse, params, audio.sampleRate, sampleMath(mathIsExact(params)), undefined, { tempo, firstBar: firstBar || 1 });
  }, beatsOf(extra)),
  // the 1.x twins that had no vector (plan/findings.md, 2026-12-07 audit): the bitcrusher, and the browser bass (an approximation of the set's samples)
  // sections with a lo-fi model (bitcrusher 2.0) run the twin of the models; without them the plain bitcrusher
  bitcrusher: (audio, params, tempo, firstBar, extra) => (params.$sections ? lofiAudio(audio, params, undefined, { specs: extra?.specs }) : bitcrusherAudio(audio, params)),
  // orbitkick: the kick synth of the engine (orbitkick-core.mjs); the input is the build's take
  orbitkick: (audio, params) => orbitkickAudio(audio, params),
  // galactic: the reverb of the engine sample for sample (galactic-core.mjs); the input is the build's take, the output is stereo
  galactic: (audio, params) => galacticAudio(audio, params),
  // basskit: the bass enhancer of the engine bit for bit (basskit-core.mjs); the input is the build's take
  basskit: (audio, params) => basskitAudio(audio, params),
  // mda-leslie: the rotating speaker of the build sample for sample (mda-leslie-core.mjs), always stereo
  'mda-leslie': (audio, params) => leslieAudio(audio, params),
  // tape: ToTape9 and TapeDust of the engine sample for sample (tape-core.mjs); stereo out
  tape: (audio, params) => tapeAudio(audio, params),
  // mda-loudness: the equal-loudness contour of the build sample for sample (mda-loudness-core.mjs), always stereo
  'mda-loudness': (audio, params) => loudnessAudio(audio, params),
  // mda-subsynth: the sub-octave generator of the build sample for sample (mda-subsynth-core.mjs), always stereo
  'mda-subsynth': (audio, params) => subsynthAudio(audio, params),
  // part 3 of the 1.x twins without vectors: the browser autotune, chop and rewind as the preview calls them (no melody input, no fx input)
  // the input is the build's take, padded to the bar (buildTake in dsp-conformance.mjs): the track and the bend look ahead into its silence
  autotune: (audio, params, tempo, firstBar, extra) => autotuneAudio(audio, params, { tempo, beatsPerBar: beatsOf(extra), melody: [], firstBar: firstBar || 1 }),
  chop: (audio, params, tempo) => chopAudio(audio, params, tempo, new AbortController().signal),   // chop reads beats of the take, not bars
  rewind: (audio, params, tempo, firstBar, extra) => rewindAudio(audio, params, Math.floor(beatsOf(extra) * 60 * audio.sampleRate * 1000 / Math.round(tempo * 1000)), null,
    new AbortController().signal).audio,
  // part 4: pitch and stretch, the fixed values through the worker's code (pitch-core.mjs, stretch-core.mjs), a curve through the preview's own path
  pitch: async (audio, params, tempo) => ({ sampleRate: audio.sampleRate, channels: isAutomation(params.semitones)
    ? await processPitchChannels(audio.channels, audio.sampleRate, params, undefined, { tempo, firstBar: 1 }) : pitchChannelsHere(audio.channels, audio.sampleRate, params) }),
  stretch: async (audio, params, tempo) => ({ sampleRate: audio.sampleRate, channels: isAutomation(params.speed)
    ? await processStretchChannels(audio.channels, audio.sampleRate, params, undefined, { tempo, firstBar: 1 }) : stretchChannelsHere(audio.channels, audio.sampleRate, params) }),
  bass: (audio, params) => renderSongBass(params.song),
  guitar: (audio, params) => renderSongGuitar(params.song, null, songFiles(params)),
  vocoder: (audio, params) => renderSongVocoder(params.song, null, songFiles(params)),
  macro: (audio, params) => renderSongMacro(params.song, null, songFiles(params), 44100, params.bars ?? 1),
  modal: (audio, params) => renderSongModal(params.song, null, 44100, params.bars ?? 1),
  physical: (audio, params) => renderSongPhysical(params.song, null, 44100, params.bars ?? 1),
  'mda-epiano': (audio, params) => renderSongEPiano(params.song, null, 44100, params.bars ?? 1),
  'mda-dx10': (audio, params) => renderSongDX10(params.song, null, 44100, params.bars ?? 1),
  opl: (audio, params) => renderSongOpl(params.song, null, 44100, params.bars ?? 1),
  talkbox: (audio, params) => renderSongTalkbox(params.song, null, songFiles(params)),
  // part 5: the sources, the block 'fx' of a song with the file read as the build reads it (dsp-song-sources.mjs)
  click: (audio, params) => renderSongClick(params.song),
  'import-audio': (audio, params) => renderSongImportAudio(params.song, null, songFiles(params)),
  ambience: (audio, params) => renderSongAmbience(params.song, null, songFiles(params)),
  // the seed is the block's own (gen-dsp-vectors.mjs stores it with the vector)
  granular: (audio, params, tempo, firstBar, extra) => inBar(audio, tempo,
    (channels) => processGranularBuffer(channels, audio.sampleRate, params, BigInt(extra?.seed ?? 0), undefined, { tempo, firstBar: firstBar || 1 }), beatsOf(extra)),
};
/** The blocks of OFFLINE_REFERENCES whose vector needs the block's seed (`seed` of the vector). */
export const SEEDED_OFFLINE = new Set(['granular']);

const NL = String.fromCharCode(10);
/** The blocks that have a live effect graph to compare with their render (the instruments in PARITY_REFERENCES have none). */
export const LIVE_PARITY_TYPES = new Set(['reverb', 'gate', 'limiter', 'deesser', 'eq', 'peq', 'filter', 'compressor', 'delay', 'distortion', 'chorus', 'flanger', 'phaser', 'pan', 'width', 'volume', 'tremolo']);
/** The render of the browser for each block that has a live graph: (audio, params, tempo) => audio. */
export const PARITY_REFERENCES = {
  reverb: (audio, params, tempo, firstBar, extra) => ({
    sampleRate: audio.sampleRate,
    channels: processReverbBuffer(audio.channels, params, audio.sampleRate, undefined, { tempo, beatsPerBar: beatsOf(extra), firstBar: firstBar || 1 }, extra),
  }),
  gate: (audio, params, tempo, firstBar, extra) => gateAudio(audio, params, undefined, null, tempo, firstBar || 1, extra),
  limiter: (audio, params, tempo, firstBar, extra) => limiterAudio(audio, params, undefined, null, tempo, firstBar || 1, extra),
  deesser: (audio, params, tempo, firstBar, extra) => deesserAudio(audio, params, undefined, { tempo, beatsPerBar: beatsOf(extra), firstBar: firstBar || 1 }),
  eq: (audio, params, tempo, firstBar, extra) => eqAudio(audio, params, undefined, { tempo, beatsPerBar: beatsOf(extra), firstBar: firstBar || 1 }, extra),
  peq: (audio, params, tempo, firstBar, extra) => peqAudio(audio, params, undefined, { tempo, beatsPerBar: beatsOf(extra), firstBar: firstBar || 1 }, extra),
  delay: (audio, params, tempo, firstBar, extra) => delayAudio(audio, params, undefined, tempo, firstBar || 1, extra),
  // sections with a saturation model (distortion 2.0) run the twin of the models; without them the plain distortion
  distortion: (audio, params, tempo, firstBar, extra) => (params.$sections
    ? saturationAudio(audio, params, undefined, { specs: extra?.specs })
    : distortionAudio(audio, params, undefined, tempo, firstBar, CURRENT_AMPLE)),   // the vector songs say ample CURRENT_AMPLE
  chorus: (audio, params, tempo, firstBar, extra) => chorusAudio(audio, params, undefined, tempo, firstBar, extra),
  flanger: (audio, params, tempo, firstBar) => flangerAudio(audio, params, undefined, tempo, firstBar),
  phaser: (audio, params, tempo, firstBar) => phaserAudio(audio, params, undefined, tempo, firstBar),
  master: (audio, params, tempo) => masterAudioBuffer(audio, params, tempo),
  scratch: (audio, params, tempo, firstBar) => ({
    sampleRate: audio.sampleRate,
    channels: processScratchBuffer(audio.channels, params, audio.sampleRate, Math.floor(audio.sampleRate * (barBeats() * 60) / (Number(tempo) || 120)), firstBar || 1),
  }),
  // an instrument: the whole song text of the case is rendered (the input is not read)
  synth: (audio, params, tempo, firstBar, extra) => renderSongSynth(params.song, extra.specs, songFiles(params), 44100, params.bars ?? 1),
  sampler: (audio, params, tempo, firstBar, extra) => renderSongSampler(params.song, extra.specs, songFiles(params)),
  piano: (audio, params) => renderSongPiano(params.song),
  sequencer: (audio, params) => renderSongSequencer(params.song),
  pan: (audio, params, tempo) => panAudio(audio, params, undefined, tempo),
  width: (audio, params, tempo, firstBar, extra) => widthAudio(audio, params, undefined, tempo, firstBar, extra),
  volume: (audio, params, tempo, firstBar) => volumeAudio(audio, params, tempo, firstBar),   // the vector songs do not write takes float: a 16-bit take
  filter: (audio, params, tempo, firstBar) => filterAudio(audio, params, tempo, firstBar || 1),
  compressor: (audio, params, tempo, firstBar, extra) => compressorAudio(audio, params, null, undefined, null, tempo, firstBar, extra),
  ringmod: (audio, params, tempo, firstBar) => ringmodAudio(audio, params, tempo, firstBar || 1),
  // duck and the tremolo gate follow the playing take, so a silent offline context cannot compare them
  tremolo: (audio, params, tempo, firstBar) => tremoloAudio(audio, params, tempo, firstBar || 1),
};

/** The test signal: a stereo mix of gliding tones and bursts of noise at two levels (for the dynamics blocks), deterministic. */
export function testSignal(seconds = 2, rate = RATE) {
  const frames = Math.floor(seconds * rate), left = new Float32Array(frames), right = new Float32Array(frames);
  let seed = 90210;
  for (let i = 0; i < frames; i++) {
    seed = (seed * 1664525 + 1013904223) >>> 0;
    const noise = (seed / 2 ** 32) * 2 - 1, t = i / rate, loud = Math.floor(t * 2) % 2 === 0 ? .7 : .08;
    const tone = Math.sin(2 * Math.PI * (220 + 60 * t) * t) * .5 + Math.sin(2 * Math.PI * 3100 * t) * .15;
    left[i] = loud * tone + noise * (t % 1 < .15 ? .3 : .01);
    right[i] = loud * (tone * .8 + Math.sin(2 * Math.PI * 330 * t) * .2);
  }
  return { sampleRate: rate, channels: [left, right] };
}


/** The parameters each block is checked with (text values as in the song). A block that is not listed has no conformance vector. */
/**
 * The cases that are built from an ample 2 song (#2517): what the song writes. The build reads them as AmpleVersions.ForBuild does (the 2 -> 3 steps
 * write their legacy words), and the vector keeps the params the twin reads after stepParams, so the case checks the two step rules against each other.
 */
export const AMPLE_TWO_CASES = {
  'distortion~ample2': { drive: '13 dB', mode: 'hard', tone: '16000', level: '-2', mix: '100' },
  // the song does not write true-peak-filter: the step of each side does
  'limiter~true-peak-ample2': { ceiling: '-3 dB', release: '120 ms', lookahead: '4 ms',
    $sections: '  input { gain 8 dB }\n  detector { true-peak on  oversample 4 }\n  clip { amount 50 %  shape sine }' },
};

export const CONFORMANCE_PARAMS = {
  reverb: { size: '50', decay: '60', mix: '40' }, gate: { threshold: '-30 dB' }, limiter: { ceiling: '-6 dB' }, deesser: { threshold: '-40 dB' }, eq: { low: '4 dB', high: '-3 dB' },
  peq: { band2_gain: '4 dB' }, filter: { cutoff: '800 Hz' }, compressor: { threshold: '-18 dB', ratio: '4' }, delay: { time: '250 ms', feedback: '35', mix: '30' }, distortion: { drive: '12 dB', mix: '100' },
  chorus: { depth: '5', period: '1500 ms', mix: '50' }, flanger: { depth: '2 ms', period: '2000 ms', feedback: '50', mix: '50' }, phaser: { stages: '4', period: '2500 ms', mix: '50' },
  scratch: { pattern: 'x.x.b...x.x.r...', depth: '120 ms', mix: '100' },
  pan: { pan: '16' }, width: { width: '150' }, volume: { gain: '-6 dB' }, tremolo: { shape: 'sine', rate: '4', depth: '50' },
  // normalize: the peak mode, and the loudness mode with `limit on` (the limiter of the server on the 16-bit values; the second case is stopped by max_gain)
  normalize: { peak: '-3' }, 'normalize~limit-on': { mode: 'loudness', loudness: '-5', limit: 'on' }, 'normalize~limit-max-gain': { mode: 'loudness', loudness: '-2', max_gain: '3', limit: 'on' },
  'mda-subsynth': {}, 'mda-subsynth~divide': { type: 'divide', level: '80 %', threshold: '-40 dB' },
  'mda-subsynth~oscillator': { type: 'oscillator', tune: '50 Hz', threshold: '-35 dB', release: '300 ms' },
  'mda-loudness': {}, 'mda-loudness~cut': { loudness: '-20 dB', output: '3 dB' }, 'mda-loudness~link': { loudness: '30 dB', link: 'on' },
  'mda-leslie': {}, 'mda-leslie~slow': { speed: 'slow', 'hi-depth': '90 %', crossover: '70 %' },
  'mda-leslie~stop': { speed: 'stop', output: '-6 dB', 'rotor-speed': '150 %' },
  tape: { input: '70 %', 'head-bump': '60 %' }, 'tape~hot-dusty': { input: '95 %', bias: '25 %', flutter: '80 %', dust: '40 %', output: '45 %' },
  galactic: { replace: '50 %', mix: '60 %' }, 'galactic~small-dark': { replace: '80 %', brightness: '20 %', detune: '0 %', bigness: '30 %', mix: '100 %' },
  // the Airwindows lo-fi models of the bitcrusher (crusher { model ... }); the twin runs the plugins' own arithmetic (lofi-core.mjs)
  'bitcrusher~bitglitter': { $sections: '  crusher { model bitglitter }' + String.fromCharCode(10) + '  bitglitter { input 0.6  glitter 0.3  output 0.5  dry-wet 0.8 }' },
  'bitcrusher~pockey2': { $sections: '  crusher { model pockey2 }' + String.fromCharCode(10) + '  pockey2 { defreq 0.3  derez 0.5  dry-wet 0.8 }' },
  'bitcrusher~derez5': { $sections: '  crusher { model derez5 }' + String.fromCharCode(10) + '  derez5 { derez 0.7  trim 0.8  square 0.3  bright 0.5  bassis 0.4  output 0.9 }' },
  basskit: { drive: '70 %', bass: '80 %', sub: '50 %' }, 'basskit~inverted': { drive: '30 %', voicing: '80 %', bass: '-60 %', sub: '-80 %' },
  orbitkick: { drop: '30 %', start: '80 %', mix: '70 %' }, 'orbitkick~brief': { drop: '100 %', shape: '40 %', threshold: '20 %', mix: '100 %' },
  bitcrusher: { bits: '8' }, 'bitcrusher~crushed': { bits: '5', downsample: '3', mix: '60' },
  // the input is 0.4 s: the times stay inside it
  autotune: { method: 'spectral' }, 'autotune~psola': { method: 'psola', key: 'C major', speed: '5 ms', amount: '80%', humanize: '0%', vibrato: 'flatten' },
  chop: { slices: 'auto' }, 'chop~pattern': { slices: '0 0.1 0.2 0.3', pattern: '"2 1 - 3*2"', step: '0.25', gate: '70 %', fit: '50 %' },
  rewind: { events: '"at 0.15s scratch 100ms"' },
  'rewind~back': { events: '"at 0.1s scratch 80ms back 50ms"', sound: 'spin', fade: '10 ms', hardness: '50%', blend: '40 ms', brake: '30 ms', curve: 'linear' },
  pitch: { semitones: '7' }, 'pitch~granular': { semitones: '-5', method: 'granular' }, 'pitch~curve': { semitones: 'auto(1:0, 1.1:5)' },
  // the mda RePsycho! (method repsycho): the floats of the original, bit for bit
  'pitch~repsycho': { method: 'repsycho', semitones: '-7.5', threshold: '-20 dB', hold: '40 ms', mix: '80 %', decay: '-10 %' },
  stretch: { speed: '150' }, 'stretch~slow': { speed: '60' }, 'stretch~curve': { speed: 'auto(1:100, 1.1:200)' },
  ringmod: { frequency: '220 Hz', mix: '80 %' }, 'ringmod~alien': { preset: 'alien' }, 'ringmod~radio': { preset: 'radio' },
  // variants of a block ('block~variant' is checked with the block 'block'): the cases the plain parameters do not reach
  'pan~lfo': { pan: 'lfo(2, -16, 16)' }, 'pan~auto': { pan: 'auto(1:-20, 1.1:20, 1.2:-8)' },
  'filter~highpass': { type: 'highpass', cutoff: '1500 Hz' }, 'filter~sweep': { cutoff: '800 Hz', lfo_rate: '1/4', lfo_depth: '3', lfo_shape: 'sine' }, 'filter~resonant': { cutoff: '800 Hz', resonance: '60' }, 'filter~slope24': { cutoff: '800 Hz', slope: '24' },
  'delay~odd': { time: '37 ms', feedback: '22%', mix: '18%' },   // a time that is not a whole number of samples (37 ms at 44.1 kHz = 1631.7): the server truncates it, the song's 455 ms echo is the same case
  'volume~fader-nectar': { gain: '-2 dB', fader: 'auto(0.05s:100, 0.35s:6.82)', 'fader-curve': 'nectar' },
  // the fader of a bus or mixer (#2174): the signal on lane 1 (CASE_INPUTS)
  'bus~fader-nectar': { gain: '-2 dB', fader: 'auto(0.05s:100, 0.35s:6.82)', 'fader-curve': 'nectar' },
  'bus~fader-fixed': { gain: 'auto(0.05s:0, 0.3s:-12)', fader: '42.19 %', 'fader-curve': 'nectar' },
  'mixer~fader-fixed': { fader: '42.19 %', 'fader-curve': 'nectar' },
  'mixer~fader-linear': { fader: 'auto(0.05s:100, 0.35s:20)' },
  // the level and pan of one input as a curve; a send has two outputs and no vector: its numbers are in spec-tests/nectar/channel-curves.json, read by C# and JS
  'mixer~channel-curve': { gain1: 'auto(0.05s:0, 0.3s:-12)', pan1: 'auto(0.05s:-20, 0.35s:20)' },
  'bus~channel-curve': { gain: '-2 dB', gain1: 'lfo(2, -12, 0)', pan1: '16' },
  'volume~fader-fixed': { gain: 'auto(0.05s:0, 0.3s:-12)', fader: '37.5 %', 'fader-curve': 'nectar' },
  'volume~auto': { gain: 'auto(0.05s:0, 0.2s:-18, 0.35s:-3)' }, 'volume~fadeout': { gain: 'fadeout(0.1s, 0.25s, equal)' }, 'volume~fadein': { gain: 'fadein(0.05s, 0.3s, exp)' }, 'volume~lfo': { gain: 'lfo(2, -12, 0)' }, 'volume~fractional': { gain: '-12.041 dB' },
  'chorus~deep': { depth: '12', period: '700 ms', mix: '70' },
  // values with decimals: the preview reads them as the server does
  'reverb~curves': { size: 'auto(1:20, 1.2:90)', decay: 'auto(1:40, 1.2:90)', mix: '40' },
  'delay~curves': { time: 'auto(1:40, 1.2:90)', feedback: 'auto(1:20, 1.2:70)', mix: '30' },
  'reverb~decimals': { size: '50.5', decay: '60.5', mix: '40.5' },
  'gate~decimals': { threshold: '-30.5 dB', attack: '2.5', hold: '40.5', release: '120.5' },
  'limiter~decimals': { ceiling: '-6.5 dB', lookahead: '5.5', release: '100.5' },
  'deesser~decimals': { frequency: '6000.5', threshold: '-40.5 dB', ratio: '2.5' },
  'eq~decimals': { low: '3.5 dB', mid: '-2.25', high: '-0.5', low_hz: '250.5', high_hz: '3000.5' },
  // curves step 5: a band gain and the corners follow curves
  'deesser~curve': { threshold: '-40 dB', frequency: 'auto(1:3000, 1.2:10000)' },
  // the mda De-ess (model mda): the floats of the original, bit for bit
  'deesser~mda': { model: 'mda', threshold: '-40 dB', frequency: '5000 Hz', drive: '6 dB' },
  'filter~curves': { model: 'clean', type: 'peak', cutoff: '1000 Hz', gain: 'auto(1:-12, 1.2:2)', drive: 'auto(1:0, 1.2:30)' },
  'filter~vowel': { model: 'clean', type: 'formant', cutoff: '1000 Hz', vowel: 'auto(1:0, 1.2:4)' },
  'filter~depth': { cutoff: '300 Hz', lfo_rate: '1/16', lfo_depth: 'auto(1:0, 1.2:4)' },
  'peq~slopes': { band1_type: 'lowcut', band1_hz: '150 Hz', band2_type: 'highcut', band2_hz: '5000 Hz', $sections: '  band 1 { slope 24 }' + NL + '  band 2 { slope 36 }' },
  'peq~bandpass-tilt': { $sections: '  band 1 { type bandpass  hz 800 Hz  q 2  slope 24 }' + NL + '  band 2 { type tilt  hz 1500 Hz  gain 5 dB }' + NL + '  output { gain 18 dB }' },
  'peq~bands78-midside': {
    $sections: '  band 7 { hz 3000 Hz  gain 7 dB  q 2  stereo mid }' + NL
      + '  band 8 { type highshelf  hz 9000 Hz  gain -6 dB  stereo side }' + NL + '  output { gain -2 dB }',
  },
  'peq~dynamic': { $sections: '  band 1 { type peak  hz 3100 Hz  gain -10 dB  q 3  dynamic above  threshold -30 dB  ratio 6  attack 5 ms  release 80 ms }' },
  'peq~band-curve': { $sections: '  band 7 { hz auto(1:300, 1.2:4000)  gain auto(1:-6, 1.1:6, 1.2:-6)  q 1.5 }' },
  'peq~linear': {
    band1_type: 'lowcut', band1_hz: '120 Hz',
    $sections: '  band 1 { slope 24 }' + NL + '  band 7 { hz 1800 Hz  gain 6 dB  q 1.5 }' + NL + '  phase { mode linear  quality low }',
  },
  'peq~linear-midside': {
    $sections: '  band 7 { hz 900 Hz  gain -5 dB  q 2  stereo mid }' + NL + '  band 8 { type highshelf  hz 6000 Hz  gain 5 dB  stereo side }' + NL + '  phase { mode linear  quality low }',
  },
  'peq~linear-curve': {
    $sections: '  band 7 { hz auto(1:400, 1.2:3000)  gain auto(1:-6, 1.1:6, 1.2:-6)  q 1.5 }' + NL + '  band 8 { type highshelf  hz 5000 Hz  gain auto(1:0, 1.2:6)  stereo side }' + NL
      + '  phase { mode linear  quality low  follow-curves on }',
  },
  'peq~linear-dynamic': {
    $sections: '  band 1 { type peak  hz 3100 Hz  gain -10 dB  q 3  dynamic above  threshold -30 dB  ratio 6  attack 5 ms  release 80 ms }' + NL
      + '  band 2 { type lowshelf  hz 200 Hz  gain 5 dB  dynamic below  threshold -20 dB  ratio 3  attack 5 ms  release 100 ms  stereo mid }' + NL
      + '  phase { mode linear  quality low  follow-curves on }',
  },
  'eq~shapes': {
    low: '5 dB', mid: '-4 dB', high: '4 dB', low_hz: '300 Hz', high_hz: '4000 Hz',
    $sections: '  low { q 1.5 }' + NL + '  mid { q 2 }' + NL + '  high { q 1 }' + NL + '  output { gain -3 dB }',
  },
  'eq~mid-curve': { low: 'auto(1:0, 1.2:5)', mid: '6 dB', $sections: '  mid { hz auto(1:300, 1.2:3000)  q 1.2 }' + NL + '  output { gain -2 dB }' },
  'peq~q': { band3_gain: '10 dB', band3_hz: '2000', band3_q: 'auto(1:0.5, 1.2:12)' },
  'peq~curve': { band3_gain: 'auto(1:-12, 1.2:6)', band3_hz: 'auto(1:200, 1.2:6000)', band3_q: '2', band5_gain: 'auto(1:4, 1.2:-8)' },
  'eq~curve': { low: 'auto(1:-12, 1.2:4)', high: 'auto(1:3, 1.2:-12)', low_hz: 'auto(1:80, 1.2:1500)', high_hz: 'auto(1:9000, 1.2:2000)' },
  'filter~decimals': { cutoff: '800.5 Hz' },
  'compressor~decimals': { threshold: '-18.5 dB', ratio: '1.5', attack: '2.5', release: '120.5', makeup: '1.5' },
  'delay~decimals': { time: '187.5 ms', feedback: '35.5', mix: '30.5' },
  'distortion~decimals': { drive: '12.5 dB', tone: '8000.5', level: '-3.5', mix: '80.5' },
  'distortion~4x-hard': { drive: '13 dB', mode: 'hard', tone: '16000', level: '-2', mix: '100', oversample: '4x' },
  'distortion~4x-soft-mix': { drive: '24 dB', tone: '9000', mix: '60', oversample: '4x' },
  'distortion~legacy': { drive: '13 dB', mode: 'hard', tone: '16000', level: '-2', mix: '100', oversample: 'ample-legacy-v0.2.2' },
  // an ample 2 song (#2517): the song writes AMPLE_TWO_CASES; the vector keeps what the twin reads after the 2 -> 3 steps (stepParams)
  ...Object.fromEntries(Object.entries(AMPLE_TWO_CASES).map(([key, written]) => [key,
    stepParams(key.split('~')[0], written, { version: 2, sections: '$sections' in written })])),
  'chorus~decimals': { depth: '5.5', period: '1500.5 ms', mix: '40.5' },
  'flanger~decimals': { depth: '2.5 ms', period: '2000.5 ms', feedback: '50.5', mix: '40.5' },
  'phaser~decimals': { period: '2500.5 ms', mix: '40.5' },
  'pan~decimals': { pan: '12.5' },
  'width~decimals': { width: '150.5' }, 'width~curve': { width: 'auto(0.05s:0, 0.2s:200, 0.35s:80)' },
  'tremolo~curves': { shape: 'sine', rate: 'auto(0.05s:2, 0.3s:12)', depth: 'auto(0.05s:10, 0.3s:90)', phase: 'auto(0.05s:0, 0.3s:90)' },
  'chorus~curves': { depth: 'auto(0.05s:2, 0.3s:12)', period: 'auto(0.05s:400, 0.3s:2000)', mix: '50' },
  'flanger~curves': { depth: 'auto(0.05s:1, 0.3s:3)', period: 'auto(0.05s:300, 0.3s:1500)', feedback: '50', mix: '50' },
  'phaser~curves': { stages: '4', period: 'auto(0.05s:300, 0.3s:2500)', mix: '50' },
  'ringmod~curves': { frequency: '220 Hz', mix: 'auto(1:20, 2:100)', wobble_rate: 'auto(0.05s:1, 0.3s:8)', wobble_depth: 'auto(0.05s:10, 0.3s:80)' },
  'scratch~curves': { pattern: 'x.x.b...x.x.r...', depth: 'auto(1:60, 2:300)', mix: 'auto(1:20, 2:100)' },
  // curves step 8 (part 3)
  duck: { depth: '12 dB', pattern: 'x.x.x.x.x.x.x.x.' }, 'duck~curves': { depth: 'auto(0.05s:0, 0.3s:40)', pattern: 'xxxxxxxxxxxxxxxx', release: '100 ms' },
  'trim~curve': { threshold: 'auto(0s:-6, 0.3s:-60)', padding: '0 ms' },
  granular: { grain: '60 ms', density: '50', scatter: '30' },
  'granular~curves': { grain: 'auto(0.05s:20, 0.3s:150)', density: 'auto(0.05s:20, 0.3s:200)', scatter: 'auto(0.05s:0, 0.3s:80)' },
  'distortion~tone-curve': { drive: '12 dB', tone: 'auto(0.05s:600, 0.3s:12000)', mix: '100' },
  // curves step 4d: convolution mix and level (the flat case must be the fixed one sample for sample)
  convolution: { file: IMPULSE_FILE, mix: '40', level: '-3' },
  'convolution~curves': { file: IMPULSE_FILE, mix: 'auto(1:0, 2:100)', level: 'auto(1:-24, 2:12)' },   // the mix takes whole bars (AMP5371)
  'convolution~flat': { file: IMPULSE_FILE, mix: 'auto(1:40, 2:40)', level: 'auto(1:-3, 2:-3)' },
  'gate~curves': { threshold: 'auto(0.05s:-60, 0.3s:-10)', attack: 'auto(0.05s:2, 0.3s:40)', hold: 'auto(0.05s:5, 0.3s:200)', release: 'auto(0.05s:20, 0.3s:300)' },
  'compressor~curves': { threshold: '-30 dB', ratio: 'auto(0.05s:2, 0.3s:12)', attack: 'auto(0.05s:5, 0.3s:50)', release: 'auto(0.05s:40, 0.3s:400)', makeup: 'auto(0.05s:0, 0.3s:6)' },
  'volume~lrcurve': { left_gain: 'auto(0.05s:0, 0.3s:-30)', right_gain: 'auto(0.05s:-30, 0.3s:0)' },
  'distortion~curves': { drive: 'auto(0.05s:0, 0.3s:30)', level: 'auto(0.05s:-12, 0.3s:0)', mix: 'auto(1:20, 2:100)' },
  'volume~decimals': { gain: '-3.5 dB', left_gain: '-0.7', right_gain: '1.25' },
  'delay~freeze': { time: '120 ms', feedback: '60', mix: '50', $sections: '  loop { freeze auto(0s:0, 0.2s:100) }' },
  'delay~modes': { time: '150 ms', feedback: '50', mix: '40', $sections: '  echo { mode pingpong  left 110 ms  right 170 ms  pan -30 %  dry 80 % }' },
  'delay~cross-count': { time: '100 ms', feedback: '60', mix: '50', $sections: '  echo { mode cross  count 3  left 90 ms }' },
  'delay~inverted': { time: '130 ms', feedback: '55', mix: '40', $sections: '  echo { mode inverted  pan 40 % }' },
  'delay~alternate': { time: '130 ms', feedback: '55', mix: '40', $sections: '  echo { mode alternate  pan 40 % }' },
  'delay~mono': { time: '130 ms', feedback: '55', mix: '40', $sections: '  echo { mode mono }' },
  'delay~loop': { time: '90 ms', feedback: '70', mix: '50', $sections: '  loop { input 80 %  low-cut 200 Hz  high-cut 5000 Hz  saturation 60 % }' },
  'delay~wobble-duck': { time: '100 ms', feedback: '50', mix: '50', $sections: '  wobble { rate 3 Hz  depth 2 ms }' + String.fromCharCode(10) + '  duck { amount 60 %  release 100 ms }' },
  'delay~synced': { sync: '1/8', feedback: '50', mix: '40', $sections: '  echo { right 1/16d }' },
  'delay~taps': { time: '120 ms', mix: '80', $sections: '  taps { count 5  gain-step -4 dB  pan -30 %  pan-step 25 % }' },
  'delay~taps-pitch': { time: '90 ms', mix: '70', $sections: '  taps { count 3  gain-step -3 dB  time 1/16  pitch-step 35 cents }' },
  'reverb~spring': { mix: '60', $sections: '  room { time 1.2 s  type spring  dry 80 % }' },
  'reverb~hall-colour': { mix: '50', $sections: '  room { time 2 s  type hall  predelay 12 ms }' + String.fromCharCode(10) + '  tone { colour -40 % }' },
  'reverb~early-width': { mix: '50', $sections: '  room { type plate }' + String.fromCharCode(10) + '  reflections { early 60 %  late 70 % }' + String.fromCharCode(10) + '  image { width 150 % }' },
  'reverb~modulation': { mix: '50', $sections: '  room { time 1 s }' + String.fromCharCode(10) + '  modulation { rate 0.7 Hz  depth 1.5 ms }' },
  'reverb~freeze': { mix: '50', $sections: '  room { time 0.4 s  freeze auto(0s:0, 0.2s:100) }' },
  'reverb~tone': { size: '70', mix: '45', $sections: '  room { time 1.5 s  predelay 20 ms  damping 60 %  diffusion 40 % }' + String.fromCharCode(10) + '  tone { low-cut 300 Hz  high-cut 6000 Hz }' },
  'reverb~chamber-mixcurve': { size: '30', mix: 'auto(1:0, 2:100)', $sections: '  room { time 0.8 s  type chamber  dry 60 % }' },
  'reverb~nectar': { $sections: '  room { model nectar }' + String.fromCharCode(10) + '  nectar { size 0.402  decay 0.086  damping 0.166  high-cut 0.163  low-cut 0.05  wet 0.56 }' },
  'reverb~nectar-large': {
    $sections: '  room { model nectar }' + String.fromCharCode(10) + '  nectar { size 0.7  decay 0.1  damping 0.4  colour 0.4  high-cut 0.8  low-cut 0.1  wet 0.6 }',
  },
  'reverb~nectar-moving': {
    $sections: '  room { model nectar }' + String.fromCharCode(10)
      + '  nectar { size 0.402  decay 0.2267  damping 0.166  high-cut 0.163  low-cut 0.4953  wet 0.57  modulation-rate 0.7 Hz  modulation-depth 1.2 ms }',
  },
  'reverb~nectar-tank': {
    $sections: '  room { model nectar }' + String.fromCharCode(10)
      + '  nectar { size 0.402  decay 0.2267  damping 0.166  high-cut 0.163  low-cut 0.4953  wet 0.57  modulation-rate 1 Hz  modulation-depth 1 ms  shape tank }',
  },
  // the Airwindows saturation models of the distortion (saturation { model ... }); the twin runs the plugins' own arithmetic (saturation-core.mjs)
  'distortion~density3': { $sections: '  saturation { model density3 }' + String.fromCharCode(10) + '  density3 { density 0.45  highpass 0.2  output 0.8  dry-wet 0.9 }' },
  'distortion~purestdrive': { $sections: '  saturation { model purestdrive }' + String.fromCharCode(10) + '  purestdrive { drive 0.8 }' },
  'distortion~mackity': { $sections: '  saturation { model mackity }' + String.fromCharCode(10) + '  mackity { in-trim 0.4  out-pad 0.9 }' },
  'distortion~desk4': { $sections: '  saturation { model desk4 }' + String.fromCharCode(10) + '  desk4 { overdrive 0.5  hi-choke 0.3  power-sag 0.4  frequency 0.6  output-trim 0.8  dry-wet 0.9 }' },
  'distortion~peaksonly': { $sections: '  saturation { model peaksonly }' },
  'distortion~tube2': { $sections: '  saturation { model tube2 }' + String.fromCharCode(10) + '  tube2 { input 0.7  tube 0.6 }' },
  // Jezar's Freeverb (room { model freeverb }): the twin computes the floats of the original (clientside-reverb-freeverb.mjs)
  // Airwindows kCyberCity (room { model kcybercity }): the doubles of the plugin (clientside-reverb-kcybercity.mjs)
  'reverb~kcybercity': { $sections: '  room { model kcybercity }' },
  'reverb~freeverb': { $sections: '  room { model freeverb }' },
  'reverb~freeverb-wide': {
    $sections: '  room { model freeverb }' + String.fromCharCode(10) + '  freeverb { room-size 0.9  damping 0.2  width 0.3  wet 0.6  dry 0.3  freeze auto(1:0, 2:100) }',
  },
  // the STK flavour (freeverb { flavour stk }): the doubles of STK's FreeVerb
  'reverb~freeverb-stk': {
    $sections: '  room { model freeverb }' + String.fromCharCode(10) + '  freeverb { flavour stk  room-size 0.85  width 0.6  mix 0.5  freeze auto(1:0, 2:100) }',
  },
  // the Airwindows kAlienSpaceship (room { model alien-spaceship }): the plugin's translated loop (clientside-reverb-alien.mjs), doubles as the engine
  'reverb~alien-spaceship': { $sections: '  room { model alien-spaceship }' + String.fromCharCode(10) + '  alien-spaceship { regen 0.7  derez 0.8  position 0.3  wet 0.6 }' },
  'reverb~nectar-dark': {
    $sections: '  room { model nectar }' + String.fromCharCode(10) + '  nectar { size 0.1  decay 0.02  damping 0  colour 0.2  diffusion 0.5  predelay 0.04  dry 0.7  wet 0.9 }',
  },
  'compressor~mode-nectar': { threshold: '-22 dB', ratio: '4', attack: '20 ms', release: '100 ms', makeup: '2 dB', mode: 'nectar' },
  'compressor~reduction-db': { threshold: '-24 dB', ratio: '5', attack: '5 ms', release: '90 ms', reduction: 'db' },
  'compressor~knee-db': { threshold: '-24 dB', ratio: '6', attack: '4 ms', release: '90 ms', reduction: 'db', knee: '9 dB' },
  'compressor~mode-nectar-hard': { threshold: '-20 dB', ratio: '1.77', attack: '16.04 ms', release: '54.2 ms', makeup: '1.87 dB', mode: 'nectar', knee: '0 dB' },
  'compressor~mode-nectar-hard-sections': { threshold: '-20 dB', ratio: '1.77', attack: '16.04 ms', release: '54.2 ms', mode: 'nectar', $sections: '  curve { knee 0 dB }' },
  'compressor~mode-nectar-sections': { threshold: '-22 dB', ratio: '4', attack: '20 ms', release: '100 ms', mode: 'nectar', $sections: '  output { mix 80 % }' },
  'compressor~knee-linear': { threshold: '-24 dB', ratio: '6', attack: '4 ms', release: '90 ms', knee: '9 dB' },
  'compressor~knee': { threshold: '-24 dB', ratio: '6', attack: '4 ms', release: '90 ms', makeup: '3 dB', $sections: '  curve { type vintage  knee 9 dB }' },
  'compressor~rms-link': { threshold: '-28 dB', ratio: '3', attack: '8 ms', release: '120 ms', $sections: '  detector { mode rms  window 30 ms  link 60 % }' },
  'compressor~ahead-hold': { threshold: '-26 dB', ratio: '8', attack: '2 ms', release: '150 ms',
    $sections: '  detector { lookahead 5 ms }' + String.fromCharCode(10) + '  time { hold 40 ms  auto-release on }' },
  'compressor~midside-mix': { threshold: '-26 dB', ratio: '5', attack: '3 ms', release: '100 ms',
    $sections: '  detector { stereo mid-side }' + String.fromCharCode(10) + '  output { mix 60 %  auto-gain on }' },
  'compressor~expand-range': { threshold: '-30 dB', ratio: '0.6', attack: '5 ms', release: '80 ms',
    $sections: '  curve { range 12 dB  type smooth }' + String.fromCharCode(10) + '  key { low-cut 200 Hz  high-cut 6000 Hz }' },
  'chorus~voices': { depth: '6 ms', period: '1200 ms', mix: '60', $sections: '  voices { count 4  delay 18 ms  dry 80 % }' + String.fromCharCode(10) + '  stereo { spread 70 %  phase 120 deg }' },
  'chorus~sine-feedback': { depth: '4 ms', period: '900 ms', mix: '50',
    $sections: '  lfo { shape sine }' + String.fromCharCode(10) + '  feedback { amount 40 % }' + String.fromCharCode(10) + '  tone { low-cut 200 Hz  high-cut 6000 Hz }' },
  // the Airwindows StereoEnsemble (voices { model stereo-ensemble }): the doubles of the plugin (stereo-ensemble-core.mjs)
  'chorus~stereo-ensemble': { $sections: '  voices { model stereo-ensemble }' + String.fromCharCode(10) + '  stereo-ensemble { depth 30 %  level 80 % }' },
  'chorus~synced-saw': { depth: '8 ms', mix: '50', $sections: '  voices { count 3 }' + String.fromCharCode(10) + '  lfo { rate 1/4  shape saw }' },
  'chorus~random-rate': { depth: '10 ms', mix: '50', $sections: '  voices { count 2  delay 25 ms }' + String.fromCharCode(10) + '  lfo { rate 0.7 Hz  shape random }' },
  'chorus~square-negative': { depth: '3 ms', period: '600 ms', mix: '40', $sections: '  lfo { shape square }' + String.fromCharCode(10) + '  feedback { amount -50 % }' },
  'limiter~gain-knee': { ceiling: '-6 dB', release: '80 ms', lookahead: '6 ms',
    $sections: ['  input { gain 9 dB }', '  curve { knee 6 dB }', '  time { attack 3 ms  hold 20 ms  curve linear }'].join(NL) },
  'limiter~true-peak-clip': { ceiling: '-3 dB', release: '120 ms', lookahead: '4 ms',
    $sections: ['  input { gain 8 dB }', '  detector { true-peak on  oversample 4 }', '  clip { amount 50 %  shape sine }'].join(NL) },
  'limiter~true-peak-legacy': { ceiling: '-3 dB', release: '120 ms', lookahead: '4 ms', 'true-peak-filter': 'ample-legacy-v0.3.2',
    $sections: ['  input { gain 8 dB }', '  detector { true-peak on  oversample 4 }', '  clip { amount 50 %  shape sine }'].join(NL) },
  'limiter~auto-link-mix': { ceiling: '-9 dB', release: '200 ms', lookahead: '10 ms',
    $sections: ['  input { gain 6 dB }', '  detector { link 40 % }', '  time { auto-release on  curve fast }', '  output { mix 70 %  auto-gain on }'].join(NL) },
  'limiter~key-slow': { ceiling: '-6 dB', release: '60 ms', lookahead: '0 ms',
    $sections: ['  input { gain 10 dB }', '  key { low-cut 200 Hz  high-cut 5000 Hz }', '  clip { amount 40 %  shape tanh }', '  time { curve slow  attack 0 ms }'].join(NL) },
  'gate~ratio-knee': { threshold: '-26 dB', attack: '3 ms', hold: '30 ms', release: '90 ms',
    $sections: ['  curve { ratio 4  knee 8 dB  range 40 dB }'].join(NL) },
  'gate~hysteresis-ahead': { threshold: '-24 dB', attack: '8 ms', hold: '20 ms', release: '120 ms',
    $sections: ['  curve { hysteresis 9 dB }', '  detector { lookahead 12 ms  window 20 ms }'].join(NL) },
  'gate~rms-link-mix': { threshold: '-30 dB', attack: '0 ms', hold: '60 ms', release: '200 ms',
    $sections: ['  curve { range 24 dB }', '  detector { mode rms  window 25 ms  link 30 % }', '  output { mix 80 % }'].join(NL) },
  'gate~key-curve': { threshold: 'auto(1:-40, 2:-18)', attack: '2 ms', hold: '10 ms', release: '60 ms',
    $sections: ['  curve { range 60 dB  ratio 10 }', '  key { low-cut 150 Hz  high-cut 4000 Hz }'].join(NL) },
  'width~image': { $sections: '  image { width 400  mid 80  side 120  mono-below 200 Hz }' },
  'pan~decimalcurve': { pan: 'auto(0s:-20.5, 0.2s:20.5, 0.35s:-8.25)' }, 'volume~decimalcurve': { gain: 'auto(0.05s:-0.5, 0.2s:-18.5, 0.35s:-3.25)' },
};
/**
 * Cases of the 2.0 blocks with sections, rendered by the engine into the vectors (`engineOnly`) until their browser twin exists; then they move to CONFORMANCE_PARAMS.
 * '$sections' is the text of the sections as written in the block.
 */
export const ENGINE_ONLY_PARAMS = {
};
/**
 * Instruments of the 2.0 blocks: a whole song with the block 'fx' (rendered by the engine into `engineOnly`; no browser twin yet). 'song' is the song text.
 */
const FM_SONG = (body) => 'composition "vec" { ample 1  tempo 120  master-seed 17 }' + String.fromCharCode(10) + String.fromCharCode(10)
  + 'midi-clip m at 1 for 1 {' + String.fromCharCode(10) + '  melody C4:1 E4:1 G4:1' + String.fromCharCode(10) + '  bars 1' + String.fromCharCode(10) + '}' + String.fromCharCode(10)
  + String.fromCharCode(10) + 'synth fx {' + String.fromCharCode(10) + '  from m.notes -> notes' + String.fromCharCode(10) + body + '}' + String.fromCharCode(10) + String.fromCharCode(10)
  + 'master master {' + String.fromCharCode(10) + '  tail off' + String.fromCharCode(10) + '  from fx.audio -> audio' + String.fromCharCode(10) + '}' + String.fromCharCode(10);
const NECTAR_SONG = (body, tempo = 120) => FM_SONG(body).replace('tempo 120', 'tempo ' + tempo);
const OP6 = [1, 2, 3, 4, 5, 6].map((n) => '  op ' + n + ' { ratio ' + n + '  feedback 1  decay 300 ms  sustain 30 % }' + String.fromCharCode(10)).join('');
/** Whole songs with the synth 2.0 block 'fx' (an FM instrument): the vector is the engine's render of the block, the twin renders the same song text. */
const TONE = { 'recordings/tone-table.wav': 'tools/dsp-fixtures/tone-table.wav' };
export const CONFORMANCE_SONGS = {
  // the plain synth (no sections, synth 1.x): its twin is synth-one.mjs, integer for integer
  'synth~one-saw': { song: FM_SONG('  wave saw' + NL) },
  'synth~one-sine-detune': { song: FM_SONG('  wave sine' + NL + '  detune 12.5' + NL + '  attack 40 ms' + NL) },
  'synth~one-square-release': { song: FM_SONG('  wave square' + NL + '  release 900 ms' + NL + '  sustain 45.5' + NL + '  gain -3.5 dB' + NL) },
  'synth~one-triangle-cutoff': { song: FM_SONG('  wave triangle' + NL + '  cutoff 700 Hz' + NL + '  decay 80 ms' + NL) },
  'synth~one-noise': { song: FM_SONG('  wave noise' + NL + '  cutoff 20000 Hz' + NL) },
  'synth~one-cutoff-curve': { song: FM_SONG('  cutoff auto(1:200, 2:6000)' + NL) },
  'synth~one-cutoff-decimal-curve': { song: FM_SONG('  cutoff auto(1:300.5, 2:4000)' + NL) },
  'synth~one-gain-curve': { song: FM_SONG('  gain auto(1:-20, 1.5:-3.25, 2:0)' + NL) },
  'synth~one-gain-loud': { song: FM_SONG('  gain 12 dB' + NL + '  detune 50' + NL) },
  'synth~one-off': { song: FM_SONG('  enabled off' + NL) },
  'synth~fm-algorithm5': { song: FM_SONG(OP6 + '  algorithm { number 5  index 2 }' + String.fromCharCode(10)) },
  'synth~fm-algorithm4': { song: FM_SONG(OP6 + '  algorithm { number 4  index 1.5 }' + String.fromCharCode(10)) },
  'synth~fm-drawn': { song: FM_SONG('  op 1 { output 100 %  wave drawn  points 0 80 100 60 0 -60 -100 -80 }' + NL + '  op 2 { ratio 2  wave drawn  points 100 -100 }' + NL
    + '  link 1 { from 2  to 1  index 1.5 }' + NL) },
  'synth~fm-high': { song: FM_SONG('  op 1 { output 100 %  quality high }' + NL + '  op 2 { ratio 7  quality high }' + NL + '  link 1 { from 2  to 1  index 6 }' + NL) },
  'synth~fm-modulated': { song: FM_SONG('  op 1 { output 100 %  decay 400 ms  sustain 40 % }' + NL + '  op 2 { ratio 2  decay 300 ms  sustain 20 % }' + NL + '  link 1 { from 2  to 1  index 2 }' + NL
    + '  lfo 1 { rate 2 Hz }' + NL + '  mod 1 { from lfo1  to link1.index  amount 80 % }' + NL + '  mod 2 { from lfo1  to op2.ratio  amount 8 % }' + NL
    + '  mod 3 { from velocity  to op1.feedback  amount 20 % }' + NL) },
  'synth~fm-coarse-fine': { song: FM_SONG('  op 1 { output 100 %  coarse 1  fine 50  detune 7 cents }' + String.fromCharCode(10)
    + '  op 2 { coarse 3  fine 25  feedback 0.5 }' + String.fromCharCode(10)
    + '  link 1 { from 2  to 1  index 2 }' + String.fromCharCode(10)) },
};
// a tie whose first piece starts off the frame grid (0.0133 beat: it ends a frame before the bar line); `ties ample-legacy-v0.1.32` strikes the bar line again
// (the join of 0.1.32, TieJoin.FramesOf), without the word the piece goes on with the note (twin: tieFramesOf in clientside-synth2.mjs)
const TIE_SONG = (word) => NECTAR_SONG(word + '  osc 1 { wave saw }' + NL + '  amp { attack 5 ms  decay 300 ms  sustain 40 %  release 50 ms }' + NL, 240)
  .replace('midi-clip m at 1 for 1 {', 'midi-clip m at 1 for 2 {').replace('  melody C4:1 E4:1 G4:1' + NL + '  bars 1',
    '  notes "1:0.0133:3.9867:48:100;tie=1 2:0:1:48:100;tie=1"' + NL + '  bars 2');
Object.assign(CONFORMANCE_SONGS, {
  'synth~tie-off-grid-legacy': { song: TIE_SONG('  ties ample-legacy-v0.1.32' + NL), bars: 2 },
  'synth~tie-off-grid-join': { song: TIE_SONG(''), bars: 2 },
});
Object.assign(CONFORMANCE_SONGS, {
  'synth~fm-link-types': { song: FM_SONG('  op 1 { output 100 %  decay 400 ms  sustain 60 % }' + NL + '  op 2 { ratio 3  decay 300 ms  sustain 50 % }' + NL
    + '  op 3 { ratio 1.5  output 40 %  wave triangle }' + NL + '  op 4 { fixed 120 Hz  wave saw }' + NL + '  link 1 { from 2  to 1  type frequency  index 0.5 }' + NL
    + '  link 2 { from 3  to 1  type ring  depth 60 % }' + NL + '  link 3 { from 4  to 3  type amplitude  depth 80 % }' + NL) },
  'synth~fm-waves-keys': { song: FM_SONG('  op 1 { output 100 %  wave pulse  pulse-width 30 %  key-break 62  key-high -6 dB  key-low 3 dB }' + NL
    + '  op 2 { ratio 2  wave wavetable  table basic  position 40 %  key-high 4 dB  key-high-curve linear }' + NL + '  op 3 { ratio 0.5  wave square  output 30 %  quality draft }' + NL
    + '  link 1 { from 2  to 1  index 1 }' + NL + '  link 2 { from 3  to 1  index 0.8 }' + NL) },
  'synth~fm-filters': { song: FM_SONG('  op 1 { output 100 %  wave saw  filter 1 }' + NL + '  op 2 { ratio 2  output 60 %  wave saw  filter 2 }' + NL
    + '  op 3 { ratio 4  output 30 %  filter off }' + NL + '  filter 1 { type lowpass  model clean  cutoff 900 Hz  resonance 20 % }' + NL
    + '  filter 2 { type highpass  model clean  cutoff 1500 Hz }' + NL + '  filters { routing split }' + NL) },
  'synth~fm-mod-targets': { song: FM_SONG('  op 1 { output 100 %  decay 400 ms  sustain 40 % }' + NL + '  op 2 { ratio 2  output 20 %  decay 300 ms  sustain 20 % }' + NL
    + '  op 3 { ratio 3  decay 200 ms  sustain 30 % }' + NL + '  link 1 { from 2  to 1  index 2 }' + NL + '  link 2 { from 3  to 1  type ring  depth 50 % }' + NL
    + '  lfo 1 { rate 3 Hz }' + NL + '  env 1 { attack 0 ms  decay 400 ms  sustain 0 % }' + NL + '  mod 1 { from lfo1  to op1.level  amount 30 % }' + NL
    + '  mod 2 { from env1  to op2.output  amount 60 % }' + NL + '  mod 3 { from lfo1  to op3.detune  amount 25 % }' + NL + '  mod 4 { from env1  to link2.depth  amount -40 % }' + NL
    + '  mod 5 { from velocity  to link1.index  amount 30 % }' + NL) },
  // wavetables and samples from files of the project (docs-site/example-assets/files/guitar/c4.wav copied by the generator)
  'synth~osc-wavetable-file': { song: FM_SONG('  osc 1 { wave wavetable  table recordings/tone-table.wav  position 30 % }' + NL), copyFiles: TONE },
  'synth~osc-sample-file': { song: FM_SONG('  osc 1 { wave sample  sample recordings/tone-table.wav  root 60 }' + NL), copyFiles: TONE },
  // the same frames as tone-table.wav with another rate in the header: a 48 kHz and a 22.05 kHz file in a 44.1 kHz song play at their own speed (#1839)
  'synth~osc-sample-file-48k': { song: FM_SONG('  osc 1 { wave sample  sample recordings/tone-48k.wav  root 60 }' + NL),
    copyFiles: { 'recordings/tone-48k.wav': 'tools/dsp-fixtures/tone-table-48k.wav' } },
  'synth~osc-sample-file-22k': { song: FM_SONG('  osc 1 { wave sample  sample recordings/tone-22k.wav  root 60 }' + NL),
    copyFiles: { 'recordings/tone-22k.wav': 'tools/dsp-fixtures/tone-table-22k.wav' } },
  'synth~fm-sample-file-48k': { song: FM_SONG('  op 1 { output 100 %  wave sample  sample recordings/tone-48k.wav  root 60 }' + NL + '  op 2 { ratio 2 }' + NL
    + '  link 1 { from 2  to 1  index 1 }' + NL), copyFiles: { 'recordings/tone-48k.wav': 'tools/dsp-fixtures/tone-table-48k.wav' } },
  // the oversampled oscillator with a 96 kHz file, and oversampled operators that modulate a 22.05 kHz sample (#2015 follow-up review)
  'synth~osc-sample-file-96k-high': { song: FM_SONG('  osc 1 { wave sample  sample recordings/tone-96k.wav  root 60  quality high }' + NL),
    copyFiles: { 'recordings/tone-96k.wav': 'tools/dsp-fixtures/tone-table-96k.wav' } },
  'synth~fm-sample-file-22k-high': { song: FM_SONG('  op 1 { output 100 %  wave sample  sample recordings/tone-22k.wav  root 60  quality high }' + NL
    + '  op 2 { ratio 2  quality high }' + NL + '  link 1 { from 2  to 1  index 1 }' + NL),
    copyFiles: { 'recordings/tone-22k.wav': 'tools/dsp-fixtures/tone-table-22k.wav' } },
  'synth~fm-files': { song: FM_SONG('  op 1 { output 100 %  wave sample  sample recordings/tone-table.wav  root 60 }' + NL + '  op 2 { ratio 2  wave wavetable  table recordings/tone-table.wav }' + NL
    + '  link 1 { from 2  to 1  index 1 }' + NL), copyFiles: TONE },
  // noise oscillators, a random phase and two random LFOs (the synth is seed-free: the build seed is 0 whatever the master-seed, here 31337)
  'synth~random-sources': { song: FM_SONG('  osc 1 { wave saw  phase-mode random }' + NL + '  osc 2 { wave white  level -14 dB }' + NL + '  osc 3 { wave pink  level -14 dB }' + NL
    + '  osc 4 { wave brown  level -14 dB }' + NL + '  filter 1 { type lowpass  model clean  cutoff 1500  resonance 30 }' + NL + '  lfo 1 { shape sample-hold  rate 12 Hz }' + NL
    + '  lfo 2 { shape smooth-random  rate 7 Hz }' + NL
    + '  mod 1 { from lfo1  to filter1.cutoff  amount 40 % }' + NL + '  mod 2 { from lfo2  to osc1.level  amount 30 % }' + NL).replace('master-seed 17', 'master-seed 31337') },
  // the controllers of the clip as sources: cc 74 sweeps up over the bar and opens the cutoff, cc 1 scales a pitch slot, a smoothed curve shapes the level
  'synth~controllers': (() => {
    const base = FM_SONG('  gain 6 dB' + NL + '  osc 1 { wave saw }' + NL + '  filter 1 { type lowpass  model ladder  cutoff 300 Hz  resonance 20 % }' + NL
      + '  mod 1 { from cc74  to filter1.cutoff  amount 60 % }' + NL + '  mod 2 { from constant  to osc1.pitch  amount 25 %  via cc1 }' + NL
      + '  mod 3 { from cc74  to osc1.level  amount -40 %  curve s-curve  smooth 30 ms }' + NL);
    return { song: base.replace('  bars 1' + NL, '  bars 1' + NL + '  cc "74=auto(1:0, 2:127) 1=64"' + NL) };
  })(),
  // the nectar options of the synth 2.0 (plan/instrument-depth/nectar-mode-twin-cases.md), one song per option
  'synth~nectar-right-phase': { song: NECTAR_SONG('  osc 1 { wave sine  right-phase 90 deg }' + NL + '  osc 2 { wave saw  tune -12  right-phase 40 deg  level -9 dB }' + NL) },
  'synth~nectar-right-detune': { song: NECTAR_SONG('  osc 1 { wave saw  right-detune 25 cents }' + NL + '  osc 2 { wave square  quality high  right-detune -30 cents  level -9 dB }' + NL) },
  'synth~nectar-right-random': { song: NECTAR_SONG('  osc 1 { wave saw  right-random 40 %  unison { voices 3  detune 15 } }' + NL) },
  'synth~nectar-quality': { song: NECTAR_SONG('  osc 1 { wave saw  quality nectar }' + NL + '  osc 2 { wave square  quality nectar  tune 12 }' + NL + '  osc 3 { wave triangle  quality nectar  tune -12 }' + NL) },
  'synth~nectar-am': { song: NECTAR_SONG('  osc 1 { wave sine  tune -12  invert on  mute on }' + NL + '  osc 2 { wave saw  am 1  am-depth 70.68 %  am-mode bipolar }' + NL) },
  'synth~nectar-dc-block': { song: NECTAR_SONG('  osc 1 { wave square }' + NL + '  voice { dc-block 3 Hz }' + NL) },
  // 137 BPM: the notes lie between frames, so nearest rounding and the exact clock decide where they start
  'synth~nectar-note-start': { song: NECTAR_SONG('  osc 1 { wave saw }' + NL + '  voice { start-offset 64  start-rounding nearest }' + NL, 137) },
  'synth~nectar-curves': { song: NECTAR_SONG('  gain 6 dB' + NL + '  osc 1 { wave saw }' + NL + '  amp { velocity-curve nectar  velocity 100 %  volume 95 %  volume-curve nectar }' + NL) },
  'synth~nectar-svf': { song: NECTAR_SONG('  osc 1 { wave saw }' + NL + '  filter 1 { type lowpass  model nectar-svf  cutoff 1500 Hz  resonance 50 % }' + NL) },
  'synth~nectar-env-law': { song: NECTAR_SONG('  osc 1 { wave saw }' + NL + '  filter 1 { type lowpass  model nectar-svf  cutoff 400 Hz  resonance 30 %  env-amount 30 %  env-law nectar }' + NL
    + '  env 1 { attack 5 ms  decay 300 ms  sustain 10 % }' + NL) },
  'synth~nectar-note-end': { song: NECTAR_SONG('  osc 1 { wave saw }' + NL + '  amp { note-end nectar  release 120 ms }' + NL) },
  'synth~nectar-fast': { song: NECTAR_SONG('  osc 1 { wave saw }' + NL + '  filter 1 { type lowpass  model nectar-fast  cutoff 800 Hz  resonance 40 % }' + NL) },
  'synth~filter-curves': { song: FM_SONG('  osc 1 { wave saw }' + NL + '  filter 1 { type lowpass  model clean  cutoff auto(1:200, 2:8000)  resonance lfo(2, 10, 60) }' + NL) },
});
// the sources: the block fx itself, one bar from bar 1 (a mono file at the song's rate, a stereo one, one at 22.05 kHz that the build resamples)
const SOURCE_FILES = {
  'recordings/minuet.wav': 'docs-site/example-assets/files/minuet-synth.wav',
  'recordings/tom.wav': 'spec-tests/drum-kit-folders/project/samples/sfzkit/wav/tom.wav',
  'recordings/rain.wav': 'docs-site/example-assets/files/rain-room.wav',
};
const SOURCE_SONG = (type, body) => 'composition "vec" { ample 1  tempo 120  master-seed 17 }' + NL + NL + type + ' fx at 1 for 1 {' + NL + body + '}' + NL
  + NL + 'master master {' + NL + '  tail off' + NL + '  from fx.audio -> audio' + NL + '}' + NL;
const sourceCase = (type, lines) => ({ song: SOURCE_SONG(type, lines.map((l) => '  ' + l + NL).join('')), copyFiles: SOURCE_FILES });
Object.assign(CONFORMANCE_SONGS, {
  click: sourceCase('click', []),
  'click~off-four': sourceCase('click', ['accent off', 'per_beat 4']),
  'import-audio': sourceCase('import-audio', ['file recordings/minuet.wav']),
  'import-audio~crop-offset': sourceCase('import-audio', ['file recordings/minuet.wav', 'start 1.25', 'end 3.5', 'offset "1 beat"']),
  'import-audio~stereo-loop': sourceCase('import-audio', ['file recordings/tom.wav', 'loop on', 'crossfade 0.04', 'crossfade_curve linear', 'offset 0.1']),
  'import-audio~resample': sourceCase('import-audio', ['file recordings/rain.wav', 'start 0.5']),
  ambience: sourceCase('ambience', ['file recordings/minuet.wav']),
  'ambience~short': sourceCase('ambience', ['file recordings/minuet.wav', 'segment 0.6', 'crossfade 0.2', 'variation 70', 'start 0.5', 'end 9']),
  'ambience~stereo': sourceCase('ambience', ['file recordings/tom.wav', 'segment 0.1', 'crossfade 0.03']),
});
Object.assign(CONFORMANCE_PARAMS, CONFORMANCE_SONGS);
export const ENGINE_ONLY_SOURCES = {};
// the sampler cases play a short CC0 guitar note (docs-site/example-assets/files/guitar/c4.wav, copied into the project by the generator)
export const SAMPLER_SAMPLE = { 'recordings/guitar-c4.wav': 'docs-site/example-assets/files/guitar/c4.wav' };
const SAMPLER_SONG = (body) => 'composition "vec" { ample 1  tempo 120  master-seed 17 }' + NL + NL
  + 'midi-clip m at 1 for 1 {' + NL + '  melody C4:1 E4:1 G4:1' + NL + '  bars 1' + NL + '}' + NL
  + NL + 'sampler fx {' + NL + '  from m.notes -> notes' + NL + '  file recordings/guitar-c4.wav' + NL + '  root 60' + NL + '  mode hold' + NL + body + '}' + NL + NL
  + 'master master {' + NL + '  tail off' + NL + '  from fx.audio -> audio' + NL + '}' + NL;
const SFZ_FILES = Object.fromEntries(['guitar', 'extra', 'groups', 'random', 'voices', 'controllers'].map((n) => [`recordings/${n}.sfz`, `tools/dsp-fixtures/${n}.sfz`]));
const SAMPLER = (body, copyFiles = SAMPLER_SAMPLE, masterSeed = 17) => ({ song: SAMPLER_SONG(body).replace('master-seed 17', `master-seed ${masterSeed}`), copyFiles });
// two seconds of drum hits (tools/dsp-fixtures/hits.wav) for the transient slices
const HITS = (body) => ({ song: SAMPLER_SONG(body).replace('file recordings/guitar-c4.wav', 'file recordings/hits.wav'),
  copyFiles: { 'recordings/hits.wav': 'tools/dsp-fixtures/hits.wav' } });
// what a new note does to the one before it, the loop of a held key and a tuning (B26); the melody of the duplicate case strikes one key twice
const SCALE = { 'scales/19.scl': 'tools/dsp-fixtures/19-tone.scl' };
const TWICE = (made) => ({ ...made, song: made.song.replace('melody C4:1 E4:1 G4:1', 'melody C4:1 E4:0.5 C4:1.5 G4:1') });
const RINGS = '  amp { attack 5 ms  release 900 ms }' + NL;
Object.assign(CONFORMANCE_SONGS, {
  'synth~new-note-cut': { song: FM_SONG('  osc 1 { wave saw }' + NL + RINGS + '  voice { new-note cut }' + NL) },
  'synth~new-note-off': { song: FM_SONG('  osc 1 { wave saw }' + NL + RINGS + '  voice { new-note off  duplicate note  duplicate-action cut }' + NL) },
  'synth~new-note-fade': { song: FM_SONG('  osc 1 { wave saw }' + NL + RINGS + '  voice { new-note fade  fade-out 180 ms }' + NL) },
  'synth~tuning': { song: FM_SONG('  osc 1 { wave saw }' + NL + '  op 1 { ratio 2  output 40 % }' + NL + '  voice { tuning scales/19.scl  tuning-root 60 }' + NL), copyFiles: SCALE },
  'sampler~sustain-loop': SAMPLER('  sustain-loop { mode ping-pong  start 80 ms  end 200 ms }' + NL + '  loop { mode forward  start 300 ms  end 450 ms  crossfade 20 ms }' + NL
    + '  amp { release 400 ms }' + NL),
  'sampler~sustain-loop-alone': SAMPLER('  sustain-loop { mode forward  start 100 ms  end 150 ms }' + NL + '  amp { release 600 ms }' + NL),
  'sampler~new-note-cut': SAMPLER(RINGS + '  voice { new-note cut }' + NL),
  'sampler~new-note-fade': SAMPLER(RINGS + '  voice { new-note fade  fade-out 180 ms }' + NL),
  'sampler~duplicate-cut': TWICE(SAMPLER(RINGS + '  voice { duplicate note }' + NL)),
  'sampler~duplicate-off': TWICE(SAMPLER(RINGS + '  voice { duplicate sample  duplicate-action off }' + NL)),
  'sampler~tuning': SAMPLER('  voice { tuning scales/19.scl  tuning-root 62 }' + NL, { ...SAMPLER_SAMPLE, ...SCALE }),
  'sampler~loop': SAMPLER('  loop { mode ping-pong  start 300 ms  end 700 ms  crossfade 40 ms }' + NL),
  'sampler~filter': SAMPLER('  filter 1 { type lowpass  cutoff 1500 Hz  resonance 30 %  key-tracking 50 % }' + NL
    + '  env 1 { attack 0 ms  decay 300 ms  sustain 0 % }' + NL
    + '  mod 1 { from env1  to filter1.cutoff  amount 40 % }' + NL),
  'sampler~pan': SAMPLER('  amp { pan 60 % }' + NL),
  'sampler~tracking': SAMPLER('  tracking { pitch 50 % }' + NL + '  velocity { pitch 15 cents  start 30 ms }' + NL),
  // the formants and the length kept when a note moves away from the recorded pitch, also in a loop
  'sampler~formant-keep': SAMPLER('  tracking { formant keep  tune 30 cents }' + NL),
  'sampler~formant-keep-loop': SAMPLER('  tracking { formant keep }' + NL + '  loop { mode forward  start 300 ms  end 700 ms  crossfade 40 ms }' + NL),
  'sampler~tune': SAMPLER('  tracking { pitch 50 %  tune -37 cents }' + NL + '  velocity { pitch 15 cents }' + NL),
  'sampler~tune-slices': SAMPLER('  tracking { tune 130 cents }' + NL + '  slices { count 3  first-key 60 }' + NL),
  'sampler~slices-transients': HITS('  slices { mode transients  first-key 60 }' + NL),
  'sampler~slices-transients-count': HITS('  slices { mode transients  count 5  sensitivity 80 %  gap 120 ms  first-key 60 }' + NL),
  'sampler~zones': SAMPLER('  zone 1 { file recordings/guitar-c4.wav  keys 0-62  root 60  pan -50 % }' + NL
    + '  zone 2 { file recordings/guitar-c4.wav  keys 63-127  root 64  tune 20 cents  gain -3 dB  pan 50 % }' + NL),
  'sampler~fit-resample': SAMPLER('  play { fit 300 ms }' + NL),
  'sampler~fit-keep-pitch': SAMPLER('  play { fit 400 ms  stretch keep-pitch }' + NL),
  'sampler~region-reverse': SAMPLER('  play { start 100 ms  end 600 ms  reverse on }' + NL),
  'sampler~loop-forward': SAMPLER('  loop { mode forward  start 200 ms  end 500 ms  crossfade 30 ms  release play-on }' + NL + '  amp { release 100 ms }' + NL),
  'sampler~loop-backward': SAMPLER('  loop { mode backward  start 150 ms  end 450 ms  crossfade 20 ms }' + NL + '  amp { attack 10 ms  release 80 ms }' + NL),
  'sampler~slices': SAMPLER('  slices { count 8  first-key 57 }' + NL),
  'sampler~slices-points': SAMPLER('  slices { points 50 100 150 200 250 300 350  first-key 57 }' + NL),
  'sampler~release-sample': SAMPLER('  release-sample { file recordings/guitar-c4.wav  gain -6 dB  velocity 50 % }' + NL),
  'sampler~choke-self': SAMPLER('  choke { self on  fade 10 ms }' + NL),
  'sampler~amp-envelope': SAMPLER('  amp { attack 20 ms  decay 200 ms  sustain 40 %  release 120 ms  velocity 50 %  attack-curve exponential }' + NL),
  'sampler~mod-targets': SAMPLER('  filter 1 { type lowpass  cutoff 3000 Hz  resonance 20 % }' + NL + '  filter 2 { type highpass  cutoff 200 Hz }' + NL
    + '  env 1 { attack 0 ms  decay 300 ms  sustain 0 % }' + NL + '  lfo 1 { rate 4 Hz }' + NL + '  lfo 2 { rate 1 Hz }' + NL
    + '  mod 1 { from lfo1  to amp.level  amount 20 % }' + NL + '  mod 2 { from env1  to amp.pitch  amount 10 % }' + NL
    + '  mod 3 { from lfo2  to filter1.resonance  amount 40 % }' + NL + '  mod 4 { from velocity  to lfo1.depth  amount -30 % }' + NL),
  'sampler~zone-loop': SAMPLER('  loop { mode backward  start 50 ms  end 150 ms }' + NL
    + '  zone 1 { file recordings/guitar-c4.wav  keys 0-62  root 60' + NL + '    loop { mode forward  start 100 ms  end 400 ms  crossfade 20 ms  release play-on }' + NL + '  }' + NL
    + '  zone 2 { file recordings/guitar-c4.wav  keys 63-127  root 64 }' + NL + '  amp { release 90 ms }' + NL),
  'sampler~nectar-env-law': SAMPLER('  filter 1 { type lowpass  model nectar-svf  cutoff 400 Hz  resonance 30 %  env-amount 30 %  env-law nectar }' + NL
    + '  env 1 { attack 0 ms  decay 300 ms  sustain 0 % }' + NL),
  'sampler~shaper-soft': SAMPLER('  shaper { type soft  drive 14 dB }' + NL),
  // a shaper written at mix 0 that a slot opens, its drive and bias moved too
  'sampler~shaper-mod': SAMPLER('  shaper { type soft  drive 6 dB  mix 0 % }' + NL + '  lfo 1 { rate 3 Hz }' + NL
    + '  mod 1 { from lfo1  to shaper.mix  amount 80 % }' + NL + '  mod 2 { from constant  to shaper.drive  amount 40 % }' + NL
    + '  mod 3 { from lfo1  to shaper.bias  amount 20 % }' + NL),
  'sampler~shaper-fold': SAMPLER('  shaper { type fold  drive 12 dB  bias 15 % }' + NL),
  'sampler~shaper-bits': SAMPLER('  shaper { type bits  bits 5  mix 80 % }' + NL),
  'sampler~shaper-after': SAMPLER('  filter 1 { type lowpass  cutoff 1800 Hz  resonance 25 % }' + NL
    + '  shaper { type tube  drive 16 dB  bias -10 %  place after  quality draft  mix 70 % }' + NL),
  'sampler~sfz': SAMPLER('  sfz { file recordings/guitar.sfz }' + NL, { ...SAMPLER_SAMPLE, ...SFZ_FILES }),
  // the render seed of a sampler is 0 whatever the master seed (BuildEngine.IsSeedFree), so the random ranges pick the same regions
  'sampler~sfz-stereo': SAMPLER('  sfz { file recordings/stereo.sfz }' + NL,
    { ...SAMPLER_SAMPLE, 'recordings/stereo.sfz': 'tools/dsp-fixtures/stereo.sfz', 'recordings/stereo-c4.wav': 'tools/dsp-fixtures/stereo-c4.wav' }),
  'sampler~sfz-rand': SAMPLER('  sfz { file recordings/random.sfz }' + NL, { ...SAMPLER_SAMPLE, ...SFZ_FILES }, 424242),
  // an SFZ region with its own filter, envelopes, LFOs and velocity response (ID11)
  'sampler~sfz-voice': SAMPLER('  sfz { file recordings/voices.sfz }' + NL, { ...SAMPLER_SAMPLE, ...SFZ_FILES }),
  // the controllers of the clip (cc 74 sweeps over the bar, cc 1 holds 100) move the cutoff, pitch, pan, level, band and LFO depth of three regions, per sample
  'sampler~sfz-controllers': (() => {
    const base = SAMPLER('  sfz { file recordings/controllers.sfz }' + NL, { ...SAMPLER_SAMPLE, ...SFZ_FILES });
    return { ...base, song: base.song.replace('  bars 1' + NL, '  bars 1' + NL + '  cc "74=auto(1:0, 2:127) 1=100"' + NL) };
  })(),
  // the block's shaper also shapes the regions with their own sound (filter, controllers, amplitude_oncc), after their filters
  'sampler~sfz-controllers-shaper': (() => {
    const base = SAMPLER('  sfz { file recordings/controllers.sfz }' + NL + '  shaper { type tube  drive 14 dB  place after }' + NL, { ...SAMPLER_SAMPLE, ...SFZ_FILES });
    return { ...base, song: base.song.replace('  bars 1' + NL, '  bars 1' + NL + '  cc "74=auto(1:0, 2:127) 1=100"' + NL) };
  })(),
  // the order of the stages: the shaper after the filters, then amp.level (-6.02 dB of a span of 48 dB)
  'sampler~shaper-level': SAMPLER('  shaper { type hard  drive 12 dB  place after  quality draft }' + NL
    + '  mod 1 { from constant  to amp.level  amount -12.5429 % }' + NL),
  'sampler~sfz-groups': SAMPLER('  sfz { file recordings/groups.sfz }' + NL + '  choke { fade 8 ms }' + NL, { ...SAMPLER_SAMPLE, ...SFZ_FILES }),
  // a group written as a name, and a zone that cuts its own group (the numbers of names count from 129 in both runtimes)
  'sampler~zone-group-names': SAMPLER('  zone 1 { file recordings/guitar-c4.wav  keys 0-127  root 60  group hats  cuts ride }' + NL
    + '  zone 2 { file recordings/guitar-c4.wav  keys 0-127  root 72  group ride  cuts ride  gain -4 dB }' + NL + '  choke { fade 6 ms }' + NL),
  'sampler~choke-group-self': SAMPLER('  choke { group hats  cuts hats  fade 3 ms }' + NL),
  'sampler~zone-groups': SAMPLER('  zone 1 { file recordings/guitar-c4.wav  keys 0-127  root 60  group 1  cuts 2 }' + NL
    + '  zone 2 { file recordings/guitar-c4.wav  keys 0-127  root 72  group 2  gain -4 dB }' + NL + '  choke { fade 8 ms }' + NL),
});
// curves step 4d: the gain of piano, sampler and sequencer as a number, as a flat curve (the same samples) and as a moving curve
const PIANO_SONG = (body) => 'composition "vec" { ample 1  tempo 120  master-seed 17 }' + NL + NL
  + 'midi-clip m at 1 for 1 {' + NL + '  melody C4:1 E4:1 G4:1 C5:1' + NL + '  bars 1' + NL + '}' + NL
  + NL + 'piano fx {' + NL + '  from m.notes -> notes' + NL + body + '}' + NL + NL + 'master master {' + NL + '  tail off' + NL + '  from fx.audio -> audio' + NL + '}' + NL;
const SAMPLER_AMP = '  amp { pan 0 % }' + NL;
const SEQUENCER_SONG = (body) => 'composition "vec" { ample 1  tempo 120  master-seed 17 }' + NL + NL + 'sequencer fx at 1 for 1 {' + NL + body
  + ['  sequence {', '    sequencer 1', '    channel lead notes wave=triangle vol=0', '    pattern a bars=1', '      lead 1:0:1:60:100 1:1:1:64:100 1:2:1:67:100 1:3:1:72:100',
    '    playlist', '      clip a track=1 at=1 for=1', '  }'].join(NL) + NL + '}' + NL + NL + 'master master {' + NL + '  tail off' + NL + '  from fx.audio -> audio' + NL + '}' + NL;
Object.assign(CONFORMANCE_SONGS, {
  'piano~gain': { song: PIANO_SONG('  gain -5' + NL) }, 'piano~gain-flat': { song: PIANO_SONG('  gain auto(1:-5, 2:-5)' + NL) },
  'piano~gain-curve': { song: PIANO_SONG('  gain auto(1:-24, 1.5:6)' + NL) },
  // a section makes it a sampler 2.0 (the twin of the 1.x sampler is the 2.0 one, close but not exact)
  'sampler~gain': SAMPLER('  gain -5 dB' + NL + SAMPLER_AMP), 'sampler~gain-flat': SAMPLER('  gain auto(1:-5, 2:-5)' + NL + SAMPLER_AMP),
  'sampler~gain-curve': SAMPLER('  gain auto(1:-24, 1.5:6)' + NL + SAMPLER_AMP),
  'sequencer~gain': { song: SEQUENCER_SONG('  gain -5 dB' + NL) }, 'sequencer~gain-flat': { song: SEQUENCER_SONG('  gain auto(1:-5, 2:-5)' + NL) },
  'sequencer~gain-curve': { song: SEQUENCER_SONG('  gain auto(1:-24, 1.5:0)' + NL) },   // the build would clip above 0 dB
});
// the bass block (set analog-808, pattern bass-A): the default, and a gain
const BASS_SONG = (body) => 'composition "vec" { ample 1  tempo 120  master-seed 17 }' + NL + NL
  + 'midi-clip m at 1 for 1 {' + NL + '  melody C3:2 G2:2' + NL + '  bars 1' + NL + '}' + NL
  + NL + 'bass fx {' + NL + '  from m.notes -> notes' + NL + body + '}' + NL + NL + 'master master {' + NL + '  tail off' + NL + '  from fx.audio -> audio' + NL + '}' + NL;
Object.assign(CONFORMANCE_SONGS, { bass: { song: BASS_SONG('') }, 'bass~gain': { song: BASS_SONG('  gain -6 dB' + NL) } });
// the guitar block: a C major chord strummed from the CC0 guitar notes (docs-site/example-assets/files/guitar, copied as the set recordings/guitar);
// the default (open voicing, stagger 22 ms) and power chords with another strum, a shorter stagger and a gain
const GUITAR_FILES = Object.fromEntries(['e2', 'gb2', 'a2', 'c3', 'eb3', 'gb3', 'a3', 'c4', 'a4'].map((n) => [`recordings/guitar/${n}.wav`, `docs-site/example-assets/files/guitar/${n}.wav`]));
const GUITAR_SONG = (body) => 'composition "vec" { ample 1  tempo 120  master-seed 17 }' + NL + NL
  + 'midi-clip m at 1 for 1 {' + NL + '  notes "1:0:4:48:96 1:0:4:52:96 1:0:4:55:96"' + NL + '  bars 1' + NL + '}' + NL
  + NL + 'guitar fx {' + NL + '  set recordings/guitar' + NL + '  from m.notes -> notes' + NL + body + '}' + NL
  + NL + 'master master {' + NL + '  tail off' + NL + '  from fx.audio -> audio' + NL + '}' + NL;
// the vocoder: two recordings at 44.1 kHz (the drum hits of tools/dsp-fixtures speak through the synth minuet of docs-site/example-assets), the defaults and fewer bands with a shift
const VOCODER_FILES = { 'recordings/voice.wav': 'tools/dsp-fixtures/hits.wav', 'recordings/sound.wav': 'docs-site/example-assets/files/minuet-synth.wav' };
const VOCODER_SONG = (body) => 'composition "vec" { ample 1  tempo 120  master-seed 17 }' + NL + NL
  + 'import-audio voice at 1 for 1 {' + NL + '  file recordings/voice.wav' + NL + '}' + NL + NL + 'import-audio sound at 1 for 1 {' + NL + '  file recordings/sound.wav' + NL + '}' + NL
  + NL + 'vocoder fx {' + NL + '  from voice.audio -> modulator' + NL + '  from sound.audio -> carrier' + NL + body + '}' + NL
  + NL + 'master master {' + NL + '  tail off' + NL + '  from fx.audio -> audio' + NL + '}' + NL;
// the talkbox: the same two recordings, the sound that speaks on audio and the voice on modulator; the defaults, and every option away from its default
const TALKBOX_SONG = (body) => 'composition "vec" { ample ' + CURRENT_AMPLE + '  takes 16  tempo 120  master-seed 17 }' + NL + NL
  + 'import-audio voice at 1 for 1 {' + NL + '  file recordings/voice.wav' + NL + '}' + NL + NL + 'import-audio sound at 1 for 1 {' + NL + '  file recordings/sound.wav' + NL + '}' + NL
  + NL + 'talkbox fx {' + NL + '  from sound.audio -> audio' + NL + '  from voice.audio -> modulator' + NL + body + '}' + NL
  + NL + 'master master {' + NL + '  tail off' + NL + '  from fx.audio -> audio' + NL + '}' + NL;
Object.assign(CONFORMANCE_SONGS, {
  talkbox: { song: TALKBOX_SONG(''), copyFiles: VOCODER_FILES },
  'talkbox~options': { song: TALKBOX_SONG('  wet 150 %' + NL + '  dry 20 %' + NL + '  quality 60 %' + NL + '  gain 6 dB' + NL), copyFiles: VOCODER_FILES },
  'talkbox~swap': { song: TALKBOX_SONG('  swap on' + NL + '  level raw' + NL), copyFiles: VOCODER_FILES },
  'talkbox~limit': { song: TALKBOX_SONG('  limit on' + NL + '  ceiling 6 dB' + NL), copyFiles: VOCODER_FILES },
});
Object.assign(CONFORMANCE_SONGS, {
  vocoder: { song: VOCODER_SONG(''), copyFiles: VOCODER_FILES },
  'vocoder~shift': { song: VOCODER_SONG('  bands 12' + NL + '  shift 5 st' + NL + '  sibilance 0 %' + NL + '  mix 70 %' + NL + '  gain -3 dB' + NL), copyFiles: VOCODER_FILES },
  guitar: { song: GUITAR_SONG(''), copyFiles: GUITAR_FILES },
  'guitar~power': { song: GUITAR_SONG('  voicing power' + NL + '  strum "D.u.D.u.D...Dd.."' + NL + '  stagger 10' + NL + '  gain -6 dB' + NL), copyFiles: GUITAR_FILES },
  'guitar~gain-curve': { song: GUITAR_SONG('  gain auto(1:-12, 1.5:0)' + NL), copyFiles: GUITAR_FILES },   // GainCurve: the take scaled per sample
});
Object.assign(CONFORMANCE_PARAMS, CONFORMANCE_SONGS);
// the macro block (Plaits): the twin in macro-core.mjs gives the float bits of the build (spec-tests/macro/render-cases.json); these songs add the
// song path: the notes of a clip, the options as text, curves, the user data files, the seed and the gain
const MACRO_SONG = (body, melody = 'C4:1 E4:1 G4:1 C5:1') => 'composition "vec" { ample 1  tempo 120  master-seed 17 }' + NL + NL
  + 'midi-clip m at 1 for 1 {' + NL + '  melody ' + melody + NL + '  bars 1' + NL + '}' + NL
  + NL + 'macro fx {' + NL + '  from m.notes -> notes' + NL + body + '}' + NL + NL + 'master master {' + NL + '  tail off' + NL + '  from fx.audio -> audio' + NL + '}' + NL;
const MACRO_DATA = { 'data/terrain.bin': 'tools/dsp-fixtures/macro-terrain.bin', 'data/waves.bin': 'tools/dsp-fixtures/macro-wavetable.bin',
  'data/bank.syx': 'tools/dsp-fixtures/macro-bank.syx' };
Object.assign(CONFORMANCE_SONGS, {
  macro: { song: MACRO_SONG('') },
  'macro~chords-curves': { song: MACRO_SONG('  engine chords' + NL + '  harmonics auto(1:10, 2:90)' + NL + '  morph lfo(2, 20, 80)' + NL + '  output stereo' + NL
    + '  chord-set extended' + NL) },
  'macro~gate-options': { song: MACRO_SONG('  engine string' + NL + '  mode gate' + NL + '  tune 25 cents' + NL + '  octave -1' + NL + '  velocity 60 %' + NL
    + '  decay 80 %' + NL + '  colour 20 %' + NL + '  pitch-env 30 %' + NL + '  gain -4 dB' + NL) },
  'macro~voices-seed': { song: MACRO_SONG('  engine particles' + NL + '  voices 3' + NL + '  timbre 70 %' + NL + '  output mix' + NL, 'C4:2 E4:2 G4:1 B4:1') },
  'macro~kick-free': { song: MACRO_SONG('  engine bass-drum' + NL + '  mode free' + NL + '  output aux' + NL + '  gain 6 dB' + NL, 'C2:1 C2:1 C2:1 C2:1') },
  'macro~user-data': { song: MACRO_SONG('  engine wave-terrain' + NL + '  harmonics 100 %' + NL + '  terrain data/terrain.bin' + NL), copyFiles: MACRO_DATA },
  'macro~wavetable-bank': { song: MACRO_SONG('  engine wavetable' + NL + '  harmonics 95 %' + NL + '  wavetable-bank data/waves.bin' + NL), copyFiles: MACRO_DATA },
  'macro~six-op-syx': { song: MACRO_SONG('  engine six-op-1' + NL + '  harmonics 40 %' + NL + '  six-op-bank data/bank.syx' + NL), copyFiles: MACRO_DATA },
  'macro~off': { song: MACRO_SONG('  enabled off' + NL) },
});
Object.assign(CONFORMANCE_PARAMS, CONFORMANCE_SONGS);
// the physical block (STK): the twin in stk/stk-models.mjs plays the samples of the build (the same player, PhysicalPlayer.cs); one case per model
// of the pilot, group 1 and group 2 with its own options written, a pressure curve with a gain, and the block off
const PHYSICAL_SONG = (body, melody = 'C4:1 E4:1 G4:1 C5:1') => 'composition "vec" { ample ' + CURRENT_AMPLE + '  takes 16  tempo 120  master-seed 17 }' + NL + NL
  + 'midi-clip m at 1 for 1 {' + NL + '  melody ' + melody + NL + '  bars 1' + NL + '}' + NL
  + NL + 'physical fx {' + NL + '  from m.notes -> notes' + NL + body + '}' + NL + NL + 'master master {' + NL + '  tail off' + NL + '  from fx.audio -> audio' + NL + '}' + NL;
const physicalCase = (model, options = '', melody = undefined) => ({ song: PHYSICAL_SONG('  model ' + model + NL
  + options.split(';').filter(Boolean).map((o) => '  ' + o.trim() + NL).join(''), melody) });
Object.assign(CONFORMANCE_SONGS, {
  physical: { song: PHYSICAL_SONG('') },
  'physical~stifkarp': physicalCase('stifkarp', 'pickup 30 %; stiffness 60 %; sustain 70 %'),
  'physical~shakers': physicalCase('shakers', 'instrument sleigh-bells; energy 80 %; decay 60 %; objects 40'),
  'physical~flute': physicalCase('flute', 'jet 35 %; noise 50 %; vibrato 30 %; vibrato-rate 6 Hz'),
  'physical~saxofony': physicalCase('saxofony', 'reed 60 %; aperture 40 %; blow-position 50 %; voices 2'),
  'physical~brass': physicalCase('brass', 'lip 60 %; slide 40 %; vibrato 20 %', 'C3:2 G3:2'),
  'physical~recorder': physicalCase('recorder', 'softness 70 %; breath-cutoff 800 Hz; noise 40 %; gain -12 dB'),
  'physical~blowbotl': physicalCase('blowbotl', 'noise 40 %; vibrato 10 %'),
  'physical~blowhole': physicalCase('blowhole', 'reed 40 %; tonehole 60 %; vent 30 %'),
  'physical~whistle': physicalCase('whistle', 'fipple-pitch 30 %; fipple-gain 60 %; blow-pitch 70 %'),
  'physical~bowed': physicalCase('bowed', 'bow-pressure 60 %; bow-position 20 %; vibrato 15 %; release 20 %', 'G3:2 D4:2'),
  'physical~plucked': physicalCase('plucked', 'voices 3', 'C4:1/2 E4:1/2 G4:1/2 C5:1/2 G4:1/2 E4:1/2 C4:1'),
  'physical~sitar': physicalCase('sitar', '', 'D3:2 A3:2'),
  'physical~mandolin': physicalCase('mandolin', 'mic 4; body 60 %; detune 10 %; pickup 30 %; sustain 90 %'),
  'physical~guitar': physicalCase('guitar', 'coupling 40 %; pickup 50 %; voices 6', 'E2:1 A2:1 D3:1 G3:1'),
  'physical~pressure-gain': physicalCase('clarinet', 'pressure auto(1:20, 1.75:90); gain -6 dB', 'C4:2 G4:2'),
  'physical~off': physicalCase('clarinet', 'enabled off'),
  // group 2: the FM, modal, voice, mesh and resonator models
  'physical~rhodey': physicalCase('rhodey', 'modulation 60 %; crossfade 40 %; vibrato 20 %; vibrato-rate 5 Hz'),
  'physical~wurley': physicalCase('wurley', 'modulation 40 %; crossfade 70 %'),
  'physical~tubebell': physicalCase('tubebell', 'modulation 50 %; vibrato 30 %', 'C4:2 G4:2'),
  'physical~beethree': physicalCase('beethree', 'modulation 70 %; crossfade 30 %; vibrato 40 %; vibrato-rate 7 Hz'),
  'physical~hevymetl': physicalCase('hevymetl', 'modulation 50 %; crossfade 60 %; vibrato 20 %', 'E2:2 A2:2'),
  'physical~percflut': physicalCase('percflut', 'modulation 40 %; vibrato 30 %'),
  'physical~fmvoices': physicalCase('fmvoices', 'vowel 60 %; modulation 50 %; vibrato 20 %', 'A3:2 E4:2'),
  'physical~modalbar': physicalCase('modalbar', 'preset vibraphone; hardness 70 %; position 30 %; stick 40 %; vibrato 25 %; vibrato-rate 4 Hz'),
  'physical~bandedwg': physicalCase('bandedwg', 'preset glass; pressure 60 %', 'C5:2 G5:2'),
  'physical~voicform': physicalCase('voicform', 'vowel 40 %; noise 20 %; vibrato 30 %; vibrato-rate 5 Hz', 'A3:2 D4:2'),
  'physical~mesh2d': physicalCase('mesh2d', 'size 60 %; position 30 %'),
  'physical~resonate': physicalCase('resonate', 'resonance 90 %'),
  'physical~modalbar-agogo': physicalCase('modalbar', 'preset agogo'),
  'physical~bandedwg-pluck': physicalCase('bandedwg', 'preset tuned-bar; pressure velocity'),
});
// the modal block (Elements): the twin in modal-core.mjs gives the float bits of the build (spec-tests/modal/render-cases.json, which also checks
// the audio inputs); these songs add the song path: the notes of a clip, the options as text, the seed and the gain
const MODAL_SONG = (body, melody = 'C4:1 E4:1 G4:1 C5:1') => 'composition "vec" { ample 1  tempo 120  master-seed 17 }' + NL + NL
  + 'midi-clip m at 1 for 1 {' + NL + '  melody ' + melody + NL + '  bars 1' + NL + '}' + NL
  + NL + 'modal fx {' + NL + '  from m.notes -> notes' + NL + body + '}' + NL + NL + 'master master {' + NL + '  tail off' + NL + '  from fx.audio -> audio' + NL + '}' + NL;
Object.assign(CONFORMANCE_SONGS, {
  modal: { song: MODAL_SONG('') },
  'modal~bow-strings': { song: MODAL_SONG('  model strings' + NL + '  bow 70 %' + NL + '  bow-speak 30 %' + NL + '  geometry 40 %' + NL + '  voices 3' + NL
    + '  space 100 %' + NL, 'C4:2 E4:2 G4:1 B4:1') },
  'modal~blow-string': { song: MODAL_SONG('  model string' + NL + '  blow 100 %' + NL + '  flow 30 %' + NL + '  contour 50 %' + NL + '  geometry 10 %' + NL
    + '  damping 100 %' + NL + '  strike 0 %' + NL) },
  'modal~strike-options': { song: MODAL_SONG('  mallet 100 %' + NL + '  strike-timbre 80 %' + NL + '  strike 100 %' + NL + '  velocity 50 %' + NL
    + '  legato on' + NL + '  serial 99' + NL + '  position 80 %' + NL + '  gain -6 dB' + NL) },
  'modal~ominous': { song: MODAL_SONG('  model ominous' + NL + '  low-cut 40 Hz' + NL + '  bow 10 %' + NL + '  position 60 %' + NL + '  contour 30 %' + NL,
    'C2:2 G2:2') },
  'modal~freeze': { song: MODAL_SONG('  space 190 %' + NL + '  mallet 30 %' + NL) },
  'modal~off': { song: MODAL_SONG('  enabled off' + NL) },
});
// the mda-epiano block: the twin in mda-epiano-core.mjs gives the float bits of the build (spec-tests/mda/epiano-cases.json and the compiled original,
// spec-tests/mda/epiano-reference.json); these songs add the song path: the notes of a clip, the options as text and the gain
const EPIANO_SONG = (body, melody = 'C4:1 E4:1 G4:1 C5:1') => 'composition "vec" { ample 1  tempo 120  master-seed 17 }' + NL + NL
  + 'midi-clip m at 1 for 1 {' + NL + '  melody ' + melody + NL + '  bars 1' + NL + '}' + NL
  + NL + 'mda-epiano fx {' + NL + '  from m.notes -> notes' + NL + body + '}' + NL + NL + 'master master {' + NL + '  tail off' + NL + '  from fx.audio -> audio' + NL + '}' + NL;
Object.assign(CONFORMANCE_SONGS, {
  'mda-epiano': { song: EPIANO_SONG('') },
  'mda-epiano~tremolo': { song: EPIANO_SONG('  preset tremolo' + NL + '  gain -6 dB' + NL + '  lfo-rate 80 %' + NL) },
  'mda-epiano~bright-few-voices': { song: EPIANO_SONG('  preset bright' + NL + '  polyphony 3 %' + NL + '  tune -20 cents' + NL + '  rounding nearest' + NL,
    'C3:0.5 G3:0.5 C4:0.5 E4:0.5 G4:1 C6:1') },
  'mda-epiano~off': { song: EPIANO_SONG('  enabled off' + NL) },
});
// the mda-dx10 block: the twin in mda-dx10-core.mjs gives the float bits of the build and of the compiled original (spec-tests/mda/dx10-reference.json)
const DX10_SONG = (body, melody = 'C4:1 E4:1 G4:1 C5:1') => EPIANO_SONG(body, melody).replace('mda-epiano fx {', 'mda-dx10 fx {');
Object.assign(CONFORMANCE_SONGS, {
  'mda-dx10': { song: DX10_SONG('') },
  'mda-dx10~organ-vibrato': { song: DX10_SONG('  preset chiff-organ' + NL + '  vibrato 60 %' + NL + '  gain -6 dB' + NL, 'C3:0.5 G3:0.5 C4:0.5 E4:0.5 G4:1 C6:1') },
  'mda-dx10~knobs': { song: DX10_SONG('  preset e-bass' + NL + '  octave 1' + NL + '  tune -30 cents' + NL + '  coarse 30 %' + NL + '  fine 70 %' + NL + '  mod-thru 40 %' + NL) },
  'mda-dx10~off': { song: DX10_SONG('  enabled off' + NL) },
});
// the opl block: the chip of the tracker core, so the twin gives the bits of the build. An ample 1 song keeps its take in 16 bits
const OPL_SONG = (body, melody = 'C4:1 E4:1 G4:1 C5:1') => EPIANO_SONG(body, melody).replace('mda-epiano fx {', 'opl fx {');
Object.assign(CONFORMANCE_SONGS, {
  opl: { song: OPL_SONG('') },
  'opl~organ-depths': { song: OPL_SONG('  preset wide-organ' + NL + '  gain -6 dB' + NL + '  voice { tremolo-depth high  vibrato-depth high }' + NL,
    'C3:0.5 G3:0.5 C4:0.5 E4:0.5 G4:1 C6:1') },
  'opl~operators': { song: OPL_SONG('  voice { feedback 5 }' + NL + '  op 1 { ratio 3  level 14  wave 1  decay 8 }' + NL
    + '  op 2 { attack 9  release 4  vibrato on  key-scale-level 2 }' + NL) },
  'opl~bytes-few-voices': { song: OPL_SONG('  file "21 31 4F 00 F2 D2 52 73 00 00 0C 00"' + NL + '  voice { voices 1 }' + NL, 'C4:0.5 E4:0.5 G4:0.5 C5:0.5 E5:1 C3:1') },
  'opl~off': { song: OPL_SONG('  enabled off' + NL) },
});
Object.assign(CONFORMANCE_PARAMS, CONFORMANCE_SONGS);

/** The block type of a conformance key ('pan~lfo' is a pan block). */
export const blockOf = (key) => String(key).split('~')[0];
export const CONFORMANCE_SECONDS = 0.4, CONFORMANCE_TEMPO = 120;

/**
 * The odd contexts (#2517): the base cases are all 4/4, 120 BPM, bar 1 and 44.1 kHz. One case of every block family whose reference reads the tempo,
 * the meter or the start bar is rendered again in each context below: another meter and tempo, a source that starts at a later bar, and once at the
 * preview rate. The input is a shorter signal at the rate of the build (a stereo file at another rate is mixed to mono by import-audio); like the
 * base cases the vector holds the frames of the signal.
 */
export const ODD_CONTEXTS = {
  'odd-7-8': { tempo: 173, meter: [7, 8], firstBar: 3, preview: false },
  'odd-3-4-preview': { tempo: 97, meter: [3, 4], firstBar: 2, preview: true },
};
export const ODD_SECONDS = 0.25, PREVIEW_RATE = 22050;
export const oddRate = (context) => (context.preview ? PREVIEW_RATE : RATE);
/** The quarter notes of a bar: 7/8 is 3.5. */
export const beatsOfMeter = ([numerator, denominator]) => (4 * numerator) / denominator;
/** The samples of one bar, as FixedAudio.SamplesPerBar of the engine works them out (whole numbers, rounded down). */
export const samplesPerBarOf = (rate, tempo, [numerator, denominator] = [4, 4]) => Math.floor((4 * numerator * 60 * rate * 1000) / (denominator * Math.round(tempo * 1000)));

/**
 * The case of each family that is rendered in the odd contexts: one with bar curves or a synced time where the family has one (they read the start
 * bar and the meter), else its plain case. 'delay~synced' exists only here. bus and mixer are left out: their --block take starts at bar 1, so with a
 * source at a later bar the window of the vector is silence (they are checked in 4/4 at bar 1 by the base cases).
 */
export const ODD_CASES = Object.fromEntries([
  ...['normalize', 'duck', 'trim~curve', 'convolution~curves', 'autotune~psola', 'chop~pattern', 'rewind',
    'pitch~curve', 'stretch~curve', 'granular', 'reverb~curves', 'gate', 'limiter', 'deesser~curve', 'eq', 'peq', 'delay~curves', 'distortion~curves',
    'chorus~synced-saw', 'flanger', 'phaser', 'scratch', 'pan~auto', 'width~curve', 'volume~auto', 'filter~sweep', 'compressor', 'ringmod~curves',
    'tremolo'].map((key) => [key, CONFORMANCE_PARAMS[key]]),
  ['delay~synced', { time: '1/8', feedback: '35', mix: '30' }],
]);

/**
 * The bar an effect block reads its curves from. The source of an odd case starts at context.firstBar, but today the engine reads the curves of an
 * effect block from the start of its own take, so a curve at bar 1 falls on the first sound of a source at bar 3 (the docs say "over the song": #2597).
 * The references get this bar, so the vectors check the engine as it is; when #2597 is decided this is the one place to change.
 */
export const ODD_EFFECT_FIRST_BAR = 1;

// a bend that comes with the notes (#2789): the build bends the take of every block that plays them (PitchBend.Apply), the sequencer its own notes
// (PitchBend.Notes). A curve of the clip in percent of bend_range, and the ;bend= of single notes (a glide to that many cents at the note's end).
const BEND_CURVE = '  bend auto(1:0, 1.5:-60, 2:100)' + NL + '  bend_range 3' + NL;
const BEND_NOTES = '  notes "1:0:1:60:100 1:1:1.5:64:100;bend=-300 1:2.5:1:67:90;bend=150 1:3.5:0.5:72:100"' + NL;
const withNoteBends = (song) => song.replace(/(midi-clip m at 1 for 1 \{\n)[^}]*?(  bars 1\n)/, (_, head, bars) => head + BEND_NOTES + bars);
Object.assign(CONFORMANCE_SONGS, {
  'bass~bend': { song: BASS_SONG('').replace(/(  bars 1\n)/, '$1' + BEND_CURVE) }, 'bass~bend-notes': { song: withNoteBends(BASS_SONG('')) },
  'macro~bend': { song: MACRO_SONG('').replace(/(  bars 1\n)/, '$1' + BEND_CURVE) }, 'macro~bend-notes': { song: withNoteBends(MACRO_SONG('')) },
  'modal~bend': { song: MODAL_SONG('').replace(/(  bars 1\n)/, '$1' + BEND_CURVE) },
  'mda-epiano~bend': { song: EPIANO_SONG('').replace(/(  bars 1\n)/, '$1' + BEND_CURVE) }, 'mda-dx10~bend-notes': { song: withNoteBends(DX10_SONG('')) },
  'opl~bend-notes': { song: withNoteBends(OPL_SONG('')) },
  'physical~bend': { song: PHYSICAL_SONG('').replace(/(  bars 1\n)/, '$1' + BEND_CURVE) },
  'sampler~bend': { ...SAMPLER('  gain -5 dB' + NL + SAMPLER_AMP), song: SAMPLER('  gain -5 dB' + NL + SAMPLER_AMP).song.replace(/(  bars 1\n)/, '$1' + BEND_CURVE) },
  'sequencer~bend': { song: SEQUENCER_SONG('  gain -5 dB' + NL).replace('1:1:1:64:100 1:2:1:67:100', '1:1:1:64:100;bend=-200 1:2:1:67:100;bend=300') },
});
Object.assign(CONFORMANCE_PARAMS, CONFORMANCE_SONGS);

/** The song twins of the blocks that play notes, each followed by the bend step of the build (PitchBend.Apply runs after every renderer with a midi input, #2789). */
export const BENT_SONG_KINDS = ['synth', 'sampler', 'piano', 'bass', 'guitar', 'vocoder', 'talkbox', 'macro', 'modal', 'physical', 'mda-epiano', 'mda-dx10',
  'opl'];
for (const kind of BENT_SONG_KINDS) {
  for (const table of [OFFLINE_REFERENCES, PARITY_REFERENCES]) {
    const render = table[kind];
    if (render) table[kind] = async (audio, params, ...rest) => (params?.song === undefined ? render(audio, params, ...rest) : bendSongTake(params.song, kind, await render(audio, params, ...rest)));
  }
}
