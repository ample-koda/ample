// View > Waveform style: how the cards of the board show the waveform of a block. It is a setting of the project, as in Serendipity
// (BlockWaves.cs: blockWaves head|bars|hills|leds|row); the drawing is in the board, which hears 'ample:block-waves'.
import { api } from './api.js';

export const BLOCK_WAVES = Object.freeze([['head', 'Behind the name'], ['bars', 'Bars'], ['hills', 'Hills'], ['leds', 'LEDs'], ['row', 'Row below']]
  .map(([value, label]) => Object.freeze({ value, label })));
let chosen = 'head';

export const blockWaveStyle = () => chosen;

function use(value) {
  const known = BLOCK_WAVES.some((style) => style.value === value) ? value : 'head';
  if (known === chosen) return;
  chosen = known;
  document.dispatchEvent(new CustomEvent('ample:block-waves', { detail: { style: chosen } }));
}

/** Reads the choice of the project that is open. */
export async function loadBlockWaves() {
  try { use((await api.get('/api/project/settings')).blockWaves); } catch { /* the style that is shown stays */ }
}

/** Saves the choice in the project; it is shown only when the server has it. */
export async function chooseBlockWaves(value) {
  await api.post('/api/project/settings', { blockWaves: value });
  use(value);
}
