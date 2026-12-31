// Where played notes go, for the keyboard dock and for the MIDI input alike: the window that was used last (keys-router.js: the Jam, the Delay Llama window) or, without one, the selected block (a MIDI clip,
// an instrument that a clip feeds, a Delay Llama). One player for the whole app; the MIDI input of midi-hub.js is wired to it here, so a note from a MIDI cable is played even when no dock is open. It also
// knows the hold latch and the sustain pedal, the pitch wheel, the transposing and the scale lock. @ample:virtual-keyboard
import { S, flat, subscribeSelection } from './store.js';
import { createNoteAudition } from './note-audition.js';
import { llamaLive, llamaTweaks, onLlamaTweak } from './llama-live.js';
import { physicalLive } from './physical-live.js';
import { withTuning } from '../lib/physical-stream.mjs';
import { llamaSettings, llamaVersion as versionOf } from '../lib/clientside-delay-llama.mjs';
// the version a llama block is read as: its limit follows it when it has no limit line (LlamaLimit)
const llamaVersion = (node) => versionOf(node, S.doc?.project);
import { liveInstrumentOf } from './live-instruments.js';
import { liveAudioContext } from './live-play.js';
import { liveDestination } from './keys-chain.js';
import { activeReceiver } from './keys-router.js';
import { midiActive, onMidiNote, onMidiState } from './midi-hub.js';
import { resolveRollInstrument } from '../lib/roll-instrument.mjs';
import { playedNode } from '../lib/ample-steps.mjs';
import { snapToScale } from '../lib/virtual-keys.mjs';
import { ownSound } from './keys-sound.js';
import { drums } from './keys-drums.js';
import { followWorklet, liveExpression } from './live-expression.js';
import { DRUM_CHANNEL } from '../lib/midi-input.mjs';

const INSTRUMENTS = new Set(['gm', 'synth', 'piano', 'bass', 'guitar', 'sampler', 'sequencer', 'drums', 'delay-llama', 'tracker']);   // modal and the mda instruments: live-instruments.js

/** What the selected block means for the keyboard: { kind: 'clip', clip, choose } | { kind: 'llama' | 'physical' | 'live', node (as the build plays it) } | null. */
export function keysTarget() {
  const graph = flat();
  return targetOf(graph.nodes.find((candidate) => candidate.id === S.sel), graph);
}
function targetOf(node, graph) {
  if (!node) return null;
  const played = () => playedNode(node, S.doc?.project);
  if (node.tpl === 'midi-clip') return { kind: 'clip', clip: node.id, title: node.title || node.id };
  if (node.tpl === 'delay-llama') return { kind: 'llama', node: played(), title: node.title || node.id };
  if (node.tpl === 'physical' && node.params?.enabled !== 'off') return { kind: 'physical', node: played(), title: node.title || node.id };
  if (liveInstrumentOf(node.tpl)) return { kind: 'live', node: played(), title: node.title || node.id };   // played live by the engine of the build, with or without a clip
  if (!INSTRUMENTS.has(node.tpl)) return null;
  const feed = graph.links.find((link) => !link.disabled && link.to === node.id && link.inName === 'notes');
  const clip = feed && graph.nodes.find((candidate) => candidate.id === feed.from && candidate.tpl === 'midi-clip');
  return clip ? { kind: 'clip', clip: clip.id, choose: node.id, title: node.title || node.id } : null;
}

/** The instruments of the song for a list: [{ id, title, type, current (the keys play it now), playable (the browser can play it live, by itself or through its clip) }]. */
export function songInstruments() {
  const graph = flat(), target = player.settings.plays === 'own' || activeReceiver() ? null : keysTarget();
  const fed = target?.kind === 'clip' && !target.choose ? resolveRollInstrument(graph, target.clip)?.node.id : null;
  const now = target?.node?.id ?? target?.choose ?? fed ?? null;
  return graph.nodes.filter((node) => INSTRUMENTS.has(node.tpl) || node.tpl === 'physical' || liveInstrumentOf(node.tpl))
    .map((node) => ({ id: node.id, title: node.title || node.id, type: node.tpl, current: node.id === now, playable: targetOf(node, graph) !== null }));
}

const ppqOf = (clip) => Number.parseInt(clip?.params?.ppq ?? '', 10) || 1_000_000;
const tempo = () => Number(S.doc?.project?.tempo) || 120;

function createPlayer() {
  const auditions = new Map();   // clip id -> audition
  const voices = new Map();      // played key (channel * 128 + pitch; channel 0 is the screen) -> { pitch, channel, stop, released }
  // hold: a latch of the screen; scale: a Set of pitch classes (or null) that played notes are moved into when lock is on; bendRange: semitones of a full wheel
  // plays: 'auto' (the window used last, else the selected block, else the dock's own sound) or 'own' (always the dock's own sound)
  // padsFollow: the pads (channel 10) play what the keys play, instead of the drums
  const settings = { hold: false, transpose: 0, scale: null, lock: false, bendRange: 2, plays: 'auto', padsFollow: false };
  const down = new Set();        // the keys that are held down right now
  const pedals = new Set();      // the channels whose sustain pedal is down
  const taps = new Set();        // listeners of what is played ('on' and 'off' with the pitch that sounds, 'bend' with semitones, and the channel), for an ad-hoc take
  const tell = (type, pitch, value, channel = 0) => { for (const tap of taps) tap(type, pitch, value, channel); };
  const heard = new Set();       // listeners of every message as it was played, for a take: the key that goes up and the pedal apart, the wheel 0 to 16383 (live-take.mjs)
  const said = (kind, number, value, channel, drums = false) => { for (const listener of heard) listener({ kind, number, value, channel, drums }); };
  const isDrums = (channel) => channel === DRUM_CHANNEL && !settings.padsFollow;
  const windowPlayed = () => (settings.plays === 'own' ? null : activeReceiver());
  let llama = null, llamaNode = null, llamaStop = null, llamaOut = null;
  const liveOuts = new Map();     // block type -> the output of that voice
  const liveVoices = new Map();   // block type -> the live voice of that type (live-instruments.js), wired to the playback output once
  const auditionFor = (target) => {
    if (!auditions.has(target.clip)) {
      const clip = flat().nodes.find((node) => node.id === target.clip);
      auditions.set(target.clip, createNoteAudition({ clipId: target.clip, ppq: ppqOf(clip), bpm: tempo }));
    }
    const audition = auditions.get(target.clip);
    if (target.choose) audition.preview.choose(target.choose);
    return audition;
  };
  async function llamaFor(target) {
    const ctx = liveAudioContext();
    if (!llama) {
      llama = await llamaLive(ctx);
      llamaOut = ctx.createGain();
      llama.connect(llamaOut);
      liveExpression(ctx).join(llama);
    }
    route(ctx, llamaOut, target.node.id);
    llamaNode = target.node;
    llamaStop?.();
    llamaStop = onLlamaTweak((block, patch) => { if (block === llamaNode?.id) llama.set(llamaSettings({ ...llamaNode.params, ...llamaTweaks(block), ...patch }, llamaVersion(llamaNode))); });
    llama.set(llamaSettings({ ...target.node.params, ...llamaTweaks(target.node.id) }, llamaVersion(target.node)));
    return llama;
  }
  let physical = null, physicalOut = null;

  const routes = new Map();      // the output of a live instrument -> where it goes now
  /** Lets an instrument be heard through the effects behind the block it plays (keys-chain.js). */
  function route(ctx, out, block) {
    const to = liveDestination(ctx, block);
    if (routes.get(out) === to) return;
    out.disconnect(); out.connect(to); routes.set(out, to);
  }
  // the physical block plays the key live with the model of the build (physical-worklet.mjs)
  async function physicalFor(target) {
    const ctx = liveAudioContext();
    if (!physical) {
      physical = await physicalLive(ctx);
      physicalOut = ctx.createGain();
      physical.connect(physicalOut);
    }
    route(ctx, physicalOut, target.node.id);
    followWorklet(ctx, physical.node);
    physical.set(withTuning(target.node.params || {}, llamaVersion(target.node)));   // the tuning of its version (PhysicalTuning)
    return physical;
  }

  async function liveFor(target) {
    const ctx = liveAudioContext(), tpl = target.node.tpl;
    if (!liveVoices.has(tpl)) {
      const voice = await liveInstrumentOf(tpl).live(ctx), out = ctx.createGain();
      voice.connect(out); liveOuts.set(tpl, out);
      followWorklet(ctx, voice.node);
      liveVoices.set(tpl, voice);
    }
    const voice = liveVoices.get(tpl);
    route(ctx, liveOuts.get(tpl), target.node.id);
    voice.set(target.node.params, undefined, target.node);
    return voice;
  }
  /** Starts a note on where the keyboard plays (the window used last, else the selected block); resolves to the way to end it, or null when there is nowhere to play. */
  async function sound(pitch, velocity) {
    if (settings.plays !== 'own') {
      const receiver = activeReceiver();
      if (receiver) { receiver.noteOn(pitch, velocity); return () => receiver.noteOff(pitch); }
      const target = keysTarget();
      if (target?.kind === 'llama') { const voice = await llamaFor(target); voice.noteOn(pitch, velocity); return () => voice.noteOff(pitch); }
      if (target?.kind === 'physical') { const voice = await physicalFor(target); voice.noteOn(pitch, velocity); return () => voice.noteOff(pitch); }
      if (target?.kind === 'live') { const voice = await liveFor(target); voice.noteOn(pitch, velocity); return () => voice.noteOff(pitch); }
      if (target) {
        const audition = auditionFor(target), key = { heldMs: 4000, startedAt: performance.now(), live: true };
        const id = audition.trigger({ pitch, velocity, length: ppqOf(null) }, key);
        return () => audition.release(id);
      }
    }
    // nothing else to play (or the own sound was asked for): the dock plays an instrument itself
    return ownSound.play(pitch, velocity);
  }
  // the key itself goes up: the sound can go on under a pedal or Hold
  const lift = (key, voice) => { if (voice.up) return; voice.up = true; said('off', voice.pitch, 0, channelOf(key), voice.channel === DRUM_CHANNEL); };
  const release = (key) => {
    const voice = voices.get(key);
    if (!voice) return;
    voices.delete(key);
    lift(key, voice);
    voice.released = true;
    if (!voice.silent) tell('off', voice.pitch, 0, voice.channel);
    voice.stop?.();   // a note that is still starting is ended by the one that starts it
  };
  const channelOf = (key) => Math.floor(key / 128);
  const sustained = (channel) => settings.hold || pedals.has(channel);
  const letGo = () => { for (const key of [...voices.keys()]) if (!down.has(key) && !sustained(channelOf(key))) release(key); };
  // a pad is a hit: the pedal, Hold, the transposing and the scale are for the keys
  function hit(key, pitch, velocity) {
    const receiver = windowPlayed(), voice = { pitch, channel: DRUM_CHANNEL, stop: null, released: false };
    down.add(key);
    voices.set(key, voice);
    tell('on', pitch, velocity, DRUM_CHANNEL); said('on', pitch, velocity, DRUM_CHANNEL, true);
    if (receiver?.drumOn) { receiver.drumOn(pitch, velocity); voice.stop = () => receiver.drumOff?.(pitch); }
    else { drums.hit(pitch, velocity); voice.stop = () => drums.off(pitch); }
  }
  return {
    settings,
    sound,
    /** Listens to what is played; returns the way to stop. */
    tap(listener) { taps.add(listener); return () => taps.delete(listener); },
    /** Listens to every message as it was played ({ kind, number, value, channel, drums }, as live-take.mjs reads them); returns the way to stop. */
    messages(listener) { heard.add(listener); return () => heard.delete(listener); },
    /** A key goes down. `channel` is the MIDI channel, 0 for the keys on the screen; channel 10 plays the drums. */
    async on(played, velocity, channel = 0) {
      const key = channel * 128 + played;
      if (voices.has(key)) release(key);
      if (isDrums(channel)) { hit(key, played, velocity); return; }
      let pitch = Math.max(0, Math.min(127, played + settings.transpose));
      if (settings.lock && settings.scale) pitch = snapToScale(pitch, settings.scale);
      down.add(key);
      const voice = { pitch, channel: channel === DRUM_CHANNEL ? 0 : channel, stop: null, released: false };   // pads that follow the block are keys
      voices.set(key, voice);
      tell('on', pitch, velocity, voice.channel); said('on', pitch, velocity, channel);
      const stop = await sound(pitch, velocity);
      if (!stop) {   // no sound, but the key is still down: a take hears it go up (release)
        if (!voice.released) { voice.silent = true; tell('off', pitch, 0, voice.channel); }
        return;
      }
      voice.stop = stop;
      if (voice.released) stop();   // the key was let go before the sound had started
    },
    off(played, channel = 0) {
      const key = channel * 128 + played;
      down.delete(key);
      if (isDrums(channel) || !sustained(channel)) release(key);
      else if (!settings.hold && voices.has(key)) lift(key, voices.get(key));
    },
    /** Hold: the notes keep sounding after the key is let go, until Hold is switched off. */
    setHold(on) { settings.hold = on; if (!on) letGo(); },
    /** The sustain pedal: like Hold, but it follows the pedal of its own channel. */
    setPedal(on, channel = 0) { said('control', 64, on ? 127 : 0, channel); if (on) pedals.add(channel); else { pedals.delete(channel); letGo(); } },
    /** The pitch wheel, -1 to 1: it bends everything that is played live, as many semitones as the range says. */
    bend(value, channel = 0) {
      const semitones = value * settings.bendRange;
      tell('bend', 0, semitones); said('bend', 0, Math.max(0, Math.min(16383, Math.round((value + 1) * 8192))), channel);
      liveExpression().bend(semitones);
      activeReceiver()?.bend?.(semitones);
    },
    /** The modulation strip and the pressure on the keys, 0 to 127: a vibrato on everything that is played live. */
    modulate(value, channel = 0) {
      said('control', 1, value, channel);
      liveExpression().modulate(value); windowPlayed()?.hear?.({ kind: 'control', number: 1, value });
    },
    /** `played` is the key that is pressed, or -1 for all of them. */
    press(played, value, channel = 0) {
      const voice = voices.get(channel * 128 + played), pad = isDrums(channel), pitch = voice?.pitch ?? played;
      said(played < 0 ? 'channel-pressure' : 'pressure', Math.max(0, pitch), value, channel, pad);
      windowPlayed()?.hear?.({ kind: played < 0 ? 'channel-pressure' : 'pressure', number: Math.max(0, pitch), value, drums: pad });
      if (pad) { if (played >= 0) drums.press(played, value); return; }
      liveExpression().press(value);
    },
    /** Any other controller: nothing sounds by it here, a take keeps it. */
    control(number, value, channel = 0) { said('control', number, value, channel); windowPlayed()?.hear?.({ kind: 'control', number, value }); },
    /** What the pads play: the name of a drums block, or null for the General MIDI kit. */
    drumsName: () => drums.name(),
    warmDrums() { if (!settings.padsFollow) drums.warm(); },
    /** True when a note goes to the dock's own sound (nothing is open or selected to play, or it was asked for). */
    usesOwnSound() { return settings.plays === 'own' || (!activeReceiver() && !keysTarget()); },
    /** Renders the notes of the keys on the screen ahead for the clip that is played, so that they sound with the real instrument and not the rough sketch voice. */
    warm(first, last) {
      const target = settings.plays === 'own' || activeReceiver() ? null : keysTarget();
      if (target?.kind === 'clip') auditionFor(target).warm([], last, first);
    },
    setScale(set, lock) { settings.scale = set; settings.lock = Boolean(lock && set); },
    allOff() {
      down.clear(); pedals.clear();
      for (const key of [...voices.keys()]) release(key);
      physical?.allOff(); drums.allOff();
      for (const voice of liveVoices.values()) voice.allOff();
    },
  };
}

export const player = createPlayer();
// a note, the pedal, the wheel, the modulation strip and the pressure of the MIDI input are played like those of the keyboard
onMidiNote((type, pitch, value, channel) => {
  if (type === 'on') player.on(pitch, value, channel);
  else if (type === 'off') player.off(pitch, channel);
  else if (type === 'sustain') player.setPedal(value >= 64, channel);
  else if (type === 'pressure') player.press(pitch, value, channel);
  else if (channel === DRUM_CHANNEL && !player.settings.padsFollow) return;   // a pad has no wheel
  else if (type === 'bend') player.bend(value, channel);   // (the value of the wheel travels in the third place)
  else if (type === 'modulation') player.modulate(value, channel);
  else if (type === 'control') player.control(pitch, value, channel);
});
// the effects behind the chosen block are made ahead, so its first note sounds through them
const readyChain = () => { if (midiActive() && player.settings.plays !== 'own') { const target = keysTarget(); if (target) liveDestination(liveAudioContext(), target.node?.id ?? target.choose); } };
subscribeSelection(readyChain);
onMidiState(readyChain);
onMidiState((on, names) => { if (on && names.length) player.warmDrums(); });
