// What the program around a player can do with it: hear of every row, steer it, play notes by ear, give it plugins (PlayerTests.cs).
import test from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, readFileSync } from 'node:fs';
import { TrackerPlayer, limits, trackerPluginState, trackerTimeline } from '../tracker/index.mjs';
import { emptyCell, trackerCell } from '../tracker/model/cell.mjs';
import { TrackerLimitsK } from '../tracker/model/limits.mjs';
import { trackerPlugin } from '../tracker/model/plugin.mjs';
import { BuiltIn } from '../tracker/playing/built-in.mjs';
import { levelsOfPlugins } from '../tracker/playing/levels.mjs';
import { TrackerControl, trackerOutsideNote, trackerPlayOptions } from '../tracker/playing/options.mjs';
import { TrackerPluginEventKind } from '../tracker/playing/plugin-contract.mjs';
import { sameSamples } from './sample-compare.mjs';
import { differs, failsWith, nearSamples, nextOf, planOf, sameSound, songPlan, textPlan, wholeOf } from './tracker-play.mjs';

const HEAD = 'tracker 1\nformat it\nchannel 1 pan 128\nchannel 2 pan 128\nsample 1 file "s/loop.wav" rate 8363 volume 64 loop 0..64\n';
const SONG = 'pattern 0 rows 16 {\n  0 1 C-5 01\n  8 1 E-5 01 v40\n}\nsequence 1 { 0 } speed 6\n';
const spot = (p) => [p.frame, p.order, p.pattern, p.row, p.pass, p.speed, p.tempoTenThousandths];

for (const name of ['mod', 'xm', 'mptm']) {
  test(`KP-18 ${name}: the player tells of every row at its frame`, () => {
    const plan = songPlan(name), rows = [], player = new TrackerPlayer(plan, null, { row: (position) => rows.push(spot(position)) });
    nextOf(player, plan.lengthFrames, 700);
    assert.deepEqual(rows, trackerTimeline.rows(plan).map(spot));
    player.restart();
    assert.equal(player.position, 0);
    assert.equal(player.skipTo(100), false);
    nextOf(player, 100);
    assert.equal(player.skipTo(0), true);
    sameSound(wholeOf(plan).subarray(0, 20000), nextOf(player, 10000), name);
  });
}

test('KC-01 curves from outside move the volume, the pan and the pitch', () => {
  const plan = textPlan(HEAD + SONG), plain = wholeOf(plan);
  const steered = (channel, what, value) => nextOf(new TrackerPlayer(plan, null, null, {
    has: (c, w) => c === channel && w === what,
    fill: (c, w, frame, values) => { for (let i = 0; i < values.length; i++) values[i] = value(frame + i); },
  }), plan.lengthFrames);
  for (const channel of [0, 1]) nearSamples(plain.map((x) => x * 0.5), steered(channel, TrackerControl.Gain, () => 0.5), 1e-7, `gain of ${channel}`);
  sameSound(plain, steered(2, TrackerControl.Gain, () => 0), 'another channel');
  nearSamples(plain.map((x, i) => x * (i >> 1) / 100000), steered(1, TrackerControl.Gain, (frame) => frame / 100000), 1e-6, 'a line');

  // to one side; the law of IT keeps the sum of both sides
  nearSamples(plain.map((x, i) => (i % 2 === 0 ? x * 2 : 0)), steered(1, TrackerControl.Pan, () => -1), 1e-6, 'a channel to the left');
  sameSound(plain.map((x, i) => (i % 2 === 0 ? x : 0)), steered(0, TrackerControl.Pan, () => -1), 'the whole to the left');
  const octave = wholeOf(textPlan(HEAD + SONG.replace('C-5', 'C-6').replace('E-5', 'E-6')));
  nearSamples(octave.subarray(0, 4000), steered(1, TrackerControl.Pitch, () => 1200).subarray(0, 4000), 1e-3, 'an octave');
  assert.ok(differs(plain, steered(1, TrackerControl.Cutoff, () => -60)));
});

test('KC-02 a note by ear is heard and leaves the song as it was', () => {
  const plan = textPlan(HEAD + SONG), plain = wholeOf(plan), player = new TrackerPlayer(plan), clean = new TrackerPlayer(plan);
  sameSound(plain.subarray(0, 2000), nextOf(player, 1000), 'before');
  player.playNote(1, trackerCell(68, 1, 0, 0, 0, 0));
  assert.ok(differs(plain.subarray(2000, 22000), nextOf(player, 10000)));
  assert.equal(player.voicesInUse, 2);
  clean.advance(11000, null);
  sameSamples(player.saveState(), clean.saveState(), 'state');
  player.stopNote(1);
  nextOf(player, 1000);
  assert.equal(player.voicesInUse, 1);
  sameSound(plain.subarray(24000), nextOf(player, plan.lengthFrames - 12000), 'after');
  assert.throws(() => player.playNote(65, emptyCell), RangeError);
  assert.throws(() => player.setMute(0, true), RangeError);
});

test('KC-03 the loudest sound of every channel is told once', () => {
  const player = new TrackerPlayer(textPlan(HEAD + SONG)), sound = nextOf(player, 4000), peaks = new Float32Array(4);
  player.channelPeaks(peaks);
  assert.ok(Math.abs(peaks[0] - sound.reduce((most, x) => Math.max(most, Math.abs(x)), 0)) <= 1e-6);
  assert.deepEqual([...peaks.slice(1)], [0, 0, 0]);
  player.channelPeaks(peaks);
  assert.equal(peaks[0], 0);
});

test('KC-04 options outside their range and states over the limit are refused', () => {
  const { module } = textPlan(HEAD + SONG), off = (frame) => trackerOutsideNote(frame, 1, emptyCell, true);
  const wrong = [
    { sampleRate: 7999 }, { sequence: 1 }, { startOrder: 1 }, { stereoSeparation: 201 }, { profile: 'no-such' }, { tempoFactor: { numerator: 5, denominator: 1 } },
    { laneOfChannel: [9] }, { maxFrames: 0 }, { tailSeconds: 601 }, { notes: [off(5), off(4)] },
    { notes: [trackerOutsideNote(5, 1, trackerCell(61, 1, 0, 0, 0, 0), false, 12001)] },
  ];
  for (const init of wrong) assert.throws(() => planOf(module, trackerPlayOptions({ tail: 0, ...init })), RangeError, JSON.stringify(init));
  const small = planOf(module, trackerPlayOptions({ tail: 0 }), limits.of({ maxStateBytes: 100 }));
  failsWith('AMP5800', () => new TrackerPlayer(small).saveState());
});

test('KC-05 a note from outside sounds higher by its cents, until the next note or bend', () => {
  const { module } = textPlan(`${HEAD}pattern 0 rows 16 {\n}\nsequence 1 { 0 } speed 6\n`);
  const of = (...notes) => planOf(module, trackerPlayOptions({ tail: 1, tailSeconds: 1, playPatterns: false, notes: notes.map((n) => trackerOutsideNote(...n)) }));
  const played = (...notes) => wholeOf(of(...notes)), low = trackerCell(61, 1, 0, 0, 0, 0), high = trackerCell(73, 1, 0, 0, 0, 0);
  const plain = played([0, 1, low, false]);
  nearSamples(played([0, 1, high, false]).subarray(0, 4000), played([0, 1, low, false, 1200]).subarray(0, 4000), 1e-3, 'an octave');

  // an empty cell only bends: the note is not struck again, and the bend is there at the next tick
  const bent = played([0, 1, low, false], [4000, 1, emptyCell, false, 1200]);
  sameSound(plain.subarray(0, 8000), bent.subarray(0, 8000), 'before the bend');
  assert.ok(differs(plain.subarray(10000, 14000), bent.subarray(10000, 14000)));

  // the bend belongs to the note: the next one has its own
  const plan = of([0, 1, low, false, 700], [9000, 1, low, false]), none = of([0, 1, low, false], [9000, 1, low, false]);
  sameSound(wholeOf(none).subarray(24000, 32000), wholeOf(plan).subarray(24000, 32000), 'the note after it');
  assert.notEqual(none.score.fingerprint, plan.score.fingerprint);
});

// A plugin that only waits: what goes in comes out some frames later. As an instrument it gives a click for a note.
class Waiting {
  exact = true; events = []; sent = []; blocks = 0; click = 0; at = 0;
  constructor(latency, hasState = true, instrument = undefined) {
    if (instrument !== undefined) this.isInstrument = () => instrument;
    this.late = latency; this.hasState = hasState; this.line = new Float32Array(Math.max(1, latency) * 2);
  }
  has(slot) { return slot === 1; }
  latency() { return this.late; }
  send(slot, event) {
    this.events.push([this.blocks * 512 + event.frame, event.kind, event.channel, event.a]);
    this.sent.push(event);
    if (event.kind === TrackerPluginEventKind.NoteOn) this.click = 1;
  }
  process(slot, input, output, frames) {
    assert.equal(frames, 512);
    for (let i = 0; i < frames * 2; i++) {
      const now = input[i] + (i < 2 ? this.click : 0);
      output[i] = this.late === 0 ? now : this.line[this.at];
      if (this.late === 0) continue;
      this.line[this.at] = now;
      this.at = (this.at + 1) % this.line.length;
    }
    this.click = 0;
    this.blocks++;
  }
  reset() { this.line.fill(0); this.at = 0; this.click = 0; }
  saveState() { return this.hasState ? new Uint8Array(Float32Array.from([this.at, this.click, ...this.line]).buffer) : null; }
  restoreState(slot, state) {
    if (state.length !== 8 + this.line.length * 4) return false;
    const [at, click, ...line] = new Float32Array(Uint8Array.from(state).buffer);
    this.at = at; this.click = click; this.line.set(line);
    return true;
  }
}

const plugged = `${HEAD.replace('channel 1 pan 128', 'channel 1 pan 128 plugin 1')}plugin 1 "wait" {\n  id 56737450 41424344\n}\n`;

for (const latency of [0, 100, 1500]) {
  test(`KH-01 a plugin that is ${latency} frames late makes nothing late`, () => {
    // channel 1 goes through the plugin and channel 2 does not: the two stay together
    const both = SONG.replace('0 1 C-5 01', '0 1 C-5 01 | 2 G-4 01'), plain = textPlan(HEAD + both), plan = textPlan(plugged + both), wanted = wholeOf(plain);
    assert.equal(plan.lengthFrames, plain.lengthFrames);
    assert.ok(!plan.capabilities.exact && plan.capabilities.usesHostPlugins);
    nearSamples(wanted, nextOf(new TrackerPlayer(plan, new Waiting(latency)), plan.lengthFrames, 333), 1e-6, `${latency} frames`);
    nearSamples(wanted, wholeOf(plan), 1e-6, 'no plugin');
  });
}

test('KH-02 the state of a plugin goes with the state of the player', () => {
  const plan = textPlan(plugged + SONG), whole = nextOf(new TrackerPlayer(plan, new Waiting(700)), plan.lengthFrames);
  const first = new TrackerPlayer(plan, new Waiting(700)), second = new TrackerPlayer(plan, new Waiting(700));
  nextOf(first, 12345);
  second.restoreState(first.saveState());
  sameSound(whole.subarray(24690), nextOf(second, plan.lengthFrames - 12345), 'restored');
  assert.deepEqual({ ...first.now }, { frame: 12344, sequence: 0, order: 0, pattern: 0, row: 2, tick: 1, pass: 0, speed: 6, tempoTenThousandths: 1250000 });

  // a state for a plugin of another size is refused, and the player goes on with its own
  const other = new TrackerPlayer(plan, new Waiting(701));
  nextOf(other, 5000);
  failsWith('AMP5801', () => other.restoreState(first.saveState()));
  nearSamples(whole.subarray(10000, 30000), nextOf(other, 10000), 1e-6, 'untouched');
  failsWith('AMP5803', () => new TrackerPlayer(plan, new Waiting(5, false)).saveState());
});

// What a plugin gets in the first four rows.
function toPlugin(quirk, channel, instrument, rows, more = '') {
  const plan = textPlan(`tracker 1\nformat it\nprofile impulse-tracker-2.14 ${quirk}\nflags instruments\nchannel 1 pan 128 ${channel}\nsample 1 empty\n`
    + `instrument 1 "" {\n  ${instrument}\n}\nplugin 1 "synth" {\n  id 56737450 41424344\n}\n${more}`
    + `pattern 0 rows 8 {\n  ${rows}\n}\nsequence 1 { 0 } speed 6\n`), plugin = new Waiting(0);
  nextOf(new TrackerPlayer(plan, plugin), plan.lengthFrames);
  return plugin.sent.filter((e, i) => plugin.events[i][0] < 4 * 5292);
}

// a note, a volume, a glide and a key off with a volume; then what is sent: N note:velocity, F note, P program:bank, C controller:value
const ASKED = '0 1 C-5 01\n  1 1 ... .. v32\n  2 1 E-5 .. ... G08\n  3 1 === .. v16', TWO = '0 1 C-5 01\n  1 1 E-5 01\n  2 1 ';
const OWN = 'plugin 1 midi channel 3 program 1 bank 1', GOES_ON = 'nna continue plugin 1 midi channel 3';
for (const [quirk, channel, instrument, rows, expected] of [
  ['', '', OWN, ASKED, 'P0:0 N60:127 C7:64 F60 C7:32'],
  ['+plugin-ignore-tone-portamento', '', OWN, ASKED, 'P0:0 N60:127 C7:64 F60 N64:64 F64 C7:32'],
  ['+midi-volume-on-note-off-bug', '', OWN, ASKED, 'P0:0 N60:127 C7:64 F60'],
  ['+midi-cc-bug-emulation', '', OWN, ASKED, 'P0:0 N60:127 C32:39 F60 N64:64 F64'],
  ['+plugin-default-program-and-bank1', '', OWN, ASKED, 'N60:127 C7:64 F60 C7:32'],
  ['', 'plugin 1', 'midi channel 3', ASKED, ''],
  ['+midi-notes-from-channel-plugin', 'plugin 1', 'midi channel 3', ASKED, 'N60:127 C7:64 F60 C7:32'],
  ['', '', GOES_ON, `${TWO}===`, 'N60:127 N64:127 F64'],
  ['+legacy-plugin-nna-behaviour', '', GOES_ON, `${TWO}===`, 'N60:127 N64:127 F64 F60'],
  ['', '', GOES_ON, `${TWO}... .. ... S70`, 'N60:127 N64:127 F60'],
]) {
  test(`KH-04 what a plugin gets: ${quirk || 'as now'}, ${instrument}, ${rows.slice(-3)}`, () => {
    const { NoteOn, NoteOff, ProgramChange, Controller, Bend } = TrackerPluginEventKind;
    const word = (e) => ({ [NoteOn]: `N${e.a}:${e.b}`, [NoteOff]: `F${e.a}`, [ProgramChange]: `P${e.a}:${e.b}`, [Controller]: `C${e.a}:${e.b}` })[e.kind] ?? `${e.kind}`;
    assert.equal(toPlugin(quirk, channel, instrument, rows).filter((e) => e.kind !== Bend).map(word).join(' '), expected);
  });
}

for (const [quirk, rows, expected] of [
  ['', '0 1 C-5 01 v64 J37\n  2 1 ===', 'N60 N63 F60 N67 F63 N60 F67 N63 F60 N67 F63 N60 F67 F60'],
  ['', '0 1 C-5 01 v64\n  1 1 ... .. ... J30\n  2 1 E-5 01', 'N60 N60 F60 N63 F60 N60 F63 N63 F60 N60 F63 F60 N64'],
  ['-it-tremor', '0 1 C-5 01 v64 I11', 'N60 F60 N60 F60 N60 F60'],
]) {
  test(`KH-05 an arpeggio and a tremor give a plugin notes: ${expected}`, () => {
    const { NoteOn, NoteOff, Bend } = TrackerPluginEventKind, all = toPlugin(quirk, '', 'plugin 1 midi channel 3 bend 12', rows);
    const notes = all.filter((e) => e.kind === NoteOn || e.kind === NoteOff).map((e) => (e.kind === NoteOn ? 'N' : 'F') + e.a);
    assert.equal(notes.join(' '), expected);
    assert.ok(!all.some((e) => e.kind === Bend && Math.abs(e.a - 8192) > 8));
  });
}

test('KH-06 a plugin that is an instrument is as loud as the module says', () => {
  const plan = textPlan(plugged + SONG), gain = levelsOfPlugins(plan.module.profile);
  const effect = nextOf(new TrackerPlayer(plan, new Waiting(0)), plan.lengthFrames), told = nextOf(new TrackerPlayer(plan, new Waiting(0, true, true)), plan.lengthFrames);
  assert.notEqual(gain, 1);
  nearSamples(effect.map((x) => x * gain), told, 1e-6, 'an instrument');
  nearSamples(effect, nextOf(new TrackerPlayer(plan, new Waiting(0, true, false)), plan.lengthFrames), 1e-6, 'an effect');
});

for (const [name, latency] of [['a plugin', 0], ['a late plugin', 100], ['the FM chip', -1]]) {
  test(`KH-07 the global volume moves ${name}`, () => {
    const sound = (volume) => {
      const plan = textPlan(latency < 0
        ? `tracker 1\nformat s3m\nchannel 1 pan 128\nsample 1 opl 21 31 4F 00 F2 D2 52 73 00 00 0C 00 rate 8363 volume 64\n`
          + `pattern 0 rows 64 {\n  0 1 C-5 01 ... ${volume}\n}\nsequence 1 { 0 } speed 6\n`
        : `tracker 1\nformat it\nflags instruments\nchannel 1 pan 128\nsample 1 empty\ninstrument 1 "" {\n  plugin 1 midi channel 3\n}\n`
          + `plugin 1 "synth" {\n  id 56737450 41424344\n}\npattern 0 rows 8 {\n  0 1 C-5 01 ... ${volume}\n}\nsequence 1 { 0 } speed 6\n`);
      return nextOf(new TrackerPlayer(plan, latency < 0 ? null : new Waiting(latency, true, true)), Math.min(20000, plan.lengthFrames));
    };
    // 80 is full in IT and 40 in S3M
    const full = sound(latency < 0 ? 'V40' : 'V80');
    assert.ok(full.some((x) => Math.abs(x) > 0.001));
    nearSamples(full.map((x) => x / 2), sound(latency < 0 ? 'V20' : 'V40'), 1e-6, 'half');
  });
}

test('KH-08 a smooth macro moves a message for a plugin over the row', () => {
  const all = toPlugin('', 'plugin 1', 'map C-0..B-9 = 1', '0 1 ... .. ... Z00\n  1 1 ... .. ... \\7F', 'macros {\n  sfx 0 "B001z"\n}\n');
  assert.deepEqual(all.filter((e) => e.kind === TrackerPluginEventKind.Controller && e.a === 1).map((e) => e.b), [0, 21, 42, 63, 84, 105, 127]);
});

test('KH-09 a song that starts in the middle knows the instrument of the rows before it', () => {
  const text = (plugins, instrument, macro) => 'tracker 1\nformat it\nflags instruments\nchannel 1 pan 128\n'
    + 'sample 1 opl 21 31 4F 00 F2 D2 52 73 00 00 0C 00 rate 8363 volume 64\n'
    + `instrument 1 "" {\n  ${instrument}\n}\n${plugins}macros {\n  sfx 0 "${macro}"\n}\n`
    + 'pattern 0 rows 8 {\n  0 1 C-5 01\n  2 1 ... .. ... Z40\n  3 1 E-5\n}\nsequence 1 { 0 } speed 6\n';

  // the note of row 3 has no number: it plays the instrument of row 0
  const sound = nextOf(new TrackerPlayer(textPlan(text('', 'map C-0..B-9 = 1\n  fadeout 100', 'F0F080z'), { startRow: 3 }), null), 4096);
  assert.ok(sound.some((x) => Math.abs(x) > 0.001));

  // the macro of row 2 reaches the plugin that played; the note of row 0 is missing
  const plugin = new Waiting(0);
  nextOf(new TrackerPlayer(textPlan(text('plugin 1 "synth" {\n  id 56737450 41424344\n}\n', 'plugin 1 midi channel 3', 'B001z'), { startRow: 2 }), plugin), 512);
  assert.deepEqual(plugin.sent.filter((e) => e.kind === TrackerPluginEventKind.Controller).map((e) => [e.a, e.b]), [[1, 64]]);
  assert.ok(!plugin.sent.some((e) => e.kind === TrackerPluginEventKind.NoteOn));
});

test('KH-09 a song that starts in the middle gives a plugin the values of the rows before it', () => {
  const text = 'tracker 1\nformat it\nflags instruments\nchannel 1 pan 128 plugin 1\nsample 1 empty\n'
    + 'instrument 1 "" {\n  plugin 1 midi channel 3 program 5 bank 2\n}\nplugin 1 "synth" {\n  id 56737450 41424344\n}\nmacros {\n  sfx 0 "B001z"\n}\n'
    + 'pattern 0 rows 8 {\n  0 1 ... .. ... Z10\n  1 1 C-5 01\n  2 1 ... .. ... Z40\n}\nsequence 1 { 0 } speed 6\n';
  const whole = textPlan(text, { repeats: 1 }), { NoteOn, ProgramChange, Controller } = TrackerPluginEventKind;
  const first = (plan) => {
    const plugin = new Waiting(0);
    nextOf(new TrackerPlayer(plan, plugin), 512);
    return plugin.sent.filter((e) => [NoteOn, ProgramChange, Controller].includes(e.kind))
      .map((e) => `${{ [NoteOn]: 'N', [ProgramChange]: 'P', [Controller]: 'C' }[e.kind]}${e.a}:${e.b}`).join(' ');
  };
  const from = (pass, row) => TrackerPlayer.prepareFrom(whole, trackerTimeline.rows(whole).find((r) => r.pass === pass && r.row === row).frame,
    trackerPlayOptions({ tail: 0, startRow: row }), TrackerLimitsK.Default, null);

  // from row 4: the program, then the last value of the controller; the note is missing
  assert.equal(first(textPlan(text, { startRow: 4 })), 'P4:1 C1:64');
  assert.equal(first(from(0, 4)), 'P4:1 C1:64');

  // from the first row there is nothing before it, but the second time around there is
  assert.equal(first(textPlan(text)), 'C1:16');
  assert.equal(first(from(1, 0)), 'P4:1 C1:64 C1:16');
  assert.equal(first(from(0, 0)), 'C1:16');
});

test('KH-04 an old bend is a little smaller', () => {
  const last = (quirk) => toPlugin(quirk, '', 'plugin 1 midi channel 3 bend 12', '0 1 C-5 01\n  1 1 ... .. ... F10\n  2 1 ... .. ... F10')
    .findLast((e) => e.kind === TrackerPluginEventKind.Bend).a;
  const now = last(''), old = last('+old-midi-pitch-bends');
  assert.ok(now > 8192 && now < 16384);
  assert.ok(Math.abs(old - 8192 - (now - 8192) * 208 / 255) <= 2);
});

test('KH-03 notes of an instrument go to its plugin at their frames', () => {
  const plan = textPlan(`tracker 1
format it
flags instruments
channel 1 pan 128
sample 1 empty
instrument 1 "" {
  plugin 1 midi channel 3 program 5 bank 2 bend 12
}
plugin 1 "synth" {
  id 56737450 41424344
}
pattern 0 rows 8 {
  0 1 C-5 01
  2 1 E-5 01
  4 1 ===
}
sequence 1 { 0 } speed 6
`);
  const plugin = new Waiting(0), sound = nextOf(new TrackerPlayer(plan, plugin), plan.lengthFrames), { NoteOn, NoteOff, ProgramChange } = TrackerPluginEventKind;
  assert.ok(sound.some((x) => x !== 0));
  assert.deepEqual(plugin.events.filter(([, kind]) => [NoteOn, NoteOff, ProgramChange].includes(kind)), [
    [0, ProgramChange, 3, 4], [0, NoteOn, 3, 60], [10584, NoteOff, 3, 60], [10584, NoteOn, 3, 64], [21168, NoteOff, 3, 64],
  ]);
  assert.ok(plan.issues.some((i) => i.message.includes('2 notes')));
  assert.ok(wholeOf(plan).every((x) => x === 0));
});

test('KG-05 the settings of the wave plugin are the piece that OpenMPT keeps', () => {
  // by hand after PluginData of LFOPlugin.cpp: the word, version 0, amplitude 1, offset 0.25, frequency 0.5, wave 2, parameter 7, tempo, polarity, not bypassed, no controller, one shot
  const piece = [0x4C, 0x46, 0x4F, 0x20, 0, 0, 0, 0, 0, 0, 0x80, 0x3F, 0, 0, 0x80, 0x3E, 0, 0, 0, 0x3F, 2, 0, 0, 0, 7, 0, 0, 0, 1, 1, 0, 0, 1];
  const made = (data) => {
    const slot = trackerPlugin(1, 0x54504D4F, 0x204F464C, { data: Uint8Array.from(data) });
    return new BuiltIn(BuiltIn.kindOf(slot), slot, 44100, 0);
  };
  const wave = made(piece);
  assert.deepEqual([...wave.knobs], [1, 0.25, 0.5, 1, 2 / 32, 1, 0, 1, 0]);
  assert.equal(wave.moves, 7);
  // the word of a VST2 plugin before it makes it another thing, for OpenMPT too
  // sample-compare-ok: the nine settings
  assert.deepEqual([...made([0x66, 0x45, 0x76, 0x4E, ...piece]).knobs], [...made([]).knobs]);
});

test('KG-05 the settings of a VST2 plugin go to the host and come back', () => {
  const plugin = trackerPlugin(1, 0x56737450, 0x41424344, { name: 'synth', program: 2 }), { toHostState, withHostState } = trackerPluginState;
  const check = (data, wanted, back, program) => {
    const { bytes, why } = toHostState({ ...plugin, data: Uint8Array.from(data) }, 'vst2');
    assert.equal(why, null);
    // sample-compare-ok: the few bytes of a setting
    assert.deepEqual([...bytes], wanted);
    const again = withHostState(plugin, 'vst2', bytes);
    // sample-compare-ok: the few bytes of a setting
    assert.deepEqual([...again.data], back);
    assert.equal(again.program, program);
  };
  const values = [0, 0, 0, 0, 0, 0, 0x80, 0x3E, 0, 0, 0x40, 0x3F], piece = [0x66, 0x45, 0x76, 0x4E, 9, 8, 7, 6, 5], back = [0x66, 0x45, 0x76, 0x4E, 1, 2, 3];
  check(values, [2, 2, 0, 0, 0, 0, 0, 0x80, 0x3E, 0, 0, 0x40, 0x3F], values, 2);
  check(piece, [1, 9, 8, 7, 6, 5], piece, 2);

  // a bank and a program of Steinberg, high byte first
  const preset = (form, version, future) => [...Buffer.from('CcnK'), 0, 0, 0, 0, ...Buffer.from(form), 0, 0, 0, version, ...Buffer.from('ABCD'), 0, 0, 0, 1, 0, 0, 0, 1,
    ...new Array(future).fill(0), 0, 0, 0, 3, 1, 2, 3];
  check(preset('FBCh', 2, 128), [1, 1, 2, 3], back, 2);
  check(preset('FPCh', 1, 28), [3, 1, 2, 3], back, -1);

  // what cannot go says why
  const reason = (data, backend) => toHostState({ ...plugin, data: Uint8Array.from(data) }, backend);
  for (const refused of [reason(preset('FBCh', 2, 128).slice(0, 161), 'vst2'), reason(values, 'clap')]) {
    assert.equal(refused.bytes, null);
    assert.equal(refused.why.code, 'AMP7051');
  }
  assert.deepEqual(reason([], 'vst2'), { bytes: null, why: null });
  assert.throws(() => withHostState(plugin, 'vst2', Uint8Array.of(9, 1)));
  assert.throws(() => withHostState(plugin, 'vst3', Uint8Array.of(1, 1)));
});

// The product plays the core in a worker of the page and of Remix: it may lean on nothing of the page or of the Studio.
test('KJ-01 the core imports only itself, the exact mathematics and the hash', () => {
  const lib = new URL('../', import.meta.url), seen = new Set(), todo = [new URL('tracker/index.mjs', lib).href, new URL('tracker/playing/player.mjs', lib).href];
  while (todo.length > 0) {
    const url = todo.pop();
    if (seen.has(url)) continue;
    seen.add(url);
    assert.ok(existsSync(new URL(url)), `${url} is not there`);
    const source = readFileSync(new URL(url), 'utf8');
    const own = url.startsWith(new URL('tracker/', lib).href);
    // sha256.mjs is AMPLE's one hash in the browser: C# has it in .NET, and a copy inside the core would be a second one
    const hash = url === new URL('sha256.mjs', lib).href;
    assert.ok(own || hash || url === new URL('deterministic-math.mjs', lib).href, `${url} is outside the core`);
    if (own || hash) assert.ok(!/\b(?:document|window|fetch|localStorage|Date\.now|performance|Math\.random)\s*[.(]|\bimport\(/.test(source.replace(/\/\/.*$/gm, '')), url);
    for (const [, path] of source.matchAll(/(?:from|import)\s+'([^']+)'/g)) todo.push(new URL(path, url).href);
  }
  assert.ok(seen.size > 60, `${seen.size} files`);
});
