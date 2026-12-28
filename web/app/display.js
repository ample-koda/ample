// The displays of the page (M25, LK8): what is shown on the display of a device and in the simulator comes from one source (web/lib/display-center.mjs), with the choices of the person. Nothing
// is read or drawn while neither is there. The device itself is in launchkey.js, the window of the simulator in display-simulator.js. @ample:device-display
import { S, flat } from './store.js';
import { api } from './api.js';
import { playerState } from './player.js';
import { countInNow, transport } from './midi-commands.js';
import { padSet } from './performance-view.js';
import { barBeats } from '../lib/meter.mjs';
import { createDisplayCenter } from '../lib/display-center.mjs';
import { createSplashChooser, knownSplash } from '../lib/splash-chooser.mjs';
import { isReadable } from '../lib/pixel-font.mjs';
import { runFramePump } from '../lib/frame-pump.mjs';
import { SCREENS, choiceFor, withChoice } from '../lib/launchkey-profiles.mjs';

const STORE = 'ample.display', POLL_MS = 50, MOST_CHOICES = 64;
const read = () => { try { return JSON.parse(localStorage.getItem(STORE) || '{}') ?? {}; } catch { return {}; } };
const whole = (value, low, high, without) => (Number.isFinite(value) ? Math.max(low, Math.min(high, Math.round(value))) : without);

const saved = read(), before = saved.simulator ?? {};
const settings = {
  mode: ['graphics', 'text', 'mixed'].includes(saved.mode) ? saved.mode : 'graphics',
  onDevice: saved.onDevice !== false,
  scrollText: saved.scrollText !== false,
  splash: knownSplash(saved.splash), easterEggs: saved.easterEggs !== false,
  starts: whole(saved.starts, 0, 2 ** 31 - 1, 0), lastSplash: String(saved.lastSplash ?? ''), lastNight: String(saved.lastNight ?? ''),
  profiles: Object.fromEntries(Object.entries(saved.profiles ?? {}).filter(([port, id]) => port.length <= 200 && typeof id === 'string').slice(0, MOST_CHOICES)),
  simulator: {
    open: before.open === true, step: whole(before.step, 2, 10, 3), profile: SCREENS.some((s) => s.id === before.profile) ? before.profile : 'follow',
    left: whole(before.left, -10_000, 10_000, null), top: whole(before.top, -10_000, 10_000, null),
  },
};
const listeners = new Set();
const tell = () => { for (const listener of [...listeners]) listener(); };
const keep = () => { try { localStorage.setItem(STORE, JSON.stringify(settings)); } catch { /* storage can be blocked */ } };

/** The chosen block, as the screens and the encoders name it. */
export const chosenBlock = () => { const node = flat().nodes.find((n) => n.id === S.sel); return node ? [node.title, node.id].find(isReadable) ?? node.tpl : null; };

let version = '';
/** The version of AMPLE for the logo, without what a build adds after "+"; asked once, empty while it is not known. */
export const ampleVersion = async () => {
  if (!version) { try { version = String((await api.get('/api/about')).version ?? '').split('+')[0].slice(0, 24); } catch { /* the logo goes without it */ } }
  return version;
};

/** The song that is shown, by its file, and the own sound of the keys while they play it (keys-dock.js says it). */
export const songName = () => { const name = String(S.path ?? '').split('/').pop().replace(/\.[^.]+$/, ''); return isReadable(name) ? name : null; };
let ownSoundOf = () => null;
export const setOwnSound = (rule) => { ownSoundOf = rule; };
export const soundName = () => { const name = chosenBlock() === null ? ownSoundOf() : null; return name && isReadable(name) ? name : null; };

let clips = null;   // of the last question: isPlaying belongs to it
const feed = {
  block: chosenBlock,
  song: songName,
  sound: soundName,
  beatsPerBar: barBeats,
  tempo: () => transport.tempo(),
  beat: () => transport.position(),
  playing: () => transport.playing(),
  recording: () => transport.recording(),
  countIn: countInNow,
  level() { const state = playerState(); return state.playing ? [state.leftPeak, state.rightPeak] : [0, 0]; },   // what the meters show
  waiting() {
    clips = padSet();
    const scene = clips?.scenes.find((s) => s.state === 'queued');
    if (scene) return { id: `scene\n${scene.id}`, name: scene.name, lane: '' };
    for (const lane of clips?.lanes ?? []) for (const clip of lane.clips) if (clip.state === 'queued') return { id: `${lane.name}\n${clip.id}`, name: clip.id, lane: lane.name };
    return null;
  },
  // a scene has no state of its own while it plays: it did when it no longer waits
  isPlaying: (id) => id.startsWith('scene\n') || (clips?.lanes ?? []).some((lane) => lane.clips.some((clip) => `${lane.name}\n${clip.id}` === id && clip.state === 'playing')),
};

let timer = 0;
/** The source of all screens. */
export const center = createDisplayCenter({
  feed, now: () => performance.now(), run: runFramePump,
  changed() {
    if (center.active && !timer) timer = setInterval(center.poll, POLL_MS);
    else if (!center.active) { clearInterval(timer); timer = 0; }
    tell();
  },
});
center.mode = settings.mode; center.onDevice = settings.onDevice; center.director.scrolls = settings.scrollText;
const chooser = createSplashChooser({ settings, clock: () => new Date(), random: (n) => Math.floor(Math.random() * n) });
chooser.countStart(); keep();
center.director.eggs = settings.easterEggs;
center.director.splashes = (arrives, busy) => { const next = chooser.next(arrives, busy); keep(); return next; };

/** The choices, for the panel of a device and for the simulator. */
export const display = {
  get mode() { return center.mode; },
  setMode(mode) { settings.mode = mode; keep(); if (center.mode === mode) tell(); else center.mode = mode; },
  get onDevice() { return center.onDevice; },
  setOnDevice(on) { settings.onDevice = on; keep(); center.onDevice = on; },
  /** Whether a text that is too wide for its place moves; else it ends in three dots. */
  get scrollText() { return settings.scrollText; },
  setScrollText(on) { settings.scrollText = on; center.director.scrolls = on; keep(); tell(); },
  /** The profile chosen for each port, by its name. */
  get profiles() { return settings.profiles; },
  profileOf: (port) => choiceFor(settings.profiles, port),
  chooseProfile(port, id) { settings.profiles = withChoice(settings.profiles, port, id); keep(); tell(); },
  /** Where the simulator is and what it shows. */
  get simulator() { return settings.simulator; },
  setSimulator(patch) { Object.assign(settings.simulator, patch); keep(); tell(); },
  /** What the simulator is: the chosen profile, the device that is connected, or the first one. */
  screen: () => SCREENS.find((s) => s.id === settings.simulator.profile) ?? center.device ?? SCREENS[0],
  /** Shows a splash: a look, also an easter egg, or without one the chosen one. */
  splash(look = null) {
    ampleVersion();
    const asked = look ? { look, count: look === 'hundredth' ? 100 : 0 } : null;
    center.director.splash(version ? `Version ${version}` : '', center.device ? 'Connected' : '', (center.device ?? display.screen()).name, { asked });
  },
  /** Which splash the display shows: an id of SPLASHES, or RANDOM (splash-chooser.mjs). */
  get splashChoice() { return settings.splash; },
  setSplashChoice(id) { settings.splash = knownSplash(id); keep(); tell(); },
  /** Whether an easter egg can take the place of the splash. */
  get easterEggs() { return settings.easterEggs; },
  setEasterEggs(on) { settings.easterEggs = on; center.director.eggs = on; keep(); tell(); },
  onChange(listener) { listeners.add(listener); return () => listeners.delete(listener); },
  /** Whether the timer runs: only while there is a screen. */
  get runs() { return timer !== 0; },
};
