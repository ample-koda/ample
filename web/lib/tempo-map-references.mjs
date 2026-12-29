// Conformance songs with later tempos and meters (OD-11): the block 'fx' of each is built by the engine (tools/gen-tempo-map-vectors.mjs) and rendered by the browser twin on the clock of
// the song (clock-instruments.mjs); web/lib/test/tempo-map-clock.test.mjs compares the two sample for sample. Node-safe.
import { renderOnClock } from './clock-instruments.mjs';
import { SongClock } from './song-clock.mjs';
import { songMasterSeed, songNotes } from './dsp-song-render.mjs';
import { loadNodeWaves } from './mda-epiano-core.mjs';
import { loadNodeTables } from './macro-tables.mjs';
import { loadNodeSamples } from './modal-core.mjs';
import { renderSeed } from './stable-rng.mjs';
import { previewOnClock } from './clock-preview.mjs';
import { clickOnClock } from './clientside-click.mjs';
import { songFiles } from './dsp-song-files.mjs';
import { setFloatAll } from './float-all.mjs';
import { buildChannels } from './dsp-song-sources.mjs';
import { importOnClock, ambienceOnClock } from './file-source-on-clock.mjs';
import { oplBlockOf } from './opl-song.mjs';
import { renderSequenceChannels, sequencePreviewPlan } from './clientside-sequencer.mjs';

export const TEMPO_MAP_RATE = 44100;
const NL = '\n';
const fs = globalThis.process?.getBuiltinModule?.('node:fs');
const SAMPLE = 'recordings/guitar-c4.wav';   // a short CC0 note of the repository, copied into the project of the build (as the sampler cases of dsp-references.mjs)
const SAMPLE_FROM = 'docs-site/example-assets/files/guitar/c4.wav';

// notes as "bar:beat:beats:pitch:velocity", bars counted from the clip; a note must fit its bar: 3.5 beats in a 7/8 bar
const NOTES = '1:0:1:60:96 1:1.5:1:64:96 1:2.5:1:67:96 2:0:1:62:96 2:1:1.5:65:96 2:2:1.5:69:96 3:0:2:55:96 3:2:1:60:96 3:2.5:1:72:96 4:0:1:48:96 4:2:1.5:52:96';
const BODY = { sampler: `  file ${SAMPLE}` + NL + '  root 60' + NL + '  mode hold' + NL, opl: '', modal: '', macro: '', physical: '', 'mda-dx10': '',
  'mda-epiano': '', synth: '  wave saw' + NL + '  attack 5 ms' + NL + '  release 120 ms' + NL, bass: '  gain -4 dB' + NL };

/**
 * The text of a song: head (the later tempos and meters), the block 'fx' of type tpl at a bar for some bars, its notes from a clip. With `also` a second instrument 'gx' plays
 * the same notes, and `mixed` puts a mixer 'mix' (and the master) behind them: the blocks the preview sums.
 */
export function tempoMapSong(tpl, head, at, bars, body = BODY[tpl], { also = null, mixed = false } = {}) {
  const notes = NOTES.split(' ').filter((n) => Number(n.split(':')[0]) <= bars).join(' ');
  const block = (type, name) => `${type} ${name} at ${at} for ${bars} {` + NL + '  from m.notes -> notes' + NL + (BODY[type] ?? '') + '}' + NL + NL;
  return `composition "vec" { ample 4  takes 16  tempo 240  ${head}  master-seed 17 }` + NL + NL
    + `midi-clip m at ${at} for ${bars} {` + NL + `  notes "${notes}"` + NL + `  bars ${bars}` + NL + '}' + NL + NL
    + (also ? `${tpl} fx at ${at} for ${bars} {` + NL + '  from m.notes -> notes' + NL + body + '}' + NL + NL + block(also, 'gx')
      : `${tpl} fx at ${at} for ${bars} {` + NL + '  from m.notes -> notes' + NL + body + '}' + NL + NL)
    + (mixed ? 'mixer mix {' + NL + '  from fx.audio -> audio1' + NL + (also ? '  from gx.audio -> audio2' + NL : '') + '  gains -3 -6' + NL + '}' + NL + NL : '')
    + 'master master {' + NL + '  tail off' + NL + `  from ${mixed ? 'mix' : 'fx'}.audio -> audio` + NL + '}' + NL;
}

/** A song with a sequencer 'fx' of two tone channels over `bars` bars from bar `at` (patterns of the same notes as the clip; the clip of the playlist is at the block). */
export function sequencerSong(head, at, bars, extra = '') {
  const rows = (offset) => NOTES.split(' ').filter((n) => Number(n.split(':')[0]) <= bars).map((n) => n.replace(/^(\d+):/,
    (_, b) => `${Number(b)}:`).replace(/:(\d+):(\d+)$/, (_, pitch, v) => `:${Number(pitch) + offset}:${v}`)).join(' ');
  return `composition "vec" { ample 4  takes 16  tempo 240  ${head}  master-seed 17 }` + NL + NL
    + `sequencer fx at ${at} for ${bars} {` + NL + '  sequence {' + NL + '    sequencer 1' + NL + '    channel lead notes vol=-6' + NL + '    channel low bass vol=-8 pan=-8' + NL
    + `    pattern a bars=${bars}` + NL + `      lead ${rows(0)}${extra}` + NL + `      low ${rows(-12)}` + NL + '    playlist' + NL
      + `      clip a track=1 at=1 for=${bars}` + NL + '  }' + NL + '}' + NL + NL
    + 'master master {' + NL + '  tail off' + NL + '  from fx.audio -> audio' + NL + '}' + NL;
}

/** A synth 'fx' with a tremolo 'ef' behind it (the block built is 'ef'), on the bars of the synth. */
export function tremoloSong(head, at, bars, params = '  sync 1/8' + NL + '  depth 80') {
  return tempoMapSong('synth', head, at, bars).replace(/master master \{[^]*$/,
    `tremolo ef at ${at} for ${bars} {` + NL + '  from fx.audio -> audio' + NL + params + NL + '}' + NL + NL + 'master master {' + NL + '  tail off' + NL + '  from ef.audio -> audio'
    + NL + '}' + NL);
}

/** A song with an import-audio or an ambience block 'fx' at bar 1 for `bars` bars, on the recording of the repository (no notes). */
export function fileSong(tpl, head, at, bars, body = '') {
  return `composition "vec" { ample 4  takes 16  tempo 240  ${head}  master-seed 17 }` + NL + NL
    + `${tpl} fx at ${at} for ${bars} {` + NL + `  file ${MINUET}` + NL + body + '}' + NL + NL + 'master master {' + NL + '  tail off' + NL + '  from fx.audio -> audio' + NL + '}' + NL;
}
const MINUET = 'recordings/minuet.wav', MINUET_FROM = 'docs-site/example-assets/files/minuet-synth.wav';

const SHAPES = {
  change: ['tempo 150 at 2', 1, 3],
  ramp: ['tempo 120 at 2 over 1', 1, 3],
  seven8: ['meter 7/8 at 2', 1, 3],
  all: ['tempo 180 at 2 over 1  meter 7/8 at 3  tempo 100 at 4', 1, 4],
  middle: ['tempo 180 at 2 over 1  meter 7/8 at 3  tempo 100 at 4', 3, 2],
};

/**
 * The cases: name -> { tpl, song, block }. The block 'fx' of a synth and of a bass; the mixer 'mix' behind a synth and a bass, and the master (the whole song, with its tail cut).
 */
export const TEMPO_MAP_CASES = Object.fromEntries(['synth', 'bass', 'mda-dx10', 'mda-epiano', 'modal', 'macro', 'physical', 'opl',
  'sampler'].flatMap((tpl) => Object.entries(SHAPES).map(([shape, [head, at, bars]]) => [`${tpl}~${shape}`,
  { tpl, song: tempoMapSong(tpl, head, at, bars), block: 'fx', ...(tpl === 'sampler' ? { copyFiles: { [SAMPLE]: SAMPLE_FROM } } : {}) }]))
  .concat(['mixer', 'master'].flatMap((tpl) => Object.entries(SHAPES).map(([shape, [head, at, bars]]) => [`${tpl}~${shape}`,
    { tpl, song: tempoMapSong('synth', head, at, bars, undefined, { also: 'bass', mixed: true }), block: tpl === 'mixer' ? 'mix' : '' }]))));

/** A song with a click 'fx' over `bars` bars from bar `at`, with every shape of per_beat in one song of the cases: the accent is on. */
export function clickSong(head, at, bars, params = '') {
  return `composition "vec" { ample 4  takes 16  tempo 240  ${head}  master-seed 17 }` + NL + NL + `click fx at ${at} for ${bars} {` + NL + params + '}' + NL + NL
    + 'master master {' + NL + '  tail off' + NL + '  from fx.audio -> audio' + NL + '}' + NL;
}
const CLICK_CASES = Object.fromEntries(Object.entries(SHAPES).flatMap(([shape, [head, at, bars]]) => [
  [`click~${shape}`, { tpl: 'click', song: clickSong(head, at, bars), block: 'fx' }],
  [`click~${shape}~per-beat`, { tpl: 'click', song: clickSong(head, at, bars, '  per_beat 2' + NL + '  accent off' + NL), block: 'fx' }]]));
Object.assign(TEMPO_MAP_CASES, CLICK_CASES);

// the master of a song whose only block is a click, a sequencer or an opl: the preview makes it from the block on the clock (the whole song, its limiter and its tail)
const MASTER_CASES = Object.fromEntries(Object.entries(SHAPES).flatMap(([shape, [head, at, bars]]) => [
  [`master-click~${shape}`, { tpl: 'master', song: clickSong(head, at, bars), block: '' }],
  // quiet: the limiter twin is not exact for a loud signal
  [`master-sequencer~${shape}`, { tpl: 'master', song: sequencerSong(head, at, bars).replace('vol=-6', 'vol=-16').replace('vol=-8', 'vol=-18'), block: '' }],

  [`master-opl~${shape}`, { tpl: 'master', song: tempoMapSong('opl', head, at, bars), block: '' }],
  [`master-sampler~${shape}`, { tpl: 'master', song: tempoMapSong('sampler', head, at, bars), block: '', copyFiles: { [SAMPLE]: SAMPLE_FROM } }]]));
Object.assign(TEMPO_MAP_CASES, MASTER_CASES);

const SEQUENCER_CASES = Object.fromEntries(Object.entries(SHAPES).map(([shape, [head, at, bars]]) => [`sequencer~${shape}`, { tpl: 'sequencer', song: sequencerSong(head, at, bars), block: 'fx' }]));
// a note past the line of the shorter 7/8 bar is not played by the build (SeqClock.Has), and one that starts in it and runs over is played to its end
SEQUENCER_CASES['sequencer~cut'] = { tpl: 'sequencer', song: sequencerSong('meter 7/8 at 2', 1, 3, ' 2:3.75:0.25:72:96 2:3:1:67:96'), block: 'fx' };
SEQUENCER_CASES['sequencer-one~plain'] = { tpl: 'sequencer', song: sequencerSong('', 1, 4), block: 'fx', oneTempo: true };   // one tempo: no clock, the path every song of one tempo takes
SEQUENCER_CASES['sequencer-one~cut'] = { tpl: 'sequencer', song: sequencerSong('', 1, 4, ' 2:3.75:0.25:72:96'), block: 'fx', oneTempo: true };
Object.assign(TEMPO_MAP_CASES, SEQUENCER_CASES);
/** The synth and the bass behind a bus 'mix' (a gain of the whole sum), then the master. */
export const busSong = (head, at, bars, gain = '-2') => tempoMapSong('synth', head, at, bars, undefined, { also: 'bass', mixed: true }).replace('mixer mix {',
  'bus mix {').replace("  gains -3 -6", `  gains -3 -6\n  gain ${gain}`);
const BUS_CASES = Object.fromEntries(Object.entries(SHAPES).flatMap(([shape, [head, at, bars]]) => [
  [`bus~${shape}`, { tpl: 'mixer', song: busSong(head, at, bars), block: 'mix' }],
  [`master-bus~${shape}`, { tpl: 'master', song: busSong(head, at, bars), block: '' }]]));
Object.assign(TEMPO_MAP_CASES, BUS_CASES);
/** A synth 'fx' with a fade block 'ef' behind it (the block built is 'ef'). */
export function fadeSong(head, at, bars, params = '  direction out' + NL + '  start 1.5 bars' + NL + '  length 2 bars') {
  return tempoMapSong('synth', head, at, bars).replace(/master master \{[^]*$/,
    `fade ef at ${at} for ${bars} {` + NL + '  from fx.audio -> audio' + NL + params + NL + '}' + NL + NL + 'master master {' + NL + '  tail off' + NL + '  from ef.audio -> audio' + NL
    + '}' + NL);
}
/** A synth 'fx' with a duck 'ef' behind it (the block built is 'ef'). */
export function duckSong(head, at, bars, params = '') {
  return tempoMapSong('synth', head, at, bars).replace(/master master \{[^]*$/,
    `duck ef at ${at} for ${bars} {` + NL + '  from fx.audio -> audio' + NL + params + 'XX}' + NL + NL + 'master master {' + NL + '  tail off' + NL + '  from ef.audio -> audio' + NL
    + '}' + NL).replace('XX', '');
}
/** A synth 'fx' with a delay 'ef' behind it (the block built is 'ef'). */
export function delaySong(head, at, bars, params = '  sync 1/8' + NL + '  feedback 40' + NL + '  mix 35' + NL) {
  return tempoMapSong('synth', head, at, bars).replace(/master master \{[^]*$/,
    `delay ef at ${at} for ${bars} {` + NL + '  from fx.audio -> audio' + NL + params + '}' + NL + NL + 'master master {' + NL + '  tail off' + NL + '  from ef.audio -> audio' + NL
    + '}' + NL);
}
/** A synth 'fx' with a filter 'ef' behind it (the block built is 'ef'). */
export function filterSong(head, at, bars, params = '  cutoff 900 Hz' + NL + '  lfo_rate 1/4' + NL + '  lfo_depth 2' + NL) {
  return tempoMapSong('synth', head, at, bars).replace(/master master \{[^]*$/,
    `filter ef at ${at} for ${bars} {` + NL + '  from fx.audio -> audio' + NL + params + '}' + NL + NL + 'master master {' + NL + '  tail off' + NL + '  from ef.audio -> audio' + NL
    + '}' + NL);
}
const ONE_TEMPO_FILTERS = {
  'filter-one~plain': { tpl: 'filter', song: filterSong('', 1, 3), block: 'ef', oneTempo: true },
  'filter-one~high': { tpl: 'filter', song: filterSong('', 1, 3,
    '  type highpass' + NL + '  cutoff 600 Hz' + NL + '  lfo_rate 1/8t' + NL + '  lfo_depth 1.5' + NL + '  lfo_shape saw' + NL), block: 'ef', oneTempo: true },
};
const EFFECT_CASES = Object.fromEntries(Object.entries(SHAPES).flatMap(([shape, [head, at, bars]]) => [
  [`tremolo~${shape}`, { tpl: 'tremolo', song: tremoloSong(head, at, bars), block: 'ef' }],
  [`fade~${shape}`, { tpl: 'fade', song: fadeSong(head, at, bars), block: 'ef' }],
  [`fade-in-equal~${shape}`, { tpl: 'fade', song: fadeSong(head, at, bars, '  direction in' + NL + '  start 1 bar' + NL + '  length 1.25 bars' + NL + '  shape equal'), block: 'ef' }],
  [`fade-s-exp~${shape}`, { tpl: 'fade', song: fadeSong(head, at, bars, '  direction out' + NL + '  start 0.7s' + NL + '  length 1.9s' + NL + '  shape exp'), block: 'ef' }],
  [`duck~${shape}`, { tpl: 'duck', song: duckSong(head, at, bars), block: 'ef' }],
  [`duck-pattern~${shape}`, { tpl: 'duck', song: duckSong(head, at, bars, '  depth 18 dB' + NL + '  release 90 ms' + NL + '  pattern "x.x..x...x.xx..."' + NL), block: 'ef' }],
  [`delay~${shape}`, { tpl: 'delay', song: delaySong(head, at, bars), block: 'ef' }],
  [`delay-step~${shape}`, { tpl: 'delay', song: delaySong(head, at, bars, '  sync 1/4 step' + NL + '  feedback 55' + NL + '  mix 50' + NL), block: 'ef' }],
  [`delay-ms~${shape}`, { tpl: 'delay', song: delaySong(head, at, bars, '  time 210 ms' + NL + '  feedback 30' + NL + '  mix 40' + NL), block: 'ef' }],
  [`filter~${shape}`, { tpl: 'filter', song: filterSong(head, at, bars), block: 'ef' }],
  [`filter-high~${shape}`, { tpl: 'filter', song: filterSong(head, at, bars,
    '  type highpass' + NL + '  cutoff 600 Hz' + NL + '  lfo_rate 1/8' + NL + '  lfo_depth 1.5' + NL + '  lfo_shape triangle' + NL), block: 'ef' }],
  [`tremolo-gate~${shape}`, { tpl: 'tremolo', song: tremoloSong(head, at, bars, '  sync 1/8' + NL + '  shape gate' + NL + '  pattern "x.xxx.x."'), block: 'ef' }]]));
Object.assign(TEMPO_MAP_CASES, EFFECT_CASES, ONE_TEMPO_FILTERS);
// the macro block with other engines and options (the default engine is the case above)
const MACRO2 = { 'macro2~string': '  engine string' + NL + '  mode gate' + NL + '  tune 25 cents' + NL + '  gain -4 dB' + NL,
  'macro2~voices': '  engine particles' + NL + '  voices 3' + NL + '  timbre 70 %' + NL + '  output mix' + NL };
for (const [name, body] of Object.entries(MACRO2)) for (const [shape, [head, at, bars]] of Object.entries(SHAPES)) {
  TEMPO_MAP_CASES[name.replace('~', `~${shape}-`)] = { tpl: 'macro', song: tempoMapSong('macro', head, at, bars, body), block: 'fx' };
}
// the physical block with other models
const PHYS2 = { 'physical2~flute': '  model flute' + NL + '  jet 35 %' + NL + '  vibrato 30 %' + NL + '  vibrato-rate 6 Hz' + NL,
  'physical2~bowed': '  model bowed' + NL + '  bow-pressure 60 %' + NL + '  vibrato 15 %' + NL + '  gain -6 dB' + NL };
for (const [name, body] of Object.entries(PHYS2)) for (const [shape, [head, at, bars]] of Object.entries(SHAPES)) {
  TEMPO_MAP_CASES[name.replace('~', `~${shape}-`)] = { tpl: 'physical', song: tempoMapSong('physical', head, at, bars, body), block: 'fx' };
}
// a 2.0 sampler (it has sections): the same samples with an amplitude envelope, a filter, and a loop of the held key
const SAMPLER2 = { 'sampler2~amp': '  amp { attack 5 ms  release 300 ms }' + NL,
  'sampler2~filter': '  amp { attack 5 ms  release 300 ms }' + NL + '  filter 1 { type lowpass  cutoff 1500 Hz  resonance 30 %  key-tracking 50 % }' + NL,
  'sampler2~loop': '  loop { mode ping-pong  start 300 ms  end 700 ms  crossfade 40 ms }' + NL + '  amp { release 200 ms }' + NL };
for (const [name, body] of Object.entries(SAMPLER2)) for (const [shape, [head, at, bars]] of Object.entries(SHAPES)) {
  TEMPO_MAP_CASES[name.replace('~', `~${shape}-`)] = { tpl: 'sampler', song: tempoMapSong('sampler', head, at, bars, BODY.sampler + body), block: 'fx', copyFiles: { [SAMPLE]: SAMPLE_FROM } };
}
const FILE_CASES = { 'import-audio~plain': ['import-audio', ''], 'import-audio~crop-offset': ['import-audio', '  start 1.25' + NL + '  end 3.5' + NL + '  offset "1 beat"' + NL],
  'import-audio~loop': ['import-audio', '  loop on' + NL + '  crossfade 0.04' + NL + '  start 0.5' + NL + '  end 2.2' + NL], 'ambience~plain': ['ambience', ''],
  'ambience~short': ['ambience', '  segment 0.6' + NL + '  crossfade 0.2' + NL + '  variation 70' + NL + '  start 0.5' + NL + '  end 9' + NL] };
for (const [name, [tpl, body]] of Object.entries(FILE_CASES)) for (const [shape, [head, at, bars]] of Object.entries(SHAPES)) {
  TEMPO_MAP_CASES[name.replace('~', `~${shape}-`)] = { tpl, song: fileSong(tpl, head, at, bars, body), block: 'fx', copyFiles: { [MINUET]: MINUET_FROM } };
}
// a tracker 'fx' (tracker-host/): its own module on the tempos of the song, a channel out of the middle so the two sides differ; behind it a mixer with a synth, the master, or a synced effect
const TRACKER_AT = 'trackers', TRACKER_FROM = 'spec-tests/tracker-block/fixtures';
const TRACKER_FILES = Object.fromEntries(['two.ampletracker', 'seven.ampletracker', 'samples/pluck.wav', 'samples/saw.wav',
  'samples/tick.wav'].map((f) => [`${TRACKER_AT}/${f}`, `${TRACKER_FROM}/${f}`]));
const TRACKER_LINES = '  tempo song' + NL + '  end loop' + NL + '  gain auto(1:3, 2.5:-6)' + NL + '  channel 1 {' + NL + '    pan -40' + NL + '  }' + NL;
/** A song with a tracker 'fx': place 'at 1 for 4 ' or '' for none, lines: its settings; notes: it plays the notes of the clip too; mixed: a mixer 'mix' with a synth 'gx'. */
export function trackerSong(head, at, bars, { place = `at ${at} for ${bars} `, lines = TRACKER_LINES, file = 'two', notes = false, mixed = false, port = 'audio' } = {}) {
  const block = `tracker fx ${place}{` + NL + `  file "${TRACKER_AT}/${file}.ampletracker"` + NL + (notes ? '  from m.notes -> notes' + NL : '') + lines + '}' + NL;
  return tempoMapSong('synth', head, at, bars, undefined, { also: mixed ? 'synth' : null, mixed }).replace(/synth fx at [^{]*\{[^}]*\}\n/, block).replace('from fx.audio', `from fx.${port}`);
}
Object.assign(TEMPO_MAP_CASES, Object.fromEntries(Object.entries(SHAPES).flatMap(([shape, [head, at, bars]]) => [
  [`tracker-mixer~${shape}`, { tpl: 'mixer', song: trackerSong(head, at, bars, { mixed: true }), block: 'mix' }],
  [`master-tracker~${shape}`, { tpl: 'master', song: trackerSong(head, at, bars), block: '' }],
  [`master-tracker-mixer~${shape}`, { tpl: 'master', song: trackerSong(head, at, bars, { mixed: true }), block: '' }]]).concat(Object.entries({
  notes: [1, 4, { notes: true, lines: TRACKER_LINES + '  play both' + NL, mixed: true }], 'notes-middle': [3, 2, { notes: true, lines: '  play notes' + NL }],
  restart: [1, 4, { place: 'at 1 for 1, 2 for 2, 4 for 1 ', file: 'seven', lines: '  tempo song' + NL + '  end loop' + NL + '  placements restart' + NL, mixed: true }],
  lane: [1, 4, { lines: TRACKER_LINES + '  lanes lane1=1 lane2=2+3' + NL, port: 'lane2' }],
}).map(([name, [at, bars, more]]) => [`master-tracker-${name}~all`, { tpl: 'master', song: trackerSong(SHAPES.all[0], at, bars, more), block: '' }])).concat(
  Object.entries({ tremolo: '  sync 1/8' + NL + '  depth 80', fade: '  direction out' + NL + '  start 1.5 bars' + NL + '  length 2 bars', duck: '  depth 18 dB' + NL + '  release 90 ms',
    delay: '  sync 1/8' + NL + '  feedback 40' + NL + '  mix 35', filter: '  cutoff 900 Hz' + NL + '  lfo_rate 1/4' + NL + '  lfo_depth 2' })
    .map(([effect, params]) => [`tracker-${effect}~all`, { tpl: effect, block: 'ef', song: trackerSong(SHAPES.all[0], 1, 4).replace(/master master \{[^]*$/,
      `${effect} ef at 1 for 4 {` + NL + '  from fx.audio -> audio' + NL + params + NL + '}' + NL + NL + 'master master {' + NL + '  tail off' + NL + '  from ef.audio -> audio' + NL + '}' + NL) }]))
  .map(([name, c]) => [name, { ...c, copyFiles: TRACKER_FILES }])));
// the same songs without `takes 16`: from ample 3 on the takes of the build are float, which is what a song gets by default (the twins then run in float-all mode)
// the sampler and the sequencer have no float form on the clock yet (they play their take there), so they have no float case
for (const [name, c] of Object.entries({ ...TEMPO_MAP_CASES })) TEMPO_MAP_CASES[`${name}@float`] = { ...c, song: c.song.replace('takes 16  ', ''), float: true };

/** What the browser renders of the block 'fx' of such a song: { sampleRate, channels } as floats, the span as one bar. */
export async function renderTempoMapCase(given, rate = TEMPO_MAP_RATE) {
  setFloatAll(given.float === true);
  try { return await renderTempoMapCaseIn(given, rate); } finally { setFloatAll(false); }
}

async function renderTempoMapCaseIn({ tpl, song, oneTempo = false }, rate) {
  if (tpl === 'filter' && oneTempo) {
    // a song of one tempo: the filter of the preview (clientside-filter.mjs) on the synth made as ever, bars of one length
    const { filterAudio } = await import('./clientside-filter.mjs'), { nodes } = graphOf(song);
    const synth = await renderTempoMapCaseIn({ tpl: 'synth', song }, rate);
    return filterAudio(synth, nodes.get('ef').params, 240, 1, new AbortController().signal);
  }
  if (tpl === 'tremolo' || tpl === 'fade' || tpl === 'duck' || tpl === 'delay' || tpl === 'filter') return cutToBlock(await renderChain(tpl, song, rate), song, rate, 'ef');
  if (tpl === 'mixer' || tpl === 'master') return renderChain(tpl, song, rate);
  if (tpl === 'import-audio' || tpl === 'ambience') {
    const lines = song.split(/\r?\n/), header = lines.findIndex((l) => new RegExp(`^${tpl} fx at`).test(l)), [, at, bars] = /^\S+ fx at (\d+) for (\d+)/.exec(lines[header]).map(Number);
    const params = valuesOf(lines, header), clock = SongClock.ofText(song, rate),
      audio = { sampleRate: rate, channels: buildChannels(songFiles({ copyFiles: { [MINUET]: MINUET_FROM } })[MINUET], rate) };
    if (tpl === 'import-audio') return importOnClock(audio, params, clock, bars, rate, 'audio', at);
    return ambienceOnClock(audio, params, renderSeed('ambience', songMasterSeed(song), 'fx', params.seed ?? null), clock, bars, rate, at);
  }
  if (tpl === 'click') {
    const lines = song.split(/\r?\n/), header = lines.findIndex((l) => /^click fx at \d+ for \d+ \{/.test(l)), [, at, bars] = /^click fx at (\d+) for (\d+)/m.exec(song).map(Number);
    const end = lines.findIndex((l, i) => i > header && /^\}/.test(l));
    const params = Object.fromEntries(lines.slice(header + 1, end).map((l) => /^\s*([a-z_]+)\s+(.*?)\s*$/.exec(l)).filter(Boolean).map((m) => [m[1], m[2]]));
    return { sampleRate: rate, channels: [clickOnClock(params, SongClock.ofText(song, rate).from(at), bars, rate)] };
  }
  if (tpl === 'sequencer') {
    const lines = song.split(/\r?\n/), [, at, bars] = /^sequencer fx at (\d+) for (\d+)/m.exec(song).map(Number);
    const start = lines.findIndex((l) => /^\s*sequence\s*\{/.test(l)), end = lines.findIndex((l, i) => i > start && /^\s{2}\}/.test(l));
    // the sequence of a placed block counts its bars from the block (the build plays a clip at bar 3 of a block at bar 3 in silence)
    const plan = sequencePreviewPlan(lines.slice(start + 1, end).map((l) => l.replace(/^ {4}/, '')).join('\n'), '', 1, bars, 4);
    // oneTempo: the song has one tempo, so the block is made as it always was (no clock): bars of one length
    if (oneTempo) return (await renderSequenceChannels(plan, {}, rate, 1, bars, Math.round(rate * 60 * 4 / 240), new AbortController().signal, null, null)).mix;
    const clock = SongClock.ofText(song, rate).from(at);
    return (await renderSequenceChannels(plan, {}, rate, 1, bars, 0, new AbortController().signal, null, clock)).mix;
  }
  if (tpl === 'mda-epiano') await loadNodeWaves();
  if (tpl === 'modal') await loadNodeSamples();
  if (tpl === 'macro') await loadNodeTables();
  const lines = song.split(/\r?\n/), header = lines.findIndex((l) => new RegExp(`^${tpl} fx at \\d+ for \\d+ \\{`).test(l));
  const [, at, bars] = /^\S+ fx at (\d+) for (\d+)/.exec(lines[header]).map(Number);
  const end = lines.findIndex((l, i) => i > header && /^\}/.test(l));
  const params = Object.fromEntries(lines.slice(header + 1, end).map((l) => /^\s*([a-z-]+)\s+(.*?)\s*$/.exec(l)).filter((m) => m && m[1] !== 'from').map((m) => [m[1], m[2]]));
  const clock = SongClock.ofText(song, rate).from(at);
  const sampler = tpl === 'sampler' ? { lines, header, block: 'fx', files: songFiles({ copyFiles: { [SAMPLE]: SAMPLE_FROM } }), seed: renderSeed('sampler', songMasterSeed(song), 'fx'),
    specs: JSON.parse(fs.readFileSync(new URL('../../spec/templates/sampler.json', import.meta.url), 'utf8')).sections } : undefined;
  const opl = tpl === 'opl' ? oplBlockOf(song) : null;
  return renderOnClock({ tpl, params: opl?.params ?? params, sound: opl?.sound, sampler, notes: songNotes(song), clock, bars, rate,
    seed: tpl === 'modal' || tpl === 'macro' || tpl === 'physical' ? renderSeed(tpl, songMasterSeed(song), 'fx', null).toString() : undefined });
}

/** The 16-bit value of a sample of the build and the browser (round half away from zero, as the build writes its takes). */
export const toInt16 = (v) => Math.max(-32768, Math.min(32767, Math.sign(v) * Math.floor(Math.abs(v) * 32768 + 0.5)));

/** One short hash per BLOCK frames of the interleaved 16-bit channels: a difference says at which frames it starts, and nothing else of the take has to be stored. */
export const BLOCK = 4096;
export function blockHashes(channels, hash) {
  const frames = channels[0].length, out = [];
  for (let from = 0; from < frames; from += BLOCK) {
    const to = Math.min(frames, from + BLOCK), bytes = new Uint8Array((to - from) * channels.length * 2), view = new DataView(bytes.buffer);
    for (let i = from; i < to; i++) channels.forEach((channel, c) => view.setInt16(((i - from) * channels.length + c) * 2, channel[i], true));
    out.push(hash(bytes));
  }
  return out;
}

const BLOCKS = /^(tracker|synth|bass|opl|sampler|import-audio|ambience|click|sequencer|tremolo|fade|duck|delay|filter|mixer|bus|master) (\w+)(?: at (\d+(?: for \d+)?(?:, \d+ for \d+)*))? \{/;
const valuesOf = (lines, header) => {
  const end = lines.findIndex((l, i) => i > header && /^\}/.test(l));
  return Object.fromEntries(lines.slice(header + 1, end).map((l) => /^\s*([a-z_-]+)\s+(.*?)\s*$/.exec(l)).filter((m) => m && m[1] !== 'from').map((m) => [m[1], m[2]]));
};

/**
 * The graph of a song of these references as the preview has it: its blocks, their links ('from a.audio -> audioN' and 'from m.notes -> notes'), and the clip as a block.
 * The preview's own function (clock-preview.mjs) then plays the target.
 */
export function graphOf(song) {
  const lines = song.split(/\r?\n/), nodes = new Map(), links = [];
  let current = null;
  lines.forEach((line, header) => {
    const clip = /^midi-clip (\w+) at (\d+) for (\d+) \{/.exec(line), block = BLOCKS.exec(line);
    if (clip) { current = clip[1]; nodes.set(current, { id: current, tpl: 'midi-clip', params: {}, parts: [{ at: Number(clip[2]), length: Number(clip[3]) }] }); return; }
    if (block) {
      current = block[2];
      const sequence = block[1] === 'sequencer' ? lines.slice(lines.findIndex((l, i) => i > header && /^\s*sequence\s*\{/.test(l))
        + 1).join('\n').split(/\n\s{2}\}/)[0].split('\n').map((l) => l.replace(/^ {4}/, '')).join('\n') : null;
      nodes.set(current, { id: current, tpl: block[1], params: { ...valuesOf(lines, header), ...(sequence ? { sequence } : {}) },
        parts: (block[3] ?? '').split(', ').filter(Boolean).map((p) => p.split(' for ').map(Number)).map(([at, length]) => ({ at, length })) });
      return;
    }
    const from = /^\s+from (\w+)\.(\w+) -> (\w+)/.exec(line);
    if (from && current) links.push({ from: from[1], to: current, type: from[2] === 'notes' ? 'midi' : 'audio', outName: from[2], inName: from[3] });
  });
  return { nodes, links };
}

/** What the sampler twin needs for the block of a song of these references (the preview of the app gets the same from the project: web/app/sampler-clock.js). */
function samplerOfSong(song, block) {
  const lines = song.split(/\r?\n/), header = lines.findIndex((l) => new RegExp(`^sampler ${block} `).test(l));
  return { lines, header, block, files: songFiles({ copyFiles: { [SAMPLE]: SAMPLE_FROM } }), seed: renderSeed('sampler', songMasterSeed(song), block),
    specs: JSON.parse(fs.readFileSync(new URL('../../spec/templates/sampler.json', import.meta.url), 'utf8')).sections };
}

/** What makes the tracker 'fx' of a song of these references (the preview of the app reads it from the project and makes it in a worker). */
async function trackerOfSong(song, whole, rate) {
  if (!/^tracker fx /m.test(song)) return undefined;
  const [{ prepareTracker }, { renderTracker }, { blockOf }, { loadSong }, { TrackerLimitsK }] = await Promise.all([import('./tracker-host/prepared.mjs'), import('./tracker-host/render.mjs'),
    import('./test/tracker-tempo-songs.mjs'), import('./test/tracker-songs.mjs'), import('./tracker/model/limits.mjs')]);
  return async (node, { bars, ports, notes }) => {
    const own = whole.from(Math.min(...node.parts.map((p) => p.at))),
      clock = { rate, samplesPerBar: own.barFrames(1), beatsPerBar: own.beatsInBar(1), tempoMilli: Math.round(own.tempoAt(0) * 1000), song: own };
    const block = { ...blockOf({ song, clip: Boolean(notes) }, 'fx'), parts: node.parts }, file = /([a-z]+)\.ampletracker/.exec(block.params.file)[1];
    const prepared = prepareTracker(block, { ...loadSong(file), missing: [] }, clock, bars, notes && { ppq: 1_000_000, notes }, TrackerLimitsK.Server);
    return renderTracker(prepared, { frames: own.frames(1, bars), outputs: ports });
  };
}

/** The mixer 'mix' or the master of a song of the references, on the clock, as the preview plays it. */
async function renderChain(tpl, song, rate) {
  const { nodes, links } = graphOf(song), whole = SongClock.ofText(song, rate), all = songNotes(song);
  const songBars = Math.max(...[...nodes.values()].filter((n) => n.parts?.length).map((n) => Math.max(...n.parts.map((p) => p.at + p.length - 1))));
  const trackerOf = await trackerOfSong(song, whole, rate);
  return previewOnClock({ trackerOf, target: (tpl === 'mixer' || tpl === 'bus') ? nodes.get('mix')
    : (tpl === 'tremolo' || tpl === 'fade' || tpl === 'duck' || tpl === 'delay' || tpl === 'filter') ? nodes.get('ef') : nodes.get('master'), nodes, links,
    notesOf: async () => all, soundOf: async () => oplBlockOf(song).sound, samplerOf: async (node) => samplerOfSong(song, node.id), clock: whole, rate, songBars,
    tail: !/^ {2}tail off$/m.test(song) });   // as the master of the song says
}

/** The part of a sound that the block of an effect covers (the build of a block is its bars only). */
function cutToBlock(audio, song, rate, name) {
  const [, at, bars] = new RegExp(`^\\w+ ${name} at (\\d+) for (\\d+) \\{`, 'm').exec(song).map(Number), clock = SongClock.ofText(song, rate);
  return { ...audio, channels: audio.channels.map((c) => c.slice(clock.barStart(at), clock.barStart(at + bars))) };
}
