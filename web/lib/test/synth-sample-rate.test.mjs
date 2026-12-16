import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { renderSynth2Channels } from '../clientside-synth2.mjs';
import { loadedSynthFiles } from '../voice-files.mjs';
import { EXACT } from '../sample-math.mjs';   // the engine's maths, as the C# twins play

// A synth 2.0 plays a project WAV at the rate the WAV was recorded at, whatever the rate of the song (#1839); twin of SynthSampleRateTests.cs.
const template = JSON.parse(readFileSync(new URL('../../../spec/templates/synth.json', import.meta.url), 'utf8'));
const RATE = 44100;

/** A 441 Hz sine of one second, recorded at the given rate, as the bytes of a mono 16-bit WAV. */
function sine(rate) {
  const bytes = Buffer.alloc(44 + rate * 2);
  bytes.write('RIFF', 0); bytes.writeUInt32LE(bytes.length - 8, 4); bytes.write('WAVE', 8); bytes.write('fmt ', 12); bytes.writeUInt32LE(16, 16);
  bytes.writeUInt16LE(1, 20); bytes.writeUInt16LE(1, 22); bytes.writeUInt32LE(rate, 24); bytes.writeUInt32LE(rate * 2, 28); bytes.writeUInt16LE(2, 32);
  bytes.writeUInt16LE(16, 34); bytes.write('data', 36); bytes.writeUInt32LE(rate * 2, 40);
  for (let i = 0; i < rate; i++) bytes.writeInt16LE(Math.round(16000 * Math.sin(2 * Math.PI * 441 * i / rate)), 44 + i * 2);
  return new Uint8Array(bytes);
}

function render(section, fileRate) {
  const song = `composition "x" { ample 1  tempo 120 }\n\nsynth lead {\n${section}}\n`;
  return renderSynth2Channels({
    lines: song.split('\n'), header: 2, block: 'lead', specs: template.sections, notes: [{ bar: 1, beat: 0, beats: 2, pitch: 69, velocity: 100 }],
    rate: RATE, firstBar: 1, bars: 1, samplesPerBar: 2 * RATE, bpm: 120, files: { 'tone.wav': sine(fileRate) },
  }).left;
}

// the pitch heard: rising zero crossings from 0.2 s to 0.7 s
function hz(samples) {
  let first = -1, last = -1, count = 0;
  for (let i = RATE / 5; i < RATE * 7 / 10; i++) {
    if (samples[i - 1] < 0 && samples[i] >= 0) { if (first < 0) first = i; last = i; count++; }
  }
  return count < 2 ? 0 : (count - 1) * RATE / (last - first);
}

for (const fileRate of [22050, 44100, 48000]) {
  test(`a sample oscillator plays a ${fileRate} Hz WAV at its own rate`, () => {
    const heard = hz(render('  osc 1 { wave sample  sample tone.wav  root 69 }\n', fileRate));
    assert.ok(heard > 439 && heard < 443, `${heard} Hz`);
  });
}

for (const fileRate of [22050, 48000]) {
  test(`a sample operator plays a ${fileRate} Hz WAV at its own rate`, () => {
    const heard = hz(render('  op 1 { output 100 %  wave sample  sample tone.wav  root 69 }\n', fileRate));
    assert.ok(heard > 439 && heard < 443, `${heard} Hz`);
  });
}

test('a loaded sample keeps the rate of its file', () => {
  const out = loadedSynthFiles({ samples: { 0: 'tone.wav' } }, { 'tone.wav': sine(48000) }, undefined, EXACT);
  assert.equal(out.samples[0].rate, 48000);
  assert.equal(out.samples[0].frames.length, 48000);
});

// #2015 follow-up review: other rates, a transposed note, the high quality, and header rates no recording has (twin of SynthSampleRateTests.cs)
const withHeader = (bytes, rate) => { const b = new Uint8Array(bytes); new DataView(b.buffer).setUint32(24, rate, true); return b; };
function renderBytes(section, bytes, pitch = 69) {
  const song = `composition "x" { ample 1  tempo 120 }\n\nsynth lead {\n${section}}\n`;
  return renderSynth2Channels({
    lines: song.split('\n'), header: 2, block: 'lead', specs: template.sections, notes: [{ bar: 1, beat: 0, beats: 2, pitch, velocity: 100 }],
    rate: RATE, firstBar: 1, bars: 1, samplesPerBar: 2 * RATE, bpm: 120, files: { 'tone.wav': bytes },
  }).left;
}

for (const [fileRate, pitch, quality] of [[96000, 69, ''], [48000, 81, ''], [22050, 57, ''], [48000, 69, '  quality high'], [22050, 69, '  quality draft']]) {
  test(`a sample oscillator plays a ${fileRate} Hz WAV at its own rate at pitch ${pitch}${quality}`, () => {
    const heard = hz(renderBytes(`  osc 1 { wave sample  sample tone.wav  root 69${quality} }\n`, sine(fileRate), pitch)), want = 441 * 2 ** ((pitch - 69) / 12);
    assert.ok(heard > want * 0.995 && heard < want * 1.005, `${heard} Hz, want ${want}`);
  });
}

for (const header of [0, 0x80000000, 0xFFFFFFFF]) {
  test(`a header rate of ${header} plays at the song rate`, () => {
    const heard = hz(renderBytes('  osc 1 { wave sample  sample tone.wav  root 69 }\n', withHeader(sine(RATE), header)));
    assert.ok(heard > 439 && heard < 443, `${heard} Hz`);
  });
}

for (const body of ['  osc 1 { wave sample  sample tone.wav  root 69 }\n', '  osc 1 { wave sample  sample tone.wav  root 69  quality high }\n',
  '  op 1 { output 100 %  wave sample  sample tone.wav  root 69 }\n', '  op 1 { output 100 %  wave sample  sample tone.wav  root 69  quality high }\n']) {
  test(`a recording with an extreme header rate runs out without an error: ${body.trim()}`, () => {
    const left = renderBytes(body, withHeader(sine(RATE), 2147483647));
    for (let i = RATE / 10; i < left.length; i++) assert.equal(left[i], 0, `frame ${i}`);
  });
}

for (const quality of ['', '  quality high']) {
  test(`a phase-modulated sample operator sounds the same from a 48k and a 44.1k recording${quality}`, () => {
    const body = `  op 1 { output 100 %  wave sample  sample tone.wav  root 69${quality} }\n  op 2 { ratio 2${quality} }\n  link 1 { from 2  to 1  index 1 }\n`;
    const at48 = renderBytes(body, sine(48000)), at44 = renderBytes(body, sine(RATE));
    let peak = 0, most = 0;
    for (let i = 0; i < at44.length; i++) { peak = Math.max(peak, Math.abs(at44[i])); most = Math.max(most, Math.abs(at48[i] - at44[i])); }
    assert.ok(peak > 0.03, `peak ${peak}`);
    assert.ok(most <= peak / 50, `largest difference ${most} of a peak of ${peak}`);
  });
}
