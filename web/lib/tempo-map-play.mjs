// What the browser plays by itself in a song with later tempos or meters, the twin of RenderClock.PlaysLive (src/Ample.Audio/Engine/RenderClock.cs), less what the live
// graph keeps on bars. An instrument, a pattern and
// everything that counts bars or beats play the sound the build made of them, which follows the clock of the song; an effect that counts nothing in time runs live on that sound.
import { isAutomation } from './automation-model.mjs';

const CLOCKLESS = new Set(['bitcrusher', 'chorus', 'compressor', 'deesser', 'delay', 'distortion', 'eq', 'filter', 'galactic', 'gate', 'limiter', 'pan', 'peq', 'reverb', 'tape',
  'volume', 'width', 'convolution']);

/** What the preview and the live chain say about a block that plays its built sound because of the tempo. */
export const MAP_REASON = 'the song changes its tempo or its meter, so it plays its built sound, which follows them';

const word = (value) => String(value ?? '').trim().replace(/^"|"$/g, '').trim();

// a value that is, or may be, a number of bars, beats or steps: a rate that is on the beat, a note value
function counts(name, value) {
  const v = word(value);
  if (name === 'sync' || name.includes('lfo')) return !['off', '0', ''].includes(v);
  if (name === 'follow') return !['off', ''].includes(v);
  return !['file', 'ir'].includes(name) && /\/|bar|beat|step/.test(v);
}

/** Whether an effect runs live in such a song: node { tpl, params, hasSections }. A curve is counted in bars, so a block with one plays its built sound. */
export function playsOnTempoMap(node) {
  if (!CLOCKLESS.has(node?.tpl) || node.hasSections) return false;
  return !Object.entries(node.params ?? {}).some(([name, value]) => Array.isArray(value) || isAutomation(value) || counts(name, value));
}
