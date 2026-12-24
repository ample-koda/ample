// The operations of a tracker text: the twin of src/Ample.Tracker/Contract/TrackerEditCommand.cs and of the switch in
// Editing/TrackerEdit.cs. A field is its kind, a question mark when it can be null, and the value that it has when it is left out;
// a field without one has to be there.
import {
  blockEditsAmplify, blockEditsClear, blockEditsInstrument, blockEditsInterpolate,
  blockEditsRandomize, blockEditsReverse, blockEditsRotate, blockEditsShrink,
  blockEditsSpread, blockEditsSwap, blockEditsTranspose,
} from './block-edits.mjs';
import { cellEditsPaste, cellEditsSet, cellEditsSetMany, cellEditsType } from './cell-edits.mjs';
import { channelEditsAdd, channelEditsDelete, channelEditsDuplicate, channelEditsMove, channelEditsSet } from './channel-edits.mjs';
import { envelopeEditsPoint, envelopeEditsSet, envelopeEditsShape } from './envelope-edits.mjs';
import { findEditsReplace } from './find-edits.mjs';
import {
  instrumentEditsAdd, instrumentEditsDelete, instrumentEditsDuplicate, instrumentEditsMove,
  instrumentEditsOfSamples, instrumentEditsSet, instrumentEditsSetMap, instrumentEditsTransposeMap,
  instrumentEditsTuning,
} from './instrument-edits.mjs';
import {
  orderEditsAdd, orderEditsDelete, orderEditsDeleteList, orderEditsDuplicate,
  orderEditsInsert, orderEditsMakeUnique, orderEditsMove, orderEditsSet,
  orderEditsSetList,
} from './order-edits.mjs';
import {
  patternEditsAddEmpty, patternEditsDelete, patternEditsDeleteRows, patternEditsDuplicate,
  patternEditsInsertRows, patternEditsJoin, patternEditsRenumber, patternEditsResize,
  patternEditsSet, patternEditsSplit,
} from './pattern-edits.mjs';
import { pluginEditsDelete, pluginEditsMove, pluginEditsParameter, pluginEditsSet, pluginEditsSetState } from './plugin-edits.mjs';
import { repairEditsCleanUp } from './repair-edits.mjs';
import {
  sampleEditsAdd, sampleEditsDelete, sampleEditsDuplicate, sampleEditsFindLoop,
  sampleEditsMove, sampleEditsReplace, sampleEditsSet, sampleEditsSetCues,
  sampleEditsSetLoop, sampleEditsSetOpl, sampleEditsSlice,
} from './sample-edits.mjs';
import {
  settingEditsConvert, settingEditsSet, settingEditsSetMacro, settingEditsSetMessage,
  settingEditsSetProfile, settingEditsSetQuirk,
} from './setting-edits.mjs';
import {
  soundEditsCrop, soundEditsCrossfade, soundEditsCut, soundEditsDraw,
  soundEditsInsert, soundEditsMix, soundEditsNormalize, soundEditsRemoveDc,
  soundEditsResample, soundEditsReverse, soundEditsScale, soundEditsTo16Bit,
  soundEditsTo8Bit, soundEditsToMono, soundEditsToStereo, soundEditsUnroll,
} from './sound-edits.mjs';
import { tuningEditsAdd, tuningEditsDelete, tuningEditsSet } from './tuning-edits.mjs';

const op = (fields, run) => ({ fields, run });

export const findFields = { noteFrom: 'text? = null', noteTo: 'text? = null', instrumentFrom: 'int? = null', instrumentTo: 'int? = null',
  volumeLetter: 'text? = null', volumeFrom: 'int? = null', volumeTo: 'int? = null', effectLetter: 'text? = null', paramFrom: 'int? = null', paramTo: 'int? = null' };
export const replaceFields = { note: 'text? = null', noteDelta: 'int = 0', instrument: 'int? = null', instrumentDelta: 'int = 0',
  volume: 'text? = null', volumeDelta: 'int = 0', effect: 'text? = null', paramDelta: 'int = 0' };

export const operations = {
  set: op(
    {
      pattern: 'int', row: 'int', channel: 'int', note: 'text? = null', instrument: 'text? = null', volume: 'text? = null',
      effect: 'text? = null',
    },
    (s, c) => cellEditsSet(s, c.pattern, c.row, c.channel, c.note, c.instrument, c.volume, c.effect),
  ),
  'set-many': op({ cells: 'cells = []' }, (s, c) => cellEditsSetMany(s, c.cells)),
  'type-note': op(
    { pattern: 'int', row: 'int', channel: 'int', note: 'text', instrument: 'int = 0', volume: 'text? = null', jump: 'int = 1' },
    (s, c) => cellEditsType(s, c.pattern, c.row, c.channel, c.note, c.instrument, c.volume, c.jump),
  ),
  clear: op({ sel: 'selection' }, (s, c) => blockEditsClear(s, c.sel)),
  paste: op(
    { pattern: 'int', row: 'int', channel: 'int', block: 'text', mode: "text = 'overwrite'", fields: "text = 'nivep'" },
    (s, c) => cellEditsPaste(s, c.pattern, c.row, c.channel, c.block, c.mode, c.fields),
  ),
  transpose: op({ sel: 'selection', steps: 'int' }, (s, c) => blockEditsTranspose(s, c.sel, c.steps)),
  'change-instrument': op(
    { sel: 'selection', to: 'int? = null', delta: 'int = 0' },
    (s, c) => blockEditsInstrument(s, c.sel, c.to, c.delta),
  ),
  interpolate: op({ sel: 'selection', column: 'text' }, (s, c) => blockEditsInterpolate(s, c.sel, c.column)),
  amplify: op(
    {
      sel: 'selection', percent: 'number = 100', fadeIn: 'number? = null', fadeOut: 'number? = null', shape: "text = 'linear'",
      keep: 'flag = false',
    },
    (s, c) => blockEditsAmplify(s, c.sel, c.percent, c.fadeIn, c.fadeOut, c.shape, c.keep),
  ),
  randomize: op(
    { sel: 'selection', column: 'text', amount: 'int', seed: 'uint = 1' },
    (s, c) => blockEditsRandomize(s, c.sel, c.column, c.amount, c.seed),
  ),
  'reverse-rows': op({ sel: 'selection' }, (s, c) => blockEditsReverse(s, c.sel)),
  'swap-channels': op({ sel: 'selection', a: 'int', b: 'int' }, (s, c) => blockEditsSwap(s, c.sel, c.a, c.b)),
  grow: op({ sel: 'selection' }, (s, c) => blockEditsSpread(s, c.sel, 2)),
  shrink: op({ sel: 'selection' }, (s, c) => blockEditsShrink(s, c.sel)),
  spread: op({ sel: 'selection', factor: 'int' }, (s, c) => blockEditsSpread(s, c.sel, c.factor)),
  'find-replace': op(
    { find: 'find', replace: 'replace', sel: 'selection? = null', pattern: 'int? = null' },
    (s, c) => findEditsReplace(s, c.find, c.replace, c.sel, c.pattern),
  ),
  'insert-row': op(
    { pattern: 'int', row: 'int', channels: 'ints = []', mode: "text = 'shift'", count: 'int = 1' },
    (s, c) => patternEditsInsertRows(s, c.pattern, c.row, c.channels, c.mode, c.count),
  ),
  'delete-row': op(
    { pattern: 'int', row: 'int', channels: 'ints = []', mode: "text = 'shift'", count: 'int = 1' },
    (s, c) => patternEditsDeleteRows(s, c.pattern, c.row, c.channels, c.mode, c.count),
  ),
  rotate: op({ sel: 'selection', rows: 'int' }, (s, c) => blockEditsRotate(s, c.sel, c.rows)),
  'order-set': op({ order: 'int', pattern: 'int', sequence: 'int = 0' }, (s, c) => orderEditsSet(s, c.sequence, c.order, c.pattern)),
  'order-insert': op({ order: 'int', pattern: 'int', sequence: 'int = 0' }, (s, c) => orderEditsInsert(s, c.sequence, c.order, c.pattern)),
  'order-delete': op({ order: 'int', count: 'int = 1', sequence: 'int = 0' }, (s, c) => orderEditsDelete(s, c.sequence, c.order, c.count)),
  'order-move': op(
    { order: 'int', to: 'int', count: 'int = 1', sequence: 'int = 0' },
    (s, c) => orderEditsMove(s, c.sequence, c.order, c.to, c.count),
  ),
  'order-duplicate': op(
    { order: 'int', count: 'int = 1', sequence: 'int = 0' },
    (s, c) => orderEditsDuplicate(s, c.sequence, c.order, c.count),
  ),
  'make-unique': op({ order: 'int', sequence: 'int = 0' }, (s, c) => orderEditsMakeUnique(s, c.sequence, c.order)),
  'sequence-add': op({ name: "text = ''", copyOf: 'int = -1' }, (s, c) => orderEditsAdd(s, c.name, c.copyOf)),
  'sequence-delete': op({ sequence: 'int' }, (s, c) => orderEditsDeleteList(s, c.sequence)),
  'sequence-set': op(
    { sequence: 'int', name: 'text? = null', restart: 'int? = null', tempo: 'number? = null', speed: 'int? = null' },
    (s, c) => orderEditsSetList(s, c.sequence, c.name, c.restart, c.tempo, c.speed),
  ),
  'pattern-add': op({ rows: 'int = 64', name: "text = ''", at: 'int? = null' }, (s, c) => patternEditsAddEmpty(s, c.rows, c.name, c.at)),
  'pattern-delete': op({ pattern: 'int' }, (s, c) => patternEditsDelete(s, c.pattern)),
  'pattern-duplicate': op({ pattern: 'int' }, (s, c) => patternEditsDuplicate(s, c.pattern)),
  'pattern-split': op({ pattern: 'int', row: 'int' }, (s, c) => patternEditsSplit(s, c.pattern, c.row)),
  'pattern-join': op({ pattern: 'int', with: 'int' }, (s, c) => patternEditsJoin(s, c.pattern, c.with)),
  'pattern-resize': op({ pattern: 'int', rows: 'int', where: "text = 'end'" }, (s, c) => patternEditsResize(s, c.pattern, c.rows, c.where)),
  'pattern-set': op(
    {
      pattern: 'int', name: 'text? = null', color: 'text? = null', rowsPerBeat: 'int? = null', rowsPerMeasure: 'int? = null',
      swing: 'numbers? = null',
    },
    (s, c) => patternEditsSet(s, c.pattern, c.name, c.color, c.rowsPerBeat, c.rowsPerMeasure, c.swing),
  ),
  'patterns-renumber': op({}, (s) => patternEditsRenumber(s, false)),
  'patterns-remove-unused': op({}, (s) => patternEditsRenumber(s, true)),
  'channel-add': op({ at: 'int? = null', name: "text = ''" }, (s, c) => channelEditsAdd(s, c.at, c.name)),
  'channel-delete': op({ channel: 'int' }, (s, c) => channelEditsDelete(s, c.channel)),
  'channel-move': op({ channel: 'int', to: 'int' }, (s, c) => channelEditsMove(s, c.channel, c.to)),
  'channel-duplicate': op({ channel: 'int' }, (s, c) => channelEditsDuplicate(s, c.channel)),
  'channel-set': op(
    {
      channel: 'int', name: 'text? = null', pan: 'int? = null', volume: 'int? = null', surround: 'flag? = null',
      muted: 'flag? = null', plugin: 'int? = null', color: 'text? = null',
    },
    (s, c) => channelEditsSet(s, c.channel, c.name, c.pan, c.volume, c.surround, c.muted, c.plugin, c.color),
  ),
  'instrument-add': op(
    { name: "text = ''", sample: 'int = 0', at: 'int? = null' },
    (s, c) => instrumentEditsAdd(s, c.name, c.sample, c.at),
  ),
  'instrument-delete': op(
    { instrument: 'int', withSamples: 'flag = false' },
    (s, c) => instrumentEditsDelete(s, c.instrument, c.withSamples),
  ),
  'instrument-duplicate': op({ instrument: 'int' }, (s, c) => instrumentEditsDuplicate(s, c.instrument)),
  'instrument-move': op({ instrument: 'int', to: 'int' }, (s, c) => instrumentEditsMove(s, c.instrument, c.to)),
  'instrument-set': op(
    { instrument: 'int', field: 'text', value: 'text' },
    (s, c) => instrumentEditsSet(s, c.instrument, c.field, c.value),
  ),
  'map-set': op(
    { instrument: 'int', from: 'text', to: 'text', sample: 'int? = null', note: 'text? = null' },
    (s, c) => instrumentEditsSetMap(s, c.instrument, c.from, c.to, c.sample, c.note),
  ),
  'map-transpose': op(
    { instrument: 'int', steps: 'int', from: "text = 'C-0'", to: "text = 'B-9'" },
    (s, c) => instrumentEditsTransposeMap(s, c.instrument, c.steps, c.from, c.to),
  ),
  'envelope-set': op(
    { instrument: 'int', envelope: 'text', value: 'text' },
    (s, c) => envelopeEditsSet(s, c.instrument, c.envelope, c.value),
  ),
  'envelope-point': op(
    { instrument: 'int', envelope: 'text', action: 'text', point: 'int', tick: 'int = 0', value: 'int = 0' },
    (s, c) => envelopeEditsPoint(s, c.instrument, c.envelope, c.action, c.point, c.tick, c.value),
  ),
  'envelope-shape': op(
    { instrument: 'int', envelope: 'text', attack: 'int', decay: 'int', sustain: 'int', release: 'int' },
    (s, c) => envelopeEditsShape(s, c.instrument, c.envelope, c.attack, c.decay, c.sustain, c.release),
  ),
  'modulate-to-instruments': op({}, (s) => instrumentEditsOfSamples(s)),
  'instrument-tuning': op({ instrument: 'int', tuning: 'int' }, (s, c) => instrumentEditsTuning(s, c.instrument, c.tuning)),
  'sample-add': op({ path: 'text', name: "text = ''", at: 'int? = null' }, (s, c) => sampleEditsAdd(s, c.path, c.name, c.at)),
  'sample-replace': op({ sample: 'int', path: 'text' }, (s, c) => sampleEditsReplace(s, c.sample, c.path)),
  'sample-delete': op({ sample: 'int' }, (s, c) => sampleEditsDelete(s, c.sample)),
  'sample-duplicate': op({ sample: 'int' }, (s, c) => sampleEditsDuplicate(s, c.sample)),
  'sample-move': op({ sample: 'int', to: 'int' }, (s, c) => sampleEditsMove(s, c.sample, c.to)),
  'sample-set': op({ sample: 'int', field: 'text', value: 'text' }, (s, c) => sampleEditsSet(s, c.sample, c.field, c.value)),
  'loop-set': op(
    { sample: 'int', start: 'int', end: 'int', pingPong: 'flag = false', sustain: 'flag = false', firstWhole: 'flag = false' },
    (s, c) => sampleEditsSetLoop(s, c.sample, c.start, c.end, c.pingPong, c.sustain, c.firstWhole),
  ),
  'loop-find': op(
    { sample: 'int', within: 'int = 512', method: "text = 'match'", sustain: 'flag = false' },
    (s, c) => sampleEditsFindLoop(s, c.sample, c.within, c.method, c.sustain),
  ),
  'cues-set': op({ sample: 'int', cues: 'ints = []' }, (s, c) => sampleEditsSetCues(s, c.sample, c.cues)),
  slice: op(
    { sample: 'int', at: 'ints = []', parts: 'int = 0', to: "text = 'samples'" },
    (s, c) => sampleEditsSlice(s, c.sample, c.at, c.parts, c.to),
  ),
  'opl-set': op({ sample: 'int', field: 'text', value: 'text' }, (s, c) => sampleEditsSetOpl(s, c.sample, c.field, c.value)),
  crop: op({ sample: 'int', from: 'int', to: 'int' }, (s, c) => soundEditsCrop(s, c.sample, c.from, c.to)),
  'cut-range': op({ sample: 'int', from: 'int', to: 'int' }, (s, c) => soundEditsCut(s, c.sample, c.from, c.to)),
  silence: op({ sample: 'int', from: 'int', to: 'int' }, (s, c) => soundEditsScale(s, c.sample, c.from, c.to, 0, 0)),
  fade: op(
    { sample: 'int', from: 'int', to: 'int', start: 'number = 100', end: 'number = 0' },
    (s, c) => soundEditsScale(s, c.sample, c.from, c.to, c.start, c.end),
  ),
  'amplify-sample': op(
    { sample: 'int', percent: 'number', from: 'int = 0', to: 'int = -1' },
    (s, c) => soundEditsScale(s, c.sample, c.from, c.to, c.percent, c.percent),
  ),
  'normalize-sample': op({ sample: 'int', from: 'int = 0', to: 'int = -1' }, (s, c) => soundEditsNormalize(s, c.sample, c.from, c.to)),
  'reverse-sample': op({ sample: 'int', from: 'int = 0', to: 'int = -1' }, (s, c) => soundEditsReverse(s, c.sample, c.from, c.to)),
  invert: op({ sample: 'int', from: 'int = 0', to: 'int = -1' }, (s, c) => soundEditsScale(s, c.sample, c.from, c.to, -100, -100)),
  'remove-dc': op({ sample: 'int', from: 'int = 0', to: 'int = -1' }, (s, c) => soundEditsRemoveDc(s, c.sample, c.from, c.to)),
  'mix-paste': op(
    { sample: 'int', at: 'int', path: 'text', percent: 'number = 100' },
    (s, c) => soundEditsMix(s, c.sample, c.at, c.path, c.percent),
  ),
  insert: op({ sample: 'int', at: 'int', path: 'text' }, (s, c) => soundEditsInsert(s, c.sample, c.at, c.path)),
  'to-mono': op({ sample: 'int', use: "text = 'mix'" }, (s, c) => soundEditsToMono(s, c.sample, c.use)),
  'to-stereo': op({ sample: 'int' }, (s, c) => soundEditsToStereo(s, c.sample)),
  'to-8-bit': op({ sample: 'int', dither: 'flag = false', seed: 'uint = 1' }, (s, c) => soundEditsTo8Bit(s, c.sample, c.dither, c.seed)),
  'to-16-bit': op({ sample: 'int' }, (s, c) => soundEditsTo16Bit(s, c.sample)),
  resample: op({ sample: 'int', rate: 'int' }, (s, c) => soundEditsResample(s, c.sample, c.rate)),
  'crossfade-loop': op(
    { sample: 'int', frames: 'int', equalPower: 'flag = true', sustain: 'flag = false' },
    (s, c) => soundEditsCrossfade(s, c.sample, c.frames, c.equalPower, c.sustain),
  ),
  'unroll-ping-pong': op({ sample: 'int', sustain: 'flag = false' }, (s, c) => soundEditsUnroll(s, c.sample, c.sustain)),
  draw: op(
    { sample: 'int', at: 'int', values: 'ints = []', side: 'int = 0' },
    (s, c) => soundEditsDraw(s, c.sample, c.at, c.values, c.side),
  ),
  'tuning-add': op(
    { name: 'text', type: 'text', value: "text = ''", notes: 'int = 12', ratio: 'number = 2' },
    (s, c) => tuningEditsAdd(s, c.name, c.type, c.value, c.notes, c.ratio),
  ),
  'tuning-set': op(
    { tuning: 'int', name: 'text? = null', firstNote: 'int? = null', fineSteps: 'int? = null', ratios: 'text? = null' },
    (s, c) => tuningEditsSet(s, c.tuning, c.name, c.firstNote, c.fineSteps, c.ratios),
  ),
  'tuning-delete': op({ tuning: 'int' }, (s, c) => tuningEditsDelete(s, c.tuning)),
  'plugin-set': op(
    {
      slot: 'int', id: 'text? = null', name: 'text? = null', library: 'text? = null', mix: 'int? = null', gain: 'int? = null',
      dry: 'number? = null', to: 'int? = null', routing: 'text? = null', program: 'int? = null',
    },
    (s, c) => pluginEditsSet(s, c.slot, c.id, c.name, c.library, c.mix, c.gain, c.dry, c.to, c.routing, c.program),
  ),
  'plugin-parameter': op({ slot: 'int', index: 'int', value: 'number' }, (s, c) => pluginEditsParameter(s, c.slot, c.index, c.value)),
  'plugin-state': op({ slot: 'int', base64: 'text' }, (s, c) => pluginEditsSetState(s, c.slot, c.base64)),
  'plugin-delete': op({ slot: 'int' }, (s, c) => pluginEditsDelete(s, c.slot)),
  'plugin-move': op({ slot: 'int', to: 'int' }, (s, c) => pluginEditsMove(s, c.slot, c.to)),
  'song-set': op({ key: 'text', value: 'text' }, (s, c) => settingEditsSet(s, c.key, c.value)),
  'profile-set': op({ profile: 'text' }, (s, c) => settingEditsSetProfile(s, c.profile)),
  'quirk-set': op({ quirk: 'text', on: 'flag' }, (s, c) => settingEditsSetQuirk(s, c.quirk, c.on)),
  'message-set': op({ text: 'text' }, (s, c) => settingEditsSetMessage(s, c.text)),
  'macro-set': op({ macro: 'text', value: 'text' }, (s, c) => settingEditsSetMacro(s, c.macro, c.value)),
  'convert-format': op({ to: 'text' }, (s, c) => settingEditsConvert(s, c.to)),
  'clean-up': op(
    { samples: 'flag = true', instruments: 'flag = true', patterns: 'flag = true', orders: 'flag = true' },
    (s, c) => repairEditsCleanUp(s, c.samples, c.instruments, c.patterns, c.orders),
  ),
  // A repair reads the text itself: the facade runs it.
  fix: op({ code: 'text', line: 'int = -1' }, null),
};
