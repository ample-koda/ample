// View > Windows > Visualiser: the sound that plays, as pictures. Three of the scenes of Serendipity (VisualiserScenes.cs): radial spectrum, ribbon and
// tunnel. It draws only while its window is open and the tab is seen; with reduced motion it shows still bars a few times a second.
import { $, el } from './ui.js';
import { outputBands, outputLevels, outputWave } from './playback-volume.js';

export const SCENES = ['Radial spectrum', 'Ribbon', 'Tunnel'];
const KEY = 'ample.visualiser.scene';
const reduced = () => globalThis.matchMedia?.('(prefers-reduced-motion: reduce)').matches;
const token = (name) => getComputedStyle(document.documentElement).getPropertyValue(name).trim();

function radial(g, w, h, colors) {
  const bands = outputBands(64), cx = w / 2, cy = h / 2, inner = Math.min(w, h) * 0.18, reach = Math.min(w, h) * 0.3;
  g.lineWidth = Math.max(2, inner / 14);
  bands.forEach((level, i) => {
    const angle = (i / bands.length) * Math.PI * 2 - Math.PI / 2, length = inner + 2 + level * reach;
    g.strokeStyle = i % 2 ? colors.second : colors.first;
    g.beginPath();
    g.moveTo(cx + Math.cos(angle) * inner, cy + Math.sin(angle) * inner);
    g.lineTo(cx + Math.cos(angle) * length, cy + Math.sin(angle) * length);
    g.stroke();
  });
}

function ribbon(g, w, h, colors) {
  const wave = outputWave();
  for (const [shift, color, width] of [[0, colors.first, 2.5], [6, colors.second, 1]]) {
    g.strokeStyle = color; g.lineWidth = width;
    g.beginPath();
    for (let x = 0; x <= w; x += 2) {
      const sample = wave.length ? wave[Math.floor((x / w) * (wave.length - 1))] : 0;
      const y = h / 2 + shift - sample * h * 0.42;
      if (x) g.lineTo(x, y); else g.moveTo(x, y);
    }
    g.stroke();
  }
}

function tunnel(g, w, h, colors, state) {
  const { left, right } = outputLevels(), loud = Math.min(1, (left + right) / 2);
  if (loud > 0.05 && loud > state.last * 1.25 + 0.02) state.rings.push({ age: 0, loud });
  state.last = loud;
  state.rings = state.rings.filter((ring) => ring.age < 1);
  for (const ring of state.rings) {
    ring.age += 0.015;
    g.globalAlpha = Math.max(0, 1 - ring.age);
    g.strokeStyle = ring.loud > 0.4 ? colors.first : colors.second;
    g.lineWidth = 2 + ring.loud * 8;
    g.beginPath();
    g.arc(w / 2, h / 2, ring.age * Math.hypot(w, h) / 2, 0, Math.PI * 2);
    g.stroke();
  }
  g.globalAlpha = 1;
}

function still(g, w, h, colors) {
  const bands = outputBands(24), step = w / bands.length;
  g.fillStyle = colors.first;
  bands.forEach((level, i) => g.fillRect(i * step + 2, h - level * h * 0.9, step - 4, level * h * 0.9));
}

export function openVisualiser() {
  if ($('#visualiser')?.open) return;
  $('#visualiser')?.remove();
  const canvas = el('canvas', { className: 'vis-canvas' });
  canvas.setAttribute('role', 'img'); canvas.setAttribute('aria-label', 'Pictures of the sound that plays');
  const choose = el('select', {}, SCENES.map((name) => el('option', { value: name, textContent: name })));
  choose.setAttribute('aria-label', 'Scene');
  let stored = null;
  try { stored = localStorage.getItem(KEY); } catch { /* storage may be blocked */ }
  choose.value = SCENES.includes(stored) ? stored : SCENES[0];
  choose.onchange = () => { try { localStorage.setItem(KEY, choose.value); } catch { /* as above */ } };
  const dialog = el('dialog', { id: 'visualiser', className: 'ask-dialog vis-dialog' }, [
    el('h3', { textContent: 'Visualiser' }), canvas,
    el('div', { className: 'row' }, [
      choose,
      el('button', { type: 'button', textContent: 'Full screen', onclick: () => canvas.requestFullscreen?.() }),
      el('button', { type: 'button', className: 'primary', textContent: 'Close', onclick: () => dialog.close() }),
    ]),
  ]);
  dialog.setAttribute('aria-label', 'Visualiser');
  document.body.append(dialog);
  dialog.showModal();
  const state = { rings: [], last: 0 };
  let frame = 0, timer = 0;
  const draw = () => {
    const w = canvas.clientWidth, h = canvas.clientHeight;
    if (canvas.width !== w || canvas.height !== h) { canvas.width = w; canvas.height = h; }
    const g = canvas.getContext('2d');
    g.clearRect(0, 0, w, h);
    const first = token('--acc') || '#e8548c';
    const colors = { first, second: token('--link') || first };
    if (reduced()) still(g, w, h, colors);
    else ({ 'Radial spectrum': radial, Ribbon: ribbon, Tunnel: tunnel })[choose.value](g, w, h, colors, state);
  };
  const tick = () => {
    if (!dialog.open) return;
    if (!document.hidden) draw();
    if (reduced()) timer = setTimeout(tick, 250); else frame = requestAnimationFrame(tick);
  };
  dialog.addEventListener('close', () => { cancelAnimationFrame(frame); clearTimeout(timer); dialog.remove(); });
  tick();
}
