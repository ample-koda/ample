// The opl block in the browser (FN-01 to FN-05): the registers of the shared corpus (spec-tests/opl), the same samples as a module that plays the sound, its files,
// too many notes, a range against the whole song, and live notes. The C# side is tests/Ample.Engine.Tests/OplBlockTests.cs. @ample:opl
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { blockSections } from '../synth-editing.mjs';
import { TrackerPlayer } from '../tracker/index.mjs';
import { TrackerLimitsK } from '../tracker/model/limits.mjs';
import { trackerPlayOptions } from '../tracker/playing/options.mjs';
import { oplCost, oplFileNames, oplSoundOf, renderOplRange } from '../tracker-host/opl-block.mjs';
import { OplEngine } from '../tracker-host/opl-engine.mjs';
import { OPL_NEUTRAL, OPL_PRESETS, oplFromHex, oplToHex } from '../tracker-host/opl-sound.mjs';
import { renderSongOpl } from '../opl-song.mjs';
import { sameChannels, sameSamples } from './sample-compare.mjs';
import { moduleOfText, ROW } from './tracker-songs.mjs';

const read = (name) => JSON.parse(readFileSync(new URL(`../../../${name}`, import.meta.url), 'utf8'));
const template = read('spec/templates/opl.json'), presets = read('spec-tests/opl/presets.json'), sounds = read('spec-tests/opl/sounds.json');
const RATE = 44100, REFERENCE = '21 31 4F 00 F2 D2 52 73 00 00 0C 00';

/** The sound of a block with these lines. */
function soundOf(body, files = {}) {
  const lines = ['composition "t" { ample 4  tempo 125 }', 'opl b at 1 for 1 {', ...body.map((l) => `  ${l}`), '}'];
  const params = Object.fromEntries(body.map((l) => /^(file|preset|gain)\s+(.*)$/.exec(l)).filter(Boolean).map((m) => [m[1], m[2]]));
  return oplSoundOf('b', { preset: 'none', ...params }, blockSections(lines, 1), template.sections, files);
}

function play(sound, notes, frames) {
  const left = new Float32Array(frames), right = new Float32Array(frames);
  new OplEngine(sound, notes, RATE, 125, frames).render(left, right, frames);
  return [left, right];
}
const note = (start, held, pitch, velocity) => ({ start, held, pitch, velocity });
const peak = (channel, from = 0, to = channel.length) => {
  let most = 0;
  for (let i = from; i < to; i++) most = Math.max(most, Math.abs(channel[i]));
  return most;
};

test('FN-02 the presets are the bytes of the corpus', () => {
  assert.equal(OPL_NEUTRAL, presets.neutral);
  assert.deepEqual(OPL_PRESETS.map(([name, bytes]) => [name, bytes]), presets.presets);
  assert.deepEqual(template.parameters.find((p) => p.name === 'preset').options, ['none', ...presets.presets.map(([name]) => name)]);
});

for (const c of sounds.cases) {
  test(`FN-02 FN-03 ${c.name}`, () => {
    if (c.error) {
      assert.throws(() => soundOf(c.body), (e) => e.message.includes(c.error));
      return;
    }
    const sound = soundOf(c.body);
    assert.equal(oplToHex(sound), c.bytes);
    assert.deepEqual([sound.voices, sound.deepTremolo, sound.deepVibrato], [c.voices, c.deep === true, c.deep === true]);
  });
}

test('FN-01 a note is what a module plays with the same bytes', () => {
  for (const [bytes, volume, velocity] of [[REFERENCE, 64, 127], [REFERENCE, 32, 64], ['02 01 1A 00 F4 F3 36 44 00 01 0E 00', 64, 127]]) {
    const { module } = moduleOfText(['tracker 1', 'format s3m', 'speed 6  tempo 125', 'channel 1 "Lead"', `sample 1 "fm" opl ${bytes} rate 8363 volume 64`,
      'pattern 0 "A" rows 64 {', `   0  1 C-5 01 v${volume}`, '}', 'sequence 1 "Main" { 0 }', ''].join('\n'));
    const frames = 8 * ROW, want = new Float32Array(2 * frames);
    new TrackerPlayer(TrackerPlayer.prepare(module, trackerPlayOptions({ sampleRate: RATE }), TrackerLimitsK.Default)).render(want, null, frames);
    const got = play(soundOf([`file "${bytes}"`]), [note(0, 2 * frames, 60, velocity)], frames);
    const left = want.filter((_, i) => i % 2 === 0), right = want.filter((_, i) => i % 2 === 1);
    assert.ok(peak(left) > 0.005, 'the module is heard');
    for (let i = 0; i < frames; i++) {
      if (Math.abs(left[i] - got[0][i]) > 1e-6 || Math.abs(right[i] - got[1][i]) > 1e-6) assert.fail(`${bytes}, frame ${i}: ${left[i]} and ${got[0][i]}`);
    }
  }
});

test('FN-03 an instrument file is read, a cut one and a missing one are refused', () => {
  const patch = oplFromHex(REFERENCE).bytes, sbi = new Uint8Array(52), s3i = new Uint8Array(80), text = (at, bytes, words) => bytes.set(new TextEncoder().encode(words), at);
  text(0, sbi, 'SBI\x1ABell');
  sbi.set(patch, 36);
  s3i[0] = 2;
  s3i.set(patch, 16);
  text(76, s3i, 'SCRI');
  const files = { 'a.sbi': sbi, 'b.s3i': s3i, 'c.sbi': new TextEncoder().encode(REFERENCE), 'cut.sbi': sbi.slice(0, 30), 'cut.s3i': s3i.slice(0, 60) };
  for (const name of ['a.sbi', 'b.s3i', 'c.sbi']) assert.equal(oplToHex(soundOf([`file ${name}`], files)), REFERENCE, name);
  for (const name of ['cut.sbi', 'cut.s3i']) assert.throws(() => soundOf([`file ${name}`], files), /is not an FM instrument/, name);
  assert.throws(() => soundOf(['file none.sbi'], files), /was not found/);
  assert.deepEqual(oplFileNames({ file: 'fm/a.sbi' }, [], template.sections), ['fm/a.sbi']);
  assert.deepEqual(oplFileNames({ file: `"${REFERENCE}"` }, [], template.sections), []);
});

for (const [connection, most] of [['fm', 18], ['4op-fm-fm', 9]]) {
  test(`FN-04 one note more than the ${most} voices of ${connection} takes the place of the oldest without a click`, () => {
    const apart = 1000, sound = soundOf([`voice { connection ${connection} }`, 'op 2 { level 24  sustained on }', 'op 1 { sustained on }']);
    assert.equal(sound.voices, most);
    const last = most * apart, frames = last + 8000;
    const notes = Array.from({ length: most + 1 }, (_, i) => note(i * apart, 2 * frames, 48 + 2 * i, 40));
    const [all] = play(sound, notes, frames), [rest] = play(sound, notes.slice(1), frames);
    const gap = (from, to) => { let g = 0; for (let i = from; i < to; i++) g = Math.max(g, Math.abs(all[i] - rest[i])); return g; };
    const jump = (from, to) => { let g = 0; for (let i = from + 1; i <= to; i++) g = Math.max(g, Math.abs(all[i] - all[i - 1])); return g; };
    assert.ok(gap(last - 2000, last) > 0.0003, 'the oldest note was heard');   // quiet notes: all of them together have a peak of 0.01
    assert.ok(gap(last + 200, frames) < 0.00001, 'the other notes go on, with the new one');
    assert.ok(jump(last - 1, last + 200) < 2 * jump(last - 4000, last - 1), 'no click');
  });
}

const BAR = 88200;
const melody = [
  { bar: 1, beat: 2, beats: 2, pitch: 60, velocity: 100 }, { bar: 1, beat: 3, beats: 2, pitch: 64, velocity: 90 },
  { bar: 2, beat: 3.5, beats: 1.5, pitch: 72, velocity: 70 }, { bar: 3, beat: 1, beats: 1.5, pitch: 55, velocity: 110 },
];
const job = (body, params, firstBar, bars) => (
  { params, sound: soundOf(body), notes: melody, rate: RATE, firstBar, bars, samplesPerBar: BAR, beatsPerBar: 4, songBars: 4 });

test('FN-05 a range from bar 3 is the same bars of the whole song', () => {
  const body = ['preset wide-organ', 'voice { tremolo-depth high  vibrato-depth high }'];
  const whole = renderOplRange(job(body, { gain: '-3 dB' }, 1, 4)), part = renderOplRange(job(body, { gain: '-3 dB' }, 3, 1));
  sameChannels(part.channels, whole.channels.map((ch) => ch.subarray(2 * BAR, 3 * BAR)), 'bar 3');
  assert.ok(peak(part.channels[0], 0, 1000) > 0.005, 'a note from bar 2 rings into it');
  assert.ok(renderOplRange(job(body, { enabled: 'off' }, 3, 1)).channels[0].every((v) => v === 0));
  assert.equal(oplCost(job(body, { enabled: 'off' }, 3, 1)), 0);
  assert.ok(oplCost(job(body, {}, 3, 1)) > 0);
});

test('FN-05 the pieces in which it is rendered change nothing', () => {
  const sound = soundOf(['preset reed']), notes = [note(100, 30000, 60, 100), note(20000, 20000, 67, 80)], frames = 60000;
  const [want] = play(sound, notes, frames), engine = new OplEngine(sound, notes, RATE, 125, frames);
  const got = new Float32Array(frames), other = new Float32Array(frames);
  for (let at = 0, n = 1; at < frames; at += n, n = (n * 7) % 500 + 1) engine.render(got, other, Math.min(n, frames - at), at);
  sameSamples(got, want, 'odd pieces');
});

test('FN-05 the song of the vectors is the range of the preview in 16 bits', async () => {
  const song = ['composition "vec" { ample 1  tempo 120  master-seed 17 }', '', 'midi-clip m at 1 for 1 {', '  melody C4:1 E4:1 G4:1 C5:1', '  bars 1', '}', '',
    'opl fx {', '  from m.notes -> notes', '  preset reed', '  voice { feedback 2 }', '}', ''].join('\n');
  const taken = await renderSongOpl(song, template), notes = [60, 64, 67, 72].map((pitch, i) => ({ bar: 1, beat: i, beats: 1, pitch, velocity: 96 }));
  const range = renderOplRange({ ...job(['preset reed', 'voice { feedback 2 }'], {}, 1, 1), notes, songBars: 1 });
  assert.ok(peak(taken.channels[0]) > 0.02);
  for (let i = 0; i < BAR; i++) {
    if (Math.abs(taken.channels[0][i] - range.channels[0][i]) > 0.51 / 32768) assert.fail(`frame ${i}: ${taken.channels[0][i]} and ${range.channels[0][i]}`);
  }
});

test('a key that is played sounds until it is let go, next to the notes of the song', () => {
  const sound = soundOf(['op 2 { sustained on  release 10 }']), engine = new OplEngine(sound, [], RATE);
  const left = new Float32Array(4000), right = new Float32Array(4000);
  engine.render(left, right, 4000);
  assert.equal(peak(left), 0);
  engine.live(60, 100);
  engine.render(left, right, 4000);
  assert.ok(peak(left) > 0.015);
  assert.equal(engine.sounding, 1);
  engine.live(60, 0);
  for (let i = 0; i < 30; i++) engine.render(left, right, 4000);
  assert.ok(peak(left) < 0.0005, 'it dies away');
});
