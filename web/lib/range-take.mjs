// The built take of a block in a range preview. The build makes every take over the whole song, also for a range: a block that is not arranged (an instrument:
// nothing on its `in` chain is a mixer, bus or master) from its own start, an arranged one from bar 1, and the mixer cuts the range from them; the master take
// of a range build is cut to the range. The browser mixes takes and twins itself, so it cuts the range here (twin of BlockTiming.IsArranged and
// BlockTiming.Origin). @ample:range-take

import { BitcrusherCore } from './bitcrusher-core.mjs';

const TIMELINE = new Set(['mixer', 'bus', 'master']);
const byName = (blocks, name) => blocks.find((b) => b.name === name);

/** Whether a block is placed on the song time by the build (twin of BlockTiming.IsArranged). blocks: the document view's blocks. */
export function isArranged(blocks, name, visited = new Set()) {
  const block = byName(blocks, name);
  if (!block) return false;
  if (TIMELINE.has(block.type)) return true;
  if (visited.has(name)) return false;
  visited.add(name);
  const input = (block.froms || []).find((f) => !f.disabled && (f.input === 'in' || f.input === 'render_in'));
  return !!input && isArranged(blocks, input.block, visited);
}

/** The bar a block's own take starts at on the song (twin of BlockTiming.Origin): its first part, else the origin of what feeds it, else 1. */
export function blockOrigin(blocks, name, visited = new Set()) {
  const block = byName(blocks, name);
  if (!block || TIMELINE.has(block.type) || visited.has(name)) return 1;
  visited.add(name);
  if (block.parts?.length) return Math.min(...block.parts.map((p) => p.at));
  const input = (block.froms || []).find((f) => !f.disabled && ['in', 'render_in', 'notes'].includes(f.input));
  return input ? blockOrigin(blocks, input.block, visited) : 1;
}

/**
 * How much later than its own time a block is heard, in bars (twin of CurveBars.Late). The Playlist lays the clip of a block that makes its own sound inside a bar with a shift block
 * behind it that says `of clip` (clip-spots.mjs). The curves of the block count in its own time, so they are heard that much later too: what draws a curve, reads its value at a place
 * of the song or writes the moves of a knob counts this in. beatsPerBar: evenBeats(), 0 in a song whose bars differ. blocks: the blocks of the
 * document ({ name, type, parameters, froms }); 0 for every other block.
 */
export function blockLate(blocks, name, beatsPerBar = 4) {
  const said = (block, key) => String((block?.parameters ?? []).findLast((p) => p.name === key)?.value ?? '').trim().replace(/^"|"$/g, '').trim();
  const shift = blocks.find((b) => b.type === 'shift' && said(b, 'of') === 'clip' && (b.froms || []).some((f) => !f.disabled && f.block === name));
  const beats = shift ? Number(said(shift, 'beats')) : 0;
  return Number.isFinite(beats) && beatsPerBar > 0 ? beats / beatsPerBar : 0;
}

/**
 * The range of a take that is not arranged: { sampleRate, channels } of `bars` bars from `firstBar` of the song, cut from a take that starts at bar `origin`
 * (silence where the take has no frames). barSeconds: the length of one bar; secondsAt(bar): where a bar starts, in a song whose bars differ.
 */
export function cutTakeToRange(audio, { firstBar, bars, origin = 1, barSeconds, secondsAt = null }) {
  const rate = audio.sampleRate, span = (first, count) => (secondsAt ? secondsAt(first + count) - secondsAt(first) : count * barSeconds);
  const from = Math.round(span(origin, firstBar - origin) * rate), length = Math.round(span(firstBar, bars) * rate);
  const channels = audio.channels.map((channel) => {
    const out = new Float32Array(length);
    const start = Math.max(0, from), at = start - from;
    if (start < channel.length && at < length) out.set(channel.subarray(start, Math.min(channel.length, start + length - at)), at);
    return out;
  });
  return { sampleRate: rate, channels };
}

/** Effects whose state carries sound from before a range into it (a delay line, a reverb, a filter, an envelope follower). */
export const TAIL_EFFECTS = new Set(['delay', 'delay-llama', 'reverb', 'ambience', 'convolution', 'chorus', 'flanger', 'phaser', 'compressor', 'limiter',
  'distortion', 'gate', 'duck', 'filter', 'peq', 'eq', 'deesser', 'denoise', 'vocoder', 'pitch', 'autotune', 'width', 'galactic', 'basskit', 'orbitkick', 'mda-leslie',
  'mda-loudness', 'mda-subsynth']);

/**
 * Effects whose twin, given only the range, makes the same samples as the twin run from bar 1 and cut to the range: no state, or a state on the song clock
 * (range-twin-audit.test.mjs runs each against noise up to the range). meter passes its sound through unchanged. distortion is not here: its tone low pass
 * carries state. bitcrusher only without a hold (downsample 1): its hold counts from the start of its buffer.
 */
export const RANGE_SAFE = new Set(['bitcrusher', 'pan', 'tremolo', 'ringmod', 'volume', 'splitter', 'meter']);

/** Tail effects that also read their whole input: denoise learns its noise and autotune its key from all of it, so sound after the range counts too. */
export const READS_WHOLE = new Set(['denoise', 'autotune']);

/**
 * Why a block in a range plays its built take instead of its twin, or null when the twin is the build. The build makes every take over the whole song (an
 * arranged one from bar 1, #2062), and a twin here starts at the range: a tail effect carries the sound before the range into it ('tail', only when
 * sound comes before the range), and any other effect that is not known to be safe (a reverse, a shift, a fade, a stretch, a peak normalize,
 * granular) reads or places its whole input ('whole'). A block without an audio input chain (an instrument) is not decided here.
 */
export async function rangeTakeReason(blocks, name, tpl, firstBar, notesOf, params = {}) {
  const block = byName(blocks, name);
  if (!block || !(block.froms || []).some((f) => !f.disabled && (f.input === 'in' || f.input === 'render_in'))) return null;
  if (rangeSafe(tpl, params)) return null;   // after a mixer too: the build makes an arranged effect over the whole song, so only a range-safe twin is the build
  if (READS_WHOLE.has(tpl)) return 'whole';
  if (TAIL_EFFECTS.has(tpl)) return await soundsBeforeRange(blocks, name, firstBar, notesOf) ? 'tail' : null;
  return 'whole';
}

/** Whether the twin of `tpl` with these parameters is range-safe: in RANGE_SAFE, and a bitcrusher without a hold (a curve on downsample is not). */
export function rangeSafe(tpl, params = {}) {
  if (!RANGE_SAFE.has(tpl)) return false;
  if (tpl !== 'bitcrusher') return true;
  if (Array.isArray(params.downsample)) return false;
  const core = new BitcrusherCore(1);
  core.configure(params);
  return core.hold === 1;
}

/**
 * Whether sound can reach block `name` before bar `firstBar` through its audio input chain. The build makes the take of a block that is not arranged from its
 * own start, so an effect there carries the tail of what came before into the range; a twin that starts at the range cannot. notesOf(name) gives the notes of
 * an instrument (bars of its clip) or null when they are not known here; anything not known counts as sound.
 */
export async function soundsBeforeRange(blocks, name, firstBar, notesOf, visited = new Set()) {
  const block = byName(blocks, name);
  if (!block || visited.has(name)) return true;
  visited.add(name);
  const input = (block.froms || []).find((f) => !f.disabled && (f.input === 'in' || f.input === 'render_in'));
  if (input) return soundsBeforeRange(blocks, input.block, firstBar, notesOf, visited);
  const notes = await notesOf(name);
  if (!Array.isArray(notes)) return true;
  const origin = blockOrigin(blocks, name);
  return notes.some((n) => origin + n.bar - 1 < firstBar);
}
