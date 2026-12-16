// Writes spec-tests/marbles/notes-cases.json: the notes of the marbles block for a set of settings, made by the browser twin
// (web/lib/clientside-midi-marbles.mjs). MarblesNotesTests (C#) builds the same cases and must give the same notes; the node test checks the file
// is current. Run: node tools/gen-marbles-corpus.mjs [--check]
import fs from 'node:fs';
import { marblesMidiEvents } from '../web/lib/clientside-midi-marbles.mjs';

const chords = [
  { bar: 1, beat: 0, beats: 8, pitch: 50, velocity: 90 }, { bar: 1, beat: 0, beats: 8, pitch: 57, velocity: 90 },
  { bar: 3, beat: 0, beats: 6, pitch: 45, velocity: 90 }, { bar: 4, beat: 2.5, beats: 1.5, pitch: 52, velocity: 90 },
];
const cases = [
  { name: 'defaults', params: {}, seed: '1', barBeats: 4, input: null, firstBar: 1, bars: 4 },
  { name: 'coin pentatonic loop', params: { 't-bias': '35', spread: '30', steps: '85', scale: 'pentatonic', 'deja-vu': '50', length: '5' },
    seed: '424242', barBeats: 4, input: null, firstBar: 1, bars: 8 },
  { name: 'clusters jitter', params: { model: 'clusters', 't-bias': '80', jitter: '30', rate: '1/16', voices: 'all' }, seed: '77', barBeats: 4,
    input: null, firstBar: 1, bars: 4 },
  { name: 'drums in 7/8', params: { model: 'drums', 't-bias': '90', rate: '1/16', range: 'positive', gate: '30' }, seed: '9', barBeats: 3.5,
    input: null, firstBar: 1, bars: 4 },
  { name: 'markov minor', params: { model: 'markov', 't-bias': '70', scale: 'minor', 'deja-vu': '70', 'deja-vu-on': 't', voices: 't1' },
    seed: '5', barBeats: 4, input: null, firstBar: 1, bars: 6 },
  { name: 'divider full range', params: { model: 'divider', 't-bias': '20', range: 'full', steps: '30', voices: 't3', velocity: '70' },
    seed: '13', barBeats: 3, input: null, firstBar: 1, bars: 4 },
  { name: 'a range of the song', params: { model: 'three-states', 'x-bias': '70', scale: 'pelog' }, seed: '21', barBeats: 4, input: null,
    firstBar: 3, bars: 2 },
  { name: 'chords as windows', params: { model: 'independent', rate: '1/8', scale: 'bhairav', 'deja-vu': '30', 'deja-vu-on': 'x' }, seed: '3',
    barBeats: 4, input: { notes: chords }, firstBar: 1, bars: 5 },
  { name: 'off without notes', params: { enabled: 'off' }, seed: '3', barBeats: 4, input: null, firstBar: 1, bars: 2 },
];

const out = cases.map((c) => ({
  ...c,
  expected: marblesMidiEvents(c.input, c.params, c.seed, c.barBeats, { firstBar: c.firstBar, bars: c.bars }).notes,
}));
const text = JSON.stringify({ about: 'Made by tools/gen-marbles-corpus.mjs from the browser twin; MarblesNotesTests builds the same cases.', cases: out }, null, 1) + '\n';
const file = new URL('../spec-tests/marbles/notes-cases.json', import.meta.url);
if (process.argv.includes('--check')) {
  if (fs.readFileSync(file, 'utf8') !== text) { console.error('spec-tests/marbles/notes-cases.json is not current: node tools/gen-marbles-corpus.mjs'); process.exit(1); }
} else {
  fs.mkdirSync(new URL('../spec-tests/marbles/', import.meta.url), { recursive: true });
  fs.writeFileSync(file, text);
}
console.log(`${out.length} cases, ${out.reduce((n, c) => n + c.expected.length, 0)} notes`);
