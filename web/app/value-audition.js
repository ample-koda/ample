// Play and Loop of the hover of a value in the web editor (owner request 2026-12-08), on the paths the page already has: a note through the audition of the
// piano roll (note-audition.js: the instrument the clip is routed to), a drum lane or a whole pattern through the browser drums of the preview
// (clientside-drums.mjs, with only those lanes, for the bars they take). @ample:value-hover

import { S, errors, flat } from './store.js';
import { createNoteAudition } from './note-audition.js';
import { liveAudioContext } from './live-play.js';
import { playbackOutput } from './playback-volume.js';
import { effectiveSeed } from './clientside-preview.js';
import { resolveDrums } from './drum-folders.js';
import { drumSong, onlyVoiceSections } from './drum-song.js';
import { resolveRollInstrument } from '../lib/roll-instrument.mjs';
import { builtinDrumSongSupported, renderBuiltinDrumChannels } from '../lib/clientside-drums.mjs';
import { blockVersion, playParams, songVersion } from '../lib/drum-grid.mjs';
import { barBeats } from '../lib/meter.mjs';
import { tempoOfBlock } from './song-time.js';
import { playPreviewTone } from '../lib/preview-tone.mjs';

const tempoAt = (node) => tempoOfBlock(node);
const ppqOf = (clip) => Number.parseInt(clip?.params?.ppq ?? '', 10) || 1_000_000;
const auditions = new Map();

// the drums block with only the lanes of Play: the pattern is the lanes, voice lines (values that start with =) are left out
function lanesParams(node, lanes) {
  const version = blockVersion(node, songVersion(S.doc?.project));
  const params = Object.fromEntries(Object.entries(playParams(node.params, version) ?? {}).filter(([, v]) => !(typeof v === 'string' && /^\s*=/.test(v))));
  return { ...params, pattern: lanes, tempo: tempoAt(node) };
}

/** The audition of the hover for a block: { tempo(), blocked(play) → reason or null, start(play, loop) → Promise of { stop() } }. */
export function valueAudition(blockName) {
  const node = () => flat().nodes.find((n) => n.id === blockName);
  return {
    tempo: () => tempoAt(node()),
    blocked(play) {
      if (errors().length) return 'The song has errors';
      const n = node();
      if (!n) return 'Not in a block';
      if (play.kind === 'note') return null;   // no instrument: the fallback tone (preview-tone.mjs, the same as the Studio's)
      if (n.tpl !== 'drums') return 'Only a drums block plays its lanes';
      if (!onlyVoiceSections(n.title) || !builtinDrumSongSupported(lanesParams(n, play.lanes))) return 'The browser does not play this drums block';
      return null;
    },
    async start(play, loop) {
      return play.kind === 'note' ? startNote(node(), play, loop) : startLanes(node(), play, loop);
    },
  };
}

function startNote(clip, play, loop) {
  if (!resolveRollInstrument(flat(), clip.id)) return startTone(play, loop, tempoAt(clip));
  if (!auditions.has(clip.id)) auditions.set(clip.id, createNoteAudition({ clipId: clip.id, ppq: ppqOf(clip), bpm: () => tempoAt(flat().nodes.find((n) => n.id === clip.id)) }));
  const audition = auditions.get(clip.id), ppq = ppqOf(clip);
  const once = () => audition.trigger({ pitch: play.pitch, velocity: play.velocity, length: Math.max(1, Math.round(play.beats * ppq)) });
  once();
  const timer = loop ? setInterval(once, play.beats * 60000 / tempoAt(clip)) : 0;
  return { stop() { clearInterval(timer); audition.cut(); } };
}

// a note that no instrument plays: the fallback tone at its own length
function startTone(play, loop, tempo) {
  const ctx = liveAudioContext(), bus = ctx.createGain(), seconds = play.beats * 60 / tempo;
  bus.connect(playbackOutput(ctx));
  const once = () => playPreviewTone(ctx, bus, play.pitch, play.velocity, seconds);
  once();
  const timer = loop ? setInterval(once, seconds * 1000) : 0;
  return { stop() { clearInterval(timer); bus.gain.setTargetAtTime(0, ctx.currentTime, 0.01); setTimeout(() => bus.disconnect(), 250); } };
}

async function startLanes(n, play, loop) {
  const controller = new AbortController(), rate = 44100;
  const bars = Math.max(1, Math.ceil(play.beats / barBeats()));
  const seed = await effectiveSeed(n.id, controller.signal);
  const resolved = await resolveDrums(lanesParams(n, play.lanes), rate, controller.signal, drumSong(n.title, rate, (block) => effectiveSeed(block, controller.signal)));
  if (resolved.silent) throw new Error(resolved.silent);
  const channels = await renderBuiltinDrumChannels(resolved.params, seed, rate, 1, bars, Array.from({ length: bars }, (_, i) => i + 1), controller.signal,
    resolved.folders, resolved.context);
  const ctx = liveAudioContext(), buffer = ctx.createBuffer(channels.length, channels[0].length, rate);
  channels.forEach((c, i) => buffer.copyToChannel(c, i));
  const source = ctx.createBufferSource();
  source.buffer = buffer;
  source.loop = loop;
  source.loopEnd = Math.min(buffer.duration, play.beats * 60 / tempoAt(n));
  source.connect(playbackOutput(ctx));
  source.start();
  return { stop() { controller.abort(); try { source.stop(); } catch { /* ended */ } source.disconnect(); } };
}
