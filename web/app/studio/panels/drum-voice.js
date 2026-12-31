// The drum voice editor (NT9 c): one card per voice section of a drum-voice block. Text stays the source: every control patches one option of one voice
// (commit of "voice.<voice>.<option>", the server's one section edit), Extract and Embed are one text change each. The audition, the waveform and the spectrum come
// from the browser twin of the engine (renderDrumVoice of drumVoiceOf), the same voice the build plays.
import { api } from '../../api.js';
import { S, applyText, flat } from '../../store.js';
import { placesOfBlock } from '../../song-time.js';
import { ask, el, toast } from '../../ui.js';
import { cutoffText, DRUM_VOICE_PRESETS, drumPattern, drumVoiceOf, renderDrumVoice } from '../../../lib/drum-voice.mjs';
import { blockVoices, defaultPath, drumVoiceActions, embedVoices, extractVoices, isPath } from '../../../lib/drum-voice-file.mjs';
import { explicitKey, seededStep } from '../../../lib/note-random.mjs';
import { fft } from '../../../lib/voice-oscillators.mjs';
import { control, plot, svg } from './helpers.js';
import { mathIsExact, playedParams } from '../../../lib/ample-steps.mjs';
import { songVersion } from '../../../lib/drum-grid.mjs';
import { sampleMath } from '../../../lib/sample-math.mjs';
import { registerStudioPanel } from './registry.js';

const RATE = 44100;
const headerOf = (block) => S.doc?.blocks.find((b) => b.name === block)?.line;
const optionsOf = (voice) => Object.fromEntries(voice.params.map((p) => [p.name, p.value]));
// the maths the block plays (#2515): the audition and the picture are made in it, as the build makes the voice
const mathsOf = (context) => sampleMath(mathIsExact(playedParams(flat().nodes.find((n) => n.id === context.block) || { tpl: 'drum-voice' }, context.params, songVersion(S.doc?.project))));
let audio = null;
// the step row of every voice (block:voice -> 16 steps): only to try the voice, never written into the song; four on the beat to start with
const patterns = new Map();
const patternOf = (key) => { if (!patterns.has(key)) patterns.set(key, Array.from({ length: 16 }, (_, i) => i % 4 === 0)); return patterns.get(key); };

// NT9: a row of 16 steps (sixteenths at the song's tempo) and Play pattern, to hear the voice in a groove
function stepRow(context, name, spec, M) {
  const steps = patternOf(`${context.block ?? ''}:${name}`);
  const buttons = steps.map((on, i) => {
    const b = el('button', { type: 'button', className: 'drum-voice-step', textContent: String(i + 1), 'aria-pressed': String(on), 'aria-label': `Step ${i + 1} of ${name}` });
    b.onclick = () => { steps[i] = !steps[i]; b.setAttribute('aria-pressed', String(steps[i])); };
    return b;
  });
  const title = 'Plays the voice on the steps that are on (sixteenths at the song tempo); the steps are not saved in the song.';
  const playPattern = el('button', { type: 'button', textContent: 'Play pattern', disabled: !spec, title });
  playPattern.onclick = () => play(Float32Array.from(drumPattern(renderDrumVoice(spec, 127, RATE, 1n, M), steps, placesOfBlock(context.block).tempoAt(1), RATE)));
  return el('div', { className: 'drum-voice-steps', role: 'group', 'aria-label': `Step row of ${name}` }, [...buttons, playPattern]);
}

function play(samples) {
  audio ??= new AudioContext();
  const buffer = audio.createBuffer(1, samples.length, RATE);
  buffer.getChannelData(0).set(samples);
  const source = audio.createBufferSource();
  source.buffer = buffer;
  source.connect(audio.destination);
  source.start();
}

// the spectrum runs from 20 Hz to 16 kHz on a log scale (as the native editor): the frequency at a place 0..1 across, and the place of a frequency
const spectrumHz = (across) => 20 * (16000 / 20) ** across;
const spectrumAcross = (hz) => Math.log(hz / 20) / Math.log(16000 / 20);

// the waveform (top) and the spectrum (bottom, 20 Hz to 16 kHz, 0 to -90 dB) of one hit
function picture(samples, M) {
  return plot('Waveform and spectrum of the voice', (graph) => {
    const step = Math.max(1, Math.floor(samples.length / 480)), wave = [];
    // both traces run from x 20 to 512 of the 520 wide plot (they ended about 30 px before the right edge)
    const across = (x) => 20 + (x * 492) / 479;
    for (let x = 0; x < 480 && x * step < samples.length; x++) wave.push(`${across(x)},${55 - 45 * samples[x * step]}`);
    graph.append(svg('polyline', { points: wave.join(' '), class: 'studio-graph-line' }));
    const n = 4096, re = new Float64Array(n), im = new Float64Array(n);
    for (let i = 0; i < n && i < samples.length; i++) re[i] = samples[i] * (0.5 - 0.5 * Math.cos(2 * Math.PI * i / n));
    fft(re, im, false, M);
    const spectrum = [];
    for (let x = 0; x < 480; x++) {
      // between two bins the level is interpolated: low down the log scale spreads one bin over many pixels, which drew steps
      const at = Math.min(n / 2 - 2, Math.max(1, spectrumHz(x / 479) * n / RATE)), bin = Math.floor(at), t = at - bin;
      const level = (1 - t) * Math.hypot(re[bin], im[bin]) + t * Math.hypot(re[bin + 1], im[bin + 1]);
      const db = 20 * Math.log10(level / 64 + 1e-9);
      spectrum.push(`${across(x)},${Math.max(120, Math.min(210, 120 - db))}`);
    }
    // a faint fill down to the floor (-90 dB): a quiet part lies on the floor and does not look cut off
    graph.append(svg('polygon', { points: `20,210 ${spectrum.join(' ')} 512,210`, class: 'drum-voice-floor' }));
    graph.append(svg('polyline', { points: spectrum.join(' '), class: 'studio-graph-curve' }));
    // the axis: 100 Hz, 1 kHz and 10 kHz across, 0 dB and -90 dB at the left
    for (const [hz, label] of [[100, '100 Hz'], [1000, '1 kHz'], [10000, '10 kHz']]) {
      const x = across(479 * spectrumAcross(hz));
      graph.append(svg('line', { x1: x, x2: x, y1: 120, y2: 210, class: 'drum-voice-tick' }));
      const text = svg('text', { x: x + 3, y: 207, class: 'drum-voice-axis' });
      text.textContent = label;
      graph.append(text);
    }
    for (const [y, label] of [[131, '0 dB'], [207, '-90 dB']]) {
      const text = svg('text', { x: 22, y, class: 'drum-voice-axis' });
      text.textContent = label;
      graph.append(text);
    }
  });
}

// a knob of a layer that is off is dimmed, still editable (it sounds once the layer is on again)
const off = (knob, level) => { if (!(level > 0)) { knob.classList.add('drum-voice-off'); knob.title = 'Its layer is off: the value is kept, it sounds when the layer is on.'; } return knob; };

function voiceCard(context, voice, refresh) {
  const options = optionsOf(voice), name = voice.label, M = mathsOf(context);
  let spec = null, error = '';
  try { spec = drumVoiceOf(options, name, voice.sections); } catch (e) { error = e.message; }
  const commit = (option, value) => Promise.resolve(context.commit(`voice.${name}.${option}`, value)).then(refresh);
  const card = el('section', { className: 'studio-live-panel drum-voice-card', 'aria-label': `Voice ${name}` });
  const presets = el('select', { 'aria-label': `Preset of ${name}`, disabled: context.readOnly },
    [el('option', { value: '', textContent: '(no preset)' }), ...Object.keys(DRUM_VOICE_PRESETS).map((p) => el('option', { value: p, textContent: p, selected: p === options.preset }))]);
  presets.onchange = () => commit('preset', presets.value);
  const playButton = el('button', { type: 'button', textContent: 'Play', disabled: !spec, title: 'Plays one hit in the browser (the same voice the build makes).' });
  playButton.onclick = () => play(Float32Array.from(renderDrumVoice(spec, 127, RATE, 1n, M)));
  card.append(el('h4', { textContent: `voice ${name}` }), el('div', { className: 'studio-eq-controls' }, [presets, playButton]));
  if (error) { card.append(el('p', { className: 'note', textContent: error })); return card; }
  // the layers: a switch writes 0 % (off) or the level of the preset (on)
  const preset = DRUM_VOICE_PRESETS[options.preset] ?? {};
  const layers = [['tone', 'toneLevel', 'Tone'], ['noise', 'noiseLevel', 'Noise'], ['click', 'clickLevel', 'Click']].map(([option, field, label]) => {
    const input = el('input', { type: 'checkbox', checked: spec[field] > 0, disabled: context.readOnly });
    input.onchange = () => commit(option, input.checked ? `${Math.round(100 * (preset[field] > 0 ? preset[field] : 1))} %` : '0 %');
    return el('label', {}, [input, label]);
  });
  card.append(el('div', { className: 'drum-voice-layers' }, layers));
  const start = el('input', { type: 'number', min: 1, max: 20000, value: Math.round(spec.pitchStart), 'aria-label': 'Start pitch (Hz)', disabled: context.readOnly });
  const end = el('input', { type: 'number', min: 1, max: 20000, value: Math.round(spec.pitchEnd), 'aria-label': 'End pitch (Hz)', disabled: context.readOnly });
  start.onchange = end.onchange = () => commit('pitch', `${start.value}Hz..${end.value}Hz`);
  // one compact row, like the native field (120Hz..48Hz): from, two small inputs and the unit
  card.append(el('label', { className: 'drum-voice-pitch' }, [el('span', { textContent: 'Pitch' }), start, el('span', { textContent: '..' }), end, el('span', { textContent: 'Hz' })]));
  // knobs that show the voice's real values (the preset changed by the options) and write one option each
  const shown = {
    'pitch-decay': `${spec.pitchDecayMs} ms`, 'tone-decay': `${spec.toneDecayMs} ms`, 'noise-decay': `${spec.noiseDecayMs} ms`, cutoff: `${spec.noiseCutoff} Hz`,
    decay: `${spec.decayMs} ms`, drive: `${spec.drive} %`, level: `${spec.levelDb} dB`, gain: `${spec.gainDb ?? 0} dB`,
  };
  const voiceContext = { ...context, definitions: [], commit: (option, value) => commit(option, option === 'cutoff' ? cutoffText(spec, value) : value) };
  card.append(el('div', { className: 'studio-eq-controls' }, [
    off(control(voiceContext, shown, 'pitch-decay', 'Pitch fall', 1, 2000, 'ms', 'log'), spec.toneLevel),
    off(control(voiceContext, shown, 'tone-decay', 'Tone decay', 5, 4000, 'ms', 'log'), spec.toneLevel),
    off(control(voiceContext, shown, 'noise-decay', 'Noise decay', 5, 4000, 'ms', 'log'), spec.noiseLevel),
    off(control(voiceContext, shown, 'cutoff', 'Noise cutoff', 100, 20000, 'Hz', 'log'), spec.noiseLevel),
    control(voiceContext, shown, 'decay', 'Decay', 5, 4000, 'ms', 'log'), control(voiceContext, shown, 'drive', 'Drive', 0, 100, '%'),
    control(voiceContext, shown, 'level', 'Level', -30, 12, 'dB'), control(voiceContext, shown, 'gain', 'Gain', -60, 24, 'dB'),
  ]));
  card.append(stepRow(context, name, spec, M));
  card.append(picture(renderDrumVoice(spec, 127, RATE, 1n, M), M));
  return card;
}

// "Randomize a little": the times and the cutoff move up to 10 % up or down, the same for the same seed
function randomize(context, voices, seed) {
  const key = explicitKey(BigInt(seed)), changes = [];
  voices.forEach((voice, v) => {
    const spec = drumVoiceOf(optionsOf(voice), voice.label, voice.sections);
    [['pitch-decay', spec.pitchDecayMs, 'ms'], ['tone-decay', spec.toneDecayMs, 'ms'], ['noise-decay', spec.noiseDecayMs, 'ms'], ['decay', spec.decayMs, 'ms'], ['cutoff', spec.noiseCutoff, 'Hz']]
      .forEach(([option, value, unit], i) => {
        const factor = 1 + (seededStep(key, 'drum-voice.randomize', v * 16 + i, 2001) - 1000) / 10000;
        const text = `${Math.round(value * factor * 10) / 10} ${unit}`;
        changes.push({ name: `voice.${voice.label}.${option}`, value: option === 'cutoff' ? cutoffText(spec, text) : text });
      });
  });
  return context.commitMany ? context.commitMany(changes) : Promise.all(changes.map((c) => context.commit(c.name, c.value)));
}

async function extract(context) {
  const line = headerOf(context.block);
  const input = el('input', { value: defaultPath(context.block), 'aria-label': 'Path of the drum voice file' });
  const choices = [{ label: 'Extract', value: true, primary: true }, { label: 'Cancel', value: false }];
  if (!(await ask('Extract to a file', 'The voices are written to this file, and the block reads the file from now on.', choices, [input]))) return;
  const path = input.value.trim().replace(/^\/+/, '');
  if (!isPath(path)) { toast('A drum voice file is a .ampledrum file of the project.'); return; }
  const result = extractVoices(S.doc.text, line, path, context.block);
  if (result.error) { toast(result.error); return; }
  const exists = await api.get(`/api/file?path=${encodeURIComponent(path)}`).then(() => true, () => false);
  if (exists && !(await ask('File exists', `${path} is already there. Replace it with these voices?`, [{ label: 'Replace', value: true, primary: true }, { label: 'Cancel', value: false }]))) return;
  await api.put('/api/file', { path, text: result.file });
  if (await applyText(result.song)) toast(`The voices are in ${path} now, and the block reads it.`);
}

async function embed(context) {
  const line = headerOf(context.block), file = blockVoices(S.doc.text, line).file;
  if (!file) { toast(`${context.block} reads no file.`); return; }
  const read = await api.get(`/api/file?path=${encodeURIComponent(file.value)}`).catch(() => null);
  const text = typeof read === 'string' ? read : read?.text;
  if (typeof text !== 'string') { toast(`${file.value} cannot be read.`); return; }
  const result = embedVoices(S.doc.text, line, text, context.block);
  if (result.error) { toast(result.error); return; }
  if (await applyText(result.song)) toast(`The voices of ${file.value} are in the song now (${file.value} is still there).`);
}

export function drumVoiceControls(context) {
  const panel = el('section', { className: 'studio-live-panel drum-voice-controls', 'aria-label': 'Drum voices' });
  let seed = 1;
  const draw = () => {
    const line = headerOf(context.block);
    panel.replaceChildren();
    if (line === undefined) { panel.append(el('p', { className: 'note', textContent: 'The block is not in the song.' })); return; }
    const { voices, file } = blockVoices(S.doc.text, line);
    const actions = drumVoiceActions(voices.length, file?.value);   // one rule with Serendipity (DrumVoiceFile.Actions)
    const tools = el('div', { className: 'studio-eq-controls' });
    const button = (label, title, action, enabled = true) => {
      const b = el('button', { type: 'button', textContent: label, title, disabled: context.readOnly || !enabled });
      b.onclick = () => action();
      return b;
    };
    tools.append(
      button('Extract to a file', 'Writes the voices to a .ampledrum file and lets the block read it.', () => extract(context), actions.extract),
      button('Embed in the song', 'Copies the voices of the block\'s file into the song.', () => embed(context), actions.embed),
      button('Randomize a little', 'Moves the times and the cutoff of every voice up to 10 % (seeded).', () => randomize(context, voices, seed++).then(draw), voices.length > 0),
    );
    panel.append(tools);
    // a disabled button shows no tooltip in every browser: say why Embed is off in the panel itself
    if (actions.embedOff && voices.length) panel.append(el('p', { className: 'note', textContent: actions.embedOff }));
    if (file) panel.append(el('p', { className: 'note', textContent: `The block reads ${file.value}; voices written in the song win over the file's.` }));
    voices.forEach((voice) => panel.append(voiceCard(context, voice, draw)));
    if (!voices.length && !file) panel.append(el('p', { className: 'note', textContent: 'No voices yet: write voice kick { preset 808-kick } in the block.' }));
  };
  draw();
  panel.onpointerdown = (event) => event.stopPropagation();
  panel.onclick = (event) => event.stopPropagation();
  return panel;
}

registerStudioPanel('drum-voice', drumVoiceControls);
