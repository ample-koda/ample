// The sound itself against numbers that tools/tracker-oracle/sounds.py worked out apart, and against the hashes of C# (SoundTests.cs, HashTests.cs).
import test from 'node:test';
import assert from 'node:assert/strict';
import { existsSync } from 'node:fs';
import { TrackerPlayer, foundations, trackerTimeline } from '../tracker/index.mjs';
import { PaulaTables } from '../tracker/playing/paula-tables.g.mjs';
import { trackerPlayOptions } from '../tracker/playing/options.mjs';
import { corpusJson } from './tracker-fixtures.mjs';
import { differs, hashOf, isHeard, nextOf, planOf, sameSound, songNames, songPlan, textPlan, wholeOf } from './tracker-play.mjs';
import { caseIndex, caseOf, moduleOfCase, moduleOfText, optionsOfCase } from './tracker-tracer.mjs';

for (const one of corpusJson('sounds.json').sounds) {
  test(`${one.id.join(' ')} ${one.name}: ${one.says}`, () => {
    const plan = planOf(moduleOfCase(one, one.name), optionsOfCase(one));
    if (one.length !== undefined) assert.equal(plan.lengthFrames, one.length);
    if (!one.sound) return;
    const sound = wholeOf(plan);
    for (const { from, near, left, right } of one.sound) {
      [left, right].forEach((side, offset) => (side ?? []).forEach((wanted, i) => {
        const found = sound[(from + i) * 2 + offset];
        assert.ok(Math.abs(found - wanted) <= near, `${one.name}: side ${offset} of frame ${from + i} is ${found}, not ${wanted}`);
      }));
    }
  });
}

test('KP-14 an FM patch of one sine sounds at its pitch and falls silent', () => {
  const plan = textPlan(`tracker 1
format mptm
channel 1 pan 128
sample 1 opl 21 21 3F 00 F0 F0 0F 0F 00 00 01 00 rate 8363 volume 64
instrument 1 "" {
  map C-0..B-9 = 1
}
pattern 0 rows 2 {
  0 1 A-5 01
}
sequence 1 { 0 } speed 50
`, { tail: 1, tailSeconds: 5 });
  const sound = wholeOf(plan), crossings = [];
  for (let i = 4410; i < 4410 + 44100; i++) {
    const before = sound[i * 2], now = sound[(i + 1) * 2];
    if (before < 0 && now >= 0) crossings.push(i + before / (before - now));
  }
  const hertz = 44100 * (crossings.length - 1) / (crossings.at(-1) - crossings[0]);
  assert.ok(hertz > 439.8 && hertz < 440.2, `${hertz} Hz`);
  assert.equal(plan.songFrames, 88200);
  assert.ok(plan.capabilities.usesOpl && plan.lengthFrames > plan.songFrames);
  // the fastest release is 64 samples of the chip, 57 of the 83 frames after the song: the last 30 are silent
  assert.ok(sound.subarray(-60).every((x) => Math.abs(x) <= 1e-4));
});

// How loud 960 frames of the left and the right side are together.
const loudness = (sound, at) => Math.sqrt(sound.subarray(at * 2, at * 2 + 960).reduce((sum, x) => sum + x * x, 0) / 960);
const FM = 'opl 21 31 4F 00 F2 D2 52 73 00 00 0C 00 rate 22050 volume 64';

test('KP-14 an FM note that a slide takes its pitch away rings on, as in libopenmpt', () => {
  // the tick without a pitch does not reach the chip; the numbers are what libopenmpt 0.8.10 gives
  const sound = wholeOf(textPlan(`tracker 1
format mptm
pitch-law it-amiga
channel 1 pan 128
sample 1 ${FM}
sample 2 file "s/loop.wav" rate 22050 volume 64 loop 0..64
pattern 0 rows 4 {
  0 1 B-6 02
  1 1 ... 01 ... F25
}
sequence 1 { 0 } speed 6
`, { sampleRate: 48000, interpolation: 1 }));
  for (const [at, wanted] of [[6720, 0.100662], [7680, 0.087255], [9600, 0.065262], [11520, 0.048941]]) {
    assert.ok(Math.abs(loudness(sound, at) - wanted) < 1e-4, `${loudness(sound, at)} at frame ${at}, not ${wanted}`);
  }
});

test('KP-14 a number after a cut FM note takes the sides of the chip away, as in libopenmpt', () => {
  const sound = wholeOf(textPlan(`tracker 1
format it
channel 1 pan 128
sample 1 ${FM}
sample 2 ${FM}
pattern 0 rows 8 {
  0 1 C-5 01
  1 1 ^^^
  2 1 ... 02
}
sequence 1 { 0 } speed 2
`, { sampleRate: 48000, interpolation: 1 }));
  assert.ok(Math.abs(loudness(sound, 2880) - 0.067077) < 1e-4, `the cut note rings on: ${loudness(sound, 2880)}`);
  assert.ok(sound.subarray(4800 * 2).every((x) => Math.abs(x) < 1e-6));
});

test('KP-14 a pitch becomes the number and the block of the chip', () => {
  const { OplVoice } = foundations;
  assert.equal(OplVoice.numberFor(440), 580 | (4 << 10));
  assert.equal(OplVoice.numberFor(0), 0);
  assert.equal(OplVoice.numberFor(6000) >> 10, 7);
  assert.equal(OplVoice.numberFor(100000), 1023 | (7 << 10));
});

test('KP-15 a step of the Paula chip is its table', () => {
  const plan = textPlan(`tracker 1
format it
channel 1 pan 128
sample 1 file "s/step.wav" rate 44100 volume 64
pattern 0 rows 1 {
  0 1 C-5 01
}
sequence 1 { 0 } speed 1
`, { interpolation: 6, ramping: 1 });
  const sound = wholeOf(plan), level = 16384 / 32768 * 48 / 128 / 2;
  assert.ok(plan.capabilities.usesPaula);
  let age = 0;
  for (let frame = 0; frame < 200; frame++) {
    if (frame < 8) { assert.equal(sound[frame * 2], 0); continue; }
    age += 80 + Math.floor((frame + 1) * 18895 / 44100) - Math.floor(frame * 18895 / 44100);
    const wanted = age >= PaulaTables.Length ? level : level * (1 - PaulaTables.A1200[age] / 131072);
    assert.ok(Math.abs(sound[frame * 2] - wanted) <= 1e-6, `frame ${frame}: ${sound[frame * 2]}, not ${wanted}`);
  }
});

const effects = {
  chorus: '44584D4F EFE6629C', compressor: '44584D4F EF011F79', distortion: '44584D4F EF114C90', echo: '44584D4F EF3E932C',
  flanger: '44584D4F EFCA3D92', gargle: '44584D4F DAFD8210', reverb: '44584D4F EF985E71', 'waves reverb': '44584D4F 87FC0268', digibooster: '304D4244 6F686345',
};
for (const [name, id] of Object.entries(effects)) {
  test(`KP-16 ${name} changes the sound and stays finite`, () => {
    const song = (plugin) => `tracker 1
format it
channel 1 pan 60 plugin 1
sample 1 file "s/loop.wav" rate 8363 volume 64 loop 0..64
${plugin}pattern 0 rows 16 {
  0 1 C-5 01
  8 1 ^^^
}
sequence 1 { 0 } speed 6
`;
    const plan = textPlan(song(`plugin 1 "${name}" {\n  id ${id}\n}\n`)), sound = wholeOf(plan);
    const other = wholeOf(textPlan(song(`plugin 1 "${name}" {\n  id ${id}\n  values 0.4 0.6 0.3 0.7 0.35\n}\n`)));
    assert.ok(plan.capabilities.usesBuiltInPlugins);
    assert.ok(sound.every((x) => Math.abs(x) <= 8) && other.every((x) => Math.abs(x) <= 8));
    assert.ok(differs(wholeOf(textPlan(song(''))), sound), `${name} does nothing`);
    assert.ok(differs(other, sound), `the parameters of ${name} do nothing`);
    sameSound(sound, wholeOf(plan, 77), name);
  });
}

test('KP-20 a song that starts later sounds as the whole song does from there', () => {
  // at 57,600 frames a second a tick of 144 BPM is 1,000 frames, so no part of a frame is left over at order 2
  const module = moduleOfText(`tracker 1
format it
channel 1 pan 40
channel 2 pan 200
sample 1 file "s/loop.wav" rate 8363 volume 64 loop 0..64
pattern 0 rows 8 {
  0 1 C-5 01 ... T90 | 2 E-5 01 ... V50
}
pattern 1 rows 8 {
  0 1 ^^^ | 2 ^^^
}
pattern 2 rows 8 {
  0 1 G-5 01 | 2 D-4 01 v40 H48
}
sequence 1 { 0 1 2 } speed 4
`, 'later');
  const all = { tail: 0, sampleRate: 57600 }, whole = planOf(module, trackerPlayOptions(all)), later = planOf(module, trackerPlayOptions({ ...all, startOrder: 2 }));
  const from = trackerTimeline.rows(whole).find((r) => r.order === 2).frame;
  assert.equal(from, 64000);
  assert.equal(later.lengthFrames, whole.lengthFrames - from);
  sameSound(wholeOf(whole).subarray(from * 2), wholeOf(later), 'from order 2');
});

// hashes.json is made once by HashTests.cs with AMPLE_TRACKER_RECORD=1; both languages must make these bits
test('KQ-06 every song gives the recorded bits', () => {
  assert.ok(existsSync(new URL('../../../spec-tests/tracker/hashes.json', import.meta.url)), 'hashes.json is not there: run HashTests with AMPLE_TRACKER_RECORD=1');
  const known = corpusJson('hashes.json'), made = {};
  for (const name of songNames) {
    made[`song ${name} 44100`] = hashOf(wholeOf(songPlan(name)));
    for (const rate of [22050, 48000]) made[`song ${name} ${rate}`] = hashOf(nextOf(new TrackerPlayer(songPlan(name, { sampleRate: rate })), rate));
  }
  for (const name of caseIndex.cases) {
    const one = caseOf(name), plan = planOf(moduleOfCase(one, name), optionsOfCase(one));
    made[`case ${name}`] = hashOf(nextOf(new TrackerPlayer(plan), Math.min(plan.lengthFrames, 3 * 44100)));
  }
  assert.ok(isHeard(wholeOf(songPlan('mod'))));
  const wrong = [...new Set([...Object.keys(made), ...Object.keys(known)])].filter((key) => made[key] !== known[key]);
  assert.equal(wrong.length, 0, `${wrong.length} songs sound different: ${wrong.slice(0, 20).join(', ')}`);
});
