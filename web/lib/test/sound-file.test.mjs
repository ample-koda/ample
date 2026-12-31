// The twin of SoundFileReader.cs (import-audio from ample 4 on): the same bits as the build for the shared rows, and what a person hears. The C# side is tests/Ample.Engine.Tests/FileReadTests.cs.
import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { openSoundFile, soundFileChannels, withLoopEnds } from '../sound-file.mjs';
import { placeImportedAudio } from '../clientside-import-audio.mjs';
import { isDeepWav } from '../float-wav.mjs';

const rows = JSON.parse(readFileSync(new URL('../../../spec-tests/sound-file/cases.json', import.meta.url), 'utf8')).rows;
const steps = (i, c) => ((i * (c ? 193 : 97)) % 4001 - 2000) / 4096;

export function wavOf({ rate, channels, kind, frames, extensible = false }, sound = steps) {
  const width = (kind === 33 ? 32 : kind) / 8, head = extensible ? 68 : 44, bytes = new Uint8Array(head + frames * channels * width), view = new DataView(bytes.buffer);
  const tag = (at, text) => [...text].forEach((c, i) => { bytes[at + i] = c.charCodeAt(0); });
  tag(0, 'RIFF'); tag(8, 'WAVEfmt '); view.setInt32(16, extensible ? 40 : 16, true); view.setUint16(20, extensible ? 0xfffe : kind === 33 ? 3 : 1, true); view.setInt16(22, channels, true);
  view.setInt32(24, rate, true); view.setInt32(28, rate * channels * width, true); view.setInt16(32, channels * width, true); view.setInt16(34, width * 8, true);
  if (extensible) { view.setInt16(36, 22, true); view.setInt16(38, width * 8, true); view.setInt32(40, 3, true); view.setInt16(44, kind === 33 ? 3 : 1, true); }
  tag(head - 8, 'data'); view.setInt32(head - 4, frames * channels * width, true);
  for (let i = 0; i < frames; i++) for (let c = 0; c < channels; c++) {
    const v = sound(i, c), p = head + (i * channels + c) * width;
    if (kind === 8) bytes[p] = Math.floor(v * 128) + 128;
    else if (kind === 16) view.setInt16(p, Math.floor(v * 32768), true);
    else if (kind === 24) { const whole = Math.floor(v * 8388608); view.setInt16(p, (whole << 16) >> 16, true); bytes[p + 2] = whole >> 16; }
    else if (kind === 32) view.setInt32(p, Math.floor(v * 2147483648), true);
    else view.setFloat32(p, v, true);
  }
  return bytes;
}

export const loopOf = (row) => (row.loop ? { from: row.loop[0], to: row.loop[1], fade: row.loop[2] } : null);

for (const row of rows) {
  test(`${row.rate} Hz, ${row.channels} channels, kind ${row.kind} at ${row.song} Hz${row.loop ? `, loop ${row.loop}` : ''} gives the bits of the build`, () => {
    const file = openSoundFile(wavOf(row), row.song);
    assert.equal(file.length, row.length);
    // sample-compare-ok: a hash per channel, no samples
    assert.deepEqual(Array.from({ length: file.channels }, (_, c) => createHash('sha256').update(new Uint8Array(file.floats(c, 0, file.length, loopOf(row)).buffer)).digest('hex')), row.sha256);
  });
}

test('16 bits at the rate of the song are what the file says, and the 16-bit way rounds everything else', () => {
  const same = wavOf({ rate: 44100, channels: 2, kind: 16, frames: 500 });
  assert.deepEqual(soundFileChannels(same, 44100, false), soundFileChannels(same, 44100, true));
  const [left] = soundFileChannels(wavOf({ rate: 48000, channels: 2, kind: 24, frames: 5000 }), 44100, false);
  assert.ok(left.every((v) => Number.isInteger(v * 32768)));
});

test('a stretch is that part of the whole, and one broken float is silence', () => {
  const file = openSoundFile(wavOf({ rate: 48000, channels: 2, kind: 24, frames: 9000 }), 44100);
  assert.deepEqual(file.floats(1, 500, 5001), file.floats(1).slice(500, 5001));
  const broken = openSoundFile(wavOf({ rate: 48000, channels: 1, kind: 33, frames: 4800 }, (i) => (i === 2400 ? NaN : 0.25)), 44100).floats(0);
  assert.ok(broken.every(Number.isFinite));
});

test('six channels are refused with a reason, and a head without a length of its samples is read to the end', () => {
  assert.throws(() => openSoundFile(wavOf({ rate: 48000, channels: 6, kind: 16, frames: 10 }), 44100), /it has 6 channels/);
  const stream = wavOf({ rate: 44100, channels: 1, kind: 24, frames: 10 });
  new DataView(stream.buffer).setInt32(40, -1, true);
  assert.equal(openSoundFile(stream, 44100).length, 10);
  assert.equal(isDeepWav(stream, 44100), false);   // the float path of ample 3 did not take it
});

const tone = (i) => 0.5 * Math.cos(2 * Math.PI * 100 * i / 48000);

test('only the frames near the ends of a loop change, and they are those of a reading with the loop', () => {
  const file = openSoundFile(wavOf({ rate: 48000, channels: 2, kind: 24, frames: 30000 }), 44100), plain = [0, 1].map((c) => file.rounded(c));
  for (const loop of [{ from: 0, to: file.length, fade: 0 }, { from: 3000, to: 20001, fade: 0 }, { from: 500, to: 560, fade: 0 }, { from: 0, to: file.length, fade: 7 }]) {
    withLoopEnds(file, plain, loop).forEach((made, c) => assert.ok(Buffer.from(made.buffer).equals(Buffer.from(file.rounded(c, 0, file.length, loop).buffer)), JSON.stringify(loop)));
  }
});

test('a looped block at another rate has no tick at its join', () => {
  const file = openSoundFile(wavOf({ rate: 48000, channels: 1, kind: 33, frames: 48000 }, tone), 44100), channels = [file.rounded(0)];
  // from frame 441 on: an intro begins where the file does, after silence
  const worst = (audio, params) => placeImportedAudio(audio, { loop: 'on', ...params }, 88200, 2, null, 1, 44100).channels[0].slice(441, 160000)
    .reduce((most, v, i) => Math.max(most, Math.abs(v - 0.5 * Math.cos(2 * Math.PI * 100 * i / 44100))), 0);
  for (const params of [{}, { loop_start: '0.25', loop_end: '0.75' }, { start: '0.1', end: '0.6' }]) {
    assert.ok(worst({ sampleRate: 44100, channels, file }, params) < 0.0001, JSON.stringify(params));
  }
  assert.ok(worst({ sampleRate: 44100, channels }, {}) > 0.01);   // without the file the ends are filtered against silence
});
