// What a button of a MIDI controller can do besides turning a knob, and what the play buttons of a keyboard do: Play, Stop, Record, the click and the choice of a block. One place for MIDI learn,
// MIDI start and stop, and the Launchkey (M25, LK7 and LK8). @ample:midi-learn
import { S, flat, notify, notifySelection, select, subscribeSelection } from './store.js';
import { player, songInstruments } from './keys-play.js';
import { ownSound } from './keys-sound.js';
import { GM_PROGRAMS } from '../lib/gm-programs.mjs';
import { backTo, nextOf, nextProgram } from '../lib/launchkey-sounds.mjs';
import { playerState, seekFraction } from './player.js';
import { onMidiTransport } from './midi-hub.js';
import { toggleLiveMetronome, toggleRecord } from './live-adapter.js';

export const COMMAND_NAMES = { play: 'Play', stop: 'Stop', record: 'Record', metronome: 'Metronome', previousBlock: 'Previous block', nextBlock: 'Next block' };
/** An action in words; one that the browser cannot do says so. */
export const actionName = (command) => COMMAND_NAMES[command] ?? (command === 'pluginKeys' ? 'Plugins on the keys (Studio only)' : `${command} (unknown action)`);
const button = (id) => document.getElementById(id);

let lastPlayed = null;   // the instrument of the song that was chosen last
subscribeSelection(() => { const now = songInstruments().find((one) => one.current); if (now) lastPlayed = now.id; });
const chosen = () => flat().nodes.some((node) => node.id === S.sel);
/** Whether the buttons go through the own sounds: nothing is chosen, or the dock always plays its own sound. */
const goesOwn = () => player.settings.plays === 'own' || (!chosen() && player.usesOwnSound());
const useBlock = (blocks, id) => { select(id); notifySelection(); notify(); return blocks.find((one) => one.id === id).title; };
/** Chooses the instrument of the song before or after the one the keys play; past the last one comes the first. Gives its name, or null without one. */
export function nextInstrument(step) {
  const blocks = songInstruments(), ids = blocks.map((one) => one.id);
  if (!blocks.length) return null;
  return useBlock(blocks, nextOf(ids, blocks.find((one) => one.current)?.id ?? (ids.includes(S.sel) ? S.sel : lastPlayed), step));
}
/** The buttons left of the pads: with the own sound the General MIDI sound before or after the one of now, as the list of the dock; else the instrument. Gives the name, or null. */
export function chooseBlock(step) {
  if (!goesOwn()) return nextInstrument(step);
  const program = nextProgram(ownSound.state.program, step);
  ownSound.set({ program }); notifySelection();
  return GM_PROGRAMS[program];
}
/** What the keys play, with its place in the list that chooseBlock goes through; null without one. from: the name of the song. */
export function chosenSound(from) {
  if (goesOwn()) return { name: GM_PROGRAMS[ownSound.state.program], from: 'General MIDI', list: 'GM', place: ownSound.state.program + 1, count: GM_PROGRAMS.length };
  const blocks = songInstruments(), at = blocks.findIndex((one) => one.current);
  return at < 0 ? null : { name: blocks[at].title, from: from ?? '', list: 'Song', place: at + 1, count: blocks.length };
}
/** Whether the keys play their own sound; null without an instrument in the song. */
export const playsOwn = () => (songInstruments().length ? goesOwn() : null);
/** From the own sound to the instrument that was played last, or the other way. Gives the name of what the keys play now. */
export function swapSound() {
  const blocks = songInstruments();
  if (!blocks.length) return null;
  if (goesOwn()) { player.settings.plays = 'auto'; return useBlock(blocks, backTo(blocks.map((one) => one.id), lastPlayed)); }
  select(null); notifySelection(); notify();
  return GM_PROGRAMS[ownSound.state.program];
}

let recording = false;
/** The transport of the page. */
export const transport = {
  playing: () => playerState().playing,
  recording: () => recording,
  tempo: () => Number(S.doc?.project?.tempo) || 120,
  position: () => (playerState().time * transport.tempo()) / 60,
  play() { if (!playerState().playing) button('btn-preview')?.click(); },   // the Play button: it also builds what is out of date
  stop() { button('btn-stop')?.click(); },
  record() { void toggleRecord(); },
  seek(beats) { const { duration } = playerState(); if (duration > 0) seekFraction((beats * 60) / transport.tempo() / duration); },
};
/** The dock tells when a take is recorded, for the light of a Record button. */
export const setRecording = (on) => { recording = on; };
let review = null;
/** The dock gives the review of its take ({ open, bars, playing, toggle() -> false when there is nothing to hear }), or null: Play of a Launchkey then plays the take and not the song. */
export const setTakeReview = (one) => { review = one; };
export const takeReview = () => (review?.open ? review : null);
let counting = 0;
/** The beats of the count-in that runs, or 0: the display of a device counts them down. */
export const setCountIn = (beats) => { counting = beats; };
export const countInNow = () => counting;

const COMMANDS = {
  play: () => transport.play(),
  stop: () => transport.stop(),
  record: () => transport.record(),
  metronome: () => { toggleLiveMetronome(true); },
  previousBlock: () => nextInstrument(-1),   // a mapped action says block: it never goes through the own sounds
  nextBlock: () => nextInstrument(1),
};
export const runCommand = (name) => COMMANDS[name]?.();

let mayPlay = () => true;
/** Says whether start and stop of a port work the page (midi-devices.js: its choice "Play and stop buttons" is in the rules of the port). */
export const setMayPlay = (rule) => { mayPlay = rule; };
const TRANSPORT_STORE = 'ample.midi.transport';
/** Whether MIDI start and stop worked the page before the choice was one per device: the first value of each device. */
export const midiTransportOn = () => { try { return localStorage.getItem(TRANSPORT_STORE) !== '0'; } catch { return true; } };
export const setMidiTransportOn = (on) => { try { localStorage.setItem(TRANSPORT_STORE, on ? '1' : '0'); } catch { /* storage can be blocked */ } };
/** Lets the play buttons of a MIDI keyboard work the page: start and continue play, stop stops. */
export function initMidiTransport() {
  onMidiTransport((kind, port) => {
    if (!mayPlay(port)) return;   // another device leads the tempo
    if (kind === 'stop') { if (transport.playing()) transport.stop(); }   // (Stop of the page also ends a build)
    else transport.play();
  });
}
