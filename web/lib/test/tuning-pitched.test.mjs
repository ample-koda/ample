// The tuning of the pitched blocks of the browser twins (report mode, plan/tuning-report-js.md): the same notes, options and measurement as
// tests/Ample.Engine.Tests/PitchedTuningTests.cs, through the song renderers of the twins. The blocks come from the template registry (spec/templates,
// category Instruments): a block with no twin here is listed with its reason. The models tuning exact fixed (FIXED) stay within FIXED_LIMIT_CENTS, every other
// row within LIMIT_CENTS; KNOWN_OFF lists what is off by design or waits for a decision.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { measure, hzOf } from './pitch-meter.mjs';
import { renderSongSynth } from '../dsp-song-render.mjs';
import { renderSongPhysical } from '../physical-song.mjs';
import { renderSongModal } from '../modal-song.mjs';
import { renderSongDX10 } from '../mda-dx10-song.mjs';
import { renderSongOpl } from '../opl-song.mjs';
import { renderSongEPiano } from '../mda-epiano-song.mjs';
import { renderLlamaRange } from '../clientside-delay-llama.mjs';
import { songNotes, songTempo, songMasterSeed } from '../dsp-song-render.mjs';
import { renderSeed } from '../stable-rng.mjs';
import { shippedTemplateIds } from '../../../tools/shipped-templates.mjs';

// a small deterministic generator (mulberry32), -0.5..0.5
const noiseFrom = (seed) => () => {
  seed = (seed + 0x6d2b79f5) | 0;
  let t = Math.imul(seed ^ (seed >>> 15), 1 | seed);
  t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
  return (((t ^ (t >>> 14)) >>> 0) / 4294967296) - 0.5;
};
const RATE = 44100, BAR = 2 * RATE, LIMIT_CENTS = 40, FIXED_LIMIT_CENTS = 8, FROM = 0.35, TO = 1.4;
const PLUCK = { from: 0.1, to: 0.6 };   // a plucked or struck string: its high notes have decayed by 0.35 s
const FLUTE = [55, 60, 69, 76, 84];   // the flute's range (C3 is below it: the jet overblows to the third harmonic)
/** The models that tuning exact (PhysicalTuning) puts in tune. */
const FIXED = new Set(['stifkarp', 'flute', 'saxofony', 'blowhole', 'plucked', 'sitar', 'mandolin', 'guitar', 'percflut'].map((m) => `physical/${m}`));
const WIDE = [36, 48, 60, 72, 84];   // plucked strings: the error grows with the pitch
const MID = [48, 55, 60, 69, 76], LOW = [28, 33, 40, 45, 52];
const SPEC = new URL('../../../spec/templates/', import.meta.url);
const templates = Object.fromEntries(readdirSync(SPEC).filter((f) => f.endsWith('.json')).map((f) => JSON.parse(readFileSync(new URL(f, SPEC), 'utf8'))).map((t) => [t.id, t]));
const options = (id, name) => templates[id].parameters.find((p) => p.name === name).options;

/** Instrument blocks with no twin case, and why. */
const NOT_MEASURED = {
  bass: 'plays the notes of a sample set of the project', piano: 'plays the notes of a sample set of the project', guitar: 'plays the notes of a sample set of the project',
  gm: 'needs a SoundFont file of the project', sampler: 'needs a WAV file of the project', 'midi-render': 'plays a MIDI file through a SoundFont of the project',
  macro: 'a user-made block', drums: 'unpitched', 'drum-voice': 'unpitched',
  'mda-piano': 'no song renderer in the twin (mda-piano-core.mjs is checked by the conformance vectors)', miauw: 'no twin (made on the server)',
  'plugin-instrument': 'a plugin of the machine, not a model of AMPLE',
};

/** Models that are off by design or wait for a decision (key block/option), with the reason (PitchedTuningTests.KnownOff). Each fails the limit; the test fails when one no longer does. */
const KNOWN_OFF = {
  'mda-dx10/e-bass': 'the lowest note (A1) has no clear pitch: weak fundamental, check',
  'physical/brass': 'does not speak below about A4 at velocity 100 (the lip does not lock to the bore; also so in STK 5.0.1); where it speaks, 25-65 cents sharp. '
    + 'Waits for a decision (lip tension or pressure per note)',
  'physical/modalbar': 'no pitch on the lowest notes (guess: bar modes of the preset not scaled to the note, or by design for inharmonic bars)',
  'mda-dx10/koto': 'by design? inharmonic FM ratio patch, no single pitch',
  'mda-dx10/chunky-bass': 'by design? FM patch with a noisy attack, the pitch moves',
  'mda-dx10/square-bass': 'by design: partials 2, 3, 5, 6 and 7 of a quarter of the note (an FM ratio patch with no fundamental); the meter reads the '
    + 'strongest, the third, a fourth under the note; the series is in tune',
  'mda-dx10/syn-tom': 'by design: drum patch with a falling pitch',
  'modal/strings': 'by design: five strings tuned to a chord (an octave under, the note, a minor third, a fifth, an octave up); the lowest is the loudest',
  'modal/ominous': 'by design: the hidden voice of the module, two FM oscillators a fourth under and a major third over the note',
  'physical/recorder': 'the register follows the breath pressure per note (a recorder needs its own pressure for each note); at velocity 100 most notes sound '
    + 'a higher register; on its fundamental it is 9-16 cents sharp. Waits for a decision (a pressure per note)',
  'physical/whistle': 'by design: STK\'s police whistle sounds two octaves over the note (4 x the frequency), and the pea and the breath move it about 100 '
    + 'cents up',
  'physical/bowed': 'at velocity 100 the bow drives the second mode (an octave up) on most notes; bow-pressure 70 % or a lower pressure plays the note '
    + '(+2 to +9 cents). A playing regime, not the length (tuning exact takes the delays off it). Waits for a decision (the bow force)',
  'physical/tubebell': 'by design: a bell; the strongest partial is the note (two partials 9 cents either side), and partials a tritone and two octaves '
    + 'and a half apart make the meter read an octave under',
  'physical/mesh2d': 'by design: a 2D mesh of noise, no pitch',
  'physical/resonate': 'by design: a noise resonator, no clear pitch',
};

/** The cases of the Instruments templates: { type, option, lines (block options), notes }. */
function casesOf(id) {
  const c = (type, option, lines, notes = MID, fold = false, window = { from: FROM, to: TO }) => ({ type, option, lines, notes, fold, ...window });
  switch (id) {
    case 'synth': return options(id, 'wave').filter((w) => w !== 'noise').map((w) => c(id, w, [`wave ${w}`]));
    case 'delay-llama': return [c(id, 'vowel a', ['vowel 0']), c(id, 'vowel o', ['vowel 75'])];
    case 'modal': return options(id, 'model').map((m) => (m === 'string' ? c(id, m, [`model ${m}`], MID, false, PLUCK) : c(id, m, [`model ${m}`])));
    case 'physical': return options(id, 'model').filter((m) => m !== 'shakers').map((m) => (['sitar', 'plucked', 'mandolin', 'guitar', 'stifkarp'].includes(m)
      ? c(id, m, [`model ${m}`], WIDE, false, PLUCK) : c(id, m, [`model ${m}`], m === 'flute' ? FLUTE : MID)));
    case 'mda-epiano': case 'mda-dx10': return options(id, 'preset').map((p) => c(id, p, [`preset ${p}`], p.includes('bass') ? LOW : MID, id === 'mda-dx10'));
    case 'opl': return options(id, 'preset').map((p) => c(id, p, [`preset ${p}`], MID, true,
      ['electric-piano', 'glass-bells', 'plucked-string', 'marimba'].includes(p) ? PLUCK : { from: FROM, to: TO }));   // these die away by themselves
    default: return [];
  }
}

// only the blocks the tree ships: a block of the private plugin system (release-paths.txt) has no tuning case and is not named here
const shipped = new Set(shippedTemplateIds());
const instruments = Object.values(templates).filter((t) => t.category === 'Instruments' && shipped.has(t.id)).map((t) => t.id).sort();
const key = (c) => (c.option ? `${c.type}/${c.option}` : c.type);

function song(c) {
  const notes = c.notes.map((p, i) => `${i + 1}:0:3:${p}:100`).join(' ');
  const head = 'composition "tuning" { ample 3  tempo 120  master-seed 7 }\n\n';
  const clip = `midi-clip notes at 1 for ${c.notes.length} {\n  notes "${notes}"\n}\n\n`;
  return `${head}${clip}${c.type} fx {\n${c.lines.map((l) => `  ${l}\n`).join('')}}\n`;
}

async function render(c) {
  const text = song(c), bars = c.notes.length;
  const take = (r) => r.channels[0];
  switch (c.type) {
    case 'synth': return take(renderSongSynth(text, null, null, RATE, bars));
    case 'physical': return take(renderSongPhysical(text, templates.physical, RATE, bars));
    case 'modal': return take(await renderSongModal(text, templates.modal, RATE, bars));
    case 'mda-dx10': return take(await renderSongDX10(text, templates['mda-dx10'], RATE, bars));
    case 'opl': return take(await renderSongOpl(text, templates.opl, RATE, bars));
    case 'mda-epiano': return take(await renderSongEPiano(text, templates['mda-epiano'], RATE, bars));
    case 'delay-llama': {
      const params = Object.fromEntries(c.lines.map((l) => /^(\S+)\s+(.*)$/.exec(l).slice(1, 3)));
      return renderLlamaRange(songNotes(text), params, RATE, 1, bars, BAR, renderSeed('delay-llama', songMasterSeed(text), 'fx'), Infinity, 3).left;
    }
    default: throw new Error(`no twin renderer for ${c.type}`);
  }
}

async function measureCase(c) {
  assert.equal(songTempo(song(c)), 120);
  const audio = await render(c);
  return c.notes.map((pitch, i) => {
    const r = measure(audio, RATE, i * 2 + c.from, i * 2 + c.to, hzOf(pitch));
    if (c.fold && r.pitched) r.cents -= 1200 * Math.round(r.cents / 1200);   // a preset sets its own octave
    return { c, pitch, r };
  });
}

const NAMES = ['C', 'C#', 'D', 'D#', 'E', 'F', 'F#', 'G', 'G#', 'A', 'A#', 'B'];
const noteName = (p) => `${NAMES[p % 12]}${Math.floor(p / 12) - 1}`;
const cell = ({ r }) => (r.pitched ? `${r.cents >= 0 ? '+' : ''}${r.cents.toFixed(1)} / ${Number.isNaN(r.spread) ? 'spectrum' : r.spread.toFixed(1)}` : 'no pitch');
const off = ({ c, r }) => !r.pitched || Math.abs(r.cents) > (FIXED.has(key(c)) ? FIXED_LIMIT_CENTS : LIMIT_CENTS);

function report(rows) {
  const lines = ['# Tuning of the pitched blocks (JS twins)', '',
    'Pitch of the steady part of each note (0.35 s to 1.4 s of a note of 1.5 s; plucked strings and modal string 0.1 s to 0.6 s) '
      + 'against equal temperament, A = 440 Hz, by YIN. Each cell is cents / spread: the median of the frames, and highest minus lowest frame. '
      + '`no pitch`: no clear period. Songs are `ample 3` (tuning exact).', '',
    `Limit of the test: ${LIMIT_CENTS} cents; ${FIXED_LIMIT_CENTS} cents for the models tuning exact fixed. Known off: ${Object.keys(KNOWN_OFF).length}.`, '',
    '| block / model | note 1 | note 2 | note 3 | note 4 | note 5 | worst | notes |', '|---|---|---|---|---|---|---|---|'];
  for (const k of [...new Set(rows.map((x) => key(x.c)))]) {
    const mine = rows.filter((x) => key(x.c) === k), worst = Math.max(...mine.filter((x) => x.r.pitched).map((x) => Math.abs(x.r.cents)));
    const cells = mine.map((x) => `${noteName(x.pitch)} ${cell(x)}`).join(' | ');
    const flag = `${mine[0].c.fold ? 'octave folded. ' : ''}${FIXED.has(k) ? 'fixed by tuning exact. ' : ''}${KNOWN_OFF[k] ? `known off: ${KNOWN_OFF[k]}` : ''}`;
    lines.push(`| ${k} | ${cells} | ${Number.isFinite(worst) ? worst.toFixed(1) : 'no pitch'} | ${flag} |`);
  }
  return `${lines.join('\n')}\n`;
}

test('every instrument block has twin cases or a reason not to', () => {
  const missing = instruments.filter((id) => casesOf(id).length === 0 && !NOT_MEASURED[id]);
  assert.deepEqual(missing, [], `no case in casesOf and no reason in NOT_MEASURED for: ${missing.join(', ')}`);
  const dead = Object.keys(NOT_MEASURED).filter((id) => !templates[id] || casesOf(id).length > 0);
  assert.deepEqual(dead, [], `NOT_MEASURED lists a block that is gone or has cases: ${dead.join(', ')}`);
});

test('the meter reads a known pitch and shows a harmonic lock as hundreds of cents', () => {
  const tone = (hz, harmonics) => Float64Array.from({ length: RATE * 3 }, (_, i) => harmonics.reduce((s, a, h) => s + a * Math.sin((2 * Math.PI * hz * (h + 1) * i) / RATE), 0));
  for (const [expected, off] of [[55, 0], [261.6256, 0], [440, 30], [880, -45], [1318.5, 12]]) {
    for (const harmonics of [[1], [1, 0.5, 0.33, 0.25, 0.2], [0.2, 1, 0.3]]) {
      const r = measure(tone(expected * 2 ** (off / 1200), harmonics), RATE, 0.3, 2.5, expected);
      assert.ok(r.pitched && Math.abs(r.cents - off) < 2 && r.spread < 2, `${expected} ${off}: ${JSON.stringify(r)}`);
    }
  }
  const high = measure(tone(1320, [1]), RATE, 0.3, 2.5, 440);
  assert.ok(Math.abs(high.cents - 1902) < 2, JSON.stringify(high));
  const rand5 = noiseFrom(5), noise = Float64Array.from({ length: RATE * 3 }, rand5);
  assert.equal(measure(noise, RATE, 0.3, 2.5, 440).pitched, false);
});

test('a tone in loud noise has no period but is read from the spectrum', () => {
  const rand = noiseFrom(3);
  const x = Float64Array.from({ length: RATE * 3 }, (_, i) => Math.sin(2 * Math.PI * 440 * 2 ** (20 / 1200) * i / RATE) + 0.5 * Math.sin(2 * Math.PI * 880 * 2 ** (20 / 1200) * i / RATE) + 4 * rand());
  const r = measure(x, RATE, 0.3, 2.5, 440);
  assert.ok(r.pitched && Number.isNaN(r.spread) && Math.abs(r.cents - 20) < 5, JSON.stringify(r));
});

test('every pitched block and model of the twins is in tune or in the known off list', { timeout: 570000 }, async () => {
  const rows = [];
  for (const id of instruments) for (const c of casesOf(id)) rows.push(...await measureCase(c));
  if (process.env.AMPLE_TUNING_REPORT_JS) writeFileSync(process.env.AMPLE_TUNING_REPORT_JS, report(rows));
  const bad = rows.filter((x) => off(x) && !KNOWN_OFF[key(x.c)]).map((x) => `${key(x.c)} ${noteName(x.pitch)} ${cell(x)}`);
  assert.deepEqual(bad, [], `off by more than ${LIMIT_CENTS} cents and not in KNOWN_OFF`);
  const stale = Object.keys(KNOWN_OFF).filter((k) => !rows.some((x) => key(x.c) === k && off(x)));
  assert.deepEqual(stale, [], 'in KNOWN_OFF but within the limit (remove it)');
});
