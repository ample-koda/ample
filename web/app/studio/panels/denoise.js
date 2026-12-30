// The denoise panel: the waveform of the input, and a stretch to drag over the part that holds only noise (a pause between phrases).
// The stretch is written as noise start, learn_from and learn; reduction and sensitivity are two sliders.

import { el, redrawOnTheme } from '../../ui.js';
import { registerStudioPanel } from './registry.js';
import { fitRegion } from '../../../lib/denoise-region.mjs';
import { liveAudioContext } from '../../live-play.js';
import { playbackOutput } from '../../playback-volume.js';

const WIDTH = 640, HEIGHT = 110;

function number(value, fallback) {
  const n = Number.parseFloat(value);
  return Number.isFinite(n) ? n : fallback;
}

function denoisePanel(context) {
  const root = el('section', { className: 'studio-effect-panel studio-denoise-panel', 'aria-label': 'Denoise' });
  const canvas = el('canvas', { width: WIDTH, height: HEIGHT, className: 'denoise-wave', role: 'img', 'aria-label': 'Waveform of the input: drag over the stretch that holds only noise, or type its start and end in the fields below' });
  const readout = el('output', { className: 'denoise-readout' });
  let duration = 0;
  let peaks = null;
  let from = number(context.params.learn_from, 0);
  let length = number(context.params.learn, 0.5);
  const learnsFromStart = () => (context.params.noise || 'auto') === 'start';

  // the stretch can be typed too: start and end in seconds, validated like the drag, and played back to check it holds only noise (issue 178)
  let sourceBuffer = null;
  const startField = el('input', { type: 'number', min: '0', step: '0.1', className: 'denoise-field', 'aria-label': 'Noise start in seconds', disabled: context.readOnly });
  const endField = el('input', { type: 'number', min: '0', step: '0.1', className: 'denoise-field', 'aria-label': 'Noise end in seconds', disabled: context.readOnly });
  const syncFields = () => { startField.value = learnsFromStart() ? String(from) : ''; endField.value = learnsFromStart() ? String(Math.round((from + length) * 10) / 10) : ''; };
  const say = () => {
    syncFields();
    readout.textContent = learnsFromStart() ? `Noise: ${from.toFixed(1)} s to ${(from + length).toFixed(1)} s` : 'Noise: found by itself (the quietest moments). Drag over a pause to choose it yourself.';
  };

  redrawOnTheme(canvas, () => draw());
  const draw = () => {
    const g = canvas.getContext('2d');
    g.clearRect(0, 0, WIDTH, HEIGHT);
    const styles = getComputedStyle(document.documentElement);
    g.fillStyle = styles.getPropertyValue('--panel2').trim() || '#222';
    g.fillRect(0, 0, WIDTH, HEIGHT);
    if (peaks) {
      g.fillStyle = styles.getPropertyValue('--acc').trim() || '#6cf';
      for (let x = 0; x < WIDTH; x++) {
        const p = peaks[Math.floor((x / WIDTH) * peaks.length)] || 0;
        const h = Math.max(1, p * (HEIGHT - 6));
        g.fillRect(x, (HEIGHT - h) / 2, 1, h);
      }
    }

    if (learnsFromStart() && duration > 0) {
      g.fillStyle = 'rgba(229, 83, 75, 0.35)';
      g.fillRect((from / duration) * WIDTH, 0, Math.max(2, (length / duration) * WIDTH), HEIGHT);
    }
  };

  const commit = (items) => {
    if (context.commitMany) context.commitMany(items);
    else items.forEach((item) => context.commit(item.name, item.value));
  };

  // the waveform comes from the decoded input of the block (when it is built)
  Promise.resolve(context.inputBuffer?.()).then((buffer) => {
    if (!buffer) { say(); return; }
    duration = buffer.duration;
    sourceBuffer = buffer;
    const data = buffer.getChannelData(0);
    const step = Math.max(1, Math.floor(data.length / WIDTH));
    peaks = new Float32Array(WIDTH);
    for (let x = 0; x < WIDTH; x++) {
      let max = 0;
      for (let i = x * step; i < Math.min(data.length, (x + 1) * step); i += 8) max = Math.max(max, Math.abs(data[i]));
      peaks[x] = max;
    }

    draw();
    say();
  }).catch(() => say());

  if (!context.readOnly) {
    let anchor = null;
    const at = (event) => {
      const box = canvas.getBoundingClientRect();
      return Math.min(1, Math.max(0, (event.clientX - box.left) / box.width)) * (duration || 1);
    };

    canvas.onpointerdown = (event) => { if (!duration) return; canvas.setPointerCapture(event.pointerId); anchor = at(event); from = anchor; length = 0.1; context.params.noise = 'start'; say(); draw(); };
    canvas.onpointermove = (event) => {
      if (anchor === null) return;
      const now = at(event);
      from = Math.min(anchor, now);
      length = Math.max(0.1, Math.abs(now - anchor));
      say();
      draw();
    };
    canvas.onpointerup = () => {
      if (anchor === null) return;
      anchor = null;
      const fit = fitRegion(from, length, duration);   // a short selection near the end is moved earlier, it never describes audio that is not there
      from = fit.from; length = fit.length;
      if (fit.moved) { say(); draw(); }
      const learnFrom = fit.from, learn = fit.length;
      context.params.learn_from = String(learnFrom);
      context.params.learn = String(learn);
      commit([{ name: 'noise', value: 'start' }, { name: 'learn_from', value: String(learnFrom) }, { name: 'learn', value: String(learn) }]);
    };
  }

  const slider = (name, label, min, max, fallback, unit) => {
    const input = el('input', { type: 'range', min: String(min), max: String(max), step: '1', value: String(number(context.params[name], fallback)), disabled: context.readOnly, 'aria-label': label });
    const value = el('output', { textContent: `${input.value} ${unit}` });
    input.oninput = () => { value.textContent = `${input.value} ${unit}`; };
    input.onchange = () => commit([{ name, value: input.value }]);
    return el('label', { className: 'denoise-slider' }, [`${label} `, input, ' ', value]);
  };

  const applyFields = () => {
    const a = Number(startField.value), b = Number(endField.value);
    if (startField.value === '' || endField.value === '' || !Number.isFinite(a) || !Number.isFinite(b)) { readout.textContent = 'Type the start and the end of the noise in seconds.'; return; }
    if (b <= a) { readout.textContent = 'The end of the noise must come after its start.'; return; }
    const fit = fitRegion(a, b - a, duration);
    from = fit.from; length = fit.length;
    context.params.noise = 'start'; context.params.learn_from = String(from); context.params.learn = String(length);
    say(); draw();
    commit([{ name: 'noise', value: 'start' }, { name: 'learn_from', value: String(from) }, { name: 'learn', value: String(length) }]);
  };
  startField.onchange = applyFields;
  endField.onchange = applyFields;
  let playing = null;
  const listen = el('button', { type: 'button', textContent: 'Listen to the noise', title: 'Play only the chosen stretch, to check that it holds nothing but noise' });
  listen.onclick = () => {
    if (playing) { playing.stop(); return; }
    if (!sourceBuffer) { readout.textContent = 'Build the input first.'; return; }
    if (!learnsFromStart()) { readout.textContent = 'Choose a stretch first (drag on the waveform or type its start and end).'; return; }
    const ctx = liveAudioContext(), source = ctx.createBufferSource();
    source.buffer = sourceBuffer;
    source.connect(playbackOutput(ctx));
    source.onended = () => { playing = null; listen.textContent = 'Listen to the noise'; };
    playing = source;
    listen.textContent = 'Stop';
    source.start(0, from, length);
  };
  const fieldsRow = el('div', { className: 'denoise-fields' }, [el('label', {}, ['Noise from ', startField, ' s']), el('label', {}, [' to ', endField, ' s']), listen]);

  const automatic = el('button', { type: 'button', textContent: 'Find the noise by itself', disabled: context.readOnly, onclick: () => { context.params.noise = 'auto'; say(); draw(); commit([{ name: 'noise', value: 'auto' }]); } });

  // "optimize" is an execution-policy parameter (spec/templates/denoise.json marks it affectsOutput:false): every value renders byte-identical
  // audio, so it is shown apart from the musical controls above rather than as another sound knob (see ExtraDenoise.cs for the policy itself).
  const execution = el('details', { className: 'denoise-execution' }, [el('summary', { className: 'note', textContent: 'Execution (never changes the sound):' })]);   // a compact secondary setting, closed until it is wanted (issue 178)
  const optimizeButtons = [
    ['auto', 'Optimize: auto', 'AMPLE picks speed or memory by itself, based on how big the noise-floor scan of a long sound would get (default).'],
    ['speed', 'Optimize: speed', 'Faster on long sounds: keeps the noise-floor scan in memory instead of redoing it while cleaning. Same result either way.'],
    ['memory', 'Optimize: memory', 'Lower memory use: redoes the scan while cleaning instead of keeping it.'],
  ].map(([value, label, title]) => {
    const button = el('button', { type: 'button', textContent: label, title, disabled: context.readOnly });
    button.onclick = () => { context.params.optimize = value; syncOptimize(); commit([{ name: 'optimize', value }]); };
    return Object.assign(button, { optimizeValue: value });
  });
  const syncOptimize = () => {
    const active = String(context.params.optimize || 'auto');
    for (const button of optimizeButtons) { const on = button.optimizeValue === active; button.classList.toggle('on', on); button.setAttribute('aria-pressed', String(on)); }
  };
  execution.append(...optimizeButtons);
  syncOptimize();

  root.append(canvas, readout, fieldsRow, slider('reduction', 'Reduction', 0, 40, 12, 'dB'), slider('sensitivity', 'Sensitivity', 0, 100, 50, '%'), automatic, execution);
  say();
  draw();
  return root;
}

registerStudioPanel('denoise', denoisePanel);
