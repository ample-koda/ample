// The waveform of a block on its card in the style of View > Waveform style (block-waves.js holds the choice). 'row' is the player's own waveform; the other
// styles draw over the head or the body of the card, faintly and without taking the pointer, so dragging the card and its controls stay as they are.
import { blockWaveShape, pairsOf } from '../lib/wave-shape.mjs';
import { blockWaveStyle } from './block-waves.js';
import { el } from './ui.js';

/** Puts the art on a card; does nothing for 'row'. */
export function blockWaveArt(card, peaks) {
  const style = blockWaveStyle();
  card.dataset.waves = style;
  card.querySelector('.bwave')?.remove();
  if (style === 'row') return;
  const art = el('canvas', { className: 'bwave', 'aria-hidden': 'true' });
  (style === 'head' ? card.querySelector('.node-nameplate') ?? card : card).append(art);
  const width = art.clientWidth, height = art.clientHeight;
  if (!width || !height) return;
  art.width = width;
  art.height = height;
  const ink = art.getContext('2d'), shape = blockWaveShape(style, pairsOf(peaks), width, height);
  ink.fillStyle = getComputedStyle(art).color;
  if (shape.polygon) {
    ink.beginPath();
    shape.polygon.forEach(([x, y], i) => (i ? ink.lineTo(x, y) : ink.moveTo(x, y)));
    ink.fill();
  } else for (const box of shape.boxes) ink.fillRect(...box);
}
