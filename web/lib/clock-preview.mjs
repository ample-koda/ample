// The preview of a song with later tempos or meters, made in the browser where the browser equals the build there: a master or mixer with the plain synth and the bass behind it, all on
// the clock of the song (render-clock.mjs, clock-instruments.mjs, mix-on-clock.mjs). Anything else - another block, a mixer with pan, a fader or a curve, a master with a slice -
// returns null, and the caller plays the take of the build. Node-safe: the app (clientside-preview.js) and tests/vectors share this function.
import { renderOnClock, renderSourceOnClock } from './clock-instruments.mjs';
import { CLOCK_INSTRUMENTS, CLOCK_SOURCES } from './render-clock.mjs';
import { masterOnClock, mixOnClock, mixesOnClock, tailBarsOnClock } from './mix-on-clock.mjs';
import { CLOCK_EFFECTS, applyEffectOnClock, effectPlaysOnClock } from './clock-effects.mjs';
import { floatAll } from './float-all.mjs';
import { gapBars, playedNotes } from './played-notes.mjs';
import { importOnClock, ambienceOnClock } from './file-source-on-clock.mjs';
import { playedParams } from './ample-steps.mjs';
import { playsOnClockChain, playsOnClockSourceChain, playsOnClockFileChain } from './tempo-map-play.mjs';

const off = (node) => !node || node.disabledBy || node.flags?.includes('disabled');

const portOf = (outName) => (/^lane\d$/.test(outName ?? '') ? outName : 'mix');
/** A sound in the 16-bit steps of a take of a song with `takes 16`, rounded as the build does (FloatTake.Round). */
const steps = (sound) => sound.map((v) => Math.max(-32768, Math.min(32767, Math.sign(v) * Math.floor(Math.abs(v) * 32768 + 0.5))) / 32768);

/** The bars a block covers, from the bar where it starts (a block without parts covers the song). */
export const blockSpan = (node, songBars) => {
  const parts = node.parts ?? [];
  if (!parts.length) return { origin: 1, bars: songBars };
  const origin = Math.max(1, Math.min(...parts.map((p) => p.at)));
  return { origin, bars: Math.max(1, Math.max(...parts.map((p) => p.at + p.length)) - origin) };
};

/**
 * The sound of a target (a master or a mixer) on the clock, or null when something behind it needs the build's take.
 * nodes: Map of id to { id, tpl, params, parts, hasSections, flags, disabledBy }; links: { from, to, type, inName, disabled }; notesOf(clipNode): the notes of a clip as the build gives them
 * to a block (bars counted from the clip); soundOf(node): the sound of an opl block (readOplBlock); samplerOf(node): the text, sections and file of a sampler
 * (sampler-clock.js); trackerOf(node, { bars, ports, notes }): the outputs of a tracker by name (mix, lane1 ...), each [left, right] over its bars; seedOf(node): the
 * seed of a block that has one (modal), as a number text; clock: the SongClock of the song; songBars: its bars; tail: whether the master runs on after the last bar.
 */
export async function previewOnClock({ target, nodes, links, notesOf, seedOf, soundOf, samplerOf, fileOf, trackerOf, versionOf, clock, rate, songBars, tail, signal }) {
  if (clock.isConstant) return null;   // a song of one tempo and one meter is previewed as it always was
  const frames = clock.barStart(songBars + (tail ? tailBarsOnClock(clock, songBars) : 0) + 1);
  const audioIn = (id) => links.filter((l) => l.to === id && l.type === 'audio' && !l.disabled && !off(nodes.get(l.from)));
  const placed = (made) => {   // a sound of the song's frames from bar 1
    const channels = made.audio.channels.map((c) => { const out = new Float32Array(frames); out.set(c.subarray(0, Math.max(0, frames - made.offset)), made.offset); return out; });
    return { sampleRate: rate, channels };
  };
  const trackers = new Map();   // a tracker makes all its outputs in one go
  const trackerPorts = (id) => [...new Set(links.filter((l) => l.from === id && l.type === 'audio' && !l.disabled).map((l) => portOf(l.outName)))];
  const visit = async (node, outName) => {
    if (node.tpl === 'tracker') {
      // it follows the clock itself (tracker-host/prepared.mjs), with the notes of a clip that begins where it does; what changes those notes or steers it is not made here
      const given = links.filter((l) => l.to === node.id && !l.disabled && !off(nodes.get(l.from))), feed = given.find((l) => l.type === 'midi' && l.inName === 'notes');
      const { origin, bars } = blockSpan(node, songBars), clip = feed && nodes.get(feed.from);
      if (given.some((l) => l.type === 'control') || (clip && (clip.tpl !== 'midi-clip' || blockSpan(clip, songBars).origin !== origin))) return null;
      if (!trackers.has(node.id)) {
        const notes = clip ? await notesOf(clip) : null;
        trackers.set(node.id, clip && !notes ? null : await trackerOf?.(node, { bars, ports: trackerPorts(node.id), notes }));
      }
      const channels = trackers.get(node.id)?.[portOf(outName)];
      return channels ? { audio: { sampleRate: rate, channels: floatAll() ? channels : channels.map(steps), stereo: true }, offset: clock.barStart(origin) } : null;
    }
    if (CLOCK_INSTRUMENTS.has(node.tpl)) {
      if (!playsOnClockChain(node, node.id, links.filter((l) => !off(nodes.get(l.from))), nodes)) return null;
      const feed = links.find((l) => l.to === node.id && l.type === 'midi' && l.inName === 'notes' && !l.disabled);
      if ((node.tpl === 'modal' || node.tpl === 'macro') && audioIn(node.id).length) return null;   // its blow, strike and fm inputs are read by the build only
      const { origin, bars } = blockSpan(node, songBars), notes = playedNotes(node, await notesOf(nodes.get(feed.from)), versionOf?.(node), true);
      if (!notes || notes.some((note) => note.bend)) return null;   // a bent note: the built sound has the bend on the clock
      const sound = node.tpl === 'opl' ? await soundOf?.(node) : undefined;
      if (node.tpl === 'opl' && !sound) return null;
      const sampler = node.tpl === 'sampler' && !node.params.channels ? await samplerOf?.(node) : undefined;
      if (node.tpl === 'sampler' && !sampler) return null;
      const audio = renderOnClock({ tpl: node.tpl, params: node.params, notes, clock: clock.from(origin), bars, rate,
        ...(node.tpl === 'modal' || node.tpl === 'macro' || node.tpl === 'physical' ? { seed: await seedOf?.(node) } : {}),
        ...(node.tpl === 'physical' && versionOf ? { songVersion: versionOf(node) } : {}), ...(sound ? { sound } : {}), ...(sampler ? { sampler } : {}) });
      return audio && { audio, offset: clock.barStart(origin) };
    }
    if (CLOCK_SOURCES.has(node.tpl)) {
      // a click or a sequencer: made from its own text; a lane of a sequencer is the output its link names
      if (!playsOnClockSourceChain(node, node.id, links.filter((l) => !off(nodes.get(l.from))))) return null;
      const { origin, bars } = blockSpan(node, songBars), port = node.tpl === 'sequencer' && /^lane\d+$/.test(outName ?? '') ? outName : 'mix';
      const level = node.tpl === 'sequencer' ? { 'tone-level': playedParams(node, {}, versionOf?.(node))['tone-level'] } : {};
      const audio = await renderSourceOnClock({ tpl: node.tpl, params: { ...node.params, ...level }, clock: clock.from(origin), bars, rate, signal, port,
        silent: gapBars(node, versionOf?.(node)) });
      return audio && { audio, offset: clock.barStart(origin) };
    }
    if (node.tpl === 'import-audio' || node.tpl === 'ambience') {
      // a recording of the project placed on the frames of the song (file-source-on-clock.mjs); the file comes decoded at the rate of the song
      if (!playsOnClockFileChain(node, node.id, links.filter((l) => !off(nodes.get(l.from))))) return null;
      const { origin, bars } = blockSpan(node, songBars), file = await fileOf?.(node);
      if (!file) return null;
      // read through the steps of the block's own version, as the build and the live chain do (a block of an ample 3 module keeps file-start ample-legacy-v0.3.2)
      const params = playedParams(node, {}, versionOf?.(node));
      const audio = node.tpl === 'ambience' ? ambienceOnClock(file, params, await seedOf?.(node), clock, bars, rate, origin)
        : importOnClock(file, params, clock, bars, rate, outName === 'body' ? 'body' : outName === 'loop-region' ? 'region' : 'audio', origin);
      return { audio, offset: clock.barStart(origin) };
    }
    if (CLOCK_EFFECTS.has(node.tpl)) {
      // a synced tremolo with one input on the same bars: the wave counts the quarter notes that went by (clientside-tremolo.mjs); a rate in Hz or a curve plays the take
      const given = audioIn(node.id), { origin, bars } = blockSpan(node, songBars), written = (name) => String(node.params?.[name] ?? '').trim().replace(/^"|"$/g, '');
      if (given.length !== 1 || node.hasSections || !effectPlaysOnClock(node.tpl, node.params)) return null;
      const made = await visit(nodes.get(given[0].from), given[0].outName);
      if (!made || made.offset !== clock.barStart(origin)) return null;
      const audio = await applyEffectOnClock(node.tpl, made.audio, node.params, clock.from(origin), bars, signal);
      if (!audio) return null;
      return written('enabled') === 'off' ? made : { audio, offset: made.offset };
    }
    if (node.tpl === 'mixer' || node.tpl === 'bus') {
      if (!mixesOnClock(node.tpl, node.params)) return null;
      const inputs = [];
      for (const link of audioIn(node.id)) {
        const made = await visit(nodes.get(link.from), link.outName);
        if (!made) return null;
        inputs.push({ audio: made.audio, index: Number(/(\d+)$/.exec(link.inName)?.[1] ?? inputs.length + 1) - 1, offset: made.offset });
      }
      const mix = inputs.length ? mixOnClock(inputs, node.params, frames, node.tpl) : null;
      return mix && { audio: mix, offset: 0 };
    }
    return null;
  };
  if (CLOCK_EFFECTS.has(target.tpl)) { const made = await visit(target); return made && placed(made); }
  if (target.tpl === 'mixer' || target.tpl === 'bus') { const made = await visit(target); return made && placed(made); }
  if (target.tpl !== 'master') return null;
  const link = audioIn(target.id)[0], source = link && (await visit(nodes.get(link.from), link.outName));
  if (!source) return null;
  return masterOnClock(placed(source), { ...target.params, tail: tail ? 'on' : 'off' }, clock.barStart(songBars + 1), signal);
}
