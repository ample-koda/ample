// The built take of a block in a range preview. The build makes every take over the whole song, also for a range: a block that is not arranged (an instrument:
// nothing on its `in` chain is a mixer, bus or master) from its own start, an arranged one from bar 1, and the mixer cuts the range from them; the master take
// of a range build is cut to the range. The browser mixes takes and twins itself, so it cuts the range here (twin of BlockTiming.IsArranged and
// BlockTiming.Origin). @ample:range-take

import { BitcrusherCore } from './bitcrusher-core.mjs';
import { WINDOW, hiddenBars } from './clip-window.mjs';

const TIMELINE = new Set(['mixer', 'bus', 'master']);
const byName = (blocks, name) => blocks.find((b) => b.name === name);

/**
 * Whether a block is placed on the song time by the build (twin of BlockTiming.IsArranged). blocks: the document view's blocks. A block with `window: true` (withWindows) makes a take of
 * its own bars, and `bars` is the length a block without clips names itself (both of placedBlocks).
 */
export function isArranged(blocks, name, visited = new Set()) {
  const block = byName(blocks, name);
  if (!block) return false;
  if (TIMELINE.has(block.type)) return true;
  if (block.window) return false;
  if (visited.has(name)) return false;
  visited.add(name);
  const input = (block.froms || []).find((f) => !f.disabled && (f.input === 'in' || f.input === 'render_in'));
  return !!input && isArranged(blocks, input.block, visited);
}

// the blocks without a main sound: one that puts its sounds on their own bars (`placesSounds`, InputPlaces.Places of the server) begins with the earliest of them
const SOUNDS = { send: /^in[1-4]$/, crossfade: /^[ab]$/, vocoder: /^carrier$/ };
/** One of its sounds, and not a control that steers a level (twin of InputPlaces.IsSound). */
const isSound = (block) => (wire) => SOUNDS[block.type].test(wire.input);

/**
 * The bar a block's own take starts at on the song (twin of BlockOrigin.Of): its first part, else the origin of what feeds it (the earliest for a send or
 * a crossfade, the carrier for a vocoder), else 1.
 */
export function blockOrigin(blocks, name) {
  const seen = new Set([name]), open = [byName(blocks, name)], starts = [];
  while (open.length) {
    const block = open.pop(), wires = (block?.froms || []).filter((f) => !f.disabled);
    const feeding = !block || TIMELINE.has(block.type) || block.parts?.length ? []
      : (block.placesSounds && SOUNDS[block.type] ? wires.filter(isSound(block)) : wires.filter((f) => ['in', 'render_in', 'notes'].includes(f.input)).slice(0, 1))
        .map((f) => byName(blocks, f.block)).filter(Boolean);
    if (!feeding.length) starts.push(block?.parts?.length && !TIMELINE.has(block.type) ? Math.min(...block.parts.map((p) => p.at)) : 1);
    for (const source of feeding) if (!seen.has(source.name)) { seen.add(source.name); open.push(source); }
  }
  return starts.length ? Math.min(...starts) : 1;
}

/**
 * How much later than its own time a block is heard, in bars (twin of CurveBars.Late). The Playlist lays the clip of a block that makes its own sound inside a bar with a shift block
 * behind it that says `of clip` (clip-spots.mjs). The curves of the block count in its own time, so they are heard that much later too: what draws a curve, reads its value at a place
 * of the song or writes the moves of a knob counts this in. beatsPerBar: evenBeats(), 0 in a song whose bars differ. blocks: the blocks of the
 * document ({ name, type, parameters, froms }); 0 for every other block. A midi-clip that hides bars at its start hides those of its curves too: the others are heard earlier (below 0).
 */
export function blockLate(blocks, name, beatsPerBar = 4) {
  const said = (block, key) => String((block?.parameters ?? []).findLast((p) => p.name === key)?.value ?? '').trim().replace(/^"|"$/g, '').trim();
  const own = blocks.find((b) => b.name === name), hidden = own?.type === 'midi-clip' ? hiddenBars({ [WINDOW]: said(own, WINDOW) }) : 0;
  if (hidden) return -hidden;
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

/**
 * The bars a block works on when bars `firstBar` to `firstBar + bars` of the song are made. The build makes a block that is not arranged from its own first bar (its curves, its notes and
 * its range count from there), and a mixer, a bus or the master places it. { origin: the bar of the song its own time starts at; start: the first bar of the song it is made for; lead: how many
 * bars of the song come before that; firstBar: that bar in its own time; bars: how many, 0 for a block that begins later }.
 */
export function ownWindow(blocks, name, firstBar, bars) {
  const origin = isArranged(blocks, name) ? 1 : blockOrigin(blocks, name), start = Math.max(firstBar, origin);
  return { origin, start, lead: start - firstBar, firstBar: start - origin + 1, bars: Math.max(0, firstBar + bars - start) };
}

/** The bars of its own time a block with clips sounds in: its take ends with its last clip (BlockTiming.Bars); 0 for a block without a known length. */
export const ownLength = (parts) => (parts?.length && parts.every((p) => p.length > 0) ? Math.max(...parts.map((p) => p.at + p.length)) - Math.min(...parts.map((p) => p.at)) : 0);

/** A recording knows its own end (tail-bars) and can be heard behind its last clip; the take of every other block with clips ends there. */
export const KNOWS_ITS_END = new Set(['import-audio', 'ambience']);

/**
 * How many bars of its own time a block sounds in before its take ends; 0 when nothing ends it before the song does. With clips it ends with the last one (ownLength), and an instrument
 * without clips ends with its `bars` or with the clip that gives its notes (BlockTiming.FedBars), unless that plays to the last bar of the song: then its last notes ring out (LastNotes).
 */
export function takeLength(blocks, name, songBars) {
  let block = byName(blocks, name);
  if (!block || isArranged(blocks, name)) return 0;
  if (block.parts?.length) return ownLength(block.parts);
  if (block.bars) return block.bars;
  for (const seen = new Set(); block && !block.parts?.length && !block.bars;) {
    if (seen.has(block.name)) return 0;
    seen.add(block.name);
    const notes = (block.froms || []).find((f) => !f.disabled && ['in', 'render_in', 'notes'].includes(f.input));
    block = notes?.input === 'notes' ? byName(blocks, notes.block) : null;
  }
  const length = block?.parts?.length ? ownLength(block.parts) : block?.bars || 0;
  return length && blockOrigin(blocks, name) - 1 + length < songBars ? length : 0;
}

/** The sounds that go into a block, by the wires that carry audio, which are not on the time of the song. A mixer, a bus and the master place each of theirs: they have none. */
const looseSounds = (blocks, name, wires) => (isArranged(blocks, name) ? []
  : wires.filter((w) => w.to === name && w.type === 'audio' && !w.disabled && byName(blocks, w.from) && !isArranged(blocks, w.from)));

/**
 * Whether a placed block begins at another bar than one of the sounds that go into it (its input, a key, the b of a crossfade): the build then cuts the bars of the block out of that
 * sound (BuildEngine.InputShift). wires: the links of the board ({ from, to, type, disabled }).
 */
export const readsOtherBars = (blocks, name, wires) => Boolean(byName(blocks, name)?.parts?.length)
  && looseSounds(blocks, name, wires).some((w) => blockOrigin(blocks, w.from) !== blockOrigin(blocks, name));

/**
 * Whether a block without clips gets a sound that begins at another bar than the block does, and does not put it there (`placesSounds`). The build lays the
 * takes on their first frames then, so the sound is not heard, or does not steer, in the bars of the song where it lies: a chain that plays every sound at its place cannot make such a
 * block.
 */
export function laysOnFirstFrames(blocks, name, wires) {
  const block = byName(blocks, name);
  return !block?.parts?.length && !block?.placesSounds
    && looseSounds(blocks, name, wires).some((w) => !block?.placesKeys?.includes(w.inName) && blockOrigin(blocks, w.from) !== blockOrigin(blocks, name));
}

/** The bar where the first frame of a block's take lies (twin of BuildEngine.TakeStartBar): 1 behind a mixer, a bus or the master. */
const startsAt = (blocks, name) => (isArranged(blocks, name) ? 1 : blockOrigin(blocks, name));

/**
 * Whether a block hears a key (`placesKeys`: the inputs that InputPlaces.Keys of the server names) that does not begin where the block does, and reads it at its own bars of the song.
 * What makes the block from the first frame of each sound cannot make it then; a chain that plays every sound at its place does.
 */
export function readsKeyElsewhere(blocks, name, wires) {
  const keys = byName(blocks, name)?.placesKeys;
  return Boolean(keys) && wires.some((w) => w.to === name && w.type === 'audio' && !w.disabled && keys.includes(w.inName) && byName(blocks, w.from)
    && startsAt(blocks, w.from) !== startsAt(blocks, name));
}

/** A sound made for an ownWindow on the time of the song: `lead` bars of silence before it, and nothing after frame `ends` of it (the end of its last clip). perBar: the frames of a bar. */
export function placeOwn(audio, lead, perBar, ends = Infinity) {
  if (!audio?.channels || (!(lead > 0) && !(ends < (audio.channels[0]?.length ?? 0)))) return audio;
  const before = lead * perBar;
  return { ...audio, channels: audio.channels.map((c) => { const out = new Float32Array(before + c.length); out.set(ends < c.length ? c.subarray(0, Math.max(0, ends)) : c, before); return out; }) };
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
