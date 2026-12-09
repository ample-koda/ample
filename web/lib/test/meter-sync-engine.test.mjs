// #2018 review 3: a length in bars inside the synth 2.0, sampler 2.0 and delay 2.0 twins counts the beats of a bar as the engine does. The engine gives the voice
// engines (int)BeatsPerBar (Synth2.cs, OneShotSampler.cs), so a bar of 7/8 is 3 quarter notes there, and the delay with sections reads `sync` and its echo
// times with 4 beats a bar in every meter (Effects.DelayWithSections: SyncedSeconds(sync, bpm), ReadDelay without a meter). The twins used the song meter, so
// a bar-synced LFO in 7/8 and a delay `sync 1 bar` in 3/4 differed from the build (native probe: -1.8 dB and -5.4 dB against the take).
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { renderSynth2Channels } from '../clientside-synth2.mjs';
import { renderSampler2Channels } from '../clientside-sampler-two.mjs';
import { delayWithSections } from '../clientside-delay-two.mjs';
import { blockSections } from '../synth-editing.mjs';

const specs = (name) => JSON.parse(readFileSync(new URL(`../../../spec/templates/${name}.json`, import.meta.url), 'utf8')).sections;
const rate = 8000, bpm = 120;
const most = (a, b) => { let m = 0; for (let c = 0; c < 2; c++) for (let i = 0; i < a[c].length; i++) m = Math.max(m, Math.abs(a[c][i] - b[c][i])); return m; };
const notes = [{ bar: 1, beat: 0, beats: 3, pitch: 48, velocity: 100 }, { bar: 2, beat: 0, beats: 3, pitch: 52, velocity: 100 }, { bar: 3, beat: 1, beats: 2, pitch: 55, velocity: 100 }];

test('synth 2.0: an LFO synced to 1 bar in 7/8 runs at 3 quarter notes, as the engine', () => {
  const render = (sync) => {
    const lines = ['synth fx {', '  osc 1 { wave saw }', '  filter 1 { cutoff 600 Hz }', `  lfo 1 { sync ${sync}  retrigger free }`, '  mod 1 { from lfo1  to filter1.cutoff  amount 60 % }', '}'];
    const spb = Math.floor(3.5 * 60 * rate * 1000 / (bpm * 1000));
    const out = renderSynth2Channels({ lines, header: 0, block: 'fx', specs: specs('synth'), notes, rate, firstBar: 1, bars: 3, samplesPerBar: spb, beatsPerBar: 3.5, bpm });
    return [out.left, out.right];
  };
  assert.equal(most(render('1 bar'), render('3/4')), 0);
  assert.ok(most(render('1 bar'), render('7/8')) > 0.01, 'the bar of the song meter (3.5 quarter notes) is not what the engine plays');
});

test('sampler 2.0: an LFO synced to 1 bar in 7/8 runs at 3 quarter notes, as the engine', () => {
  const wav = (() => {
    const values = Array.from({ length: 12000 }, (_, i) => Math.sin(i * 0.07) * 0.6), bytes = new Uint8Array(44 + values.length * 2), view = new DataView(bytes.buffer);
    const put = (at, t) => [...t].forEach((ch, i) => { bytes[at + i] = ch.charCodeAt(0); });
    put(0, 'RIFF'); view.setUint32(4, 36 + values.length * 2, true); put(8, 'WAVEfmt '); view.setUint32(16, 16, true); view.setUint16(20, 1, true); view.setUint16(22, 1, true);
    view.setUint32(24, rate, true); view.setUint32(28, rate * 2, true); view.setUint16(32, 2, true); view.setUint16(34, 16, true); put(36, 'data'); view.setUint32(40, values.length * 2, true);
    values.forEach((v, i) => view.setInt16(44 + i * 2, Math.round(v * 20000), true));
    return bytes;
  })();
  const render = (sync) => {
    const lines = ['sampler fx {', '  file hit.wav', '  root 60', '  mode hold', '  filter 1 { cutoff 900 Hz }', `  lfo 1 { sync ${sync}  retrigger free }`,
      '  mod 1 { from lfo1  to filter1.cutoff  amount 60 % }', '}'];
    const spb = Math.floor(3.5 * 60 * rate * 1000 / (bpm * 1000));
    const out = renderSampler2Channels({ lines, header: 0, block: 'fx', specs: specs('sampler'), notes, files: { 'hit.wav': wav }, rate, firstBar: 1, bars: 3, samplesPerBar: spb,
      beatsPerBar: 3.5, seed: 0n });
    return [out.left, out.right];
  };
  assert.equal(most(render('1 bar'), render('3/4')), 0);
  assert.ok(most(render('1 bar'), render('7/8')) > 0.01);
});

test('delay 2.0: sync 1 bar is 4 quarter notes in every meter, as the engine', async () => {
  const frames = rate * 6, input = new Float32Array(frames);
  for (let i = 0; i < 400; i++) input[i] = Math.sin(i * 0.3) * (1 - i / 400);
  const lines = ['delay fx {', '  echo { mode stereo }', '}'], sections = blockSections(lines, 0);
  const render = async (sync, beatsPerBar) => (await delayWithSections({ sampleRate: rate, channels: [input, input] }, { sync, feedback: '50%', mix: '50%' }, null, bpm, 1,
    { sections, specs: specs('delay'), beatsPerBar })).channels;
  for (const meter of [3, 5, 3.5]) assert.equal(most(await render('1 bar', meter), await render('1/1', meter)), 0, `meter of ${meter} beats`);
});
