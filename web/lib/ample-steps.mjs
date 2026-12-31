// The upgrade steps of AmpleVersions as the browser applies them to the parameters of one block (AmpleVersions.ForBuild): an ample 1 song plays as 0.1.32 did.
// The drum grid and the default kit are applied where a drums block is played (playParams in drum-grid.mjs), because the grid step must run once.
import { oldRangeParams } from './old-ranges.mjs';
import { OLD_CHOICES, oldChoiceReadAs } from './old-choices.mjs';
import { blockVersion, CURRENT_VERSION, LEGACY_KITS, songVersion } from './drum-grid.mjs';
import { LEGACY_OVERSAMPLE } from './distortion-core.mjs';
import { tiesRestrike } from './note-frames.mjs';
import { hasRoomCurve, ROOM_LEGACY, takesRoomLine } from './room-curves.mjs';
import { keepLoopCountLegacy } from './clip-loop.mjs';
import { keepFileStartLegacy } from './file-start.mjs';
import { keepDelayTimeLegacy } from './delay-time.mjs';
import { serverDb } from './server-int.mjs';
import { SOUND_LEGACY } from './sound-words.mjs';
import { keepHelperBarsLegacy } from './helper-bars.mjs';
import { keepTiedBendsLegacy } from './tied-bends.mjs';
import { canonicalParams, CURVE_CALL_SPACE_FROM, keepCurveCallsLegacy } from './curve-calls.mjs';

// the physical models whose sound the tuning changes (PhysicalTuning.Models)
/** The sets whose file names are 12 semitones off the sound (SetTuning.cs): the packs by name; a project folder may be a copy, which only its files tell (the server decides). */
const SET_TYPES = new Set(['bass', 'piano', 'guitar']);
const SHIFTED_PACKS = new Set([
  'pack:free/growlybass/sustain', 'pack:free/black-and-blue-basses/babyblue', 'pack:free/black-and-blue-basses/darkblack',
  'pack:free/black-and-green-guitars/green-electric', 'pack:free/osiris-piano/upright',
]);
/** SetTuning.MayShift: a shifted pack, or a project folder (not a pack, not an .sfz file). */
export function mayShiftSet(value) {
  const v = String(value ?? '').replace(/\s#.*$/, '').trim().replace(/^"|"$/g, '').trim().replace(/\\/g, '/').replace(/\/+$/, '').toLowerCase();
  return SHIFTED_PACKS.has(v) || (!v.startsWith('pack:') && v.includes('/') && !v.endsWith('.sfz'));
}

/** The word that keeps the built-in beats of a drums block on the step, as ample 1 and 2 played them (DrumFeel.Legacy). */
export const DRUM_FEEL_LEGACY = 'ample-legacy-v0.2.2';
const cleanWord = (value) => String(value ?? '').replace(/\s#.*$/, '').trim().replace(/^"|"$/g, '').trim();
/** DrumFeel.Moved: a value that is not 0 (a curve or a control counts as moving). */
export function drumFeelMoved(params, name) {
  const value = cleanWord(params?.[name]).replace(/[%\s]+$/, '');
  return value !== '' && !(/^[-+]?(\d+\.?\d*|\.\d+)(e[-+]?\d+)?$/i.test(value) && Number(value) === 0);
}
/** DrumFeel.KeepLegacy: a drums block of the built-in sound (LEGACY_KITS) that humanizes needs the legacy word to keep its ample 2 sound (swing moves no hit of the beats). */
export function drumFeelLegacy(params) {
  const kit = cleanWord(params?.kit);
  return LEGACY_KITS.includes(kit) && drumFeelMoved(params, 'humanize');
}
/** DrumFeel.Moves for the parameters as played (after the steps): the built-in beats follow swing and humanize unless the block says the legacy word. */
export const drumFeelMoves = (params) => cleanWord(params?.feel).toLowerCase() !== DRUM_FEEL_LEGACY;

/** The word that keeps the platform's maths of ample 1 and 2 (MathReading.Legacy). */
export const MATH_LEGACY = 'ample-legacy-v0.2.2';
/** The block types whose samples depend on the maths (MathReading.Types). */
export const MATH_TYPES = new Set(['ace-music', 'ai-voice', 'ambience', 'autotune', 'bass', 'convolution', 'denoise', 'drum-voice',
  'drums', 'gm', 'granular', 'guitar', 'import-audio', 'macro', 'mda-dx10', 'mda-epiano', 'mda-piano', 'miauw', 'midi-render', 'modal',
  'normalize', 'orbitkick', 'physical', 'piano', 'pitch', 'rewind', 'ringmod', 'sampler', 'sequencer', 'speech', 'synth',
  'talkbox', 'trim', 'vocoder']);
/** MathReading.IsExact for the parameters as played (after the steps): the engine's own maths unless the block says the legacy word. */
export const mathIsExact = (params) => cleanWord(params?.math).toLowerCase() !== MATH_LEGACY;

export const TUNING_MODELS = new Set(['stifkarp', 'flute', 'saxofony', 'blowhole', 'bowed', 'plucked', 'sitar', 'mandolin', 'guitar', 'percflut']);

/**
 * The parameters a live chain plays for a graph node ({ tpl, hasSections, params }) of a song of `version`: its written values with the knob changes on top,
 * read through the steps (review P2-6 of #2021: every block, not only the sampler and the note effects). The steps give the same values when applied again.
 */
export const playedParams = (node, override = {}, version = CURRENT_VERSION) =>
  stepParams(node?.tpl, { ...(node?.params || {}), ...override }, { sections: Boolean(node?.hasSections), version: blockVersion(node, version), model: node?.saturationModel ?? null });

/**
 * A block as a preview plays it: the node with the values it has in the build (playedParams for the version its song says). Everything in the browser that makes sound
 * from one block outside the board's own chain takes its values from here; the values as written are for what shows or edits them.
 * project is the composition line of the document model.
 */
export const playedNode = (node, project) => ({ ...node, params: playedParams(node, {}, songVersion(project)) });

/**
 * True when a piano or sampler node of a song of `version` strikes every piece of a tied note again (twin of TieJoin.Restrikes): its played parameters say
 * ties restrike, which an ample 1 block without a word gets from the steps. Every browser player of a piano asks this, never the raw parameters.
 */
export const restrikesTies = (node, version) => tiesRestrike(playedParams(node, {}, version));

/**
 * The parameters of a block of a song of `version` as the build reads them (all steps except the drum ones). A block with sections reads as ample 2 or later
 * (blockVersion), so the ample 1 steps never reach it and the steps from ample 2 on do. `model`: the saturation model of a distortion (DistortionVersions.ModelOf,
 * sent by the server as saturationModel), or null for the plain distortion.
 */
export function stepParams(type, params, { sections = false, version = CURRENT_VERSION, model = null } = {}) {
  const read = blockVersion({ tpl: type, hasSections: sections }, version);
  // from ample 4 a curve call with a space before its bracket is the call (CurveCalls.Canonical); an older block keeps its text, so its sound
  if (read >= CURVE_CALL_SPACE_FROM) params = canonicalParams(params, type);
  if (read >= CURRENT_VERSION || !params) return params;
  let out = read < 2 ? oneToTwo(type, params, { sections, version }) : params;
  if (read < 3) out = twoToThree(type, out, model);
  return threeToFour(type, out, sections);
}

/** The blocks of AmpleVersions.FloatInputTypes: their take rule changed in ample 4. */
export const FLOAT_INPUT_TYPES = new Set(['eq', 'bitcrusher', 'filter', 'deesser', 'width', 'duck', 'stretch', 'pitch']);
/** The blocks of SfzKeys.Word: they can play an SFZ file. */
const SFZ_TYPES = new Set(['sampler', 'drums', 'bass', 'piano', 'guitar', 'sequencer']);
/** The packs whose shift starts at ample 4 (SetTuning.PacksShiftedFrom(4)). */
const SHIFTED_FROM_4 = new Set(['pack:free/vsco-2-ce/violin-pizzicato']);
/** SetTuning.Legacy030 and AmpleVersions.FloatInputLegacy: the words that keep the reading of ample 3 (v0.3.0). */
export const LEGACY_030 = 'ample-legacy-v0.3.0';

// the steps from ample 3 to ample 4 (sound choices; the build keeps the old sound of an ample 3 song)
function threeToFour(type, params, sections) {
  let out = params;
  // an effect whose take was float only after a float input in ample 3 (ample 4: float by type): takes ample-legacy-v0.3.0 (AmpleVersions.KeepFloatByInput)
  if (FLOAT_INPUT_TYPES.has(type) && !sections && out.takes === undefined) out = { ...out, takes: LEGACY_030 };
  // a bass, piano or guitar read the names of violin-pizzicato as written in ample 3 (ample 4: one octave up): tuning ample-legacy-v0.3.0 (SetTuning.KeepLegacy030)
  if (SET_TYPES.has(type) && out.tuning === undefined && mayShiftSetFrom4(out.set)) out = { ...out, tuning: LEGACY_030 };
  // a delay or reverb with a curve on its time, feedback, size or decay, or a distortion with a curve on its mix, played its default on a float take in ample 3:
  // curves ample-legacy-v0.3.0 (RoomCurves.KeepLegacy)
  if (takesRoomLine(type, sections) && out.curves === undefined && hasRoomCurve(type, out)) out = { ...out, curves: ROOM_LEGACY };
  // a sequencer squeezed four quarters into every bar of its channels in ample 3 (ample 4: the song's meter): meter ample-legacy-v0.3.0
  // (SequencerMeter.KeepLegacy030; the build writes it only outside 4/4, where it is heard)
  if (type === 'sequencer' && out.meter === undefined) out = { ...out, meter: LEGACY_030 };
  // a clip with a pipeline and loop N played N times N in ample 3: loop-count ample-legacy-v0.3.1 (LoopCount.KeepLegacy)
  out = keepLoopCountLegacy(type, out);
  // a length in bars that the note language works out was four beats a bar in ample 3: helper-bars ample-legacy-v0.3.2 (HelperBars.KeepLegacy; the build writes it outside 4/4 only)
  out = keepHelperBarsLegacy(type, out);
  // the offset of a WAV of 24 bits or more was counted the other way in ample 3: file-start ample-legacy-v0.3.2 (FileStart.KeepLegacy)
  out = keepFileStartLegacy(type, out);
  // a stereo file at another rate, or deeper than 16 bits in a loop, was mono in ample 3: file-read ample-legacy-v0.3.2 (FileRead.Word)
  if ((type === 'import-audio' || type === 'ambience') && out['file-read'] === undefined) out = { ...out, 'file-read': SOUND_LEGACY };
  // a long time of a delay with sections did not fit in ample 3: long-time ample-legacy-v0.3.2 (DelayTime.Word)
  out = keepDelayTimeLegacy(type, out, sections, (time) => Math.min(200000, Math.max(100, Math.round(serverDb(time, 250) * 100))));
  // a gate and a limiter without sections did not listen to their key in ample 3: key-input ample-legacy-v0.3.2 (KeyInput.Word; the build writes it only where a key is connected)
  if ((type === 'gate' || type === 'limiter') && !sections && out['key-input'] === undefined) out = { ...out, 'key-input': SOUND_LEGACY };
  // a send laid every sound on bar 1 in ample 3 (InputPlaces.Word; the build writes it only where a sound begins later)
  if (type === 'send' && out['input-place'] === undefined) out = { ...out, 'input-place': SOUND_LEGACY };
  // a limiter with sections found the peaks between the samples with a short filter in ample 3 (TruePeakFilter.Word; the build writes it only where true-peak is on)
  if (type === 'limiter' && sections && out['true-peak-filter'] === undefined) out = { ...out, 'true-peak-filter': SOUND_LEGACY };
  // the steps of a chop were all as long as the first in ample 3 (StepGrid.Word), and a width kept the first number of an expression over a control (WidthControl.Word)
  if (type === 'chop' && out['step-grid'] === undefined) out = { ...out, 'step-grid': SOUND_LEGACY };
  if (type === 'width' && !sections && out['width-control'] === undefined) out = { ...out, 'width-control': SOUND_LEGACY };
  // a bowed modal grew without end on some notes in ample 3 (BowLoop.Word), a velvet flute fell away above g5 (HighNotes.Word) and the built-in tones of a
  // sequencer were twice as loud (ToneLevel.Word)
  if (type === 'modal' && out['bow-loop'] === undefined) out = { ...out, 'bow-loop': SOUND_LEGACY };
  if (type === 'physical' && out['high-notes'] === undefined) out = { ...out, 'high-notes': SOUND_LEGACY };
  if (type === 'sequencer' && out['tone-level'] === undefined) out = { ...out, 'tone-level': SOUND_LEGACY };
  // the <control> of an SFZ file did not move its keys in ample 3 (SfzKeys.Word; the build reads the file and writes the word only where it does)
  if (SFZ_TYPES.has(type) && out['sfz-keys'] === undefined && Object.values(out).some((v) => /\.sfz/i.test(String(v)))) out = { ...out, 'sfz-keys': SOUND_LEGACY };
  // the bend of a tied note began again in every piece in ample 3, and outside 4/4 the bends of a clip did not lie on their notes: bends ample-legacy-v0.3.1
  // (TiedBends.KeepLegacy; the build knows the song and leaves out a pipeline that cannot bend)
  out = keepTiedBendsLegacy(type, out);
  // a curve call with a space before its bracket was no curve in ample 3: curve-calls ample-legacy-v0.3.0 (CurveCalls.KeepLegacy)
  out = keepCurveCallsLegacy(out, type);
  return out;
}

/** SetTuning.KeepLegacy030 without facts: the pizzicato pack, or a project folder (not a pack, not an .sfz file) that may be a copy of it. */
export function mayShiftSetFrom4(value) {
  const v = String(value ?? '').replace(/\s#.*$/, '').trim().replace(/^"|"$/g, '').trim().replace(/\\/g, '/').replace(/\/+$/, '').toLowerCase();
  return SHIFTED_FROM_4.has(v) || (!v.startsWith('pack:') && v.includes('/') && !v.endsWith('.sfz'));
}

// the steps from ample 2 to ample 3 (a block that reads as ample 2 or older)
function twoToThree(type, params, model) {
  let out = params;
  // 2 -> 3: a delay-llama bent its peaks with a soft knee in ample 2 (ample 3: limit clean): the step writes limit ample-legacy-v0.2.2 (LlamaLimit.KeepKnee)
  if (type === 'delay-llama' && out.limit === undefined) {   // also a block switched off: switched on again, it keeps the reading of its song
    out = { ...out, limit: 'ample-legacy-v0.2.2' };
  }
  // 2 -> 3: a physical string or wind played the lengths of STK in ample 2 (ample 3: tuning exact): tuning ample-legacy-v0.2.2 (PhysicalTuning.KeepLegacy)
  if (type === 'physical' && out.tuning === undefined && TUNING_MODELS.has(String(out.model ?? '').replace(/\s#.*$/, '').trim().replace(/^"|"$/g, '').trim())) {
    out = { ...out, tuning: 'ample-legacy-v0.2.2' };
  }
  // 2 -> 3: a bass, piano or guitar read the file names of a set as written in ample 2 (ample 3: tuning exact for growlybass and the other shifted sets):
  // the step writes tuning ample-legacy-v0.2.2 where the set may be one (SetTuning.KeepLegacy without facts)
  if (SET_TYPES.has(type) && out.tuning === undefined && mayShiftSet(out.set)) out = { ...out, tuning: 'ample-legacy-v0.2.2' };
  // 2 -> 3: ample 2 shaped a distortion at four points on a line (ample 3: 4x): the step writes oversample ample-legacy-v0.2.2 (DistortionVersions.KeepOldShaping);
  // a block with a saturation model does not run the plain distortion and is left as it is (oversample next to a model is an error there)
  if (type === 'distortion' && out.oversample === undefined && !model) out = { ...out, oversample: LEGACY_OVERSAMPLE };
  // 2 -> 3: humanize moves the built-in beat-A and beat-B in ample 3 (feel all); ample 2 kept them on the step: feel ample-legacy-v0.2.2 (DrumFeel.KeepLegacy)
  if (type === 'drums' && out.feel === undefined && drumFeelLegacy(out)) out = { ...out, feel: DRUM_FEEL_LEGACY };
  // 2 -> 3: ample 2 counted the notes of midi, gm and midi-render in bars of four quarters (ample 3: the song's meter): meter ample-legacy-v0.2.2
  // (MidiMeter.KeepLegacy; the build writes it only outside 4/4, where it is heard; in 4/4 the two read the same)
  if ((type === 'midi' || type === 'gm' || type === 'midi-render') && out.meter === undefined) out = { ...out, meter: 'ample-legacy-v0.2.2' };
  // 2 -> 3: the gm channels of a sequencer counted four quarters as well (SequencerMeter.KeepLegacy)
  if (type === 'sequencer' && out.meter === undefined) out = { ...out, meter: 'ample-legacy-v0.2.2' };
  // 2 -> 3: a block makes its samples with the engine's own maths in ample 3 (math exact); ample 2 used the platform's C library: math ample-legacy-v0.2.2
  // (MathReading.KeepLegacy, for every type of MathReading.Types)
  if (MATH_TYPES.has(type) && out.math === undefined) out = { ...out, math: MATH_LEGACY };
  return out;
}

// the steps from ample 1 to ample 2 (a block that reads as ample 1 only)
function oneToTwo(type, params, { sections, version }) {
  let out = oldRangeParams(type, params, { sections, version });
  // a sampler, a piano and a sample-set bass with slides struck every piece of a tied note again in 0.1.32 (ample 2 joins them): the step writes ties restrike
  if ((type === 'sampler' || type === 'piano' || type === 'bass') && out.ties === undefined) out = { ...out, ties: 'restrike' };
  // a synth (and a tied slide of gm and midi-render) joined only on the exact frame in 0.1.32 (ample 2 allows TIE_JOIN_FRAMES): ties ample-legacy-v0.1.32
  if ((type === 'synth' || type === 'gm' || type === 'midi-render') && out.ties === undefined) out = { ...out, ties: 'ample-legacy-v0.1.32' };
  // an arpeggiator gave every step of a tied piece its tie mark in 0.1.32 (ample 2 takes a tied note as one held note): ties join
  if (type === 'arpeggiator' && out.ties === undefined) out = { ...out, ties: 'join' };
  // a strum and a humanize moved the piece of a tied note like any other note in 0.1.32, so it was struck again (ample 2 leaves it with its note): ties restrike
  if ((type === 'strum' || type === 'midi-humanize') && out.ties === undefined) out = { ...out, ties: 'restrike' };
  // humanize and quantize held a moved note below four beats in 0.1.32, whatever the meter
  if ((type === 'midi-humanize' || type === 'quantize') && out.meter === undefined) out = { ...out, meter: 'ample-legacy-v0.1.32' };
  // a master ended the song at its last bar in ample 1 (ample 2 lets it run on until it is quiet): the step writes tail off (AmpleVersions.KeepNoTail)
  if (type === 'master' && out.tail === undefined) out = { ...out, tail: 'off' };
  // a word a choice does not take was read as 0.1.32 read it (spec/old-choices.json); ample 2 refuses it (AMP2104)
  for (const name of Object.keys(OLD_CHOICES[type] || {})) {
    if (typeof out[name] !== 'string') continue;
    const word = out[name].trim().replace(/^"|"$/g, ''), quoted = out[name].trim().startsWith('"');
    if (!word || word.includes('(') || word.startsWith('ctl:')) continue;
    const read = oldChoiceReadAs(type, name, word, out, quoted);
    if (read !== null && read !== word) out = { ...out, [name]: read };
  }
  return out;
}
