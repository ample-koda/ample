// One table of what the browser can do with each parameter of each block while a knob moves: 'param' (an AudioParam or worklet message: heard while it moves), 'rebuild' (the block
// is made again in the browser, heard a moment after the knob stops) or 'offline' (only a build changes it). It is read by the badge in the Advanced window, and a test checks that every
// name in it is a real parameter of the block's template. Blocks that are not in the table are 'offline': they need a build.
const CHANNELS = Array.from({ length: 16 }, (_, k) => [`gain${k + 1}`, `pan${k + 1}`]).flat();   // the level and the pan of one input of a mixer
const only = (...names) => ({ param: names });
const peqNames = Array.from({ length: 6 }, (_, k) => ['type', 'gain', 'hz', 'q', 'enabled'].map((part) => `band${k + 1}_${part}`)).flat();

export const LIVE_PARAMETERS = {
  volume: only('gain', 'left', 'right', 'left_gain', 'right_gain', 'mono'),
  eq: only('low_hz', 'high_hz', 'low', 'mid', 'high'),
  peq: only(...peqNames),
  filter: only('type', 'slope', 'cutoff', 'resonance', 'lfo_rate', 'lfo_sync', 'lfo_depth', 'lfo_shape'),
  compressor: only('threshold', 'ratio', 'attack', 'release', 'makeup', 'keyFilter'),
  duck: only('pattern', 'depth', 'release'),
  tremolo: only('shape', 'pattern', 'depth', 'sync', 'rate'),
  distortion: only('drive', 'mode', 'tone', 'level', 'mix'),
  delay: only('time', 'sync', 'feedback', 'mix'),
  reverb: only('size', 'decay', 'mix'),
  'reverb nectar': only(),   // the knobs of its sections go to the worklet as one message (live-chain.js nectarOf)
  chorus: only('depth', 'period', 'mix'),
  convolution: { param: ['predelay', 'level', 'mix'], rebuild: ['length', 'normalize', 'ir', 'file'] },
  pan: only('pan'),
  width: only('width'),
  phaser: only('stages', 'period', 'mix'),
  flanger: only('depth', 'period', 'feedback', 'mix'),
  gate: only('threshold', 'attack', 'hold', 'release'),
  limiter: only('ceiling', 'lookahead', 'release'),
  master: only('limiter'),
  deesser: only('frequency', 'threshold', 'ratio'),
  talkbox: { rebuild: '*' },   // its worklet is made from the block's options (talkbox-worklet.mjs): a turned knob makes it again
  bitcrusher: only('bits', 'downsample', 'mix'),
  basskit: only('drive', 'voicing', 'bass', 'sub'),
  orbitkick: only('drop', 'shape', 'start', 'finish', 'threshold', 'mix'),
  galactic: only('replace', 'brightness', 'detune', 'bigness', 'mix'),
  'mda-loudness': only('loudness', 'output', 'link'),
  'mda-subsynth': only('type', 'level', 'tune', 'dry', 'threshold', 'release'),
  'mda-leslie': only('speed', 'lo-width', 'lo-throb', 'hi-width', 'hi-depth', 'hi-throb', 'crossover', 'output', 'rotor-speed'),
  tape: only('input', 'tilt', 'shape', 'flutter', 'flutter-speed', 'bias', 'head-bump', 'head-frequency', 'output', 'dust'),
  mixer: only('gains', 'pan', 'mutes', 'solos', 'fader', 'fader-curve', ...CHANNELS),
  send: only('levels', 'level1', 'level2', 'level3', 'level4'),
  bus: only('gains', 'pan', 'gain', 'mute', 'solo', 'fader', 'fader-curve', ...CHANNELS),
  // made again in the browser (Fuse chain, live-local.js): every knob re-renders the block, a moment after you stop
  drums: { rebuild: '*' }, sampler: { rebuild: '*' }, cut: { rebuild: '*' }, fade: { rebuild: '*' }, shift: { rebuild: '*' }, reverse: { rebuild: '*' }, chop: { rebuild: '*' }, rewind: { rebuild: '*' }, scratch: { rebuild: '*' },
  click: { rebuild: '*' }, 'import-audio': { rebuild: '*' }, ambience: { rebuild: '*' }, join: { rebuild: '*' }, crossfade: { rebuild: '*' }, splitter: { rebuild: '*' },
  normalize: { rebuild: '*' }, autotune: { rebuild: '*' }, midi: { rebuild: '*' }, pitch: { rebuild: '*' }, vocoder: { rebuild: '*' }, trim: { rebuild: '*' }, silence: { rebuild: '*' }, stretch: { rebuild: '*' }, granular: { rebuild: '*' }, denoise: { rebuild: '*' }, sequencer: { rebuild: '*' }, synth: { rebuild: '*' }, piano: { rebuild: '*' }, bass: { rebuild: '*' }, guitar: { rebuild: '*' },
  transpose: { rebuild: '*' }, chord: { rebuild: '*' }, quantize: { rebuild: '*' }, 'midi-humanize': { rebuild: '*' }, arpeggiator: { rebuild: '*' }, strum: { rebuild: '*' },
  marbles: { rebuild: '*' },
};

/** 'param' | 'rebuild' | 'offline' for one parameter of a block type. */
export function parameterLive(type, name) {
  const entry = LIVE_PARAMETERS[type];
  if (!entry) return 'offline';
  if (entry.param?.includes(name) || (name === 'enabled' && entry.param)) return 'param';   // the bypass of a live block is a crossfade
  if (entry.rebuild === '*' || entry.rebuild?.includes(name)) return 'rebuild';
  return 'offline';
}

export const LIVE_BADGES = {
  param: { text: 'live', title: 'Moves live: you hear it while the knob turns (approximate; the build is the truth)' },
  rebuild: { text: 're-renders', title: 'Re-renders in the browser: you hear the change a moment after the knob stops' },
  offline: { text: 'needs build', title: 'Heard after a build: the browser cannot play this parameter live' },
};

// The template of a live block type: 'reverb nectar' is the live variant of the reverb block and has no template of its own (live-chain-model.mjs). One rule for the node test and the spec.
export const templateOf = (type) => type.replace(/ nectar$/, '');
