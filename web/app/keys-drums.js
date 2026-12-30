// The drums under the pads of a MIDI keyboard (channel 10), for the keyboard dock, the Jam and a keyboard without any window open (M25, LK3): the kit of the chosen drums block, else of the first
// drums block of the song, else the General MIDI kit. Every voice is made once, the first time it is needed or as soon as a keyboard is connected; a hit then sounds at once, through the effects
// behind the block. A kit that the browser cannot make is built once by the server. Pressure on a pad works as in the native Studio (live-expression.mjs). @ample:virtual-keyboard
import { S, flat } from './store.js';
import { api } from './api.js';
import { createJamInstrument } from './jam-instrument.js';
import { liveAudioContext } from './live-play.js';
import { liveDestination } from './keys-chain.js';
import { fetchTakeAudio } from './studio/preview/audio.js';
import { effectiveSeed } from './clientside-preview.js';
import { resolveDrums } from './drum-folders.js';
import { drumSong, onlyVoiceSections } from './drum-song.js';
import { builtinDrumSongSupported, renderBuiltinDrumChannels } from '../lib/clientside-drums.mjs';
import { blockVersion, playParams, songVersion } from '../lib/drum-grid.mjs';
import { barBeats } from '../lib/meter.mjs';
import { measuredGain } from './heard-level.js';
import { drumHitText } from '../lib/drum-hit-text.mjs';
import { cutsOf, drumsTarget, hitGain, voiceOfNote } from '../lib/live-drums-model.mjs';
import { isOwnOnly } from '../lib/pad-sounds.mjs';
import { pressureBend, pressureGain, pressureLowPass } from '../lib/live-expression.mjs';

const RHYTHM = new Set(['song', 'patterns', 'steps', 'swing', 'humanize', 'nudge']);   // where the hits fall, not how they sound
const LONGEST_BARS = 31;   // of two seconds: the longest sound of a pad is a minute
const RATE = 44100, LATE_MS = 400, MOST_BUFFERS = 96, PADS = Array.from({ length: 16 }, (_, i) => 36 + i), GLIDE = 0.005;
const general = createJamInstrument({});   // the drum kit of the General MIDI pack
const buffers = new Map();   // block, its text and the lane -> Promise of { buffer } | { silent } | { general: why }; the oldest goes first
const pads = new Map();   // note -> { hits: Set of { source, gain, stop }, pressed, roll }
const listeners = new Set();
let instead = '', mode = 'volume', serverTurn = Promise.resolve();
const say = (why) => { if (instead !== why) { instead = why; for (const listener of listeners) listener(); } };

const target = () => drumsTarget(flat().nodes, S.sel);
const stepsNow = () => Math.max(1, Math.round(4 * barBeats()));
const paramsOf = (node, lane) => {
  const written = playParams(node.params, blockVersion(node, songVersion(S.doc?.project))) ?? {};
  const plain = Object.entries(written).filter(([name, v]) => !RHYTHM.has(name) && !(typeof v === 'string' && /^\s*=/.test(v)));   // no voice lines (they are formulas)
  return { ...Object.fromEntries(plain), pattern: `${lane}:X${'.'.repeat(stepsNow() - 1)}`, tempo: 120 };   // one hit, and two bars of 120 BPM to ring
};
const isSilent = (channels) => channels.every((channel) => !channel.some((v) => v !== 0));

/** The hit as the browser makes it: channels, or null when this kit is the server's. */
async function inBrowser(node, lane, bars = 2) {
  const params = paramsOf(node, lane);
  if (bars > 2) params.pattern = `${params.pattern}${'.'.repeat(stepsNow() * (bars - 1))}`;
  if (!onlyVoiceSections(node.title || node.id) || !builtinDrumSongSupported(params)) return null;
  const seed = await effectiveSeed(node.id), resolved = await resolveDrums(params, RATE, undefined, drumSong(node.title || node.id, RATE, effectiveSeed));
  if (resolved.silent) return null;
  return renderBuiltinDrumChannels(resolved.params, seed, RATE, 1, bars, [1], undefined, resolved.folders, resolved.context);
}
/** The channels without the silence after the sound. */
function trimmed(channels) {
  let end = Math.max(...channels.map((channel) => channel.length));
  while (end > 1 && channels.every((channel) => channel[end - 1] === 0)) end--;
  return channels.map((channel) => channel.slice(0, end));
}
/** The hit as the server builds it from a copy of the song text; nothing of the project changes. One at a time. */
async function onServer(node, lane) {
  const name = node.title || node.id, text = drumHitText(S.doc?.text ?? '', name, lane, stepsNow());
  if (!text) throw new Error(`${name} does not stand on lines of its own`);
  const turn = serverTurn.then(() => api.post('/api/build/text', { text, only: name }));
  serverTurn = turn.catch(() => {});
  const made = (await turn).blocks?.find((block) => block.block === name || block.block === node.id);
  if (!made?.takeId) throw new Error(made?.message || `${name} could not be built`);
  return liveAudioContext().decodeAudioData(await (await fetchTakeAudio(made.takeId)).arrayBuffer());
}
async function make(node, lane) {
  const own = lane.startsWith('note-');   // a sound file of a pad: it plays whole, and nothing plays in its place
  let channels = null;
  try {
    channels = await inBrowser(node, lane);
    if (own && channels && !isSilent(channels.map((channel) => channel.subarray(-RATE / 100)))) channels = trimmed(await inBrowser(node, lane, LONGEST_BARS));   // it rings on
  } catch { /* the server makes it */ }
  if (channels) {
    if (isSilent(channels)) return { silent: true, missing: own };   // the kit has no such voice, or the file is not there
    const buffer = liveAudioContext().createBuffer(channels.length, channels[0].length, RATE);
    channels.forEach((channel, i) => buffer.copyToChannel(channel, i));
    return { buffer };
  }
  const buffer = await onServer(node, lane);
  return isSilent(Array.from({ length: buffer.numberOfChannels }, (_, c) => buffer.getChannelData(c))) ? { silent: true } : { buffer };
}
const gone = new Set(), goneKey = (node, note) => `${node?.id}|${note}|${node?.params?.map}`;   // the sound files that were looked for and are not there
/** The sound of a pad, and whether its file was missing. */
async function soundOf(node, note) {
  const sound = await soundFor(node, note), key = goneKey(node, note);
  if (sound.missing) { if (gone.size > 500) gone.clear(); gone.add(key); } else gone.delete(key);
  return sound;
}
/** The sound of a pad: { buffer }, { silent } or, without a drums block or a server, { buffer } of the General MIDI kit. */
async function soundFor(node, note) {
  const lane = node && voiceOfNote(node, note);
  if (node && note > 81 && !lane) return { silent: true, missing: true };
  if (node && note <= 81 && isOwnOnly(node)) return { buffer: await general.sound(note, true) };   // beside the sound files the pads keep the General MIDI kit
  if (lane) {
    const key = JSON.stringify([node.id, lane, node.params, node.hasSections ? S.doc?.text : '', S.doc?.project?.ample ?? 1]);
    let made = buffers.get(key);
    if (made) buffers.delete(key); else made = make(node, lane).catch((error) => {
      buffers.delete(key);
      return lane.startsWith('note-') ? { silent: true, missing: true } : { general: error?.message || String(error) };   // a sound that is not there is silent, never another one
    });
    buffers.set(key, made);
    while (buffers.size > MOST_BUFFERS) buffers.delete(buffers.keys().next().value);
    const sound = await made;
    say(sound.general ?? '');
    if (!sound.general) return sound;
  } else if (!node) say('');
  return { buffer: await general.sound(note, true) };
}

const filterReady = new WeakMap();
const filterOf = (ctx) => {
  if (!filterReady.has(ctx)) {
    const entry = { ready: false };
    filterReady.set(ctx, entry);
    ctx.audioWorklet?.addModule(new URL('../lib/pressure-filter-worklet.mjs', import.meta.url)).then(() => { entry.ready = true; }).catch(() => {});
  }
  return filterReady.get(ctx).ready ? new AudioWorkletNode(ctx, 'ample-pressure-filter', { outputChannelCount: [2] }) : null;
};
const padOf = (note) => { if (!pads.has(note)) pads.set(note, { hits: new Set(), pressed: 0, roll: 0 }); return pads.get(note); };
/** What the pressure on a pad does to a hit that sounds. */
function lean(ctx, hit, pressed) {
  const go = (param, value) => param?.setTargetAtTime(value, ctx.currentTime, GLIDE);
  go(hit.gain.gain, hit.level * (mode === 'volume' ? pressureGain(pressed) : 1));
  go(hit.source.detune, mode === 'pitch' ? pressureBend(pressed) * 100 : 0);
  go(hit.filter?.parameters.get('open'), mode === 'filter' ? pressureLowPass(pressed) : 1);
}

function strike(node, note, velocity, buffer) {
  for (const cut of cutsOf(note)) for (const hit of pads.get(cut)?.hits ?? []) hit.stop();
  const ctx = liveAudioContext(), pad = padOf(note), source = ctx.createBufferSource(), gain = ctx.createGain(), filter = mode === 'filter' ? filterOf(ctx) : null;
  const hit = { source, gain, filter, level: hitGain(velocity), stop() {
    pad.hits.delete(hit);
    const now = ctx.currentTime;
    gain.gain.cancelScheduledValues(now); gain.gain.setTargetAtTime(0, now, 0.008);
    try { source.stop(now + 0.08); } catch { /* ended */ }
  } };
  source.buffer = buffer; gain.gain.value = hit.level;
  if (filter) source.connect(filter).connect(gain); else source.connect(gain);
  gain.connect(liveDestination(ctx, node?.id));
  source.onended = () => { pad.hits.delete(hit); filter?.disconnect(); gain.disconnect(); };
  pad.hits.add(hit);
  if (pad.pressed) lean(ctx, hit, pad.pressed);
  source.start();
}
const release = (pad) => { clearInterval(pad.roll); pad.roll = 0; pad.pressed = 0; };

const ready = new Map();   // note -> the sound of its pad as it was made last, for a player that cannot wait
export const drums = {
  /** Makes the sounds of these notes; resolves when they are there. */
  prepare(notes) {
    const node = target();
    return Promise.all([...new Set(notes)].map((note) => soundOf(node, note).then((sound) => ready.set(note, sound)).catch(() => {})));
  },
  /** Plays a note of a pattern at a time of the audio clock into `out`; false when its sound is not there yet. */
  schedule(ctx, out, event, at) {
    const sound = ready.get(event.pitch);
    if (!sound) return false;
    if (!sound.buffer) return true;   // the kit has no such voice
    const source = ctx.createBufferSource(), gain = ctx.createGain();
    source.buffer = sound.buffer; gain.gain.value = hitGain(event.velocity ?? 100);
    source.connect(gain).connect(out);
    source.start(at);
    event.tail = Math.max(event.tail || 0, sound.buffer.duration);   // a cymbal rings on after its note
    return true;
  },
  /** What the pads play: the name of the block, or null for the General MIDI kit. */
  name: () => { const node = target(); return node ? node.title || node.id : null; },
  /** The gain at which a gm block plays hits ({ at, length, pitch, velocity }, in seconds) as loud as the General MIDI kit under the pads did, or null. */
  levelOf(notes) {
    const sound = { file: 'pack:musescore-general', bank: 0, program: 0, channel: 9 };
    return measuredGain(notes.map((n) => ({ ...n, length: 2 })), sound, (n) => general.sound(n.pitch, true), (n) => hitGain(n.velocity), (ctx, to) => to);
  },
  /** The drums block that the pads play, or null. */
  block: () => target(),
  /** Whether the file of a sound on a pad was looked for and is not there. */
  isGone: (note) => gone.has(goneKey(target(), note)),
  /** Why the General MIDI kit plays although the song has drums, or an empty text. */
  get instead() { return instead; },
  onChange(listener) { listeners.add(listener); return () => listeners.delete(listener); },
  /** What pressure on a pad does: volume, filter, pitch, roll or none (as the settings of the native Studio). */
  get pressure() { return mode; },
  set pressure(value) { mode = value; for (const pad of pads.values()) release(pad); if (value === 'filter') filterOf(liveAudioContext()); },
  /** Makes the voices of the sixteen pads ahead. */
  warm() { const node = target(); for (const note of PADS) soundOf(node, note).catch(() => {}); },
  async hit(note, velocity) {
    const asked = performance.now(), node = target();
    release(padOf(note));
    const { buffer } = await soundOf(node, note).catch(() => ({}));
    if (!buffer || performance.now() - asked > LATE_MS) return;   // no such voice, or made too late for this hit; the next one sounds at once
    strike(node, note, velocity, buffer);
  },
  /** The pressure on a pad that is held, 0 to 127. */
  press(note, value) {
    const pad = pads.get(note);
    if (!pad || mode === 'none') return;
    const before = pad.pressed;
    pad.pressed = value;
    if (mode !== 'roll') { const ctx = liveAudioContext(); for (const hit of pad.hits) lean(ctx, hit, value); return; }
    if (value === 0) { release(pad); return; }
    if (before > 0) return;
    const node = target(), every = 60000 / (Number(S.doc?.project?.tempo) || 120) / 4;   // a sixteenth; the stroke of the pad itself was the first
    pad.roll = setInterval(() => soundOf(node, note).then(({ buffer }) => { if (buffer && pad.pressed) strike(node, note, pad.pressed, buffer); }).catch(() => {}), every);
  },
  /** The pad goes up: a hit rings on, its pressure ends. */
  off(note) {
    const pad = pads.get(note);
    if (!pad) return;
    release(pad);
    const ctx = liveAudioContext();
    for (const hit of pad.hits) lean(ctx, hit, 0);
  },
  allOff() { for (const pad of pads.values()) { release(pad); for (const hit of [...pad.hits]) hit.stop(); } },
};
