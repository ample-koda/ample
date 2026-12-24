// Every waveform of the app in one look (owner, 2026-12-14: "deftig, als FL"): a filled shape mirrored round the middle line,
// darker at the middle and lighter at the edge, with a thin bright outline. The canvas is sized to the device pixels, so the
// shape is sharp on a high-density screen, and a clip's waveform is fetched once per take and drawn only when it is in view.
import { waveColumns, blockColors, blockColorsOnLight, pairsOf } from '../lib/wave-shape.mjs';
import { peaksOnAxis } from '../lib/bar-axis.mjs';
import { api } from './api.js';

/**
 * Draws a waveform over the whole canvas.
 * @param {HTMLCanvasElement} canvas
 * @param {object|ArrayLike<number>} peaks the peaks route result, or its flat min/max pairs
 * @param {{ color?: string, edge?: string, from?: number, to?: number, ground?: string|null }} [options]
 *   from/to: the part of the take to show (fractions); ground: a fill behind the shape (null: transparent)
 */
export function drawWave(canvas, peaks, options = {}) {
  const ctx = canvas.getContext('2d');
  if (!ctx) return;
  const w = canvas.width, h = canvas.height, mid = h / 2;
  ctx.clearRect(0, 0, w, h);
  if (options.ground) { ctx.fillStyle = options.ground; ctx.fillRect(0, 0, w, h); }
  const cols = waveColumns(pairsOf(peaks), w, options.from ?? 0, options.to ?? 1);
  if (!cols.length) return;
  const color = options.color || '#4ec9b0', edge = options.edge || mixed(color, '#fff', 35);
  const core = mixed(color, '#000', 30);
  const top = new Path2D(), body = new Path2D();
  const scale = mid * 0.94;
  body.moveTo(0, mid - cols[1] * scale);
  for (let x = 0; x < w; x++) body.lineTo(x + 0.5, mid - cols[x * 2 + 1] * scale);
  for (let x = w - 1; x >= 0; x--) body.lineTo(x + 0.5, mid - cols[x * 2] * scale);
  body.closePath();
  top.moveTo(0, mid - cols[1] * scale);
  for (let x = 0; x < w; x++) top.lineTo(x + 0.5, mid - cols[x * 2 + 1] * scale);
  top.moveTo(0, mid - cols[0] * scale);
  for (let x = 0; x < w; x++) top.lineTo(x + 0.5, mid - cols[x * 2] * scale);
  // darker at the middle, lighter towards the edges: the FL look
  const fill = ctx.createLinearGradient(0, 0, 0, h);
  fill.addColorStop(0, edge);
  fill.addColorStop(0.5, core);
  fill.addColorStop(1, edge);
  ctx.globalAlpha = 0.9;
  ctx.fillStyle = fill;
  ctx.fill(body);
  ctx.globalAlpha = 1;
  ctx.lineWidth = Math.max(1, (globalThis.devicePixelRatio || 1) * 0.75);
  ctx.strokeStyle = edge;
  ctx.stroke(top);
  ctx.globalAlpha = 0.35;
  ctx.fillStyle = edge;
  ctx.fillRect(0, Math.floor(mid), w, Math.max(1, Math.round(globalThis.devicePixelRatio || 1) / 2));
  ctx.globalAlpha = 1;
}

/** `color` mixed with `other` by `percent` (a CSS colour); the colour itself where the browser has no color-mix. */
function mixed(color, other, percent) {
  const text = `color-mix(in srgb, ${color} ${100 - percent}%, ${other})`;
  return globalThis.CSS?.supports?.('color', text) ? text : color;
}

/** Sizes a canvas to its box in device pixels (at most `max` wide); returns true when the size changed. */
export function fitCanvas(canvas, cssWidth, cssHeight, max = 8000) {
  const dpr = Math.min(3, globalThis.devicePixelRatio || 1);
  const w = Math.max(1, Math.min(max, Math.round(cssWidth * dpr))), h = Math.max(1, Math.round(cssHeight * dpr));
  if (canvas.width === w && canvas.height === h) return false;
  canvas.width = w;
  canvas.height = h;
  return true;
}

const takeCache = new Map();
/** The peaks of a take for clip waveforms (one request per take, 4000 pairs) and the bar its take starts at. */
export function clipWaveData(takeId) {
  if (!takeCache.has(takeId)) {
    const id = encodeURIComponent(takeId);
    const load = Promise.all([api.get(`/api/takes/${id}/peaks?points=4000`), api.get(`/api/takes/${id}`)])
      .then(([p, record]) => ({ peaks: p.peaks, firstBar: Number(record.plan?.settings?.firstBar) || 1 }));
    load.catch(() => takeCache.delete(takeId));
    takeCache.set(takeId, load);
    if (takeCache.size > 256) takeCache.delete(takeCache.keys().next().value);
  }
  return takeCache.get(takeId);
}

let watcher = null;
const pending = new WeakMap();
/** Runs `draw` once the element is near the screen (a long song draws only what is in view). */
export function whenNear(element, draw) {
  if (typeof IntersectionObserver !== 'function') { draw(); return; }
  watcher ||= new IntersectionObserver((entries) => {
    for (const entry of entries) {
      if (!entry.isIntersecting) continue;
      watcher.unobserve(entry.target);
      const run = pending.get(entry.target);
      pending.delete(entry.target);
      run?.();
    }
  }, { rootMargin: '200px' });
  pending.set(element, draw);
  watcher.observe(element);
}

/**
 * Puts the waveform of a block's take into a clip box: the bars `at`..`at + length - 1` of the song, in the block's own colour.
 * @param {HTMLElement} box the clip (position: absolute or relative)
 * @param {{ take: string, block: string, at: number, length: number, axis: import('../lib/bar-axis.mjs').BarAxis }} clip  axis: the bars of the view
 */
export function addClipWave(box, clip) {
  if (!clip.take) return;
  const canvas = document.createElement('canvas');
  canvas.className = 'clip-wave';
  canvas.setAttribute('aria-hidden', 'true');
  box.prepend(canvas);
  // the ground follows the theme by itself; the wave is drawn for the theme of now
  const dark = blockColors(clip.block), light = blockColorsOnLight(clip.block);
  const colors = getComputedStyle(document.documentElement).colorScheme === 'light' ? light : dark;
  box.style.setProperty('--clip-hue-ground', `light-dark(${light.ground}, ${dark.ground})`);
  whenNear(box, () => clipWaveData(clip.take).then((data) => {
    if (!canvas.isConnected) return;
    const total = pairsOf(data.peaks).length / 2;
    const seconds = Number(data.peaks?.seconds) || 0;
    if (!total || !(seconds > 0)) return;
    const { axis } = clip, takeStart = axis.places.secondsAt(data.firstBar);
    const startSec = axis.places.secondsAt(clip.at) - takeStart, endSec = axis.places.secondsAt(clip.at + clip.length) - takeStart;
    if (endSec <= 0 || startSec >= seconds) return;
    const box2 = canvas.getBoundingClientRect();
    fitCanvas(canvas, box2.width || axis.width(clip.at, clip.length), box2.height || 30);
    const look = { color: colors.body, edge: colors.edge };
    if (axis.straight) { drawWave(canvas, data.peaks, { from: startSec / seconds, to: endSec / seconds, ...look }); return; }
    drawWave(canvas, peaksOnAxis(pairsOf(data.peaks), seconds, axis, axis.x(clip.at), axis.width(clip.at, clip.length), takeStart), look);
  }).catch(() => { canvas.remove(); }));
}
