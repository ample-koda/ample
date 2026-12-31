// The arrangement: lanes generated from the blocks, bars from their parts, a transport with the waveform of the
// built song, and preview of a bar range. @ample:arrangement @ample:preview-playback

import { movedClip, resizedClip, rulerStep } from '../lib/arrangement-keys.mjs';
import { primaryDrag } from '../lib/pointer-drag.mjs';
import { createPendingSteps } from '../lib/pending-steps.mjs';
import { $, activatable, ask, el, showMenu, toast } from './ui.js';
import { api } from './api.js';
import { blockColour, setBlockColour } from './block-colour.js';
import { familyColour } from '../lib/group-colours.mjs';
import { S, build, edit, flat, notify, readOnly, select, songEdits } from './store.js';
import { undoAction } from './new-sound.js';
import { markThing, wireOnce } from '../lib/view-menu.mjs';
import { barOfRuler, drawSections, markSection, sectionWiring } from './view-sections.js';
import { clipWish } from '../lib/part-editing.mjs';
import { sectionAt } from '../lib/view-sections.mjs';
import { sectionsOf } from './store.js';
import { seamSpans, seamText } from '../lib/seam-spans.mjs';
import { drawControl } from './control-lane.js';
import { masterTakeOf } from '../lib/transport-model.mjs';
import { drawWave, fitCanvas, addClipWave } from './wave-draw.js';
import { download, drawPeaks, onPlayer, peaksOf, play, playerState, seekFraction, setLoop, stop, toggle } from './player.js';
import { focusNode } from './canvas.js';
import { gotoSource } from './panels.js';
import { openRecorder } from './recorder.js';
import { openSoundCheck } from './soundcheck.js';
import { openAnalysis } from './analysis.js';
import { openDoctor } from './doctor.js';
import { openTranscription, renderTranscriptionPanel } from './transcription.js';
import { BarAxis, drawBarLines, labelledBars, peaksOnAxis } from '../lib/bar-axis.mjs';
import { pairsOf } from '../lib/wave-shape.mjs';
import { songPlaces } from './song-time.js';
import { tempoBox, tempoLane, updateTempoBox } from './tempo-lane.js';
import { onStartBar, startMark, startSeconds } from './start-place.js';
import { placeClicked } from './transport-bar.js';

let bw = 32;
let axis = new BarAxis(null, bw);   // the bars of the song on the screen, made again with every drawing
let partDrag = null;
const steps = createPendingSteps();   // quick or held arrow keys step from the value asked for last (bug 10)
const openTracks = new Set();
let labelsObserver = null;

const songBars = (nodes) => Math.max(16, ...nodes.flatMap((n) => n.parts.map((p) => p.at + p.length - 1)));
/** Whether a take is in the player and stays there: with another one on its way it is played again, which ends that one. */
const inPlayer = (take) => { const state = playerState(); return state.take === take && (!state.loading || state.loading === take); };
const masterTake = () => masterTakeOf(S.build.takes || {}, flat().nodes.map((n) => n.id), flat().nodes);

export const writeParts = (node, parts, trimBars) => edit([
  { type: 'setParts', block: node.id, parts: parts.map((p) => ({ at: p.at, length: p.length, name: p.name || '' })) },
  ...(trimBars ? [{ type: 'setParameter', block: node.id, name: 'bars', value: String(Math.max(...parts.map((p) => p.length))) }] : []),
]);

/**
 * Writes the clips of a block after some were moved, taken away or made shorter (clip.arrange): the clips that stay keep their sound, also when the first one changes.
 * Each part says which clip it is (`clip`, its place in node.parts). The message says what could not stay as it was.
 * A clip on another bar was moved and takes its notes along; `edge`: its left edge was dragged, which only hides or shows bars.
 * @param {{ said?: string, edge?: boolean }} [how] said: what the person did, for the message
 */
export async function writeClips(node, parts, trimBars, { said = '', edge = false } = {}) {
  if (!node.parts.length) return writeParts(node, parts, trimBars);
  const before = node.parts.map((p) => ({ at: p.at, length: Number(p.length) })), is = (a, b) => a?.at === b?.at && Number(a?.length) === Number(b?.length);
  const clips = parts.map((p) => clipWish(p, before, edge));
  const made = await songEdits(() => {
    // the clips that this edit leaves alone are where they were; the one it moves can have moved already (an arrow key that is held)
    const now = flat().nodes.find((n) => n.id === node.id)?.parts;
    return now?.length === before.length && parts.every((p) => !is(p, before[p.clip]) || is(now[p.clip], p)) ? [{ type: 'clip.arrange', block: node.id, clips }] : null;
  }, trimBars ? { first: [{ type: 'setParameter', block: node.id, name: 'bars', value: String(Math.max(...parts.map((p) => p.length))) }] } : {});
  const text = [said, made?.summary].filter(Boolean).join(' ');
  if (made && text) toast(text, undoAction());
  return !!made;
}

export async function commitParts(node, parts, originalLength, nextLength, edge = false) {
  const configuredBars = Number(node.params.bars);
  let trimBars = false;
  if (nextLength < originalLength && Number.isFinite(configuredBars) && configuredBars > nextLength) {
    const choice = await ask('Trim configured block scope?', `The clip is now ${nextLength} bars while ${node.title} is configured for ${configuredBars} bars.`, [
      { label: 'Cancel resize', value: 'cancel' }, { label: 'Keep block scope', value: 'keep' }, { label: 'Trim block scope', value: 'trim', primary: true },
    ]);
    if (choice === 'cancel' || choice === undefined) return false;
    trimBars = choice === 'trim';
  }
  return writeClips(node, parts, trimBars, { edge });
}

async function editPartTiming(node, parts, index) {
  const part = parts[index];
  const start = el('input', { type: 'number', min: 1, max: 256, value: part.at, 'aria-label': 'Start bar' });
  const length = el('input', { type: 'number', min: 1, max: 256, value: part.length, 'aria-label': 'Length in bars' });
  const result = await ask('Clip timing', `${node.title} · enter the exact bar position and length.`, [
    { label: 'Cancel', value: false }, { label: 'Apply timing', value: true, primary: true },
  ], [el('label', {}, [document.createTextNode('Start bar'), start]), el('label', {}, [document.createTextNode('Length in bars'), length])]);
  if (!result) return;
  const at = Number(start.value), bars = Number(length.value);
  if (!Number.isInteger(at) || !Number.isInteger(bars) || at < 1 || bars < 1 || at + bars > 257) { toast('Enter a valid range ending by bar 256.'); return; }
  const next = parts.map((p, i) => ({ ...p, clip: i, ...(i === index ? { at, length: bars } : {}) }));
  await commitParts(node, next, part.length, bars);
}

export async function previewSong(range) {
  const r = await build(null, range || null, range ? 'preview' : undefined);
  if (!r) return;
  const take = r.masterTakeId ?? r.MasterTakeId;
  const { offerPacks } = await import('./packs-card.js'), offer = () => offerPacks({ again: () => previewSong(range), play });
  if (!take) {
    if (!(await offer())) toast('There is nothing to play yet.');
    return;
  }
  try { await play(take, range ? 0 : startSeconds()); } catch (e) { if (!e.toasted) toast(e.message); }
  offer();   // a drum kit that is not here plays silence, so the song plays with a hole in it: said once, while it plays; offerPacks catches what can go wrong
}

/** A way into the beta Playlist from the Arrangement: whoever looks for track-level editing finds it here (issue 108). */
function playlistEntry() {
  const enabled = localStorage.getItem('ample.playlist.on') === '1';
  return el('button', {
    type: 'button',
    id: 'arr-playlist',
    'data-icon': '\u25A4',   // an icon on a phone, like the other arrangement tools (mobile.css)
    'aria-label': enabled ? 'Playlist' : 'Playlist (beta)',
    textContent: enabled ? 'Playlist' : 'Playlist (beta)',
    title: enabled ? 'Open the Playlist: the song as tracks with their effect chains' : 'Turn on the beta Playlist view: the song as tracks with their effect chains',
    onclick: async () => {
      if (!enabled) {
        try { localStorage.setItem('ample.playlist.on', '1'); } catch { /* storage may be blocked */ }
        document.querySelectorAll('[data-playlist-view-state]').forEach((item) => item.setAttribute('aria-checked', 'true'));
        (await import('./playlist.js')).setPlaylistEnabled(true);
      }

      document.querySelector('#btabs button[data-t="playlist"]')?.click();
    },
  });
}

// The places a person asks for in a take, counted per take: only the newest one of a take may still be sought in it.
const placesAsked = new Map();
const newPlace = (take) => { const place = (placesAsked.get(take) ?? 0) + 1; placesAsked.set(take, place); return place; };

/** Seeks at once: this is the newest place that was asked for in this take. */
const seekNow = (take, seek) => { newPlace(take); seek(); };

/**
 * Plays a take and then seeks in it, only when that play is the one that went through, the take is the one in the player and no newer place was
 * asked for meanwhile. A play that was overtaken or stopped resolves too: its seek would move whatever plays by then. And a play that starts late
 * would take the take back to where the press was, after the drag went on.
 */
function playThen(take, seek) {
  const mine = newPlace(take);
  return play(take).then((went) => { if (went && mine === placesAsked.get(take) && inPlayer(take)) seek(); }).catch((x) => { if (!x.toasted) toast(x.message); });
}

/** What has the keyboard focus inside the arrangement, as a key that still finds it after the arrangement is drawn again. */
function focusKeyOf(node) {
  if (node.matches?.('.bar[data-block]')) return `bar:${node.dataset.block}:${node.dataset.part}`;
  if (node.matches?.('.arr-slice-edge')) return `edge:${node.classList.contains('left') ? 'left' : 'right'}`;
  if (node.matches?.('.ruler')) return 'ruler';
  if (node.id) return `id:${node.id}`;
  return null;
}

function focusByKey(box, key) {
  const [kind, first, second] = key.split(':');
  const found = kind === 'bar' ? box.querySelector(`.bar[data-block="${CSS.escape(first)}"][data-part="${CSS.escape(second)}"]`)
    : kind === 'edge' ? box.querySelector(`.arr-slice-edge.${first}`)
      : kind === 'ruler' ? box.querySelector('.ruler')
        : box.querySelector(`#${CSS.escape(first)}`);
  found?.focus({ preventScroll: true });
}

const BAR_KEYS = 'Arrow keys move it, Shift with the arrows changes its length, Enter sets the exact timing, Ctrl+Enter opens its player.';
const barLabel = (title, kind, at, length) => `${title}${kind ? `, ${kind}` : ''}, bar ${at}, ${length} bars. ${BAR_KEYS}`;

/** Wider (positive) or narrower bars, in the steps of the buttons; the text for a display. */
export function zoomArrangement(steps) { bw = Math.max(16, Math.min(96, bw + 8 * steps)); renderArrangement(); return `${bw} px a bar`; }
export function renderArrangement() {
  lastTransport = null;   // the players are new elements
  const box = $('#b-arr');
  if (!box) return;
  wireOnce(box, ['sections', 'playlist-clip'], sectionWiring);   // the rulers and bands of the sections: right click, Shift+F10, the menu key and a long press
  const scrollBar = axis.barAt($('#arr')?.scrollLeft || 0);   // on the axis that was drawn
  const places = songPlaces();
  axis = new BarAxis(places, bw);
  const scrollTop = $('#arr')?.scrollTop || 0;
  // the arrangement is drawn again after every change: what had the keyboard focus (a clip that was just moved with the arrow keys) gets it back
  const focusKey = box.contains(document.activeElement) ? focusKeyOf(document.activeElement) : null;
  labelsObserver?.disconnect();
  box.innerHTML = '';
  const nodes = flat().nodes;
  const ctl = el('div', { className: 'row', id: 'arr-ctl' });
  ctl.append(el('button', { type: 'button', className: 'arr-info', textContent: 'i', title: 'The arrangement shows the same project as bars on a timeline, with seconds beneath. It is generated from the blocks; the source text remains authoritative. Drag over the ruler to select bars, then preview that range.', 'aria-label': 'About the arrangement' }));
  ctl.append(playlistEntry());
  ctl.append(el('button', { textContent: '-', title: 'Narrower bars', 'aria-label': 'Narrower bars', onclick: () => { bw = Math.max(16, bw - 8); renderArrangement(); } }),
    el('span', { id: 'arr-bw', textContent: `${bw} px/bar` }),
    el('button', { textContent: '+', title: 'Wider bars', 'aria-label': 'Wider bars', onclick: () => { bw = Math.min(96, bw + 8); renderArrangement(); } }));
  ctl.append(tempoBox());
  const clearRange = () => { S.range = null; renderArrangement(); notify(); };   // the header button of the range goes too (issue 104)
  // said aloud when the selected bars change (they can be chosen with the keyboard on the ruler)
  const status = el('span', { id: 'arr-range-status', className: 'sr-only', role: 'status', 'aria-live': 'polite' });
  ctl.append(status);
  if (S.range) {
    const last = S.range.firstBar + S.range.bars - 1;
    status.textContent = S.range.bars === 1 ? `Bar ${S.range.firstBar} selected` : `Bars ${S.range.firstBar} to ${last} selected`;
    ctl.append(el('button', { id: 'arr-preview', className: 'primary', textContent: `▶ preview bars ${S.range.firstBar}-${last}`, onclick: () => previewSong(S.range) }),
      el('button', { textContent: 'clear', 'aria-label': 'Clear the selected bars', onclick: clearRange }));
  }
  // the master slice: the part of the song that comes out of the master (the last master block of the song)
  const master = nodes.filter((n) => n.tpl === 'master').at(-1);
  const sliceOf = () => { const p = master?.params || {}, from = Number(p.slice_from) || 0, to = Number(p.slice_to) || 0; return from || to ? { from: from || 1, to: to || null } : null; };
  const writeSlice = (from, to) => edit([from === null ? { type: 'removeParameter', block: master.id, name: 'slice_from' } : { type: 'setParameter', block: master.id, name: 'slice_from', value: String(from) }, to === null ? { type: 'removeParameter', block: master.id, name: 'slice_to' } : { type: 'setParameter', block: master.id, name: 'slice_to', value: String(to) }]).then(() => notify());
  if (master && !readOnly()) {
    if (S.range) ctl.append(el('button', { id: 'arr-slice-set', 'data-icon': '✂', 'aria-label': 'Master slice = these bars', textContent: '✂ Master slice = these bars', title: 'Only these bars come out of the master: the song is cut to this part (drag over the ruler to choose bars first)', onclick: () => writeSlice(S.range.firstBar, S.range.firstBar + S.range.bars - 1) }));
    if (sliceOf()) ctl.append(el('button', { id: 'arr-slice-clear', 'data-icon': '✕', 'aria-label': 'Clear slice', textContent: '✕ Clear slice', title: 'The whole song comes out of the master again', onclick: () => writeSlice(null, null) }));
  }
  ctl.append(el('button', { 'data-icon': '✓', 'aria-label': 'Sound check', textContent: 'Sound check', title: 'What is wrong with the sound of the built song: silent, very quiet, clipping or unheard blocks, with a fix', onclick: () => openSoundCheck().catch((e) => toast(e.message)) }));
  ctl.append(el('button', {
    'data-icon': '∿', 'aria-label': 'Analyse', textContent: 'Analyse...',
    title: 'Key, tempo, loudness and spectrum of the built song or of one block', onclick: () => openAnalysis().catch((e) => toast(e.message)),
  }));
  ctl.append(el('button', {
    'data-icon': '✚', 'aria-label': 'Doctor', textContent: 'Doctor...',
    title: 'The health of this song and its project: errors, missing files, sound packs, storage and backup', onclick: () => openDoctor().catch((e) => toast(e.message)),
  }));
  ctl.append(el('button', {
    'data-icon': '●', 'aria-label': 'Record from the microphone', textContent: '● Record...',
    title: 'Record from the microphone, listen, then add the take to the project', onclick: () => openRecorder().catch((e) => toast(e.message)),
  }));
  ctl.append(el('button', { 'data-icon': '⇅', 'aria-label': 'Separate and transcribe audio', title: 'Separate and transcribe audio', textContent: 'Separate and transcribe audio...', onclick: () => openTranscription().catch((e) => toast(e.message)) }));
  box.append(ctl);
  const transcription = renderTranscriptionPanel();
  if (transcription) box.append(transcription);

  // transport
  const take = masterTake();
  const tr = el('div', { className: 'row', id: 'transport', style: 'flex-wrap:nowrap' });
  const playBtn = el('button', { id: 'tp-play', textContent: '▶', title: take ? 'Play the built song' : 'Build the song first', 'aria-label': 'Play the song', disabled: !take });
  playBtn.onclick = () => take && toggle(take).catch((e) => toast(e.message));
  const loop = el('input', { type: 'checkbox', id: 'tp-loop', style: 'width:auto', checked: playerState().loop });
  loop.onchange = () => setLoop(loop.checked);
  // the waveform is also the position slider of the built song: the arrow keys move by 2 seconds (Shift: 10), Home and End go to the ends
  const wave = el('div', { className: 'arr-wave', id: 'tp-wave', tabIndex: take ? 0 : -1, role: 'slider', 'aria-label': 'Position in the built song' });
  for (const [name, value] of [['aria-valuemin', '0'], ['aria-valuemax', '100'], ['aria-valuenow', '0'], ['aria-valuetext', 'Not playing']]) wave.setAttribute(name, value);
  if (!take) wave.setAttribute('aria-disabled', 'true');
  wave.dataset.firstBar = '1';
  // the song as FL shows it: the waveform dim, the part already played bright (a copy clipped at the play position), and a handle to scrub with
  const cvs = el('canvas', { width: 800, height: 44, className: 'tp-wave-rest', style: 'position:absolute;height:100%;display:block' });
  const played = el('canvas', { width: 800, height: 44, id: 'tp-played', className: 'tp-wave-played', style: 'position:absolute;height:100%;display:block' });
  const head = el('div', { id: 'tp-head', className: 'tp-head' }, [el('span', { className: 'tp-handle', 'aria-hidden': 'true' })]);
  wave.append(cvs, played, head);
  const scrub = (e) => {
    if (!take) return;
    const seconds = axis.secondsAtX(e.clientX - wave.getBoundingClientRect().left) - places.secondsAt(Number(wave.dataset.firstBar));
    const seek = () => { const duration = playerState().duration; if (duration) seekFraction(seconds / duration); };
    if (inPlayer(take)) seekNow(take, seek); else playThen(take, seek);
  };
  primaryDrag(wave, { start: scrub, move: scrub });
  wave.onkeydown = (event) => {
    if (!take) return;
    const step = event.shiftKey ? 10 : 2, state = playerState(), now = state.take === take ? state.time : 0;
    const target = { ArrowRight: now + step, ArrowUp: now + step, ArrowLeft: now - step, ArrowDown: now - step, Home: 0, End: Infinity }[event.key];
    if (target === undefined) return;
    event.preventDefault();
    const seek = () => { const duration = playerState().duration; if (duration) seekFraction(Math.max(0, Math.min(1, target / duration))); };
    if (inPlayer(take)) seekNow(take, seek); else playThen(take, seek);
  };
  const more = el('button', { textContent: '▾', title: take ? 'Stop or download this built audio' : 'Build first', disabled: !take });
  more.setAttribute('aria-label', 'Stop or download the built song');
  more.setAttribute('aria-haspopup', 'menu');
  more.onclick = (e) => { const r = more.getBoundingClientRect(); showMenu(r.left, r.bottom, [{ label: 'Stop', fn: stop }, { label: 'Download WAV', fn: () => download(take, 'wav') }, { label: 'Download MP3', fn: () => download(take, 'mp3') }]); e.stopPropagation(); };
  tr.append(playBtn, more, el('span', { id: 'tp-time', className: 'note', style: 'min-width:90px;margin:0', textContent: '0:00 / 0:00' }), el('label', {}, [loop, ' loop']));
  ctl.append(tr);
  if (take) Promise.all([peaksOf(take, 4000), api.get(`/api/takes/${encodeURIComponent(take)}`)]).then(([p, record]) => {
    if (!wave.isConnected) return;
    const firstBar = Number(record.plan?.settings?.firstBar) || 1;
    wave.dataset.firstBar = String(firstBar);
    const start = places.secondsAt(firstBar), left = axis.x(firstBar), cssWidth = Math.max(1, Math.ceil(axis.xAtSeconds(start + p.seconds) - left));
    const drawn = axis.straight ? p.peaks : peaksOnAxis(pairsOf(p.peaks), p.seconds, axis, left, cssWidth, start);
    const accent = getComputedStyle(document.documentElement).getPropertyValue('--acc').trim();
    for (const [canvas, color] of [[cvs, accent], [played, accent]]) {
      canvas.style.left = `${left}px`;
      canvas.style.width = `${cssWidth}px`;
      fitCanvas(canvas, cssWidth, wave.clientHeight || 44);
      drawWave(canvas, drawn, { color });
    }
    wave.dataset.waveLeft = String(left);
    wave.dataset.waveWidth = String(cssWidth);
    wave.style.width = `${Math.max(W, left + cssWidth)}px`;
    lastTransport = null;
    updateTransport(playerState());
  }).catch(() => {});
  else wave.title = 'Build the song to see its waveform';
  updateTransport(playerState());

  const shell = el('div', { className: 'arr-shell' });
  const labels = el('div', { className: 'arr-labels' });
  const labelContent = el('div', { className: 'arr-label-content' });
  const arr = el('div', { className: 'arr', id: 'arr' });
  const trackLabels = [];
  labels.append(labelContent);
  shell.append(labels, arr);
  arr.dataset.barWidth = String(bw);
  wave.addEventListener('wheel', (event) => {
    if (!event.deltaY) return;
    event.preventDefault();
    event.stopPropagation();
    const cursor = event.clientX - arr.getBoundingClientRect().left;
    const bar = axis.barAt(arr.scrollLeft + cursor);
    const next = Math.max(16, Math.min(96, bw + (event.deltaY < 0 ? 8 : -8)));
    if (next === bw) return;
    bw = next;
    renderArrangement();
    $('#arr').scrollLeft = Math.max(0, axis.x(bar) - cursor);
  }, { passive: false });
  wave.title = `${wave.title ? `${wave.title}. ` : ''}Scroll wheel to zoom; drag to scrub`;
  const bars = Math.min(256, Math.ceil((songBars(nodes) + 2) / 2) * 2);
  const W = axis.width(1, bars);
  wave.style.width = `${W}px`;
  drawBarLines(wave, axis, bars);
  arr.append(wave);
  const ruler = el('div', { className: 'ruler', style: `width:${W}px;cursor:col-resize` });
  drawBarLines(ruler, axis, bars);
  for (const bar of labelledBars(axis, bars, bw < 28 ? 4 : 2)) {
    ruler.append(el('span', { textContent: `bar ${bar} | ${Math.round(places.secondsAt(bar))}s`, style: `left:${axis.x(bar)}px;width:${axis.width(bar, 2)}px`, 'data-bar': bar }));
  }
  const strip = el('div', { className: 'arr-sections', role: 'group', 'aria-label': 'Sections of the song' });
  drawSections(strip, axis);
  ruler.append(strip);
  markSection(ruler, (e) => barOfRuler(axis, ruler, e), (e) => sectionAt(sectionsOf(), barOfRuler(axis, ruler, e)));
  const sel = el('div', { id: 'arr-range', style: `position:absolute;top:0;bottom:0;background:color-mix(in srgb,var(--acc) 20%,transparent);border-left:2px solid var(--acc);border-right:2px solid var(--acc);pointer-events:none;display:${S.range ? 'block' : 'none'}` });
  if (S.range) { sel.style.left = `${axis.x(S.range.firstBar)}px`; sel.style.width = `${axis.width(S.range.firstBar, S.range.bars)}px`; }
  ruler.append(sel, ...[startMark((bar) => axis.x(bar))].filter(Boolean));
  const slice = sliceOf();
  if (master && slice) {
    const endBar = slice.to || bars;
    const band = el('div', { id: 'arr-slice', className: 'arr-slice', title: `Master slice: bars ${slice.from} to ${slice.to || 'the end'}. Drag an edge to change it.` });
    band.style.left = `${axis.x(slice.from)}px`; band.style.width = `${axis.width(slice.from, endBar - slice.from + 1)}px`;
    const edge = (side) => {
      const handle = el('span', { className: `arr-slice-edge ${side}`, title: side === 'left' ? 'First bar of the slice' : 'Last bar of the slice' });
      // the edge is a slider for the keyboard: Left and Right move it by one bar
      handle.tabIndex = 0;
      handle.setAttribute('role', 'slider');
      handle.setAttribute('aria-label', side === 'left' ? 'First bar of the master slice' : 'Last bar of the master slice');
      handle.setAttribute('aria-valuemin', '1');
      handle.setAttribute('aria-valuemax', String(bars));
      handle.setAttribute('aria-valuenow', String(side === 'left' ? slice.from : endBar));
      handle.onkeydown = (event) => {
        if (event.key !== 'ArrowLeft' && event.key !== 'ArrowRight') return;
        event.preventDefault();
        const step = event.key === 'ArrowRight' ? 1 : -1;
        let { from, to } = steps.from('slice', { from: slice.from, to: endBar });   // from what the key before asked for (bug 10)
        if (side === 'left') from = Math.max(1, Math.min(to, from + step)); else to = Math.max(from, Math.min(bars, to + step));
        steps.asked('slice', { from, to });
        writeSlice(from, to >= bars && !slice.to ? null : to);
      };
      handle.onpointerdown = (event) => {
        if (event.button !== 0) return;
        event.stopPropagation(); event.preventDefault();
        const rect = ruler.getBoundingClientRect();
        let from = slice.from, to = endBar;
        const barAt = (ev) => Math.max(1, Math.min(bars, Math.round(axis.barAt(ev.clientX - rect.left)) - (side === 'left' ? 0 : 1)));
        const move = (ev) => {
          const bar = barAt(ev);
          if (side === 'left') from = Math.min(bar, to); else to = Math.max(bar, from);
          band.style.left = `${axis.x(from)}px`; band.style.width = `${axis.width(from, to - from + 1)}px`;
        };
        const up = () => { removeEventListener('pointermove', move); removeEventListener('pointerup', up); writeSlice(from, to >= bars && !slice.to ? null : to); };
        addEventListener('pointermove', move); addEventListener('pointerup', up);
      };
      return handle;
    };
    band.append(edge('left'), edge('right'));
    ruler.append(band);
  }
  // the bars to preview can be chosen from the keyboard as well: focus the ruler, then the arrow keys move the selection and Shift changes its length
  ruler.tabIndex = 0;
  ruler.setAttribute('role', 'group');
  ruler.setAttribute('aria-label', 'Bar ruler. Right and Left arrows select and move bars, Shift with the arrows changes the length, Enter previews the selected bars, Escape clears them.');
  ruler.onkeydown = (event) => {
    if (event.target !== ruler) return;
    if (event.key === 'Escape' && S.range) { event.preventDefault(); clearRange(); return; }
    if (event.key === 'Enter' && S.range) { event.preventDefault(); previewSong(S.range); return; }
    if (event.key !== 'ArrowLeft' && event.key !== 'ArrowRight') return;
    event.preventDefault();
    const step = event.key === 'ArrowRight' ? 1 : -1;
    S.range = rulerStep(S.range, step, event.shiftKey, bars);
    renderArrangement();
    notify();
  };
  // the right button asks for the menu: it chooses no bars, and the ruler stays under the pointer until the menu is there (primaryDrag)
  let rulerLeft = 0, first = 0;
  const at = (ev) => Math.max(0, Math.min(bars - 1, axis.barIn(ev.clientX - rulerLeft) - 1));
  primaryDrag(ruler, {
    start: (e) => { rulerLeft = ruler.getBoundingClientRect().left; first = at(e); },
    move: (ev) => {
      const a = Math.min(first, at(ev)), b = Math.max(first, at(ev));
      sel.style.display = 'block'; sel.style.left = `${axis.x(a + 1)}px`; sel.style.width = `${axis.width(a + 1, b - a + 1)}px`;
    },
    end: (ev, cancelled) => {
      if (cancelled) { renderArrangement(); return; }   // the bars that were chosen before it stay
      const a = Math.min(first, at(ev)), b = Math.max(first, at(ev));
      S.range = { firstBar: a + 1, bars: b - a + 1 };
      if (a === b && !playerState().playing) placeClicked(a + 1);   // a click is also where the next Play starts
      renderArrangement();
      notify();
    },
  });
  const lane = tempoLane(axis, bars);
  arr.append(lane.track, ruler);
  labelContent.append(lane.label);
  trackLabels.push([lane.label, lane.track]);
  nodes.filter((n) => n.outs.some((o) => ['audio', 'midi', 'text'].includes(o[1])) && !['mixer', 'bus', 'master'].includes(n.tpl)).forEach((n) => {
    const parts = n.parts.length ? n.parts : [{ at: 1, length: Number(n.params.bars) > 0 ? Number(n.params.bars) : songBars(nodes), name: '' }];
    const isMidi = n.outs.some((o) => o[1] === 'midi'), isText = n.outs.some((o) => o[1] === 'text');
    const t = el('div', { className: 'track', style: `width:${W}px` });
    drawBarLines(t, axis, bars);
    const lab = el('div', { className: 'tlabel', textContent: n.title, title: 'Click: select the block', style: 'cursor:pointer' });
    lab.onclick = () => { select(n.id); notify(); focusNode(n); };
    activatable(lab, `Select block ${n.title}`);
    labelContent.append(lab);
    trackLabels.push([lab, t]);
    parts.forEach((p) => {
      const kindWord = isMidi ? 'MIDI' : isText ? 'text' : n.dyn ? 'dynamic' : '';   // a clip is told apart by colour; the name says it too
      const b = el('div', {
        className: `bar${n.dyn ? ' dyn' : ''}${isMidi ? ' midi' : ''}${isText ? ' txt' : ''}`,
        title: `${n.title}: bar ${p.at} for ${p.length}${p.name ? ` (${p.name})` : ''}`,
        tabIndex: 0,
        role: 'group',
        'aria-label': barLabel(n.title, kindWord, p.at, p.length),
      });
      b.dataset.block = n.id;
      setBlockColour(b, blockColour(n.id, n.params) ?? familyColour(n.tpl));
      b.dataset.part = String(parts.indexOf(p));
      b.style.left = `${axis.x(p.at)}px`;
      b.style.width = `${axis.width(p.at, p.length) - 2}px`;
      b.append(el('span', { textContent: p.name || n.params.chords || n.title, style: 'pointer-events:none' }));
      // a block with an audio output shows its sound in the clip, in its own colour (FL); MIDI-only and text clips keep their plain colour
      if (n.outs.some((o) => o[1] === 'audio')) addClipWave(b, { take: (S.build.takes || {})[n.id], block: n.id, at: p.at, length: p.length, axis });
      b.append(el('span', { className: 'h l', ariaHidden: 'true' }), el('span', { className: 'h r', ariaHidden: 'true' }));
      b.onclick = () => { select(n.id); notify(); focusNode(n); };
      b.ondblclick = () => editPartTiming(n, parts, Number(b.dataset.part));
      markThing(b, 'playlist-clip', () => [
        { label: `Edit timing · bar ${p.at}, ${p.length} bars`, edits: true, fn: () => editPartTiming(n, parts, Number(b.dataset.part)) },
        { label: 'Show in the source editor', fn: () => gotoSource(n) },
      ]);
      b.onkeydown = async (event) => {
        // Ctrl+Enter opens or closes the player of the block, as Ctrl+click does (it only plays: it is allowed in a read-only view too)
        if (event.key === 'Enter' && (event.ctrlKey || event.metaKey) && event.target === b) {
          event.preventDefault();
          b.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, ctrlKey: true }));
          return;
        }

        if (readOnly()) return;
        // Enter opens the same dialog as a double click: an exact start and length
        if (event.key === 'Enter') { event.preventDefault(); editPartTiming(n, parts, Number(b.dataset.part)); return; }
        if (!['ArrowLeft', 'ArrowRight'].includes(event.key)) return;
        event.preventDefault();
        // step from the place the key before asked for: the clip is drawn again only when the server answers (bug 10)
        const i = Number(b.dataset.part), key = `part:${n.id}:${i}`, now = steps.from(key, parts[i]);
        const delta = event.key === 'ArrowRight' ? 1 : -1;
        const moved = (event.shiftKey ? resizedClip : movedClip)(now, delta);
        steps.asked(key, moved);
        const next = parts.map((part, j) => ({ ...(j !== i ? part : moved), clip: j }));
        await commitParts(n, next, p.length, next[i].length);
      };
      b.onpointerdown = (event) => {
        if (readOnly() || event.button !== 0) return;
        const handle = event.target.closest('.h'), edge = handle?.classList.contains('l') ? 'left' : handle ? 'right' : 'move';
        partDrag = { node: n, parts, index: Number(b.dataset.part), part: p, edge, x: event.clientX, at: p.at, length: p.length, bar: b, changed: false };
        b.setPointerCapture(event.pointerId);
        event.preventDefault();
      };
      b.onpointermove = (event) => {
        if (!partDrag || partDrag.bar !== b) return;
        const drag = partDrag, delta = axis.moved(drag.edge === 'right' ? drag.at + drag.length : drag.at, event.clientX - drag.x);
        if (!delta) {   // back at the start: nothing is moved, nothing is written (issue 100)
          drag.changed = false; drag.next = null;
          b.style.left = `${axis.x(drag.part.at)}px`;
          b.style.width = `${axis.width(drag.part.at, drag.part.length) - 2}px`;
          return;
        }
        drag.changed = true;
        let next = { ...drag.part };
        if (drag.edge === 'move') next.at = Math.max(1, drag.at + delta);
        else if (drag.edge === 'right') next.length = Math.max(1, drag.length + delta);
        else { const shift = Math.min(drag.length - 1, delta); next.at = Math.max(1, drag.at + shift); next.length = drag.length - (next.at - drag.at); }
        drag.next = next;
        b.style.left = `${axis.x(next.at)}px`;
        b.style.width = `${axis.width(next.at, next.length) - 2}px`;
      };
      b.onpointerup = async (event) => {
        if (!partDrag || partDrag.bar !== b) return;
        const drag = partDrag; partDrag = null;
        if (!drag.changed || !drag.next) return;
        const next = drag.parts.map((part, i) => ({ ...(i === drag.index ? drag.next : part), clip: i }));
        await commitParts(drag.node, next, drag.part.length, drag.next.length, drag.edge === 'left');
      };
      b.onpointercancel = () => { if (partDrag?.bar === b) { partDrag = null; renderArrangement(); } };
      attachExpand(b, t, n);
      t.append(b);
    });
    arr.append(t);
  });
  // the controls (a follow, curve or map block): a lane with the curve of the latest take, on the same bars. A block with sound (a limiter with its reduction) has its own lane
  // above and gets no second one, as in Serendipity
  nodes.filter((n) => n.outs.some((o) => String(o[1]).startsWith('control')) && !n.outs.some((o) => o[1] === 'audio')).forEach((n) => {
    const t = el('div', { className: 'track control-lane', style: `width:${W}px` });
    drawBarLines(t, axis, bars);
    const lab = el('div', { className: 'tlabel', textContent: `\u2307 ${n.title}`, title: 'A control: click to select the block', style: 'cursor:pointer' });
    lab.onclick = () => { select(n.id); notify(); focusNode(n); };
    activatable(lab, `Select block ${n.title}`);
    labelContent.append(lab);
    trackLabels.push([lab, t]);
    const cvs = el('canvas', { width: W, height: 26, className: 'control-curve', 'aria-label': `Control ${n.title}` });
    t.append(cvs);
    const take = (S.build.takes || {})[n.id];
    if (take) drawControl(cvs, take, axis, getComputedStyle(document.documentElement).getPropertyValue('--control').trim() || '#2ee6d6');
    arr.append(t);
  });
  box.append(shell);
  const alignLabels = () => {
    // everything is read first and written after it: a write between two reads lays the whole page out again for each lane (seconds with some hundred clips)
    const height = arr.clientHeight, full = arr.scrollHeight, tops = trackLabels.map(([, track]) => track.offsetTop);
    labels.style.height = `${height}px`;
    labelContent.style.height = `${full}px`;
    trackLabels.forEach(([lab], i) => { lab.style.top = `${tops[i]}px`; });
    labels.scrollTop = arr.scrollTop;
  };
  labelsObserver = new ResizeObserver(alignLabels);
  labelsObserver.observe(arr);
  trackLabels.forEach(([, track]) => labelsObserver.observe(track));
  arr.addEventListener('scroll', () => { labels.scrollTop = arr.scrollTop; });
  arr.scrollLeft = axis.x(scrollBar);
  arr.scrollTop = scrollTop;
  alignLabels();
  updateTransport(playerState());
  if (focusKey) focusByKey(box, focusKey);
}

// Ctrl+click on a bar opens or closes it: a play/stop button and the waveform of the block's own take, which can be scrubbed.
function attachExpand(bar, track, node) {
  const ex = el('div', { className: 'bar-ex' });
  const btn = el('button', { textContent: '▶', title: 'Play this block', 'aria-label': 'Play this block' });
  const wv = el('div', { className: 'bar-wv' });
  const cvs = el('canvas', { width: 400, height: 60 });
  const head = el('div', { className: 'bar-head' });
  wv.append(cvs, head);
  ex.append(btn, wv);
  // keydown too: Enter or an arrow key on the player must not reach the clip around it (that opened its timing dialog and moved the clip)
  for (const type of ['pointerdown', 'click', 'dblclick', 'keydown']) ex.addEventListener(type, (event) => event.stopPropagation());
  // the waveform of the block is its position slider: the arrow keys move by 2 seconds (Shift: 10), Home and End go to the ends
  wv.tabIndex = 0;
  wv.setAttribute('role', 'slider');
  wv.setAttribute('aria-label', `Position in ${node.title}`);
  wv.setAttribute('aria-valuemin', '0');
  wv.setAttribute('aria-valuemax', '100');
  wv.setAttribute('aria-valuenow', '0');
  const takeId = () => (S.build.takes || {})[node.id];
  let drawn = null;
  const ensure = () => {
    const take = takeId();
    if (!take || drawn === take) return;
    drawn = take;
    peaksOf(take, 400).then(async (p) => {
      drawPeaks(cvs, p.peaks, getComputedStyle(document.documentElement).getPropertyValue('--acc').trim());
      // the joins of a loop: drawn over the waveform in the colour of the seam port, with their seconds on hover
      if (node.tpl !== 'import-audio') return;
      try {
        const seam = await peaksOf(take, 400, 'loop-region');
        drawPeaks(cvs, seam.peaks, getComputedStyle(document.documentElement).getPropertyValue('--warn').trim(), true);
        const text = seamText(seamSpans(seam.peaks, seam.seconds ?? p.seconds ?? 0));
        if (text) cvs.title = text;
      } catch { /* no seam output in this take */ }
    }).catch(() => { drawn = null; });
  };
  bar.addEventListener('click', (event) => {
    if (!event.ctrlKey && !event.metaKey) return;
    event.stopImmediatePropagation();
    openTracks.has(node.id) ? openTracks.delete(node.id) : openTracks.add(node.id);
    track.classList.toggle('open', openTracks.has(node.id));
    ensure();
  }, true);
  if (openTracks.has(node.id)) { track.classList.add('open'); ensure(); }
  btn.onclick = () => { const take = takeId(); if (take) toggle(take).catch((e) => toast(e.message)); else toast('Build this block first.'); };
  let take = null;   // the take of the drag that goes on
  const scrub = (e) => {
    const r = wv.getBoundingClientRect(), f = (e.clientX - r.left) / r.width;
    if (inPlayer(take)) seekNow(take, () => seekFraction(f)); else playThen(take, () => seekFraction(f));
  };
  primaryDrag(wv, { start: (event) => { take = takeId(); if (!take) return false; return scrub(event); }, move: scrub });
  wv.onkeydown = (event) => {
    const take = takeId();
    if (!take) return;
    const step = event.shiftKey ? 10 : 2, state = playerState(), now = state.take === take ? state.time : 0;
    const target = { ArrowRight: now + step, ArrowUp: now + step, ArrowLeft: now - step, ArrowDown: now - step, Home: 0, End: Infinity }[event.key];
    if (target === undefined) return;
    event.preventDefault();
    const seek = () => { const duration = playerState().duration; if (duration) seekFraction(Math.max(0, Math.min(1, target / duration))); };
    if (inPlayer(take)) seekNow(take, seek); else playThen(take, seek);
  };
  ex.dataset.block = node.id;
  bar.append(ex);
}

const fmt = (s) => `${Math.floor(s / 60)}:${String(Math.floor(s % 60)).padStart(2, '0')}`;

// what the last call of updateTransport saw: the players are looked up and their buttons written only when this changes;
// between two changes (every frame while a song plays) only the head, the time and the players of the take that plays move
let lastTransport = null;
let playingParts = { bars: [], nodes: [] };
const setText = (e, v) => { if (e && e.textContent !== v) e.textContent = v; };
const setAttr = (e, k, v) => { if (e && e.getAttribute(k) !== v) e.setAttribute(k, v); };
const setStyle = (e, k, v) => { if (e && e.style[k] !== v) e.style[k] = v; };

/** Moves the playhead and the node players without rebuilding anything. */
export function updateTransport(st) {
  const take = masterTake();
  const head = $('#tp-head'), wave = $('#tp-wave');
  const mineSong = take && st.take === take;
  const songTime = mineSong && wave ? axis.places.secondsAt(Number(wave.dataset.firstBar)) + st.time : 0;
  const x = songTime ? axis.xAtSeconds(songTime) : 0;
  updateTempoBox(mineSong && st.playing ? axis.places.barsAt(songTime) : null);
  setStyle(head, 'transform', `translateX(${x.toFixed(1)}px)`);
  // the played part of the song: the bright copy of the waveform, cut at the head
  const played = $('#tp-played');
  if (played && wave) {
    const width = Number(wave.dataset.waveWidth) || 0, left = Number(wave.dataset.waveLeft) || 0;
    const cut = Math.max(0, Math.min(width, x - left));
    setStyle(played, 'clipPath', `inset(0 ${(width - cut).toFixed(1)}px 0 0)`);
  }
  setText($('#tp-time'), mineSong ? `${fmt(st.time)} / ${fmt(st.duration)}` : '0:00 / 0:00');
  if (wave) {
    const here = mineSong && st.duration;
    setAttr(wave, 'aria-valuenow', String(here ? Math.round(st.time / st.duration * 100) : 0));
    setAttr(wave, 'aria-valuetext', here ? `${fmt(st.time)} of ${fmt(st.duration)}` : 'Not playing');
  }
  const key = `${take}|${st.take}|${st.playing}|${st.loading}|${Object.keys(S.build.takes || {}).length}`;
  if (key !== lastTransport) {
    lastTransport = key;
    const pb = $('#tp-play');
    if (pb) {
      const on = mineSong && st.playing;
      setText(pb, on ? '⏸' : '▶');
      if (take) { setAttr(pb, 'title', on ? 'Pause the song' : 'Play the built song'); setAttr(pb, 'aria-label', on ? 'Pause the song' : 'Play the song'); }
    }
    playingParts = { bars: [], nodes: [] };
    document.querySelectorAll('.bar-ex').forEach((ex) => {
      const exTake = (S.build.takes || {})[ex.dataset.block];
      const mine = exTake && st.take === exTake;
      if (mine) playingParts.bars.push(ex);
      const exb = ex.querySelector('button');
      setText(exb, mine && st.playing ? '⏸' : '▶');
      setAttr(exb, 'title', mine && st.playing ? 'Pause this block' : 'Play this block');
      setAttr(exb, 'aria-label', exb?.title ?? '');
      barProgress(ex, mine, st);
    });
    document.querySelectorAll('.node .player').forEach((pl) => {
      const mine = pl.dataset.take === st.take;
      if (mine) playingParts.nodes.push(pl);
      nodeProgress(pl, mine, st);
      const b = pl.querySelector('button');
      if (b) {
        const loading = st.loading === pl.dataset.take;
        setText(b, loading ? '◌' : mine && st.playing ? '⏸' : '▶');
        setAttr(b, 'title', loading ? 'Loading audio... Click to cancel' : mine && st.playing ? 'Pause this block' : 'Play this block');
        setAttr(b, 'aria-label', b.title);
        setAttr(b, 'aria-busy', String(loading));
      }
    });
    return;
  }
  for (const ex of playingParts.bars) if (ex.isConnected) barProgress(ex, true, st);
  for (const pl of playingParts.nodes) if (pl.isConnected) nodeProgress(pl, true, st);
}

function barProgress(ex, mine, st) {
  setStyle(ex.querySelector('.bar-head'), 'left', mine && st.duration ? `${st.time / st.duration * 100}%` : '0');
  const exSlider = ex.querySelector('.bar-wv');
  setAttr(exSlider, 'aria-valuenow', String(mine && st.duration ? Math.round(st.time / st.duration * 100) : 0));
  setAttr(exSlider, 'aria-valuetext', mine ? `${fmt(st.time)} of ${fmt(st.duration)}` : 'Not playing');
}

function nodeProgress(pl, mine, st) {
  const percent = mine && st.duration ? Math.round(st.time / st.duration * 100) : 0;
  const slider = pl.querySelector('.plbg');
  setAttr(slider, 'aria-valuenow', String(percent));
  setAttr(slider, 'aria-valuetext', `${percent}%`);
  setStyle(pl.querySelector('.pl-played'), 'width', `${percent}%`);
  setStyle(pl.querySelector('.plhead'), 'left', `${percent}%`);
}

export function initArrangement() {
  onPlayer(updateTransport);
  onStartBar(() => renderArrangement());
}
