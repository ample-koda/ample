// What the browser plays by itself in a song with later tempos or meters, the twin of RenderClock.PlaysLive (src/Ample.Audio/Engine/RenderClock.cs), less what the browser has
// no twin on the clock for. The plain synth and the bass play on the clock (render-clock.mjs, clock-instruments.mjs: sample for sample the build); every other instrument, a pattern
// and everything that counts bars or beats plays the sound the build made of it, which follows the clock of the song; an effect that counts nothing in time runs live on that sound.
import { fileSourcePlays } from './file-source-on-clock.mjs';
import { isAutomation } from './automation-model.mjs';
import { CLOCK_EFFECTS, effectPlaysOnClock } from './clock-effects.mjs';
import { playsOnClock, playsOnClockSource } from './render-clock.mjs';
import { clipBends } from './pitch-bend.mjs';
import { clipLevels } from './preview-note-sources.mjs';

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

/**
 * Whether the browser makes a block itself on the clock of the song (render-clock.mjs): the plain synth or the bass, fed straight by a clip (no transform, no fire block, no curve),
 * with nothing steering it. links: the links of the chain; byId: its blocks by id.
 */
/** Whether a click or a sequencer plays on the clock: nothing steers it (its plan id may name a lane: sq:lane1). */
export function playsOnClockSourceChain(node, id, links) {
  if (!playsOnClockSource(node) || id.split(':')[0] !== node.id) return false;
  return !links.some((l) => l.to === node.id && l.type === 'control' && !l.disabled);
}

/** Whether an import-audio or an ambience block plays on the clock: a file, one placement from bar 1, no curve in its words, nothing steering it (its plan id may name a port: fx:body). */
export function playsOnClockFileChain(node, id, links) {
  if ((node?.tpl !== 'import-audio' && node?.tpl !== 'ambience') || id.split(':')[0] !== node.id || !fileSourcePlays(node)) return false;
  if (Object.values(node.params ?? {}).some((v) => typeof v !== 'string' || v.includes('('))) return false;
  return !links.some((l) => l.to === node.id && !l.disabled);
}

/**
 * Whether a synced tremolo or a fade block plays on the clock: one audio input, nothing steering it, no sections, its rate a note value and no curve (clientside-tremolo.mjs).
 * It is made from the sound that comes into it, so what comes into it may be anything the chain makes.
 */
export function playsOnClockEffectChain(node, id, links) {
  if (!CLOCK_EFFECTS.has(node?.tpl) || id !== node.id || node.hasSections || !effectPlaysOnClock(node.tpl, node.params)) return false;
  if (links.some((l) => l.to === id && l.type === 'control' && !l.disabled)) return false;
  const audio = links.filter((l) => l.to === id && l.type === 'audio' && !l.disabled);
  return audio.length === 1 && audio[0].inName === 'in';
}

export function playsOnClockChain(node, id, links, byId) {
  if (!playsOnClock(node) || id !== node.id) return false;
  if (links.some((l) => l.to === id && l.type === 'control' && !l.disabled)) return false;
  const feed = links.find((l) => l.to === id && l.type === 'midi' && l.inName === 'notes' && !l.disabled);
  const clip = feed && byId.get(feed.from);
  // the volume, expression, pan and bends of a clip are steps after the instrument, which the browser has for bars of one length only: the built sound has them on the clock
  return clip?.tpl === 'midi-clip' && clipLevels(clip.params).length === 0 && !clipBends(clip.params);
}
