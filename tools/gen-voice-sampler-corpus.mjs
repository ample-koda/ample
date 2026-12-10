// Makes spec-tests/voice-sampler/cases.json: the sampler 2.0 with the marks of a note (ID07: x, y, pressure, timbre, gain and the curves inside a note)
// rendered by the JavaScript twin. The C# renderer reads the same text and notes and must give the same samples (tests/Ample.Engine.Tests/NoteExpressionTests.cs).
import { writeFileSync, mkdirSync, readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { renderSampler2Channels } from '../web/lib/clientside-sampler-two.mjs';

export const RATE = 8000, BAR = 16000;
const root = fileURLToPath(new URL('..', import.meta.url));
const specs = JSON.parse(readFileSync(root + 'spec/templates/sampler.json', 'utf8')).sections;
export const sampleOf = () => Int16Array.from({ length: RATE }, (_, i) => (((i * 37) % 4000) - 2000) * 8);
const wav = (samples, rate) => {
  const bytes = new Uint8Array(44 + samples.length * 2), view = new DataView(bytes.buffer);
  const put = (at, text) => [...text].forEach((c, i) => { bytes[at + i] = c.charCodeAt(0); });
  put(0, 'RIFF'); view.setUint32(4, 36 + samples.length * 2, true); put(8, 'WAVEfmt '); view.setUint32(16, 16, true);
  view.setUint16(20, 1, true); view.setUint16(22, 1, true); view.setUint32(24, rate, true); view.setUint32(28, rate * 2, true);
  view.setUint16(32, 2, true); view.setUint16(34, 16, true); put(36, 'data'); view.setUint32(40, samples.length * 2, true);
  samples.forEach((s, i) => view.setInt16(44 + i * 2, s, true));
  return bytes;
};
const note = (beat, beats, pitch, extra = {}) => ({ bar: 1, beat, beats, pitch, velocity: 100, ...extra });
const FILTER = '  filter 1 { type lowpass  cutoff 1500 Hz }\n';
const XMOD = '  mod 1 { from x  to filter1.cutoff  amount 80 % }\n';
export const CASES = [
  {
    id: 'x and timbre move the cutoff, y the pan',
    body: `${FILTER}${XMOD}  mod 2 { from timbre  to filter1.cutoff  amount 40 % }\n  mod 3 { from y  to amp.pan  amount 60 % }\n`,
    notes: [note(0, 1, 60, { x: 100, y: 50 }), note(1, 1, 64, { timbre: 0, pressure: 100 }), note(2, 1, 67)],
  },
  { id: 'a note with its own gain', body: '', notes: [note(0, 1, 60), note(1, 1, 60, { gain: -60 }), note(2, 1, 60, { gain: 35 })] },
  {
    id: 'curves inside a note: x, pressure, timbre and pitch',
    body: `${FILTER}${XMOD}  mod 2 { from pressure  to amp.level  amount 30 % }\n  mod 3 { from timbre  to filter1.cutoff  amount 40 % }\n`,
    notes: [
      note(0, 2, 60, { curves: { x: 'auto(0:0,1:100)', pitch: 'auto(0:0,1:300,2:0)' } }),
      note(2, 2, 64, { curves: { pressure: 'auto(0:20,2:100)', timbre: 'auto(0:0,1:100)' } }),
    ],
  },
];
/** Renders one case with the JavaScript twin: { left, right } of one bar. */
export function renderCase(c) {
  const lines = `sampler lead {\n  from m.notes -> notes\n  file hit.wav\n${c.body}}`.split('\n');
  return renderSampler2Channels({
    lines, header: 0, block: 'lead', specs, notes: c.notes, files: { 'hit.wav': wav(sampleOf(), RATE) },
    rate: RATE, firstBar: 1, bars: 1, samplesPerBar: BAR, beatsPerBar: 4, seed: 5n,
  });
}
if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) {
  const cases = CASES.map((c) => {
    const { left, right } = renderCase(c);
    const at = [];
    for (let f = 0; f < BAR; f += 211) at.push(f);
    let energy = 0;
    for (let i = 0; i < BAR; i++) energy += left[i] * left[i] + right[i] * right[i];
    return { id: c.id, body: c.body, notes: c.notes, at, left: at.map((f) => left[f]), right: at.map((f) => right[f]), energy };
  });
  mkdirSync(`${root}spec-tests/voice-sampler`, { recursive: true });
  const comment = 'The sampler 2.0 with the marks of a note (ID07), made by tools/gen-voice-sampler-corpus.mjs from the JavaScript twin. '
    + 'The sample is ((i*37 % 4000) - 2000) * 8 at 8000 Hz, a bar is 16000 frames, the seed is 5.';
  writeFileSync(`${root}spec-tests/voice-sampler/cases.json`, `${JSON.stringify({ $comment: comment, rate: RATE, bar: BAR, cases })}\n`);
  console.log(cases.map((c) => `${c.id}: energy ${c.energy.toFixed(4)}`).join('\n'));
}
