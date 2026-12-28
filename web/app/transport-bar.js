// The one transport bar of the page (issues 62, 81): play, stop, record, pattern or song, the position, the tempo, the meter, the metronome and repeat. It plays nothing itself: every player says
// what it can (registerPlayer) and the one whose view is in front gets Play and Stop, as keys-router.js does for the notes. The functions that keymap.js calls are at the end; their names are in
// plan/nectar/CONTRACTS.md. The bar is for everybody; where the views hide their own Play buttons (one Play on the screen) is the choice transport.modes.
import { S, flat, subscribe } from './store.js';
import { $, el, showMenu, toast } from './ui.js';
import { behaviour, onBehaviour } from './workflow.js';
import { onPlayer, playerState, setLoop } from './player.js';
import { songBarNow } from './play-fx.js';
import { V } from './views.js';
import { tempoBox } from './tempo-box.js';
import { clickDb, initSongClick, onClick, setClickDb } from './song-click.js';
import { onStartBar, setStartBar, startBar } from './start-place.js';
import { releaseCurves } from './knob-tape.js';
import { chooseWay, wayToPlay } from './play-way.js';
import { countInOn, metronomeOn, onLive, recordState, toggleLiveCountIn, toggleLiveMetronome, toggleRecord } from './live-adapter.js';
import { SongPlaces } from '../lib/song-places.mjs';
import { afterStop, barText, timeText } from '../lib/transport-place.mjs';

const players = new Map();
/**
 * Says how something plays. { id, front(): whether its view is in front, play(), stop(), playing(), busy?(): it is being made, bar?(): the place that sounds or null, mode?(): 'pattern' | 'song',
 * setMode?(mode), whyNoPattern?(): the reason pattern cannot be chosen, or null }. The song is the player with the id 'song'. Gives back what takes it out.
 */
export function registerPlayer(player) { players.set(player.id, player); paint(); return () => { if (players.get(player.id) === player) players.delete(player.id); paint(); }; }
const song = () => players.get('song');
/** The player that Play and Stop work on: the view in front, else the song. */
export const frontPlayer = () => [...players.values()].reverse().find((p) => p.id !== 'song' && p.front()) ?? song();
/** Whether something other than the song sounds or is being made: a pattern that goes round, the sequencer. Stop ends that too. */
export const othersPlay = () => [...players.values()].some((p) => p.id !== 'song' && (p.playing() || Boolean(p.busy?.())));
const sounding = () => [...players.values()].find((p) => p.playing() || p.busy?.());

const MODE = 'ample.sq.playMode';   // the sequencer kept its choice here before there was a bar
// the sequencer that is open plays the pattern it shows; else pattern-player.js plays that of a block of the song (a Beat has no sequencer)
const patternPlayer = () => { const able = [...players.values()].filter((p) => p.setMode); return able.find((p) => p.front()) ?? able.find((p) => p.id === 'pattern') ?? able[0]; };
/** 'pattern' or 'song'. */
export function playMode() { try { return patternPlayer()?.mode() ?? (localStorage.getItem(MODE) === 'pattern' ? 'pattern' : 'song'); } catch { return 'song'; } }
/** Why there is no pattern to play, or null. */
export const noPatternReason = () => (patternPlayer() ? patternPlayer().whyNoPattern?.() ?? null : 'There is no pattern in this song: add drums or a sequencer.');

async function setMode(mode) {
  const why = mode === 'pattern' ? noPatternReason() : null;
  if (why) { toast(why); return false; }
  if (playMode() === mode) { paint(); return true; }
  const sounds = players.get('song')?.playing() || patternPlayer()?.playing();
  if (sounds) await stopAll();
  for (const player of players.values()) if (player.setMode && player.mode() !== mode) player.setMode(mode);
  try { localStorage.setItem(MODE, mode); } catch { /* storage may be blocked */ }
  paint();
  if (sounds) await playPause();   // music that plays follows the switch
  return true;
}
// what Play works on: a pattern when that is chosen, else the view in front
const target = () => (playMode() === 'pattern' && patternPlayer() ? patternPlayer() : frontPlayer());

/** Plays from the start place, pauses what plays, or goes on: the button Play and Space do this in every view. */
export async function playPause() {
  // a build that runs is left alone: Stop ends it, Play does not. What a player itself still makes ready to play is ended, as its own button did
  const now = [...players.values()].find((p) => p.playing()) ?? [...players.values()].find((p) => p.id !== 'song' && p.busy?.());
  if (now) { if (now.pause) now.pause(); else await stopAll(); return; }
  releaseCurves();
  try { await target()?.play(); } catch (error) { if (!error?.toasted) toast(error.message || String(error)); }
}
/** Stops everything; standing still it goes back to bar 1. Space, Stop and the button of every view do the same. */
export async function stopAll() {
  const playing = Boolean(sounding());
  releaseCurves();
  if (!playing) setStartBar(afterStop(false, startBar()));
  for (const player of players.values()) if (player.playing() || player.busy?.()) await player.stop();
  if (!playing) await song()?.stop();   // a preview of something else that the song player does not know
  paint();
}
/** A click on a ruler: while the song plays it jumps, else it is where the next Play starts. seek(bar) is what the view does to jump. */
export function placeClicked(bar, seek) {
  if (playerState().playing) { releaseCurves(); seek(bar); return; }
  setStartBar(bar);
}

// ------------------------------------------------------------------------------------------------ the bar
let ui = null, seconds = false;
const icon = (d, fill = 'currentColor') => `<svg class="glyph" viewBox="0 0 24 24" fill="${fill}" aria-hidden="true">${d}</svg>`;

export function initTransportBar() {
  const header = document.querySelector('header'), preview = document.querySelector('.transport-combo'), stopButton = $('#btn-stop');
  if (!header || !preview || !stopButton || ui) return;
  const button = (id, label, title, onclick, kids = []) => el('button', { type: 'button', id, 'aria-label': label, title, onclick }, kids);
  const record = button('tb-record', 'Record', 'Record what you play (R)', () => armRecord()); record.innerHTML = icon('<circle cx="12" cy="12" r="7"/>');
  record.oncontextmenu = (event) => { event.preventDefault(); recordMenu(event.clientX, event.clientY); };
  const pat = button('tb-pattern', 'Pattern', '', () => setMode('pattern')), all = button('tb-song', 'Song', 'Play the whole song', () => setMode('song'));
  pat.textContent = 'Pattern'; all.textContent = 'Song';
  const mode = el('span', { className: 'tb-mode', role: 'group', 'aria-label': 'What Play plays' }, [pat, all]);
  const place = button('tb-place', 'Position', 'The place that plays: bar, beat, hundredths. Click for minutes and seconds', () => { seconds = !seconds; paint(); });
  // what sounds is the preview of the browser and not the build: said here for as long as it plays
  const previewNote = el('span', { id: 'tb-preview', className: 'tb-preview', role: 'status', hidden: true });
  const tempo = tempoBox();
  const meter = el('span', { id: 'tb-meter', className: 'tb-meter', title: 'The meter of the song' });
  const click = button('tb-click', 'Metronome', 'Metronome (Ctrl+M). The clicks are not exported', () => toggleMetronome()); click.textContent = 'Click';
  click.oncontextmenu = (event) => { event.preventDefault(); clickMenu(event.clientX, event.clientY); };
  const repeat = button('tb-repeat', 'Repeat', 'Start again at the end', () => { setLoop(!playerState().loop);
    import('./ai.js').then((m) => m.setPreviewLoop?.(playerState().loop)); }); repeat.innerHTML = icon('<path d="M7 7h10v3l4-4-4-4v3H5v6h2zM17 17H7v-3l-4 4 4 4v-3h12v-6h-2z"/>');
  const more = button('tb-more', 'More of the transport', 'More transport options', (event) => {
    event.stopPropagation();   // a click that reaches the page closes the menu
    const r = (more.offsetParent ? more : document.querySelector('#btn-more') ?? more).getBoundingClientRect();   // on a phone it is a line of the menu of the header
    showMenu(r.left, r.bottom, moreItems(), { plan: 'plain' }); }); more.textContent = '…';
  const bar = el('span', { id: 'transport-bar', className: 'transport-bar', role: 'group', 'aria-label': 'Transport' });
  preview.before(bar);
  bar.append(preview, stopButton, record, mode, previewNote, place, tempo.box, tempo.tap, meter, click, repeat, more);   // Play and Stop keep their ids: the same buttons, in one place
  ui = { bar, note: previewNote, record, pat, all, place, tempo, meter, click, repeat };
  document.body.classList.add('has-transport');
  initSongClick(() => { const player = patternPlayer(); return player?.playing() ? player.bar?.() ?? null : null; });   // a pattern that loops has the clicks too
  followRecord();
  onPlayer(paintPlace); subscribe(paint); onStartBar(paint); onClick(paint); onBehaviour(paint);
  paint();
}

// the record button shows what the take does: live-adapter.js says it (off, armed, recording)
function followRecord() {
  if (!ui) return;
  const show = () => {
    const state = recordState();
    ui.record.dataset.state = state;
    ui.record.classList.toggle('on', state === 'recording'); ui.record.classList.toggle('armed', state === 'armed');
    ui.record.setAttribute('aria-pressed', String(state !== 'off'));
    ui.record.setAttribute('aria-label', state === 'recording' ? 'Stop recording' : state === 'armed' ? 'Record: waits for the first note' : 'Record');
    ui.record.title = state === 'recording' ? 'Stop recording (R)' : state === 'armed' ? 'Waits for Play or the first note. Click to cancel (R)' : 'Record what you play (R)';
  };
  onLive(() => { show(); paint(); }); show();
}

/** The place that sounds, or the place where the next Play starts. */
const placeNow = () => sounding()?.bar?.() ?? (playerState().playing ? songBarNow() : null) ?? null;
function paintPlace() {
  if (!ui) return;
  const places = new SongPlaces(S.doc?.project), now = placeNow(), at = now ?? startBar();
  const text = seconds ? timeText(places.secondsAt(at)) : barText(places, at);
  if (ui.place.textContent !== text) ui.place.textContent = text;
  const state = playerState(), previews = Boolean(state.playing && state.songPreview);
  if (ui.note.hidden === previews) {
    ui.note.hidden = !previews;
    ui.note.textContent = previews ? 'Preview' : '';
    ui.note.title = previews ? 'This is a preview made by the browser. The export can sound different. Build the song to hear how it will sound.' : '';
  }
  ui.tempo.at(now);
  const [top, bottom] = places.meterAt(Math.floor(at)), written = `${top}/${bottom}`;
  if (ui.meter.textContent !== written) ui.meter.textContent = written;
}
function paint() {
  if (!ui) return;
  const why = noPatternReason(), mode = why ? 'song' : playMode();
  const press = (button, on) => { button.classList.toggle('on', on); button.setAttribute('aria-pressed', String(on)); };
  press(ui.pat, mode === 'pattern'); press(ui.all, mode === 'song');
  ui.pat.setAttribute('aria-disabled', String(Boolean(why))); ui.pat.title = why ?? 'Play only the pattern (L)';
  press(ui.click, metronomeOn()); press(ui.repeat, Boolean(playerState().loop));
  ui.bar.dataset.modes = behaviour('transport.modes');
  document.body.dataset.knobWheel = behaviour('knob.wheel');   // nectar-4.css lights a knob that the wheel turns without a click
  document.body.dataset.transport = behaviour('transport.modes');   // nectar-4.css hides the Play buttons of the views where one bar plays everything
  paintPlace();
}
const moreItems = () => [
  { label: 'Tap the tempo', fn: () => ui.tempo.tap.click(), disabled: ui.tempo.tap.disabled }, { label: playerState().loop ? '✓ Repeat' : 'Repeat',
    fn: () => ui.repeat.click() }, '-', ...wayItems(), '-', ...clickItems(),
];
const wayItems = () => [['live', 'Live: plays without a build, as far as the browser can'], ['exact', 'Exact: builds the song first and sounds like the export']]
  .map(([way, label]) => ({ label: `${wayToPlay() === way ? '✓ ' : ''}${label}`, fn: () => chooseWay(way) }));
const clickItems = () => [
  { label: `${metronomeOn() ? '✓ ' : ''}Metronome`, hint: 'Ctrl+M', fn: toggleMetronome }, countInItem(),
  '-', { head: `Click level: ${clickDb()} dB` }, ...[-24, -18, -12, -6].map((db) => ({ label: `${clickDb() === db ? '✓ ' : ''}${db} dB`, fn: () => setClickDb(db) })),
];
const countInItem = () => ({ label: `${countInOn() ? '✓ ' : ''}Count in before recording`, hint: 'Ctrl+P', fn: toggleCountIn });
const clickMenu = (x, y) => showMenu(x, y, clickItems(), { plan: 'plain' });
const recordMenu = (x, y) => showMenu(x, y, [
  { label: 'Record', hint: 'R', fn: armRecord }, countInItem(), '-',
  { label: 'Record a microphone…', fn: () => import('./recorder.js').then((m) => m.openRecorder()) },
], { plan: 'plain' });

// ------------------------------------------------------------------------------------------------ the commands (keymap.js)
/** Switches between the pattern and the whole song. */
export function togglePatternSong() {
  const next = playMode() === 'pattern' ? 'song' : 'pattern';
  setMode(next).then((done) => { if (done && V.mode !== 'seq') toast(`Play mode: ${next}`); }, (error) => toast(error.message || String(error)));
}
/** Record: the take of the keyboard (live-adapter.js says how). A microphone is recorded from the menu of the button. */
export async function armRecord() { await toggleRecord(); }
/** The metronome of a song that plays and of a take. */
export function toggleMetronome() { toggleLiveMetronome(); paint(); }
/** The bars that are counted before a take. */
export function toggleCountIn() { toggleLiveCountIn(); paint(); }
