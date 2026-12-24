// The take format of every block type (twin of TakePrecision.cs): what a block reads and writes between blocks, 'pcm16' or 'float'.
// A block gets a float path by changing its entry here and in C#; nothing else decides. test/take-precision.test.mjs compares it with the spec.

const SIXTEEN_BIT = [
  'ace-music', 'ai-voice', 'arpeggiator', 'choir', 'chord',
  'curve',
  'fire', 'follow', 'group', 'lyrics',
  'map', 'marbles', 'meter', 'midi-clip',
  'midi-humanize', 'mood-scene',
  'quantize', 'scorer',
  'strum', 'transpose', 'variants', 'voice-clone',
];

/** The block types with a float path from ample 3 on (not in the legacy four); TakePrecision.FloatFromFour. */
/** The instruments with a float output stage in ample 3 (TakePrecision.FloatInstruments). */
export const FLOAT_INSTRUMENTS = ['mda-dx10', 'opl', 'mda-epiano', 'mda-piano', 'modal', 'physical', 'import-audio', 'import-amplet'];

/** The effects whose sections path is float on its own (TakePrecision.SectionFloat). */
export const SECTION_FLOAT = [];

/** The effects with a float path for every form of the block (TakePrecision.FloatNative). */
export const FLOAT_NATIVE = [
  'duck', 'pan', 'rewind', 'normalize', 'tape', 'deesser', 'gate', 'limiter',
  'compressor', 'eq', 'bitcrusher', 'distortion', 'denoise', 'filter', 'peq', 'delay',
  'flanger', 'phaser', 'chorus', 'convolution',
  'granular',
  'galactic',
  'mda-leslie',
  'talkbox', 'vocoder',
  'delay-llama',
  'autotune',
  'pitch', 'stretch',
  'reverb',
  'width', 'tremolo', 'ringmod', 'mda-loudness', 'chop', 'mda-subsynth',
  'sampler', 'drums', 'drum-voice', 'bass', 'piano', 'guitar', 'gm', 'midi', 'midi-render', 'sequencer', 'tracker',
  'miauw', 'speech', 'click', 'ambience', 'basskit', 'orbitkick', 'master', 'scratch', 'plugin-instrument', 'plugin-effect',
  'macro', 'region-merge',
];

const FLOAT_FROM_FOUR = ['cut', 'join', 'reverse', 'fade', 'crossfade', 'send', 'splitter', 'silence', 'shift', 'trim'];

export const TAKE_TABLE = Object.freeze(Object.fromEntries([
  ...SIXTEEN_BIT.map((type) => [type, Object.freeze({ reads: 'pcm16', writes: 'pcm16', needsSections: false, inLegacy: false })]),
  ...FLOAT_INSTRUMENTS.map((type) => [type, Object.freeze({ reads: 'float', writes: 'float', needsSections: false, inLegacy: false })]),
  ...FLOAT_NATIVE.map((type) => [type, Object.freeze({ reads: 'float', writes: 'float', needsSections: false, inLegacy: false })]),
  ...SECTION_FLOAT.map((type) => [type, Object.freeze({ reads: 'float', writes: 'float', needsSections: true, inLegacy: false })]),
  ...FLOAT_FROM_FOUR.map((type) => [type, Object.freeze({ reads: 'float', writes: 'float', needsSections: false, inLegacy: false })]),
  ...['mixer', 'bus', 'volume'].map((type) => [type, Object.freeze({ reads: 'float', writes: 'float', needsSections: false, inLegacy: true })]),
  ['synth', Object.freeze({ reads: 'pcm16', writes: 'float', needsSections: true, inLegacy: true, allIgnoresSections: true })],
]));

/** The mode of a song from the project of the document: 'none', 'legacy' (four blocks) or 'all' (ample 3). */
export function floatModeOf(project) {
  if ((project?.floatAll ?? project?.FloatAll) === true) return 'all';
  return (project?.floatTakes ?? project?.FloatTakes) === true ? 'legacy' : 'none';
}

/** Whether a block gives a float take (TakePrecision.Makes). */
export function makesFloat(type, sections, mode) {
  const entry = TAKE_TABLE[type];
  if (!entry || mode === 'none') return false;
  if (mode === 'legacy' && !entry.inLegacy) return false;
  return entry.writes === 'float' && (!entry.needsSections || sections === true || (mode === 'all' && entry.allIgnoresSections === true));
}

/** The first block of a chain that reads 16 bits after a float block (TakePrecision.FirstRounding), or null. */
export function firstRounding(chain, mode) {
  let floating = false;
  for (const type of chain) {
    const makes = makesFloat(type, true, mode);
    if (floating && !makes && TAKE_TABLE[type]?.reads === 'pcm16') return type;
    floating = makes;
  }
  return null;
}

/** The mode of one block: its own takes 16 / takes float (ample 3) replaces the mode of the song (TakePrecision.BlockMode). */
export function blockMode(song, word) {
  const w = typeof word === 'string' ? word.trim().replace(/^"|"$/g, '') : null;
  return w === '16' ? 'none' : w === 'float' ? 'all' : song;
}

/** AmpleVersions.FloatByTypeFrom: from this version the effects of FLOAT_BY_INPUT are float by block type alone. */
export const FLOAT_BY_TYPE_FROM = 4;

/** The effects that in ample 3 make a float take only from a float input (TakePrecision.FloatByInput). */
export const FLOAT_BY_INPUT = ['eq', 'bitcrusher', 'filter', 'deesser', 'width', 'duck'];

const isAuto = (text) => /^\s*(auto|lfo|env|fadein|fadeout)\(/.test(String(text ?? ''));
const LFO_RATES = new Set(['1/1', '1/2', '1/4', '1/8', '1/16', '1/32', '1/4t', '1/8t', '1/16t']);

/** Whether a filter with these values takes the moving path (AudioEffects.FilterMoves): the one that keeps the input guard of v0.3.0. */
export function filterMoves(params) {
  const text = (name) => String(params?.[name] ?? '').trim().replace(/^"|"$/g, '');
  const depth = Number.parseFloat(text('lfo_depth')), lfoOn = LFO_RATES.has(text('lfo_rate')) && ((Number.isFinite(depth) && depth > 0) || isAuto(text('lfo_depth')));
  const resonance = Number.parseFloat(text('resonance').replace('%', ''));
  return isAuto(text('cutoff')) || lfoOn || (Number.isFinite(resonance) && resonance > 0) || isAuto(text('resonance')) || ['bandpass', 'notch'].includes(text('type'))
    || ['24', '36', '48'].includes(text('slope'));
}

/** AmpleVersions.FloatInputLegacy: a block's takes word that keeps the take rule of v0.3.0 (float only after a float input) in ample 4 or later. */
export const FLOAT_INPUT_LEGACY = 'ample-legacy-v0.3.0';

/** AmpleVersions.FloatRuleVersion: the version whose take rule a block follows (ample 3 at most when it says takes ample-legacy-v0.3.0). */
export const floatRuleVersion = (takes, version) => {
  const v = Number.isInteger(version) ? version : 1;
  return String(takes ?? '').replace(/\s#.*$/, '').trim().replace(/^"|"$/g, '').trim().toLowerCase() === FLOAT_INPUT_LEGACY ? Math.min(v, FLOAT_BY_TYPE_FROM - 1) : v;
};

/** Whether Build makes the take of a block float only after a float input in a song of this version (TakePrecision.NeedsFloatInput): a 16-bit input gives a 16-bit take. */
export const needsFloatInput = (type, version, params, hasSections = false) => FLOAT_BY_INPUT.includes(type) && !hasSections
  && floatRuleVersion(params?.takes, version) < FLOAT_BY_TYPE_FROM && (type !== 'filter' || filterMoves(params));
