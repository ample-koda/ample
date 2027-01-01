// The Playlist: an alternative, advanced view of the same song. Lines (a chain of blocks from its sources to its bus) with clips, sections, groups, the tail, the
// master, a routing gutter, lanes and the transport. It reads the parsed song through web/lib/playlist-model.mjs and writes only through the commands every view uses
// (playlist-actions.js). Switching it off, or never opening it, changes nothing. Plan: plan/playlist-view/. @ample:playlist
import { heardRows, hiddenBars, rowOfWord } from '../lib/clip-window.mjs';
import { $, el, showMenu, toast } from './ui.js';
import { registerEditor } from './edit-acts.js';
import { markThing, wireOnce } from '../lib/view-menu.mjs';
import { api } from './api.js';
import { clipColour, groupColour, lineColour, setBlockColour } from './block-colour.js';
import { barsFromStart, songBarAt, takeSecondsOf } from '../lib/take-bars.mjs';
import { frame } from './phone-frame.js';
import { S, activeDoc, enterModule, flat, notify, readOnly, select, setModuleLevel, viewOf, sectionsOf, blockById as nodeOf } from './store.js';
import { statOf, focusNode } from './canvas.js';
import { gotoSource } from './panels.js';
import { onStartBar, startMark } from './start-place.js';
import { placeClicked } from './transport-bar.js';
import { openMidiNotesForBlock } from './midi-editors.js';
import { addClipWave } from './wave-draw.js';
import { download, drawPeaks, onPlayer, peaksOf, playerState, seekFraction, setLoopRegion, stop } from './player.js';
import { previewSong } from './arrangement.js';
import { barOfRuler, drawSections, markSection } from './view-sections.js';
import { sectionAt } from '../lib/view-sections.mjs';
import { derivePlaylist } from '../lib/playlist-model.mjs';
import { effectTypes, sourceTypes, targetsOf } from '../lib/playlist-edits.mjs';
import { snapBar } from '../lib/part-editing.mjs';
import { clipPlaces, restarts } from '../lib/clip-places.mjs';
import { loopNotes, readLoop } from '../lib/clip-loop.mjs';
import { saidLength, saidSpot, toGrid } from '../lib/clip-spots.mjs';
import { lineGraph } from '../lib/playlist-graph.mjs';
import { blockLines, laneClips, parseSequencer } from '../lib/sequencer-lanes.mjs';
import { addSection, moveSection, parsePatterns, parseSong, removeSection, sectionNames, setBars } from '../lib/pattern-model.mjs';
import { colourOf, dropIndex } from '../lib/section-timeline-model.mjs';
import { lastChange } from '../lib/playlist-diff.mjs';
import { addableParams, automatedParams, curvePath, curveStart } from '../lib/playlist-automation.mjs';
import { openAutomationEditor } from './automation-editor.js';
import { barBeats } from '../lib/meter.mjs';
import { BarAxis, drawBarLines, labelledBars } from '../lib/bar-axis.mjs';
import { songPlaces, ticksOfClip } from './song-time.js';
import { tempoLane } from './tempo-lane.js';
import { barInside } from '../lib/seq-model.mjs';
import { keyTurns } from '../lib/key-turns.mjs';
import * as act from './playlist-actions.js';
import { trackerRows } from './tracker-lanes.js';
import * as gs from './playlist-states.js';
import { clearPreview, playMix, preview, previewActive, stopMix, toggle as togglePreview } from './playlist-preview.js';
import { drawnRange, isDrag } from '../lib/playlist-draw.mjs';
import * as keymap from './keymap.js';
import { keepFocus } from './keep-focus.js';
import { documentTarget, sameTarget, staleTargetMessage } from '../lib/edit-target.mjs';
import { choosePlaylist, playlistOn } from './playlist-on.js';
import { clipRightClick, follow, hideTag, mouseScheme, showTag, sweepClips } from './sequencer-gestures.js';
import { shiftDrag } from '../lib/rack-gestures.mjs';
import { silentClips } from '../lib/silent-clips.mjs';
import { dragHasFiles, draggedFile } from './dragfile.js';
import { asWav, undoAction } from './new-sound.js';
import { uploadProjectFiles } from './filepicker.js';
import { behaviour } from './workflow.js';
import { parseSeq } from '../lib/seq-model.mjs';
import { BANDS, FoldState, folds as foldsAt, many, matches, onMany, parts, shows, smallClips, soundsAt, useSounding } from '../lib/many-lines.mjs';

export const playlistEnabled = playlistOn;
export function setPlaylistEnabled(on) {
  choosePlaylist(on);
  syncTab();
  if (on) renderPlaylist();
}

// lengths: how long the clip of a line was that was touched last
const view = {
  tempo: false, finding: false, bw: 24, open: new Set(), groups: new FoldState(), known: new Set(), search: '', soundingAt: null, routing: false, snap: 1,
  picked: new Set(), focus: null, clipboard: null, lengths: new Map(),
};
let silent = new Map();   // the clips without a note (L015), by block and first bar
let model = null, songBars = 16, axis = new BarAxis(null, 24), built = false, unlisten = null;
const editable = () => !readOnly();
// a finger needs a wider edge than a mouse to take hold of the end of a clip
const finger = () => matchMedia('(pointer: coarse)').matches;
const clipKey = (c) => `${c.block}:${c.index}`;
const lineOfId = (id) => model?.lines.find((l) => l.id === id);

/** The tab exists only while the setting is on; off means no button, no section and no code running. */
export function syncTab() {
  const on = playlistEnabled();
  let btn = $('#btabs button[data-t="playlist"]');
  let sec = $('#b-playlist');
  if (on && !btn) {
    btn = el('button', { textContent: 'Playlist' });
    btn.dataset.t = 'playlist';
    $('#btabs button[data-t="arr"]').after(btn);
    btn.onclick = async () => { const { setBottomTab } = await import('./panels.js'); if (btn.classList.contains('on') && !$('#bottom').classList.contains('min')) { $('#b-min').click(); return; } if ($('#bottom').classList.contains('min')) $('#b-min').click(); setBottomTab('playlist'); renderPlaylist(); };
  }
  if (on && !sec) { sec = el('div', { className: 'bsec', id: 'b-playlist' }); $('#bbody').append(sec); }
  if (!on) {
    if (btn?.classList.contains('on')) $('#btabs button[data-t="arr"]')?.click();
    btn?.remove();
    sec?.remove();
    unlisten?.();
    unlisten = null;
    clearPreview();
  }
}

/**
 * F5: the timeline of the song. That is the Playlist when it is on (the Nectar layout has it on), also from the sequencer, and the Arrangement otherwise.
 */
export async function openPlaylist() {
  const place = frame();   // a phone shows the Playlist where the button of its bar does, in every workflow
  if (!place) document.dispatchEvent(new CustomEvent('ample:place'));   // a panel over the work goes, also on a tablet
  if (!place && !playlistEnabled()) {
    const tab = $('#btabs button[data-t="arr"]');
    if (!tab) toast('That view is not available here.');
    else if (!tab.classList.contains('on') || $('#bottom').classList.contains('min')) tab.click();   // a second click on the tab would fold it away
    return;
  }
  syncTab();
  if (place || behaviour('layout') === 'nectar') {   // the Playlist is a part of the lanes there: the bottom panel would open empty
    document.dispatchEvent(new CustomEvent('ample:show-part', { detail: 'playlist' }));
    // the lanes take their parts in one after the other: who asked goes on when the Playlist is on the screen
    for (let i = 0; i < 120 && !$('#b-playlist')?.offsetParent; i++) await new Promise((done) => requestAnimationFrame(done));
    renderPlaylist();
    return;
  }
  const { setBottomTab } = await import('./panels.js');
  if ($('#bottom').classList.contains('min')) $('#b-min').click();
  setBottomTab('playlist');
  renderPlaylist();
  const first = $('#b-playlist .pl-clip') ?? $('#b-playlist .pl-label[tabindex]');
  first?.focus({ preventScroll: true });
}

let home = null;   // where the panel stood before a container took it
/**
 * Shows the Playlist in a container. There is one Playlist: it moves to the container and goes back to the bottom panel when the container is done with it.
 * @param {HTMLElement} host the container
 * @returns {{ update(): void, dispose(): void }}
 */
export function mountPlaylist(host) {
  if (!playlistEnabled()) choosePlaylist(true);
  syncTab();
  const box = $('#b-playlist');
  home ??= box.parentElement;
  const wasOn = box.classList.contains('on');
  host.append(box);
  box.classList.add('on', 'mounted');
  renderPlaylist();
  return {
    update: renderPlaylist,
    dispose() {
      if (box.parentElement !== host) return;
      box.classList.remove('mounted');
      box.classList.toggle('on', wasOn);
      home?.append(box);
      home = null;
    },
  };
}

const mapStatus = (n) => {
  if (!n) return null;
  const s = statOf(n);
  if (s.cls === 'invalid' || s.cls === 'blocked') return 'failed';
  if (s.cls === 'run') return 'building';
  if (s.txt === 'not built') return 'not built';
  if (s.cls === 'ok') return 'built';
  if (s.cls === 'hit') return 'built';   // taken from the cache: for a line that is built
  return null;
};

/** The first bar of what a take holds: a take of chosen bars starts there, a take of the song at bar 1 (read once from its record; 1 until then) (issue 101). */
const takeStarts = new Map();
function firstBarOf(take) {
  if (!take) return 1;
  if (!takeStarts.has(take)) {
    takeStarts.set(take, 1);
    api.get(`/api/takes/${encodeURIComponent(take)}`).then((record) => {
      const first = Number(record.plan?.settings?.firstBar) || 1;
      takeStarts.set(take, first);
      if (first !== 1) updatePlayhead(playerState());
    }).catch(() => {});
  }

  return takeStarts.get(take);
}

const masterTake = () => {
  const t = S.build.takes || {};
  if (t.master) return t.master;
  const last = flat().nodes.filter((n) => t[n.id]).pop();
  return last ? t[last.id] : null;
};

function barsOf(doc) {
  const ends = (doc.blocks || []).flatMap((b) => (b.parts || []).map((p) => (p.at || 1) + (Number(p.length) || 0) - 1));
  const used = Math.max(16, ...ends, ...sectionsOf().map((s) => s.at + s.length - 1));
  return Math.min(256, Math.ceil((used + 2) / 2) * 2);
}

// a clip that is deleted or cut leaves the keyboard on its line: Ctrl+V and the arrows go on there, and a second Delete does not take the clip beside it
function lineOfGone(gone) {
  const name = gone.closest('.pl-clip') && gone.closest('.pl-line')?.querySelector('.pl-label')?.dataset.focusName;
  return name ? () => document.querySelector(`#b-playlist .pl-label[data-focus-name="${CSS.escape(name)}"]`) : null;
}

// The keys that edit: one that comes while the edit of the one before is on its way is pressed again after the drawing (PV-7 of plan/open-followups.md)
let drawnDoc = null;   // the song of the last drawing
const atDrawing = new Set();
// waits for the drawing of the song as it is now, which follows the change of the text; it is made here when none comes (the Playlist is not in view)
function drawing() {
  if (S.doc === drawnDoc) return null;
  return new Promise((done) => {
    atDrawing.add(done);
    setTimeout(() => { if (atDrawing.delete(done)) { renderPlaylist(); done(); } }, 500);
  });
}
const turns = keyTurns({
  draw: drawing,
  press: ({ on, song, ...key }) => {
    const to = document.activeElement;
    // only on the same thing of the same song: not on what has the keyboard now because the focused thing went, another one was chosen or a dialog is open
    if (to?.dataset.focusName !== on || !$('#b-playlist')?.contains(to) || !sameTarget(song, documentTarget(S))) return;
    to.dispatchEvent(new KeyboardEvent('keydown', { ...key, bubbles: true, cancelable: true }));
  },
  failed: (error) => toast(error.message || String(error)),
});
const editsWithKey = (e) => ['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown', 'Delete', 'Backspace', 'Home', 'End'].includes(e.key)
  || ((e.ctrlKey || e.metaKey) && 'bcdvx'.includes(e.key.toLowerCase())) || e.key.toLowerCase() === 's';
// Escape and Undo (which waits for the edits itself) end what was kept, as a click does: the person went on
const endsKeys = (e) => e.key === 'Escape' || ((e.ctrlKey || e.metaKey) && 'yz'.includes(e.key.toLowerCase()));
function holdKeys(box) {
  addEventListener('pointerdown', () => turns.drop(), true);
  box.addEventListener('keydown', (e) => {
    if (endsKeys(e)) turns.drop();
    const { key, code, ctrlKey, shiftKey, altKey, metaKey } = e, on = e.target.dataset.focusName;
    if (!on || !editsWithKey(e) || !turns.hold({ key, code, ctrlKey, shiftKey, altKey, metaKey, on, song: documentTarget(S) })) return;
    e.preventDefault();
    e.stopPropagation();
  }, true);
}

let tabChosen = true;   // the panel is shared by all tabs, so its place belongs to the one that was open
document.addEventListener('ample:bottom-open', () => { tabChosen = true; });

export function renderPlaylist() {
  const box = $('#b-playlist');
  if (!box || !playlistEnabled()) return;
  if (!box.classList.contains('on') && built) return;   // not shown: draw when it is
  if (!built) holdKeys(box);
  built = true;
  const startedAt = performance.now();
  const scroller = box.querySelector('.pl-scroll');
  const scroll = scroller ? { x: scroller.scrollLeft, y: scroller.scrollTop } : { x: 0, y: 0 };
  wireOnce(box, ['playlist-clip', 'playlist-chain', 'playlist-line', 'sections'], { get readOnly() { return readOnly(); } });   // right click, Shift+F10, the menu key and a long press
  // emptying the view makes the panel around it short, so the browser puts that one at its top: it goes back to where it was, but not for another tab or song
  const panel = box.parentElement, stays = !tabChosen && view.pickedIn && sameTarget(view.pickedIn, documentTarget(S));
  const panelTop = stays ? panel.scrollTop : 0;
  tabChosen = false;
  // chosen clips are known by block and number, which mean other clips in another document
  if (view.pickedIn && !sameTarget(view.pickedIn, documentTarget(S))) view.picked = new Set();
  view.pickedIn = documentTarget(S);
  const giveBack = keepFocus(box, '.pl-clip', lineOfGone);   // a clip that is moved with the arrows keeps them for the next step
  box.textContent = '';
  if (!S.doc) { box.append(el('p', { className: 'note', textContent: 'Open a song to see its lines.' })); return; }
  axis = new BarAxis(songPlaces(), view.bw);
  songBars = barsOf(activeDoc());
  model = derivePlaylist(activeDoc(), S.tpl, { ...viewOf(), groups: S.groups }, { statusOf: (name) => mapStatus(nodeOf(name)), songBars, beatsPerBar: barBeats() });
  silent = silentClips(activeDoc());
  const W = axis.width(1, songBars);
  if (gs.scoreState.loadedFor !== `${S.project?.id || ''}:${S.path}`) gs.loadScore().then((def) => { if (def) renderPlaylist(); });

  box.append(toolbar());
  if (gs.hasScore() && gs.scoreState.show) box.append(statesMatrix());
  const scrollEl = el('div', { className: 'pl-scroll', tabIndex: -1 });
  const rows = el('div', { className: 'pl-rows', style: `width:${W + labelWidth() + (view.routing ? GUTTER : 0)}px` });
  scrollEl.append(rows);
  rows.addEventListener('pointerdown', wipe, true);
  rows.addEventListener('contextmenu', (e) => { if (wiped) { e.preventDefault(); e.stopPropagation(); } }, true);
  // lying down there is no height for the tempo lane: it is asked for under More
  if (frame() !== 'rail' || view.tempo) rows.append(tempoRow());
  rows.append(rulerRow(W));
  followMany();
  for (const g of shownGroups()) {
    const seen = g.lines.map(lineOfId).filter((line) => line && showsLine(g.title, line));
    if (!seen.length && (view.search || many.choice === 'sounding')) continue;
    rows.append(groupRow(g, W));
    for (const line of seen) appendLine(rows, line, W);
  }
  for (const t of model.terminals) rows.append(blockRow(t, W, 'terminal'));   // the bus the lines play into, then what comes after it
  for (const t of model.tail) rows.append(blockRow(t.block, W, 'tail'));
  rows.append(masterRow(W));
  if (model.loose.some((l) => !l.reader)) rows.append(...looseRows(W));
  if (view.routing) rows.append(cables());
  emptyPlace(scrollEl, rows, W);
  box.append(minimap(scrollEl), scrollEl, dock());
  scrollEl.addEventListener('scroll', () => { const svg = scrollEl.querySelector('.pl-cables'); if (svg) svg.style.left = scrollEl.scrollLeft + 'px'; }, { passive: true });   // the cables stay beside the sticky gutter
  scrollEl.scrollLeft = scroll.x;
  scrollEl.scrollTop = scroll.y;
  panel.scrollTop = panelTop;
  giveBack();
  if (!unlisten) {
    const ends = [onStartBar(() => renderPlaylist()), onPlayer(updatePlayhead), onMany(() => { if (!telling) renderPlaylist(); })];
    unlisten = () => { for (const end of ends) end?.(); };   // both, or every time the Playlist is switched on again it would be drawn once more
  }
  updatePlayhead(playerState());
  requestAnimationFrame(() => drawCables());
  box.setAttribute('aria-label', 'Playlist');
  drawnDoc = S.doc;
  for (const done of atDrawing) done();
  atDrawing.clear();
  box.dataset.renderMs = String(Math.round(performance.now() - startedAt));   // read by the performance spec
}

// the column of names is narrower on a phone, so that eight bars stay in sight
const labelWidth = () => ({ bar: 110, rail: 160 }[frame()] ?? 210);
const GUTTER = 150;

// ------------------------------------------------------------------------------------------------ minimap


/** A thin overview of the whole song above the rows: the sections, one thin band for each line, and the window that is shown. A click or a drag moves the window; the arrow keys scroll it by four bars. */
function minimap(scrollEl) {
  const wrap = el('div', { className: 'pl-minimap', role: 'group', tabIndex: 0, 'aria-label': 'Overview of the whole song. Click or drag to move the view, or use the arrow keys.' });
  const canvas = el('canvas', { height: 34, 'aria-hidden': 'true' });
  wrap.append(canvas);
  const sections = sectionsOf(), lines = model.lines;
  const colours = ['#5b8def', '#e0833a', '#4fae8b', '#b565d9', '#d9a441', '#d95f7a'];
  const own = () => document.documentElement.hasAttribute('data-native');   // the themes of Serendipity: a line in the colour of its block
  const draw = () => {
    const width = Math.max(120, wrap.clientWidth || 600), h = 34;
    canvas.width = width; canvas.height = h; canvas.style.width = width + 'px';
    const g = canvas.getContext('2d'), k = width / songBars, css = getComputedStyle(document.documentElement);
    g.fillStyle = css.getPropertyValue('--panel2') || '#222'; g.fillRect(0, 0, width, h);
    sections.forEach((s, i) => { g.fillStyle = colours[i % colours.length]; g.globalAlpha = 0.25; g.fillRect((s.at - 1) * k, 0, s.length * k, h); g.globalAlpha = 1; });
    const rowH = Math.max(1, Math.min(4, (h - 4) / Math.max(1, lines.length)));
    lines.forEach((line, i) => {
      for (const c of line.clips) {
        g.fillStyle = (own() && clipColour(c, line)) || css.getPropertyValue('--acc') || '#5b8def';
        g.fillRect((c.at - 1) * k, 2 + i * rowH, Math.max(1, (c.length || songBars - c.at + 1) * k), Math.max(1, rowH - 0.5));
      }
    });
    const seen = scrollEl.clientWidth - labelWidth() - (view.routing ? GUTTER : 0), from = axis.barAt(scrollEl.scrollLeft);
    const left = (from - 1) * k, size = Math.max(6, (axis.barAt(scrollEl.scrollLeft + seen) - from) * k);
    g.strokeStyle = '#fff'; g.lineWidth = 1.5; g.strokeRect(left + 0.75, 0.75, Math.min(size, width - left) - 1.5, h - 1.5);
  };
  const go = (x) => { const k = canvas.clientWidth / songBars; scrollEl.scrollLeft = Math.max(0, axis.x(1 + x / k) - (scrollEl.clientWidth - labelWidth()) / 2); };
  wrap.onpointerdown = (e) => { wrap.setPointerCapture(e.pointerId); go(e.clientX - wrap.getBoundingClientRect().left); wrap.onpointermove = (m) => go(m.clientX - wrap.getBoundingClientRect().left); wrap.onpointerup = () => { wrap.onpointermove = wrap.onpointerup = null; }; };
  wrap.onkeydown = (e) => { if (e.key === 'ArrowRight' || e.key === 'ArrowLeft') { e.preventDefault(); scrollEl.scrollLeft += (e.key === 'ArrowRight' ? 4 : -4) * view.bw; } };
  scrollEl.addEventListener('scroll', draw, { passive: true });
  requestAnimationFrame(draw);
  return wrap;
}

// ------------------------------------------------------------------------------------------------ toolbar

function toolbar() {
  const bar = el('div', { className: 'pl-toolbar row' });
  const button = (text, title, fn, extra = {}) => el('button', { type: 'button', textContent: text, title, 'aria-label': title, onclick: fn, ...extra });
  if (S.moduleStack.length) bar.append(button('← Song', 'Leave the module and show the song again', () => setModuleLevel(0)), el('b', { textContent: `Module ${S.moduleStack.at(-1).instance}` }));
  // on a phone Play and Stop are in the top row, and the tools that are used less stand behind More: the row stays one line
  const rest = frame() ? el('div', { hidden: true }) : bar;
  if (!frame()) bar.append(
    button('▶ Play', 'Build if needed, then play the song', () => previewSong()),
    button('■', 'Stop', () => { stop(); stopMix(); }),
  );
  bar.append(
    button('Play bars', 'Play only the bars chosen on the ruler', () => (S.range ? previewSong(S.range) : toast('Drag over the ruler to choose bars first.'))),
    button('+ Line', 'Add a line: a new source on its own bus', (e) => newLineMenu(e)),
    button('-', 'Narrower bars', () => { view.bw = Math.max(8, view.bw - 4); renderPlaylist(); }),
    button('+', 'Wider bars', () => { view.bw = Math.min(96, view.bw + 4); renderPlaylist(); }),
  );
  rest.append(
    button(view.routing ? 'Routing: on' : 'Routing: off', 'Show how the lines connect: cables to their bus, sends and sidechain keys', () => { view.routing = !view.routing; renderPlaylist(); }, { 'aria-pressed': String(view.routing) }),
    button('Open all', 'Open every line to show its chain', () => { for (const l of model.lines) view.open.add(l.id); renderPlaylist(); }),
    button('Close all', 'Close every line', () => { view.open.clear(); renderPlaylist(); }),
    button('WAV', 'Download the built song as WAV', () => { const t = masterTake(); if (t) download(t, 'wav'); else toast('Build the song first.'); }),
    ...(gs.hasScore() ? [
      button(gs.scoreState.show ? 'States: on' : 'States', 'The game score: levels of the lines in each music state', () => { gs.scoreState.show = !gs.scoreState.show; renderPlaylist(); }, { 'aria-pressed': String(gs.scoreState.show) }),
      el('label', { className: 'pl-snap' }, [document.createTextNode('State overlay '), (() => {
        const s = el('select', { 'aria-label': 'State overlay: dim the lines that are off in a state' }, [el('option', { value: '', textContent: 'none' }), ...gs.states().map((id) => el('option', { value: id, textContent: id, selected: id === gs.scoreState.overlay }))]);
        s.onchange = () => { gs.scoreState.overlay = s.value || null; renderPlaylist(); };
        return s;
      })()]),
      button('Hear state', 'Play the built stems of the chosen state (the score has to be built; nothing is rendered here)', () => (gs.scoreState.overlay ? gs.auditionState(gs.scoreState.overlay) : toast('Choose a state in the overlay first.'))),
      button('Stop state', 'Stop the state audition', () => gs.stopAudition()),
    ] : []),
  );
  bar.append(
    el('label', { className: 'pl-snap' }, [document.createTextNode('Snap '), (() => {
      const words = { beat: 'beat', half: '1/2 beat', quarter: '1/4 beat' };
      const s = el('select', { 'aria-label': 'Snap to bars' }, [...(act.finePlaces() ? Object.keys(words) : []), 1, 2, 4, 8].map((n) =>
        el('option', { value: String(n), textContent: words[n] ?? (n === 1 ? 'bar' : `${n} bars`), selected: n === view.snap })));
      s.onchange = () => { view.snap = words[s.value] ? s.value : Number(s.value); };
      return s;
    })()]),
  );
  // on a phone the search takes a third of the row: it is shown once it is asked for
  if (!frame() || view.finding || view.search) bar.append(searchField());
  else rest.append(button('Find a line…', 'Show only the lines with a name', () => {
    view.finding = true; renderPlaylist(); document.querySelector('#b-playlist .pl-find')?.focus();
  }));
  if (frame() === 'rail') rest.append(button(view.tempo ? 'Hide the tempo lane' : 'Tempo and meter', 'The tempo and the meter of the song', () => {
    view.tempo = !view.tempo; renderPlaylist();
  }));
  if (behaviour('layout') === 'nectar') rest.append(button('Arrangement', 'Open the Arrangement view of the same song', async () => (await import('./panels.js')).setBottomTab('arr')));
  if (rest !== bar) bar.append(button('More ▾', 'More tools of the Playlist', (e) => {
    e.stopPropagation();   // the click would reach the window, which closes a menu
    const r = e.currentTarget.getBoundingClientRect(), tools = [...rest.querySelectorAll('button')];
    showMenu(r.left, r.bottom, tools.map((b) => ({ label: b.textContent, fn: () => b.click() })));
  }));
  if (view.routing) bar.append(el('span', { className: 'note', textContent: 'Cables: solid is the route into a bus, dashed is a send or a sidechain key.' }));
  if (previewActive()) {
    const banner = el('div', { className: 'pl-banner', role: 'status' }, [
      el('span', { textContent: 'Preview of a mix, not the build. Mute and solo never change the song; the build ignores them.' }),
      button('Hear it', 'Play the mix of the lines that are heard (approximate: no bus or master processing)', () => playMix(model.lines, S.range, songPlaces())),
      button('Clear', 'Clear mute and solo', () => { clearPreview(); renderPlaylist(); }),
    ]);
    bar.append(banner);
  }
  return bar;
}

function newLineMenu(event) {
  const r = event.currentTarget.getBoundingClientRect();
  const types = sourceTypes(Object.values(S.tpl || {})), item = (t) => ({ label: `New ${t} line`, fn: () => act.newLine(t, model.terminals[0]) });
  const first = act.FIRST_SOURCES.filter((t) => types.includes(t));
  showMenu(r.left, r.bottom, [...first.map(item), { label: 'Another source', children: types.filter((t) => !first.includes(t)).map(item) }]);
}

// ------------------------------------------------------------------------------------------------ states (game score)

function statesMatrix() {
  const def = gs.scoreState.def, map = gs.layerMap(model);
  const wrap = el('div', { className: 'pl-states', role: 'region', 'aria-label': 'States of the game score' });
  const table = el('table');
  const head = el('tr', {}, [el('th', { textContent: 'Layer' }), el('th', { textContent: 'Line' })]);
  for (const s of def.states) head.append(el('th', { title: [s.stinger ? `stinger ${s.stinger}` : '', s.fallback ? `falls back to ${s.fallback}` : ''].filter(Boolean).join(', ') }, [document.createTextNode(s.id), ...(s.stinger ? [el('span', { className: 'pl-type', textContent: ` ♪${s.stinger}` })] : []), ...(s.fallback ? [el('span', { className: 'pl-type', textContent: ` →${s.fallback}` })] : [])]));
  table.append(head);
  for (const layer of def.layers) {
    const line = map.get(layer.id);
    const row = el('tr', {}, [el('td', { textContent: layer.id }), el('td', { className: line ? '' : 'pl-warn', textContent: line ? line.name : `block ${layer.block} is not in the song` })]);
    for (const s of def.states) {
      const value = gs.levelOf(s.id, layer.id);
      const cell = el('button', { type: 'button', className: 'pl-cell', title: `${layer.id} in ${s.id}: ${value}. Click to change.`, 'aria-label': `Level of ${layer.id} in ${s.id}: ${value}` }, [el('span', { className: 'pl-cellbar', style: `width:${Math.round(value * 100)}%` }), el('span', { className: 'pl-cellval', textContent: value ? String(value) : '·' })]);
      cell.onclick = async () => {
        if (!editable()) return;
        const { ask } = await import('./ui.js');
        const input = el('input', { type: 'number', min: 0, max: 1, step: 0.05, value: String(value), 'aria-label': 'Level from 0 to 1' });
        const ok = await ask(`${layer.id} in ${s.id}`, 'A level from 0 (silent) to 1 (full). It is written to the score file.', [{ label: 'Cancel', value: false }, { label: 'Set', value: true, primary: true }], [el('label', {}, [document.createTextNode('Level'), input])]);
        if (ok && await gs.setLevel(s.id, layer.id, Number(input.value))) renderPlaylist();
      };
      row.append(el('td', {}, [cell]));
    }
    table.append(row);
  }
  wrap.append(el('div', { className: 'note', textContent: `${gs.scoreState.summary.name}: ${def.layers.length} layers, ${def.states.length} states. A level is written to ${gs.scoreState.summary.path}; build the score to hear it.` }), table);
  return wrap;
}

// ------------------------------------------------------------------------------------------------ rows

// the grid in bars: a part of a bar only where a clip may begin inside one
const gridBars = () => {
  if (typeof view.snap === 'number') return view.snap;
  return act.finePlaces() ? { beat: 1, half: 0.5, quarter: 0.25 }[view.snap] / barBeats() : 1;
};
const wholeGrid = () => Math.max(1, gridBars());
// the smallest step of a drag with Alt: a sixteenth of a beat, or a bar where a clip begins on one
const freeStep = () => (act.finePlaces() ? 1 / 16 / barBeats() : 1);
/** The place on the grid at or before a place in bars. */
const onGrid = (at) => { const step = gridBars(); return step >= 1 ? Math.max(1, snapBar(Math.floor(at + 1e-9), step)) : 1 + Math.floor((at - 1) / step + 1e-6) * step; };
const leftOf = (bar) => `${axis.x(bar)}px`;
const widthOf = (bar, bars) => `${axis.width(bar, bars)}px`;
/** A track of the view, with its bar lines. */
const trackOf = (className, W) => { const track = el('div', { className, style: `width:${W}px` }); drawBarLines(track, axis, songBars); return track; };

/** The later tempos and meters of the song, above the ruler. */
function tempoRow() {
  const row = el('div', { className: 'pl-row pl-tempo-row' }), { track, label } = tempoLane(axis, songBars, 'pl-tempo-lane');
  label.className = 'pl-label tempo-lane-label';
  row.append(label);
  if (view.routing) row.append(el('div', { className: 'pl-gutter' }));
  row.append(track);
  return row;
}

function rulerRow(W) {
  const row = el('div', { className: 'pl-row pl-ruler-row' });
  row.append(el('div', { className: 'pl-label pl-corner', textContent: 'Lines' }));
  if (view.routing) row.append(el('div', { className: 'pl-gutter', textContent: 'routing' }));
  const ruler = el('div', { className: 'pl-ruler', style: `width:${W}px` });
  drawBarLines(ruler, axis, songBars);
  for (const bar of labelledBars(axis, songBars, view.bw < 28 ? 4 : 2)) {
    const meter = !axis.even && axis.places.meterAt(bar).join('/'), changed = meter && (bar === 1 || meter !== axis.places.meterAt(bar - 1).join('/'));
    // about 6px a letter at this size: the seconds only where the whole line fits between two labels
    const room = (axis.x(bar + 2) - axis.x(bar)) / 6, long = `bar ${bar} | ${Math.round(axis.places.secondsAt(bar))}s${changed ? ` | ${meter}` : ''}`;
    const text = long.length <= room ? long : `bar ${bar}${changed ? ` | ${meter}` : ''}`;
    ruler.append(el('span', { textContent: text, style: `left:${leftOf(bar)};width:${widthOf(bar, 2)}`, 'data-bar': bar }));
  }
  const strip = el('div', { className: 'arr-sections', 'aria-label': 'Sections of the song' });
  drawSections(strip, axis);
  ruler.append(strip);
  const range = el('div', { className: 'pl-range' });
  if (S.range) { range.style.left = leftOf(S.range.firstBar); range.style.width = widthOf(S.range.firstBar, S.range.bars); }
  const loop = el('div', { className: 'pl-loop', id: 'pl-loop' });
  const head = el('div', { className: 'pl-playhead', id: 'pl-playhead' });
  ruler.append(range, loop, head, ...[startMark((bar) => axis.x(bar))].filter(Boolean));
  markSection(ruler, (e) => barOfRuler(axis, ruler, e), (e) => sectionAt(sectionsOf(), barOfRuler(axis, ruler, e)));
  ruler.tabIndex = 0;
  ruler.setAttribute('role', 'group');
  ruler.setAttribute('aria-label', 'Ruler of the song in bars. The context menu key opens the menu for sections.');
  ruler.onpointerdown = (e) => {
    if (e.button !== 0) return;
    const rect = ruler.getBoundingClientRect();
    const at = (ev) => Math.max(1, Math.min(songBars, axis.barIn(ev.clientX - rect.left)));
    const first = at(e), shift = e.shiftKey;
    ruler.setPointerCapture(e.pointerId);
    let last = first;
    ruler.onpointermove = (ev) => { last = at(ev); const a = Math.min(first, last), b = Math.max(first, last); range.style.left = leftOf(a); range.style.width = widthOf(a, b - a + 1); };
    ruler.onpointerup = (ev) => {
      ruler.onpointermove = ruler.onpointerup = null;
      last = at(ev);
      const a = Math.min(first, last), b = Math.max(first, last);
      const dur = playerState().duration;
      const playing = playerState();
      const at0 = takeSecondsOf(a, songPlaces(), firstBarOf(playing.take), dur);   // the time in the take that is playing (null: that bar is not in it)
      if (a === b && !shift) {
        S.range = null;
        if (!playing.playing) { placeClicked(a); notify(); return; }   // it stands still: the next Play starts here
        if (!dur) toast('Play the song once to move around in it.');
        else if (at0 === null) toast('That bar is not in the bars that were played. Play the song, or those bars, once.');
        else seekFraction(at0 / dur);
        notify();
        return;
      }
      S.range = { firstBar: a, bars: b - a + 1 };
      if (shift && dur && at0 !== null) setLoopRegion([at0 / dur, Math.min(1, (at0 + songPlaces().lengthOf(a, b - a + 1)) / dur)]);
      notify();
    };
  };
  row.append(ruler);
  return row;
}

// ---- a song with many lines (web/lib/many-lines.mjs): closed groups, blocks of 16, the search, only what sounds ----

let telling = false;   // this view itself says what sounds: it is being drawn already
const clipsOf = (line) => line.clips.map((c) => ({ start: c.at, length: c.length || songBars - c.at + 1 }));

// before the rows are drawn: whether the song folds, and the group of a new sound opens
function followMany() {
  view.groups.folds = foldsAt(many.choice, model.lines.length, many.from);
  const ids = model.lines.map((l) => l.id), added = new Set(ids.filter((id) => !view.known.has(id)));
  if (view.groups.folds && added.size && added.size < ids.length) for (const g of shownGroups()) if (g.lines.some((id) => added.has(id))) view.groups.set(g.title, true);
  view.known = new Set(ids);
  readSounding(view.soundingAt === null ? 1 : view.soundingAt / 4);
}

// tells the mixer too which blocks have a clip at a bar; true when it is something else than before
function readSounding(bar) {
  view.soundingAt = Math.floor(bar * 4);
  const lines = many.choice === 'sounding' ? model.lines.filter((l) => soundsAt(clipsOf(l), bar)) : null;
  const blocks = lines && new Set(lines.flatMap(blocksOf));
  const same = blocks === null ? many.sounding === null : many.sounding !== null && blocks.size === many.sounding.size && [...blocks].every((b) => many.sounding.has(b));
  if (same) return false;
  telling = true;
  try { useSounding(blocks); } finally { telling = false; }
  return true;
}
const blocksOf = (line) => [...line.chain, ...line.sources.map((s) => s.block)].filter(Boolean);

// the groups as they are shown: while the lines are folded, lines that are in no group of the song stand in blocks
function shownGroups() {
  if (!view.groups.folds) return model.groups;
  const own = new Map(), groupOf = new Map();
  for (const g of model.groups.filter((x) => x.custom)) { if (!own.has(g.title)) own.set(g.title, g); for (const id of g.lines) if (!groupOf.has(id)) groupOf.set(id, g.title); }
  let number = 0;
  const lines = model.lines.map((l) => (groupOf.has(l.id) ? { group: groupOf.get(l.id), number: 0 } : { number: ++number }));
  return parts(lines).map((p) => (p.block ? { title: p.title, custom: false, partial: false, block: true, lines: p.lines.map((i) => model.lines[i].id) } : own.get(p.title)));
}

function showsLine(title, line) {
  const kept = view.focus === line.id || preview.solo.has(line.id);
  const only = view.search ? matches(view.search, [line.name, ...blocksOf(line)]) : many.choice === 'sounding' ? kept || blocksOf(line).some((b) => many.sounding?.has(b)) : null;
  return shows(view.groups.folds, view.groups.isOpen(title), kept, only);
}

// M or S of a group: all of its lines
function groupMark(kind, lines) {
  const set = kind === 'solo' ? preview.solo : preview.muted, all = lines.every((l) => set.has(l.id));
  for (const line of lines) if (set.has(line.id) === all) togglePreview(kind, line.id);
  renderPlaylist();
}

function groupKeys(g, lines) {
  return [['mute', 'M', preview.muted], ['solo', 'S', preview.solo]].map(([kind, text, set]) => {
    const on = lines.every((l) => set.has(l.id));
    const key = el('button', { type: 'button', className: `pl-ms${on ? ' on' : ''}`, textContent: text, title: `${kind === 'mute' ? 'Mute' : 'Solo'} all lines of the group, in the preview only`,
      'aria-label': `${kind === 'mute' ? 'Mute' : 'Solo'} group ${g.title}`, 'aria-pressed': String(on), onclick: (e) => { e.stopPropagation(); groupMark(kind, lines); } });
    key.dataset.focusName = `${kind} group ${g.title}`;
    return key;
  });
}

const smallBars = (lines) => smallClips(lines.map(clipsOf)).map((c) => {
  const left = axis.x(c.start);
  return el('i', { className: 'pl-small', style: `left:${left}px;width:${Math.max(1, axis.x(c.start + c.length) - left - 0.5)}px;top:${(c.band * 100) / BANDS}%` });
});

// the field that finds a line by its name or by one of its blocks; Esc empties it
function searchField() {
  const find = el('input', { type: 'search', className: 'pl-find', value: view.search, placeholder: 'Find a line', 'aria-label': 'Find a line' });
  find.dataset.focusName = 'find a line';
  find.oninput = () => {
    view.search = find.value.trim();
    const [from, to] = [find.selectionStart, find.selectionEnd], typed = find.value;
    renderPlaylist();
    const next = document.querySelector('#b-playlist .pl-find');
    if (next) { next.value = typed; next.focus(); next.setSelectionRange(from, to); }
  };
  find.onkeydown = (e) => { e.stopPropagation(); if (e.key === 'Escape' && find.value) { e.preventDefault(); find.value = ''; find.oninput(); } };
  return find;
}

function groupRow(g, W) {
  const folded = !view.groups.isOpen(g.title), lines = g.lines.map(lineOfId).filter(Boolean);
  // one open group over all the lines says nothing: the frame of a phone lying down leaves its row out (phone-frame.css)
  const row = el('div', { className: `pl-row pl-group${!folded && shownGroups().length === 1 ? ' pl-only' : ''}` });
  if (g.custom) setBlockColour(row, groupColour(g.id));
  const label = el('div', { className: 'pl-label', title: g.custom ? 'A group of the song (the same group as in Nodes)' : 'A group computed from the song' });
  const tg = el('button', { type: 'button', className: 'pl-fold', textContent: folded ? '▸' : '▾', 'aria-expanded': String(!folded), 'aria-label': `${g.title}: ${folded ? 'show' : 'hide'} its lines`, onclick: () => { view.groups.set(g.title, folded); renderPlaylist(); } });
  tg.dataset.focusName = `group ${g.title}`;
  label.append(tg, el('span', { className: 'pl-name', textContent: g.title }), el('span', { className: 'pl-count', textContent: `${g.lines.length}${g.partial ? ' *' : ''}` }));
  if (lines.length && !g.partial && (folded || view.groups.folds)) label.append(...groupKeys(g, lines));
  label.oncontextmenu = (e) => { e.preventDefault(); groupMenu(e, g); };
  row.append(label);
  if (view.routing) row.append(el('div', { className: 'pl-gutter' }));
  row.append(el('div', { className: 'pl-track', style: `width:${W}px` }, folded && !g.partial ? smallBars(lines) : []));
  return row;
}

function groupMenu(e, g) {
  if (!editable()) return;
  const items = [{
    label: 'Rename group…',
    fn: async () => {
      const name = await askName('Rename group', g.title);
      if (!name) return;
      if (g.custom && g.id) act.renameGroup(g.id, name);
      else toast('This group is computed; select its lines and use Group to make it one of the song.');
    },
  }];
  if (g.custom && g.id) items.push({ label: 'Ungroup', danger: true, fn: () => act.ungroup(g.id) });
  else items.push({ label: 'Make this a group of the song', fn: () => { act.groupLines(g.lines.map(lineOfId).filter(Boolean), g.title); } });
  showMenu(e.clientX, e.clientY, items, { plan: 'plain' });
}

async function askName(title, value) {
  const target = documentTarget(S);
  const { ask } = await import('./ui.js');
  const input = el('input', { type: 'text', value, 'aria-label': title });
  const ok = await ask(title, '', [{ label: 'Cancel', value: false }, { label: 'OK', value: true, primary: true }], [el('label', {}, [document.createTextNode('Name'), input])]);
  if (ok && !sameTarget(target, documentTarget(S))) { toast(staleTargetMessage(target)); return null; }
  return ok ? input.value.trim() : null;
}

function appendLine(rows, line, W) {
  rows.append(lineRow(line, W));
  if (!view.open.has(line.id)) return;
  // opened: the sources (with the effects between them and the bus), the note side, the chain, the lanes
  for (const s of line.sources) {
    if (s.block) { rows.append(blockRow(s.block, W, 'source', line)); rows.append(...extraRows(s.block, W)); }
    for (const pre of s.pre) rows.append(blockRow(pre, W, 'chain', line));
  }
  for (const side of line.noteSides) for (const step of side.steps) rows.append(blockRow(step, W, 'note', line, side.steps.length > 0 && model.sharedNotes.includes(step)));
  line.chain.forEach((b, i) => { if (!line.sources.some((s) => s.pre.includes(b))) rows.append(blockRow(b, W, 'chain', line, false, i)); });
  for (const lane of line.lanes) rows.append(blockRow(lane, W, 'lane', line));
  const blocks = [...new Set([...line.sources.flatMap((s) => [s.block, ...s.pre]), ...line.chain].filter(Boolean))];
  for (const block of blocks) rows.append(...autoRows(block, W));
}

async function editAutomation(n, name, text) {
  const result = await openAutomationEditor({ type: n.tpl, name, title: n.title + ' ' + name, text, bars: songBars, tempo: S.doc?.project?.tempo, block: n.id });
  if (result !== undefined) await act.setAutomation(n.id, name, result);
}

/** One row for each parameter of a block that carries an automation: its curve over the bars; a click opens the curve editor. */
function autoRows(block, W) {
  const n = nodeOf(block);
  if (!n) return [];
  const start = curveStart(activeDoc()?.blocks ?? [], block);   // the bars of a curve count from the start of its block
  return automatedParams(n).map((p) => {
    const row = el('div', { className: 'pl-row pl-sub pl-auto', 'data-block': block, 'data-automation': `${block}.${p.name}` });
    const label = el('div', { className: 'pl-label', title: 'Click to edit the curve of ' + p.name }, [el('span', { className: 'pl-indent' }), el('span', { className: 'pl-name', textContent: block + ' · ' + p.name }), el('span', { className: 'pl-type', textContent: p.kind })]);
    label.tabIndex = 0;
    label.onclick = () => editable() && editAutomation(n, p.name, p.text);
    label.onkeydown = (e) => { if (e.key === 'Enter' && editable()) editAutomation(n, p.name, p.text); };
    row.append(label);
    if (view.routing) row.append(el('div', { className: 'pl-gutter' }));
    const track = trackOf('pl-track pl-curve', W);
    const H = 24, ns = 'http://www.w3.org/2000/svg';
    const svg = document.createElementNS(ns, 'svg');
    svg.setAttribute('width', String(W)); svg.setAttribute('height', String(H)); svg.setAttribute('aria-hidden', 'true');
    const d = curvePath(p.points, p.range, (bar) => axis.x(start + bar - 1), W, H);
    if (d) { const path = document.createElementNS(ns, 'path'); path.setAttribute('d', d); path.setAttribute('class', 'pl-curve-line'); svg.append(path); }
    else { const text = document.createElementNS(ns, 'text'); text.setAttribute('x', '6'); text.setAttribute('y', '16'); text.textContent = p.text; text.setAttribute('class', 'pl-curve-text'); svg.append(text); }
    track.append(svg);
    track.onclick = () => editable() && editAutomation(n, p.name, p.text);
    row.append(track);
    return row;
  });
}

function lineRow(line, W) {
  const open = view.open.has(line.id);
  const row = el('div', { className: `pl-row pl-line ${line.status ? `st-${line.status.replace(/\s/g, '-')}` : ''}${view.focus === line.id ? ' sel' : ''}`, 'data-line': line.id });
  setBlockColour(row, lineColour(line));
  const label = el('div', { className: 'pl-label' });
  const tg = el('button', { type: 'button', className: 'pl-fold', textContent: open ? '▾' : '▸', 'aria-expanded': String(open), 'aria-label': `${line.name}: ${open ? 'close' : 'open'} its chain`, onclick: (e) => { e.stopPropagation(); if (open) view.open.delete(line.id); else view.open.add(line.id); renderPlaylist(); } });
  tg.dataset.focusName = `chain ${line.id}`;
  const name = el('span', { className: 'pl-name', textContent: line.name, title: `${line.name}${line.customName ? ' (named in the song)' : ''}` });
  const mute = el('button', { type: 'button', className: `pl-ms${preview.muted.has(line.id) ? ' on' : ''}`, textContent: 'M', title: 'Mute in the preview only (never changes the song)', 'aria-label': `Mute ${line.name}`, 'aria-pressed': String(preview.muted.has(line.id)), onclick: (e) => { e.stopPropagation(); togglePreview('mute', line.id); renderPlaylist(); } });
  const solo = el('button', { type: 'button', className: `pl-ms${preview.solo.has(line.id) ? ' on' : ''}`, textContent: 'S', title: 'Solo in the preview only (never changes the song)', 'aria-label': `Solo ${line.name}`, 'aria-pressed': String(preview.solo.has(line.id)), onclick: (e) => { e.stopPropagation(); togglePreview('solo', line.id); renderPlaylist(); } });
  label.append(tg, name, el('span', { className: 'pl-badge', textContent: line.status || '' }));
  const level = gs.hasScore() && gs.scoreState.overlay ? gs.lineLevel(model, line, gs.scoreState.overlay) : null;
  if (level !== null) { label.append(el('span', { className: 'pl-level', title: `Level ${level} in the state ${gs.scoreState.overlay}`, 'aria-label': `Level ${level} in ${gs.scoreState.overlay}` }, [el('span', { style: `width:${Math.round(level * 100)}%` })])); if (level === 0) row.classList.add('state-off'); }
  label.append(mute, solo);
  label.onclick = () => selectLine(line);
  label.ondblclick = async () => { if (!editable()) return; const v = await askName('Name of the line', line.name); if (v !== null) act.renameLine(line, v); };
  markThing(label, 'playlist-line', (e, hit) => lineItems(e, line, hit));
  label.tabIndex = 0;
  label.setAttribute('role', 'button');
  label.dataset.focusName = `line ${line.id}`;
  label.setAttribute('aria-label', 'Line ' + line.name + (line.status ? ', ' + line.status : '') + '. Enter selects it, the arrow keys open and close its chain, F2 renames it, Alt with the up and down arrows moves it.');
  label.onkeydown = (e) => lineKeys(e, line);
  row.append(label);
  if (view.routing) row.append(gutterCell(line));
  const track = trackOf('pl-track', W);
  for (const clip of line.clips) track.append(clipEl(clip, line));
  // a closed line of a sequencer shows its patterns as clips: they are what is moved and placed there
  if (!open && behaviour('layout') === 'nectar') for (const s of line.sources) if (nodeOf(s.block)?.tpl === 'sequencer') sequencerClips(track, nodeOf(s.block));
  trackDraw(track, line);
  wireDrop(track, line);
  row.append(track);
  if (preview.muted.has(line.id) || (preview.solo.size && !preview.solo.has(line.id))) row.classList.add('muted');
  return row;
}

const lineHead = (line) => line.chain.at(-1) || line.sources.find((s) => s.block)?.block || null;
function selectLine(line, additive = false) {
  view.focus = line.id;
  const id = lineHead(line);
  if (id) select(id, additive);
  notify();
}

/** Where a menu opens when the event has no pointer (a key or a long press): the pointer, else the corner of the thing. */
function placeOf(e, hit) {
  const x = e?.clientX ?? e?.x, y = e?.clientY ?? e?.y;
  if (typeof x === 'number' && typeof y === 'number') return { clientX: x, clientY: y };
  const r = hit?.getBoundingClientRect?.();
  return { clientX: r ? r.left : 40, clientY: r ? r.bottom : 40 };
}
/** A row that changes the song is grey when the song cannot be edited, with the reason. */
const ed = (item) => (editable() ? item : { ...item, disabled: true, reason: 'The song is read-only' });
const toggleChain = (line) => { if (view.open.has(line.id)) view.open.delete(line.id); else view.open.add(line.id); renderPlaylist(); };

/** The items of the menu of a line of the Playlist, in any order: the plan `playlist-line` puts them in place. */
function lineItems(e, line, hit) {
  const at = placeOf(e, hit), head = lineHead(line);
  const muted = preview.muted.has(line.id), soloed = preview.solo.has(line.id);
  const buses = (sends) => busTargets(line, sends);
  return [
    { label: view.open.has(line.id) ? 'Close the chain' : 'Open the chain', fn: () => toggleChain(line) },
    { label: 'Show on the board', fn: () => { const n = nodeOf(head); if (n) focusNode(n); } },
    { label: 'Show in the source editor', fn: () => { const n = nodeOf(head); if (n) gotoSource(n); } },
    { label: muted ? 'Unmute (preview)' : 'Mute (preview)', fn: () => { togglePreview('mute', line.id); renderPlaylist(); } },
    { label: soloed ? 'Take the solo away (preview)' : 'Solo (preview)', fn: () => { togglePreview('solo', line.id); renderPlaylist(); } },
    ed({ label: 'Rename…', fn: async () => { const v = await askName('Name of the line', line.name); if (v !== null) act.renameLine(line, v); } }),
    ed({ label: 'Move up', fn: () => act.moveLine(model.lines, line, -1) }),
    ed({ label: 'Move down', fn: () => act.moveLine(model.lines, line, 1) }),
    ed({ label: 'Add effect', fn: () => effectMenu(at, head) }),
    ...(buses(false).length ? [{ label: 'Route into', children: buses(false).map((b) => ed({ label: b, fn: () => act.rerouteLine(line, b) })) }] : []),
    ...(buses(true).length ? [{ label: 'Add a send to', children: buses(true).map((b) => ed({ label: b, fn: () => act.addSend(line, b) })) }] : []),
    ed({ label: 'Group', fn: () => act.groupLines([...new Set([line, ...[...view.picked].map((id) => lineOfId(id)).filter(Boolean)])], '') }),
    ed({ label: 'Paste clip', disabled: !view.clipboard, reason: view.clipboard ? '' : 'Nothing copied yet: pick a clip and press Ctrl+C', fn: () => pasteHere(S.range?.firstBar || 1) }),
    ed({ label: 'Delete…', danger: true, fn: () => act.removeLine(line) }),
  ];
}

const busTargets = (line, sends = false) => targetsOf(flat(), line, sends);

function effectMenu(e, after) {
  const x = e.clientX, y = e.clientY;
  const types = effectTypes(Object.values(S.tpl || {})).map((t) => S.tpl[t]).sort((a, b) => a.title.localeCompare(b.title));
  showMenu(x, y, types.map((t) => ({ label: t.title || t.id, fn: () => act.insertEffect(after, t.id) })));
}

function lineKeys(e, line) {
  if (!editable()) return;
  if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); selectLine(line); }
  else if (e.altKey && e.key === 'ArrowUp') { e.preventDefault(); act.moveLine(model.lines, line, -1); }
  else if (e.altKey && e.key === 'ArrowDown') { e.preventDefault(); act.moveLine(model.lines, line, 1); }
  else if (e.key === 'ArrowRight') { view.open.add(line.id); renderPlaylist(); }
  else if (e.key === 'ArrowLeft') { view.open.delete(line.id); renderPlaylist(); }
  else if (e.key === 'F2') { e.preventDefault(); askName('Name of the line', line.name).then((v) => { if (v !== null) act.renameLine(line, v); }); }
  else if ((e.key === 'v' || e.key === 'V') && (e.ctrlKey || e.metaKey)) { e.preventDefault(); turns.run(pasteHere(lineBar(line))); }
}

/** One row of a block: a source, a chain step, a note step, a lane, the tail or the terminal bus. */
function blockRow(block, W, role, line = null, shared = false, index = 0) {
  const n = nodeOf(block);
  const row = el('div', { className: `pl-row pl-sub pl-${role}${view.focus === `block:${block}` || S.selSet?.has(block) ? ' sel' : ''}`, 'data-block': block });
  const label = el('div', { className: 'pl-label' });
  const type = el('span', { className: 'pl-type', textContent: n?.tpl || '' });
  label.append(el('span', { className: 'pl-indent' }), el('span', { className: 'pl-name', textContent: block, title: `${block}: ${n?.tpl || ''}${shared ? ' (shared by several lines)' : ''}` }), type);
  if (shared) label.append(el('span', { className: 'pl-badge', textContent: 'shared' }));
  const status = mapStatus(n);
  if (status) label.append(el('span', { className: `pl-badge st-${status.replace(/\s/g, '-')}`, textContent: status }));
  if ((n?.flags || []).includes('disabled')) label.classList.add('off');
  label.onclick = () => { view.focus = `block:${block}`; select(block); notify(); };
  markThing(label, 'playlist-chain', (e, hit) => blockItems(e, block, role, line, hit));
  label.tabIndex = 0;
  label.setAttribute('role', 'button');
  label.dataset.focusName = `${role} ${block}`;
  label.setAttribute('aria-label', block + ', ' + (n?.tpl || 'block') + (status ? ', ' + status : '') + '. Enter selects it' + (role === 'chain' ? ', Delete takes it out of the chain' : '') + '.');
  label.onkeydown = (e) => { if (e.key === 'Enter') { select(block); notify(); } else if (e.key === 'Delete' && role === 'chain' && editable()) act.bypassEffect(block); };
  row.append(label);
  if (view.routing) row.append(el('div', { className: 'pl-gutter' }));
  const track = trackOf('pl-track', W);
  const parts = n?.parts?.length ? n.parts.map((p, i) => ({ block, index: i, at: p.at, length: Number(p.length) > 0 ? Number(p.length) : null, auto: !(Number(p.length) > 0), name: p.name || '' })) : [{ block, index: 0, at: 1, length: Number(n?.params?.bars) > 0 ? Number(n.params.bars) : songBars, auto: false, name: '', implicit: true }];
  // clips with places inside a bar are those of the line; the notes that place them show the bars they cover
  const placed = (line?.clips ?? []).filter((c) => c.fine), own = placed.filter((c) => c.block === block), shown = own.length ? own : parts;
  if (role === 'source' || (role === 'note' && !placed.length) || role === 'lane') for (const clip of shown) track.append(clipEl(clip, line || null, role));
  else track.append(rangeBar(parts, status));
  row.append(track);
  return row;
}

/** Rows under a source: the pattern sections of a drums song, the lanes of a sequencer, the patterns and channels of a tracker. */
function extraRows(block, W) {
  const n = nodeOf(block);
  if (!n) return [];
  const first = n.parts?.[0]?.at || 1;
  const end = n.parts?.length ? Math.max(...n.parts.map((p) => p.at + (Number(p.length) || 0) - 1)) : songBars;
  const rows = [];
  const subRow = (label, kind) => {
    const row = el('div', { className: 'pl-row pl-sub pl-' + kind, 'data-block': block });
    row.append(el('div', { className: 'pl-label' }, [el('span', { className: 'pl-indent' }), el('span', { className: 'pl-name', textContent: label }), el('span', { className: 'pl-type', textContent: kind })]));
    if (view.routing) row.append(el('div', { className: 'pl-gutter' }));
    const track = trackOf('pl-track', W);
    row.append(track);
    return { row, track };
  };
  if (n.tpl === 'drums' && String(n.params.song || '').trim()) {
    const { entries } = parseSong(n.params.song);
    const cycle = entries.reduce((sum, e) => sum + e.bars, 0);
    if (entries.length && cycle) {
      const { row, track } = subRow(block + ' patterns', 'patterns');
      // placements restart: the song of patterns begins again in every clip; the pieces of the first one are those that change it
      const stretches = clipPlaces(n.parts, n.params)?.map((p) => [first + p.offset, first + p.offset + p.bars - 1]) ?? [[first, end]];
      for (const [nth, [from, to]] of stretches.entries()) for (let at = from, cycleNo = nth; at <= Math.min(to, 256); cycleNo++) {
        for (const [i, e] of entries.entries()) {
          if (at > Math.min(to, 256)) break;
          const piece = el('div', { className: 'pl-pattern', title: e.name + ': ' + e.bars + (e.bars === 1 ? ' bar' : ' bars') + ', from bar ' + at + (cycleNo ? ' (the song repeats)' : '. Drag to move, drag the right edge to resize, right-click for more.'), textContent: e.name });
          piece.style.left = leftOf(at); piece.style.width = widthOf(at, Math.min(e.bars, to - at + 1));
          piece.style.setProperty('--pattern', 'var(--sectl-' + colourOf(e.name) + ', var(--acc))');
          if (cycleNo === 0) {
            piece.classList.add('editable');
            piece.onpointerdown = (ev) => patternDrag(ev, piece, n, entries, i, first);
            piece.oncontextmenu = (ev) => { ev.preventDefault(); ev.stopPropagation(); patternMenu(ev, n, entries, i); };
            piece.tabIndex = 0;
            piece.setAttribute('role', 'button');
            piece.dataset.focusName = `section ${n.id} ${e.name}`;
            piece.setAttribute('aria-label', 'Section ' + e.name + ', ' + e.bars + (e.bars === 1 ? ' bar' : ' bars') + '. Left and right arrows move it, with Shift they resize it, Delete removes it.');
            piece.onkeydown = (ev) => patternKeys(ev, n, entries, i);
          }
          track.append(piece);
          at += e.bars;
        }
      }
      track.oncontextmenu = (ev) => { if (ev.target === track) { ev.preventDefault(); patternMenu(ev, n, entries, -1); } };
      rows.push(row);
    }
  }
  if (n.tpl === 'tracker') rows.push(...trackerRows(n, { subRow, axis, first, colour: colourOf, select: (id) => { select(id); notify(); } }));
  if (n.tpl === 'sequencer') {
    const doc = activeDoc();
    const own = blockLines(doc.text, n.line), file = sequenceText(n);
    // the lanes are in the block, the patterns and the clips in the sequence: in the song, or in the file of the block
    const parsed = file === null ? parseSequencer(own) : { ...parseSequencer(file.split('\n')), lanes: parseSequencer(own).lanes };
    const lanes = laneClips(parsed, first);
    for (const lane of lanes) {
      const { row, track } = subRow(lane.id + ' · ' + lane.channels.join(' + '), 'lane');
      for (const c of lane.clips) {
        track.append(lanePiece(n, parsed, c, first));
      }
      track.oncontextmenu = (ev) => {
        if (ev.target !== track || !editable()) return;
        ev.preventDefault();
        const bar = axis.barIn(ev.clientX - track.getBoundingClientRect().left);
        const names = Object.entries(parsed.patterns).filter(([, p]) => p.channels.some((ch) => lane.channels.includes(ch))).map(([name]) => name);
        const laneTrack = lane.clips[0]?.track || 1;
        const add = (name) => act.editSequencerClip(n.id, 'add', { pattern: name, track: laneTrack, at: barInside(bar - first + 1), bars: parsed.patterns[name].bars });
        showMenu(ev.clientX, ev.clientY, names.map((name) => ({ label: 'Add a clip of ' + name + ' at bar ' + bar, fn: () => add(name) })));
      };
      rows.push(row);
    }
  }
  return rows;
}

const readFiles = new Map();   // the text of a sequence file, read once and again when it changed
document.addEventListener('ample:sequence-file', ({ detail }) => { readFiles.set(detail.path, detail.text); renderPlaylist(); });
document.addEventListener('ample:files-changed', () => readFiles.clear());
// a block that is shown from elsewhere (the command palette): its clip, else its row, scrolls into view when the Playlist is open
document.addEventListener('ample:reveal', ({ detail }) => requestAnimationFrame(() => {
  const rows = $('#b-playlist.on .pl-rows'), id = CSS.escape(detail);
  (rows?.querySelector(`.pl-clip[data-key^="${id}:"]`) ?? rows?.querySelector(`[data-block="${id}"]`))?.scrollIntoView({ block: 'nearest', inline: 'nearest' });
}));
/** The text of the sequence file of a block; null when the block keeps its sequence in the song. While it is read there is none, and the Playlist is drawn again when it is there. */
function sequenceText(n) {
  const path = act.sequenceFile(n);
  if (!path) return null;
  if (!readFiles.has(path)) {
    readFiles.set(path, '');
    api.get(`/api/file?path=${encodeURIComponent(path)}`).then((read) => { readFiles.set(path, read.text); renderPlaylist(); }).catch(() => { /* the build says what is wrong with the file */ });
  }
  return readFiles.get(path);
}

/** The clips of a sequencer on the closed line of its block: a piece per clip, the tracks under each other in the height of the line. */
function sequencerClips(track, n) {
  const file = sequenceText(n);
  const { seq } = parseSeq(file ?? embeddedOf(n) ?? '');
  if (!seq?.clips.length) return;
  const first = n.parts?.[0]?.at || 1, end = n.parts?.length ? Math.max(...n.parts.map((p) => p.at + (Number(p.length) || songBars) - 1)) : songBars;
  const tracks = [...new Set(seq.clips.map((c) => c.track))].sort((a, b) => a - b), height = Math.max(9, 24 / tracks.length);
  track.classList.add('has-patterns');
  track.style.minHeight = `${tracks.length * height + 6}px`;
  // the bars that are in view, with some room: a long song has thousands of clips, and a piece that nobody sees is not made
  const scroller = $('#b-playlist .pl-scroll');
  const from = scroller ? axis.barAt(scroller.scrollLeft) - 40 : 1, to = scroller ? axis.barAt(scroller.scrollLeft + scroller.clientWidth) + 40 : 400;
  const parsed = { patterns: Object.fromEntries(seq.patterns.map((p) => [p.name, p])) };
  let left = 0;
  seq.clips.forEach((c, index) => {
    const at = first + c.at - 1;
    if (at > end) return;
    if (at + c.bars < from || at > to) { left++; return; }
    const clip = { pattern: c.pattern, at, length: Math.min(c.bars, end - at + 1), index, track: c.track };
    const piece = lanePiece(n, parsed, clip, first);
    piece.style.top = `${3 + tracks.indexOf(c.track) * height}px`; piece.style.bottom = 'auto'; piece.style.height = `${height - 1}px`; piece.style.lineHeight = `${height - 3}px`;
    const colour = seq.patterns.find((p) => p.name === c.pattern)?.color;
    if (colour) piece.style.setProperty('--pattern', colour);
    track.append(piece);
  });
  if (left) track.dataset.more = String(left);
}
const embeddedOf = (n) => {
  const lines = blockLines(activeDoc().text, n.line), open = lines.findIndex((l) => l.trim() === 'sequence {');
  if (open < 0) return null;
  const indent = lines[open].length - lines[open].trimStart().length + 2;
  const close = lines.findIndex((l, i) => i > open && l.trim() === '}' && l.length - l.trimStart().length === indent - 2);
  return lines.slice(open + 1, close < 0 ? undefined : close).map((l) => l.slice(Math.min(indent, l.length - l.trimStart().length))).join('\n');
};

/** One clip of a sequencer in the Playlist: the same piece on the closed line and on the rows of its lanes. */
function lanePiece(n, parsed, c, first) {
  const bars = 'bars ' + c.at + ' to ' + (c.at + c.length - 1);
  const piece = el('div', { className: 'pl-pattern editable', title: c.pattern + ': ' + bars + '. Drag to move, drag the right edge to resize, double-click opens the pattern.',
    textContent: c.pattern });
  piece.style.left = leftOf(c.at); piece.style.width = widthOf(c.at, c.length);
  piece.style.setProperty('--pattern', 'var(--sectl-' + colourOf(c.pattern) + ', var(--acc))');
  piece.dataset.clip = String(c.index);
  piece.dataset.block = n.id;
  piece.dataset.focusName = `piece ${n.id}:${c.index}`;
  piece.dataset.place = `piece ${n.id}@${c.at}+${c.length}/${c.track || 1}`;
  piece.onpointerdown = (ev) => laneDrag(ev, piece, n, c, first);
  piece.oncontextmenu = (ev) => {
    ev.preventDefault(); ev.stopPropagation();
    if (clipRightClick(ev, piece, !editable(), touched) === 'delete') act.editSequencerClip(n.id, 'remove',
      { index: c.index }).then((made) => { if (made && !act.sequenceFile(n)) toast(`Clip ${c.pattern} deleted (${bars}).`, undoAction()); });
    else laneClipMenu(ev, n, parsed, c, first);
  };
  piece.ondblclick = (ev) => { ev.stopPropagation(); openPattern(n, c.pattern); };
  piece.tabIndex = 0;
  piece.setAttribute('role', 'button');
  piece.setAttribute('aria-label', 'Clip ' + c.pattern + ', ' + bars
    + '. Left and right arrows move it, with Shift they resize it, up and down change its track, Delete removes it, Enter opens the pattern.');
  piece.onkeydown = (ev) => laneKeys(ev, n, c, first);
  return piece;
}
const openPattern = (n, pattern) => import('./sequencer.js').then((m) => m.openSequencer(n.id, { pattern })).catch((error) => toast(error.message || String(error)));
let wiped = false;   // the right button is wiping clips: the menu event that comes with it does nothing
/**
 * A sweep with the right button in the Nectar scheme takes every clip away that it goes over: the clips of the song, or those of one sequencer when it begins on one. They only look gone while
 * the button is down; the song is written once when it comes up, and Escape puts everything back.
 */
function wipe(event) {
  wiped = false;
  if (event.button !== 2 || event.pointerType === 'touch' || event.altKey || !editable() || mouseScheme() !== 'nectar') return;
  const clipAt = (x, y) => document.elementFromPoint(x, y)?.closest?.('.pl-clip[data-key], .pl-pattern[data-clip]') ?? null;
  const first = clipAt(event.clientX, event.clientY);
  if (first ? clipRightClick(event, first, false) === 'menu' : !event.target.classList?.contains('pl-track')) return;   // the name of a clip has its menu
  wiped = true;
  // one sweep wipes the clips of the song, or those of one sequencer: they are other edits
  const kindOf = (clip) => (clip.dataset.key ? 'song' : clip.dataset.block);
  let kind = null;
  // each clip as it was when the sweep came over it
  const checks = new Map(), here = held(() => '');
  const placeOf = ({ dataset }) => {
    const at = dataset.key?.lastIndexOf(':');
    return dataset.key ? act.placeOfClip(dataset.key.slice(0, at), Number(dataset.key.slice(at + 1))) : pieceOf(dataset.block, Number(dataset.clip));
  };
  sweepClips(event, {
    clipAt: (x, y) => {
      const clip = clipAt(x, y);
      if (!clip || kindOf(clip) !== (kind ??= kindOf(clip))) return null;
      if (!checks.has(clip)) checks.set(clip, held(() => placeOf(clip)));
      return clip;
    },
    done: async (clips) => {
      if (!here() || !clips.every((clip) => checks.get(clip)())) { clips.forEach((clip) => clip.classList.remove('wiping')); return; }
      if (kind !== 'song') await act.removeSequencerClips(kind, clips.map((c) => Number(c.dataset.clip)));
      else {
        const keys = new Set(clips.map((c) => c.dataset.key)), chosen = allClips().filter((c) => keys.has(clipKey(c)));
        const line = model?.lines.find((l) => l.clips.some((c) => clipKey(c) === clipKey(chosen[0] ?? {})));
        if (chosen.length === 1 && line) await act.deleteClip(chosen[0], line, songBars); else await act.deleteClips(chosen, songBars);
      }
      renderPlaylist();
    },
  });
}
addEventListener('ample:frame', () => renderPlaylist());
let touched = false;   // whether the last press was a finger: a long press opens the menu, it never deletes
let used = false;   // whether the last press was in the Playlist: a clip that is chosen is drawn again, and then no element has the focus
addEventListener('pointerdown', (e) => { touched = e.pointerType === 'touch'; used = !!e.target.closest?.('#b-playlist'); }, true);
const hasKeys = () => {
  const focus = document.activeElement, box = $('#b-playlist');
  return !!focus?.closest?.('#b-playlist') || (used && !!box?.offsetParent && (!focus || focus === document.body || focus.id === 'nectar-playlist'));
};

/**
 * What a drag holds, as it is at the press. The answer tells at the end whether it is still that, and says so when it is not. An edit that was on its way at the press may have
 * changed the rest of the song meanwhile.
 * @param {() => string} read what is held, in words: the places of the clips, the sections
 */
function held(read) {
  const target = documentTarget(S), was = read();
  return () => {
    const here = sameTarget(target, documentTarget(S));
    if (here && read() === was) return true;
    toast(here ? 'The song changed during the drag, so nothing was changed. Drag again.' : 'Another song was opened during the drag, so nothing was changed.');
    return false;
  };
}
const placesOf = (clips) => clips.map((c) => act.placeOfClip(c.block, c.index)).join(' ');
// a clip of a sequencer, as its sequence says it now
function pieceOf(block, index) {
  const n = nodeOf(block);
  return n ? JSON.stringify(parseSeq(sequenceText(n) ?? embeddedOf(n) ?? '').seq?.clips[index] ?? null) : '';
}

/** A drag of a pattern section of a drums song: the right edge changes its bars, the rest moves it among the sections. */
function patternDrag(ev, piece, n, entries, i, first) {
  if (ev.button !== 0 || !editable()) return;
  ev.stopPropagation();
  const edge = rightOf(ev, piece) < 7, x0 = ev.clientX, track = piece.parentElement;
  const at = first + entries.slice(0, i).reduce((sum, entry) => sum + entry.bars, 0), wide = axis.width(at, entries[i].bars);
  let d = 0, moved = false;
  const same = held(() => { const now = nodeOf(n.id); return now ? `${now.params.song} ${now.params.patterns} ${now.parts?.[0]?.at}` : ''; });
  const left = track.getBoundingClientRect().left;
  const back = () => { piece.style.transform = ''; piece.style.width = wide + 'px'; };
  follow(ev, {
    move: (m) => {
      moved = true; d = m.clientX - x0;
      if (edge) piece.style.width = Math.max(axis.width(at, 1), wide + d) + 'px'; else piece.style.transform = 'translateX(' + d + 'px)';
    },
    end: async (u) => {
      back();
      if (!moved || !same()) return;
      if (edge) await act.setDrumSong(n.id, setBars(entries, i, entries[i].bars + axis.moved(at + entries[i].bars, d)));
      else await act.setDrumSong(n.id, moveSection(entries, i, dropIndex(entries, i, axis.barAt(u.clientX - (track.isConnected ? track.getBoundingClientRect().left : left)) - first, 1)));
      renderPlaylist();
    },
    cancel: back,
  });
}

function patternMenu(e, n, entries, i) {
  if (!editable()) return;
  const names = sectionNames(parsePatterns(n.params.patterns || '').patterns);
  const items = [];
  if (i >= 0) {
    items.push(
      { label: 'Repeat this section', fn: () => act.setDrumSong(n.id, addSection(entries, entries[i].name, entries[i].bars, i + 1)) },
      { label: 'Change the pattern', children: names.map((name) => ({ label: name, fn: () => act.setDrumSong(n.id, entries.map((x, k) => (k === i ? { ...x, name } : x))) })) },
      { label: 'Remove this section', danger: true, fn: () => act.setDrumSong(n.id, removeSection(entries, i)) },
    );
  }
  items.push({ label: 'Add a section at the end', children: names.map((name) => ({ label: name, fn: () => act.setDrumSong(n.id, addSection(entries, name, 1)) })) }, { label: 'Edit the pattern grid...', fn: () => { select(n.id); notify(); } });
  showMenu(e.clientX, e.clientY, items);
}

/** A drag of a clip of a sequencer: it moves, is copied (Shift) or resized in the playlist of the block, one edit when the button comes up. */
function laneDrag(ev, piece, n, clip, first) {
  if (ev.button !== 0 || !editable()) return;
  ev.stopPropagation();
  const edge = rightOf(ev, piece) < 7, x0 = ev.clientX, end = clip.at + clip.length;
  let d = 0, moved = false, copy = false;
  const same = held(() => pieceOf(n.id, clip.index));
  const back = () => { piece.style.transform = ''; piece.style.width = widthOf(clip.at, clip.length); piece.classList.remove('copying'); };
  follow(ev, {
    move: (m) => {
      if (!moved && !isDrag(x0, m.clientX)) return;
      moved = true; copy ||= !edge && m.shiftKey && shiftDrag({ scheme: mouseScheme(), view: 'playlist' }) === 'copy';
      const step = m.altKey ? 1 : wholeGrid();
      d = Math.round(axis.moved(edge ? end : clip.at, m.clientX - x0) / step) * step;
      if (edge) piece.style.width = widthOf(clip.at, Math.max(1, clip.length + d)); else piece.style.transform = `translateX(${axis.x(clip.at + d) - axis.x(clip.at)}px)`;
      piece.classList.toggle('copying', copy);
      showTag(m, edge ? `${Math.max(1, clip.length + d)} bars` : `${copy ? 'Copy to bar' : 'bar'} ${Math.max(first, clip.at + d)}`);
    },
    end: async () => {
      back();
      if (!moved || !d || !same()) return;
      const at = barInside(clip.at - first + 1 + d);
      if (copy) await act.editSequencerClip(n.id, 'add', { pattern: clip.pattern, track: clip.track || 1, at, bars: clip.length });
      else await act.editSequencerClip(n.id, 'set', { index: clip.index, ...(edge ? { bars: barInside(clip.length + d) } : { at }) });
      renderPlaylist();
    },
    cancel: back,
  });
}

const nameOf = (e) => e.currentTarget.dataset.focusName;

function patternKeys(e, n, entries, i) {
  if (!editable()) return;
  if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') {
    e.preventDefault();
    const d = e.key === 'ArrowRight' ? 1 : -1;
    turns.run(act.setDrumSong(n.id, e.shiftKey ? setBars(entries, i, entries[i].bars + d) : moveSection(entries, i, i + d)));
  } else if (e.key === 'Delete' || e.key === 'Backspace') { e.preventDefault(); turns.run(act.setDrumSong(n.id, removeSection(entries, i)), nameOf(e)); }
}

function laneKeys(e, n, clip, first) {
  if (!editable()) return;
  if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') {
    e.preventDefault();
    const d = (e.key === 'ArrowRight' ? 1 : -1) * wholeGrid();
    turns.run(act.editSequencerClip(n.id, 'set', { index: clip.index, ...(e.shiftKey ? { bars: barInside(clip.length + d) } : { at: barInside(clip.at - first + 1 + d) }) }));
  } else if (e.key === 'ArrowUp' || e.key === 'ArrowDown') {
    e.preventDefault();
    turns.run(act.editSequencerClip(n.id, 'set', { index: clip.index, track: Math.max(1, (clip.track || 1) + (e.key === 'ArrowDown' ? 1 : -1)) }));
  } else if (e.key === 'Delete' || e.key === 'Backspace') { e.preventDefault(); turns.run(act.editSequencerClip(n.id, 'remove', { index: clip.index }), nameOf(e)); }
  else if (e.key === 'Enter') { e.preventDefault(); openPattern(n, clip.pattern); }
  else if (e.key === 'ContextMenu' || (e.shiftKey && e.key === 'F10')) { e.preventDefault(); const r = e.currentTarget.getBoundingClientRect();
    laneClipMenu({ clientX: r.left, clientY: r.bottom }, n, null, clip, first); }
}

function laneClipMenu(e, n, parsed, clip, first) {
  if (!editable()) return;
  void first;
  const patterns = Object.keys(parsed?.patterns ?? {});
  showMenu(e.clientX, e.clientY, [
    { head: `${clip.pattern}, track ${clip.track || 1}` },
    { label: 'Open the pattern', fn: () => openPattern(n, clip.pattern) },
    { label: 'Duplicate after this one', fn: () => act.editSequencerClip(n.id, 'add',
      { pattern: clip.pattern, track: clip.track || 1, at: barInside(clip.at - first + 1 + clip.length), bars: clip.length }) },
    { label: 'Change the pattern', children: patterns.map((name) => ({ label: name, fn: () => act.editSequencerClip(n.id, 'set', { index: clip.index, pattern: name }) })) },
    { label: 'Delete this clip', danger: true, fn: () => act.editSequencerClip(n.id, 'remove', { index: clip.index }) },
  ], { plan: 'plain' });
}

function rangeBar(parts, status) {
  const first = Math.min(...parts.map((p) => p.at)), last = Math.max(...parts.map((p) => p.at + (p.length || songBars) - 1));
  const bar = el('div', { className: `pl-span${status ? ` st-${status.replace(/\s/g, '-')}` : ''}` });
  bar.style.left = leftOf(first);
  bar.style.width = widthOf(first, last - first + 1);
  return bar;
}

/** The items of the menu of a block row of a line (a source, a chain step, a note step), in any order: the plan `playlist-chain` puts them in place. */
function blockItems(e, block, role, line, hit) {
  const n = nodeOf(block), at = placeOf(e, hit);
  const items = [
    { label: 'Show on the board', fn: () => n && focusNode(n) },
    { label: 'Show in the source editor', fn: () => n && gotoSource(n) },
  ];
  if (n?.isModule) items.push({ label: 'Open the module', fn: () => enterModule(n) });
  const params = n ? addableParams(n) : [];
  const nameOfParam = (p) => p.name + (p.range?.unit ? ' (' + p.range.unit + ')' : '');
  if (params.length) items.push({ label: 'Automate a parameter', children: params.map((p) => ed({ label: nameOfParam(p), fn: () => editAutomation(n, p.name, n.params[p.name] ?? '') })) });
  if (n && (n.tpl === 'midi-clip' || role === 'note')) items.push({ label: 'Notes in the piano roll', fn: () => openMidiNotesForBlock(n) });
  if (line) {
    if (role === 'chain' && !['bus', 'mixer', 'send', 'join', 'master'].includes(n?.tpl)) {
      const chain = line.chain;
      const place = chain.indexOf(block);
      const isStep = (id) => id && !['bus', 'mixer'].includes(nodeOf(id)?.tpl);
      const off = (n.flags || []).includes('disabled');
      items.push(
        ed({ label: 'Add effect after it', fn: () => effectMenu(at, block) }),
        ed({ label: off ? 'Switch on' : 'Bypass', fn: () => act.setBlockDisabled(block, !off) }),
        ed({ label: 'Earlier', ...(isStep(chain[place - 1]) ? {} : { disabled: true, reason: 'It is already first.' }), fn: () => act.moveEffect(line, block, -1) }),
        ed({ label: 'Later', ...(isStep(chain[place + 1]) ? {} : { disabled: true, reason: 'It is last before the bus.' }), fn: () => act.moveEffect(line, block, 1) }),
        ed({ label: 'Delete', danger: true, fn: () => act.bypassEffect(block) }),
      );
      if ((n.ins || []).some((i) => i[0] === 'key')) {
        const others = model.lines.filter((l) => l !== line);
        items.push(
          { label: 'Sidechain from line', children: others.map((l) => ed({ label: l.name, fn: () => act.setKey(l, block) })) },
          ed({ label: 'Clear the sidechain', fn: () => act.setKey(null, block) }),
        );
      }
    } else if (role === 'chain' || role === 'source') {
      items.push(ed({ label: 'Add effect after it', fn: () => effectMenu(at, block) }));
    }
  }
  return items;
}

function masterRow(W) {
  const row = el('div', { className: 'pl-row pl-master' });
  row.append(el('div', { className: 'pl-label' }, [el('span', { className: 'pl-name', textContent: 'Master' }), el('span', { className: 'pl-type', textContent: previewActive() ? 'dimmed: the build ignores mute and solo' : 'the built song' })]));
  if (view.routing) row.append(el('div', { className: 'pl-gutter' }));
  const track = el('div', { className: `pl-track pl-wave${previewActive() ? ' dim' : ''}`, style: `width:${W}px` });
  const canvas = el('canvas', { width: Math.min(W, 4000), height: 40, 'aria-label': 'Waveform of the built song' });
  canvas.style.width = `${W}px`;
  track.append(canvas);
  row.append(track);
  const take = masterTake();
  // the peaks route gives { peaks: [...] }; the list itself was passed before, which drew nothing
  if (take) peaksOf(take, Math.min(W, 4000)).then((p) => drawPeaks(canvas, p.peaks, getComputedStyle(document.documentElement).getPropertyValue('--acc').trim())).catch(() => {});
  return row;
}

function looseRows(W) {
  const unheard = model.loose.filter((l) => !l.reader);   // a block that another one reads by its name is used
  const head = el('div', { className: 'pl-label' }, [
    el('span', { className: 'pl-name', textContent: 'Loose blocks' }),
    el('span', { className: 'pl-count', textContent: String(unheard.length) }),
  ]);
  const out = [el('div', { className: 'pl-row pl-group' }, [head, el('div', { className: 'pl-track', style: `width:${W}px` })])];
  for (const l of unheard) {
    const row = blockRow(l.block, W, 'loose');
    // the reason ends in dots where there is no room for it; the name never does before it
    const label = row.querySelector('.pl-label');
    label.append(el('span', { className: 'pl-reason', textContent: l.reason, title: l.reason }));
    label.title = `${l.block}: ${l.reason}`;
    label.setAttribute('aria-label', `${label.getAttribute('aria-label')} Loose: ${l.reason}.`);
    out.push(row);
  }
  return out;
}

// ------------------------------------------------------------------------------------------------ clips

// the clip that a drag between two places on the grid draws: with a grid inside the bar it ends at the end of the step under the mouse
const drawnBetween = (a, b) => (gridBars() < 1 ? { start: Math.min(a, b), length: Math.abs(b - a) + gridBars() } : drawnRange(a, b));

function trackDraw(track, line) {
  // a drag on an empty stretch draws a new clip on this line
  track.onpointerdown = (e) => {
    if (e.button !== 0 || e.target !== track) return;
    if (e.shiftKey) { lasso(e); return; }
    if (!editable()) return;
    const rect = track.getBoundingClientRect();
    const placeOf = (ev) => (gridBars() < 1 ? onGrid(axis.barAt(Math.max(0, ev.clientX - rect.left))) : snapBar(axis.barIn(ev.clientX - rect.left), gridBars()));
    const first = placeOf(e);
    const ghost = el('div', { className: 'pl-clip ghost' });
    ghost.style.left = leftOf(first); ghost.style.width = widthOf(first, 1);
    track.append(ghost);
    // in the Nectar scheme one click places a clip, as long as the clip of this line that was touched last
    const oneClick = mouseScheme() === 'nectar', usual = Math.max(gridBars() < 1 ? gridBars() : 1, view.lengths.get(line.id) ?? line.clips[0]?.length ?? 4);
    if (oneClick) { ghost.style.width = widthOf(first, usual); ghost.textContent = line.name; }
    let last = first, moved = false;
    const x0 = e.clientX, same = held(() => [lineHead(line), line.clips[0]?.block].map((id) => (id ? nodeOf(id)?.tpl : 'none')).join(' '));
    // a drag in either direction, also within one bar, draws a clip of at least one bar; a click without movement draws none (issue 107)
    follow(e, {
      move: (ev) => {
        if (isDrag(x0, ev.clientX)) moved = true;
        if (!moved) return;
        last = placeOf(ev);
        const drawn = drawnBetween(first, last);
        ghost.style.left = leftOf(drawn.start);
        ghost.style.width = widthOf(drawn.start, drawn.length);
        showTag(ev, `${saidSpot(drawn.start, barBeats())}, ${saidLength(drawn.length, barBeats())}`);
      },
      end: async () => {
        ghost.remove();
        if ((!moved && !oneClick) || !same()) return;
        const drawn = moved ? drawnBetween(first, last) : { start: first, length: Math.min(usual, 257 - first) };
        view.lengths.set(line.id, drawn.length);
        await act.newClip(line, drawn.start, drawn.length, songBars);
      },
      cancel: () => ghost.remove(),
    });
  };
}

/** Shift and drag on an empty stretch: a rectangle that picks every clip it touches (then they move together). */
function lasso(e) {
  const rows = $('#b-playlist .pl-rows');
  const base = rows.getBoundingClientRect();
  const x0 = e.clientX, y0 = e.clientY;
  const band = el('div', { className: 'pl-lasso', 'aria-hidden': 'true' });
  rows.append(band);
  const draw = (x, y) => { band.style.left = Math.min(x0, x) - base.left + 'px'; band.style.top = Math.min(y0, y) - base.top + 'px'; band.style.width = Math.abs(x - x0) + 'px'; band.style.height = Math.abs(y - y0) + 'px'; };
  draw(x0, y0);
  const move = (m) => draw(m.clientX, m.clientY);
  const up = (u) => {
    removeEventListener('pointermove', move); removeEventListener('pointerup', up);
    band.remove();
    const r = { l: Math.min(x0, u.clientX), r: Math.max(x0, u.clientX), t: Math.min(y0, u.clientY), b: Math.max(y0, u.clientY) };
    const keys = [...document.querySelectorAll('#b-playlist .pl-clip[data-key]')].filter((c) => { const b = c.getBoundingClientRect(); return b.left < r.r && b.right > r.l && b.top < r.b && b.bottom > r.t; }).map((c) => c.dataset.key);
    view.picked = new Set(keys);
    notify();
  };
  addEventListener('pointermove', move);
  addEventListener('pointerup', up);
}

/** Why nothing is heard in a clip, or undefined: the warning names the instrument, the clip on the screen may be the one of its notes. */
const reasonOf = (clip) => (clip.fine ? undefined : silent.get(`${clip.source}@${clip.at}`) ?? silent.get(`${clip.block}@${clip.at}`));

/** "bars 9 to 12", or "bar 9, beat 3, 4 bars long" for a clip that begins or ends inside a bar. */
const saidBars = (at, length) => (Number.isInteger(at) && Number.isInteger(length) ? `bars ${at} to ${at + length - 1}` : `${saidSpot(at, barBeats())}, ${saidLength(length, barBeats())} long`);

function clipEl(clip, line, role = 'source') {
  const n = nodeOf(clip.block), player = nodeOf(clip.source) || n;   // a clip of notes sounds as the instrument that plays them
  const length = clip.length || Math.max(1, songBars - clip.at + 1);
  const status = mapStatus(player);
  const key = clipKey(clip), empty = reasonOf(clip) ?? '';
  const gaps = empty ? [] : clip.silent ?? [];   // bars in which what gives the notes has no clip
  const b = el('button', {
    type: 'button',
    className: `pl-clip${clip.auto ? ' auto' : ''}${view.picked.has(key) ? ' picked' : ''}${status ? ` st-${status.replace(/\s/g, '-')}` : ''}`
      + `${role === 'lane' ? ' lane' : ''}${empty ? ' silent' : ''}`,
    'data-key': key,
    'data-focus-name': `clip ${key}`,
    'data-place': `${clip.block}@${clip.at}+${clip.length}`,
    title: `${clip.block}${clip.name ? ` · ${clip.name}` : ''}: ${saidBars(clip.at, length)}${clip.auto ? ' (length not known yet)' : ''}${empty ? `. No notes here. ${empty}` : ''}`,
    'aria-label': `${clip.block}${clip.name ? ` ${clip.name}` : ''}, ${saidBars(clip.at, length)}`
      + `${status ? `, ${status}` : ''}${clip.auto ? ', length not known yet' : ''}${empty ? ', no notes here' : ''}`
      + gaps.map((g) => `, no notes in ${g.length === 1 ? `bar ${g.at}` : saidBars(g.at, g.length)}`).join(''),
  });
  b.style.left = leftOf(clip.at);
  b.style.width = widthOf(clip.at, length);
  setBlockColour(b, clipColour(clip, line));
  b.append(el('span', { className: 'pl-clip-name', textContent: clip.name || clip.block }), el('span', { className: 'pl-grip', 'aria-hidden': 'true' }));
  if (empty) b.append(el('span', { className: 'pl-silent', textContent: 'no notes here' }));
  else drawNotes(b, line, clip.at, length, clip.fine ? clip.at - clip.from : Math.min(...partsAt(clip.block)), gaps);
  // an audio clip without notes shows its sound, in the colour of its block (FL); its take is the block's own
  if (!empty && !b.querySelector('.pl-notes') && player?.outs?.some((o) => o[1] === 'audio')) {
    addClipWave(b, { take: (S.build.takes || {})[player.id], block: player.id, at: clip.at, length, axis });
  }
  // a veil over those bars, under the wave (what rings out is still heard), the name and the grip
  b.prepend(...gaps.map((g) => gapEl(clip.at, g)));
  b.onclick = (e) => { e.stopPropagation(); if (e.shiftKey || e.ctrlKey || e.metaKey) { if (view.picked.has(key)) view.picked.delete(key); else view.picked.add(key); } else { view.picked = new Set([key]); } select(clip.block, e.shiftKey || e.ctrlKey); notify(); };
  b.ondblclick = (e) => {
    e.stopPropagation();
    const written = line?.noteSides.find((s) => s.instrument === (clip.source || clip.block))?.steps.find((s) => nodeOf(s)?.tpl === 'midi-clip');
    const noteBlock = written || (n?.tpl === 'midi-clip' ? clip.block : null);
    if (noteBlock) openMidiNotesForBlock(nodeOf(noteBlock)); else if (n) gotoSource(n);
  };
  markThing(b, 'playlist-clip', (e, hit) => clipItems(e, clip, line, hit));
  // the right button deletes in one mouse scheme; otherwise the event goes on to the menu of the Playlist (wireOnce in renderPlaylist)
  b.oncontextmenu = (e) => {
    if (line && clipRightClick(e, b, !editable(), touched) === 'delete') { e.preventDefault(); e.stopPropagation(); act.deleteClip(clip, line, songBars); }
  };
  b.onkeydown = (e) => clipKeys(e, clip, line, length);
  b.editClip = { clip, line, length };
  b.onpointerdown = (e) => clipDrag(e, b, clip, line, length);
  return b;
}

function gapEl(at, gap) {
  const veil = el('span', { className: 'pl-gap', title: `No notes: ${gap.by.join(', ')} ${gap.by.length === 1 ? 'has' : 'have'} no clip here`, 'aria-hidden': 'true' });
  veil.style.left = `${axis.x(gap.at) - axis.x(at) - 1}px`;   // counted inside the border of the clip
  veil.style.width = widthOf(gap.at, gap.length);
  return veil;
}

const partsAt = (block) => { const parts = nodeOf(block)?.parts ?? []; return parts.length ? parts.map((p) => p.at) : [1]; };

/** A small piano roll in a clip: the notes of the note source, when they are written in the compact form. */
function drawNotes(clipEl2, line, at, length, origin = at, gaps = []) {
  const steps = line?.noteSides.flatMap((s) => s.steps) || [];
  const src = steps.map(nodeOf).find((x) => x?.tpl === 'midi-clip' && /\d+:\d+(\.\d+)?:/.test(x.params.notes || ''));
  if (!src) return;
  const notes = String(src.params.notes).trim().replace(/^"|"$/g, '').split(/\s+/).slice(0, 4000).map(rowOfWord).filter(Boolean);
  if (!notes.length) return;
  const hidden = hiddenBars(src.params);   // the bars of its notes that the clip hides at its start
  // with `placements restart` the notes begin again at the clip of the notes that plays here
  const begins = restarts(src.params) && src.parts?.length > 1 ? src.parts.find((p) => at >= p.at && at < p.at + p.length)?.at ?? origin : origin;
  // a list with a loop goes round before its first bars are hidden
  const loop = /^\s*"?\d+:/.test(src.params.notes) ? readLoop(src.params.loop) : null;
  const ppq = Number(src.params.ppq) || 1_000_000;
  const played = heardRows(loopNotes(notes, loop, Math.ceil(hidden + at - begins + length)), hidden, { ppq, bars: ticksOfClip(src, ppq) });
  const pitches = notes.map((row) => row.pitch), lo = Math.min(...pitches), hi = Math.max(...pitches, lo + 1);
  const canvas = el('canvas', { className: 'pl-notes', width: Math.max(8, Math.round(axis.width(at, length))), height: 22, 'aria-hidden': 'true' });
  const g = canvas.getContext('2d');
  g.fillStyle = 'rgba(255,255,255,.7)';
  if (gaps.length) {
    // nothing is drawn in the bars without notes, also not the end of a note before them
    g.beginPath();
    let from = at;
    for (const gap of [...gaps, { at: at + length, length: 0 }]) {
      g.rect(axis.x(from) - axis.x(at), 0, axis.width(from, gap.at - from), canvas.height);
      from = gap.at + gap.length;
    }
    g.clip();
  }
  // a note is counted from the first bar of the block, so a second clip shows the notes that lie in its own bars
  for (const { bar: written, beat, length: len, pitch } of played) {
    const bar = written - hidden - (at - begins);
    if (written <= hidden || bar < 0 || bar > length + 1) continue;
    const inBar = axis.places.beatsIn(Math.max(1, Math.floor(at + bar - 1))), start = bar - 1 + beat / inBar;
    if (start < -1e-6 || start >= length) continue;   // the notes that begin in the clip
    const x = axis.x(at + start) - axis.x(at), w = Math.max(1.5, axis.width(at + start, len / inBar));
    if (x > canvas.width) continue;
    g.fillRect(x, 20 - ((pitch - lo) / (hi - lo)) * 18, w, 2);
  }
  clipEl2.prepend(canvas);
}

// how far a press is from the right edge; offsetX counts from the part of the clip that was hit (the grip), not from the clip
const rightOf = (e, node) => node.getBoundingClientRect().right - e.clientX;

function clipDrag(e, b, clip, line, length) {
  if (e.button !== 0 || !editable()) return;
  e.stopPropagation();
  const edge = rightOf(e, b) < (finger() ? Math.min(28, b.clientWidth / 2) : 9);
  const x0 = e.clientX, picked = view.picked.has(clipKey(clip)) && view.picked.size > 1 ? [...view.picked].map((k) => ({ block: k.slice(0, k.lastIndexOf(':')), index: Number(k.slice(k.lastIndexOf(':') + 1)) })) : [clip];
  let delta = 0, changed = false, copy = false;
  const same = held(() => placesOf(picked));
  const sizeOf = (d) => Math.max(freeStep(), length + d);   // a clip does not get shorter than the smallest step
  const nodes = () => (picked.length > 1 && !edge ? picked.map((k) => document.querySelector(`.pl-clip[data-key="${CSS.escape(`${k.block}:${k.index}`)}"]`)).filter(Boolean) : [b]);
  const back = () => { b.style.width = widthOf(clip.at, length); for (const x of nodes()) { x.style.transform = ''; x.classList.remove('copying'); } ghosts.forEach((x) => x.remove()); ghosts = []; };
  let ghosts = [];
  follow(e, {
    move: (ev) => {
      if (!changed && !isDrag(x0, ev.clientX) && !ev.shiftKey) return;
      // Alt lets go of the grid; where a clip begins on a bar (AMPLE, or a song that changes its meter) a whole bar stays the smallest step
      const step = ev.altKey ? freeStep() : gridBars(), grabbed = edge ? clip.at + length : clip.at;
      let d = step >= 1 && Number.isInteger(grabbed) ? Math.round(axis.moved(grabbed, ev.clientX - x0) / step) * step : toGrid((ev.clientX - x0) / axis.barWidth, step);
      // a clip that is off the grid comes back to it: its edge goes to the grid, not its distance
      if (step < 1 || !Number.isInteger(grabbed)) d = 1 + toGrid(grabbed + (ev.clientX - x0) / axis.barWidth - 1, step) - grabbed;
      if (!edge && ev.shiftKey && isDrag(x0, ev.clientX) && !copy && shiftDrag({ scheme: mouseScheme(), view: 'playlist' }) === 'copy') {
        copy = true;   // from here on it is a copy, also when Shift is let go: the clip stays where it is and a second one follows the mouse
        ghosts = nodes().map((x) => { const stays = x.cloneNode(true); stays.className = 'pl-clip'; stays.style.transform = ''; stays.removeAttribute('data-key'); stays.removeAttribute('data-place');
          stays.setAttribute('aria-hidden', 'true'); x.after(stays); return stays; });
        for (const x of nodes()) x.classList.add('copying');
      }
      delta = d; changed = true;
      if (edge) { b.style.width = widthOf(clip.at, sizeOf(delta)); showTag(ev, saidLength(sizeOf(delta), barBeats())); return; }
      const shift = `translateX(${axis.x(clip.at + delta) - axis.x(clip.at)}px)`;
      for (const x of nodes()) x.style.transform = shift;
      showTag(ev, `${copy ? 'Copy to ' : ''}${saidSpot(clip.at + delta, barBeats())}${ev.altKey && !act.finePlaces() ? ' (a clip starts on a whole bar)' : ''}`);
    },
    end: async () => {
      back();
      if (!changed || !delta || !same()) return;
      view.lengths.set(line?.id, edge ? sizeOf(delta) : length);
      if (edge) await act.resizeClip(clip, sizeOf(delta), songBars);
      else if (copy) await copyTo(picked, (c) => c.at + delta);
      else if (picked.length > 1) await act.moveClips(picked, delta, songBars);
      else await act.moveClip(clip, clip.at + delta, songBars);
      renderPlaylist();
    },
    cancel: () => { back(); hideTag(); },
  });
}

const allClips = () => (model?.lines ?? []).flatMap((l) => l.clips);
const sameClip = (c) => `${c.block}@${c.at}+${c.length}`;
/** Plays clips again on other bars and chooses the copies, so that the next Ctrl+B goes on from there. */
async function copyTo(keys, at) {
  const wanted = new Set(keys.map((k) => `${k.block}:${k.index}`)), clips = allClips().filter((c) => wanted.has(clipKey(c)));
  const had = new Set(allClips().map(sameClip));
  if (!(await act.repeatClips(clips.length ? clips : keys, at))) return false;
  renderPlaylist();
  view.picked = new Set(allClips().filter((c) => !had.has(sameClip(c))).map(clipKey));
  notify();
  const [first] = view.picked;
  if (first) document.querySelector(`.pl-clip[data-key="${CSS.escape(first)}"]`)?.focus({ preventScroll: true });
  return true;
}
/** Ctrl+D, and Ctrl+B in the Nectar keys: the chosen clips once more, right behind the last of them. */
export function duplicateClips(clip = null) {
  if (!editable()) return Promise.resolve(false);
  let chosen = allClips().filter((c) => view.picked.has(clipKey(c)));
  if (clip && !chosen.some((c) => clipKey(c) === clipKey(clip))) chosen = [clip];
  if (!chosen.length) { toast('Choose a clip first.'); return Promise.resolve(false); }
  const end = (c) => c.at + (c.length || 1), from = Math.min(...chosen.map((c) => c.at)), span = Math.max(...chosen.map(end)) - from;
  return copyTo(chosen, (c) => c.at + span);
}
/** Ctrl+D in the Nectar keys: no clip is chosen any more. */
export function deselectClips() { view.picked = new Set(); notify(); }

// ------------------------------------------------------------------------------------------------ sounds that are dropped

const AUDIO = /\.(wav|mp3|flac|ogg|aif|aiff)$/i;
let dropGhost = null;
const noDrop = () => { dropGhost?.remove(); dropGhost = null; hideTag(); };
addEventListener('dragend', noDrop, true);
/** A sound from the project or from the computer on the lines: it becomes a clip on that bar, on a line of its own (a line is a chain of blocks, not an empty lane). */
function wireDrop(track, line) {
  const barOf = (e) => Math.max(1, snapBar(axis.barIn(e.clientX - track.getBoundingClientRect().left), wholeGrid()));
  track.ondragover = (e) => {
    const own = draggedFile();
    if (!own && !dragHasFiles(e)) return;
    e.preventDefault(); e.stopPropagation();
    const why = !editable() ? 'the song cannot be edited now' : own && (own.isDir || !AUDIO.test(own.path)) ? 'no block reads this kind of file as a clip' : '';
    e.dataTransfer.dropEffect = why ? 'none' : 'copy';
    const name = own ? own.path.split('/').pop() : 'a sound', bar = barOf(e);
    if (dropGhost?.parentElement !== track) noDrop();
    if (why) { noDrop(); showTag(e, `${name}: ${why}`, true); return; }
    if (!dropGhost) { dropGhost = el('div', { className: 'pl-clip ghost', textContent: name }); track.append(dropGhost); }
    dropGhost.style.left = leftOf(bar); dropGhost.style.width = widthOf(bar, 1);
    showTag(e, `${name}: new line, bar ${bar}${e.altKey ? ', not connected' : ''}`);
  };
  track.ondragleave = (e) => { if (!track.contains(e.relatedTarget)) noDrop(); };
  track.ondrop = async (e) => {
    const own = draggedFile(), files = [...(e.dataTransfer?.files ?? [])], bar = barOf(e), alone = e.altKey;
    noDrop();
    if (!own && !files.length) return;
    e.preventDefault(); e.stopPropagation();
    if (!editable()) { toast('The song cannot be edited now.'); return; }
    try {
      const paths = own ? [own.path] : (await uploadProjectFiles(files, 'samples', () => {})).filter(Boolean).map((r) => r.converted || r.path);
      const fit = paths.filter((p) => AUDIO.test(p));
      if (!fit.length) { toast(`${(paths[0] ?? 'This file').split('/').pop()} is no sound: no block plays it as a clip.`); return; }
      for (const path of fit) await act.dropSound(await asWav(path), bar, line, { alone });
      renderPlaylist();
    } catch (error) { toast(error.message || String(error)); }
  };
}

/**
 * The place under the lines, which shows while a sound is dragged over the Playlist: a sound that is dropped there, or anywhere beside the lines, gets a line of its own. A song without lines
 * has it too.
 */
function emptyPlace(scrollEl, rows, W) {
  const place = trackOf('pl-track pl-empty', W), row = el('div', { className: 'pl-row pl-new-place', hidden: true }, [
    el('div', { className: 'pl-label' }, [el('span', { className: 'pl-name', textContent: 'New line' })]), ...(view.routing ? [el('div', { className: 'pl-gutter' })] : []), place]);
  wireDrop(place, null);
  rows.append(row);
  const beside = (e) => !e.target.closest?.('.pl-track') && (draggedFile() || dragHasFiles(e));
  scrollEl.addEventListener('dragover', (e) => { if (draggedFile() || dragHasFiles(e)) row.hidden = false; if (beside(e)) place.ondragover(e); });
  scrollEl.addEventListener('drop', (e) => { if (beside(e)) place.ondrop(e); row.hidden = true; });
  scrollEl.addEventListener('dragleave', (e) => { if (!scrollEl.contains(e.relatedTarget)) { row.hidden = true; noDrop(); } });
}
addEventListener('dragend', () => document.querySelectorAll('.pl-new-place').forEach((x) => { x.hidden = true; }), true);

/** Ctrl+D copies a clip; in the Nectar keys that is Ctrl+B, and Ctrl+D lets go of the choice (the keymap does that). */
const isDuplicate = (e) => (e.ctrlKey || e.metaKey) && !e.shiftKey && !e.altKey && e.key.toLowerCase() === (behaviour('keys.profile') === 'nectar' ? 'b' : 'd');

function clipKeys(e, clip, line, length) {
  if (!editable()) return;
  const step = e.shiftKey ? 'resize' : 'move';
  if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') {
    e.preventDefault();
    const d = e.key === 'ArrowRight' ? gridBars() : -gridBars();
    turns.run(step === 'resize' ? act.resizeClip(clip, Math.max(freeStep(), length + d), songBars) : act.moveClip(clip, Math.max(1, clip.at + d), songBars));
  } else if (e.altKey && (e.key === 'ArrowUp' || e.key === 'ArrowDown')) {
    e.preventDefault();
    const i = model.lines.indexOf(line), target = model.lines[i + (e.key === 'ArrowDown' ? 1 : -1)];
    if (target) turns.run(act.moveClipToLine(clip, line, target, songBars), nameOf(e));
  } else if (e.key === 'Delete' || e.key === 'Backspace') { e.preventDefault(); turns.run(act.deleteClip(clip, line, songBars), nameOf(e)); }
  else if (isDuplicate(e)) { e.preventDefault(); e.stopPropagation(); turns.run(act.placesRepeat() ? duplicateClips(clip) : act.continueClip(clip, songBars)); }
  else if ((e.key === 'c' || e.key === 'C') && (e.ctrlKey || e.metaKey)) { e.preventDefault(); copyClip(clip, length); }
  else if ((e.key === 'x' || e.key === 'X') && (e.ctrlKey || e.metaKey)) { e.preventDefault(); turns.run(cutClip(clip, line, length), nameOf(e)); }
  else if ((e.key === 'v' || e.key === 'V') && (e.ctrlKey || e.metaKey)) { e.preventDefault(); turns.run(pasteHere(clip.at + length)); }
  else if ((e.key === 's' || e.key === 'S') && !e.ctrlKey && !e.metaKey && !e.altKey) { e.preventDefault(); turns.run(splitHere(clip)); }   // Ctrl+S saves, it does not split
  else if ((e.key === 'Home' || e.key === 'End') && sectionAt(sectionsOf(), clip.at) >= 0) {
    e.preventDefault();
    const s = sectionsOf()[sectionAt(sectionsOf(), clip.at)];
    turns.run(act.moveClip(clip, e.key === 'Home' ? s.at : Math.max(s.at, s.at + s.length - length), songBars));
  }
  else if (e.key === 'Enter') { e.preventDefault(); e.currentTarget.ondblclick?.(e); }
}

/** Copy and paste of clips: the copied part is kept in the page (not in the song); a paste adds a part of the same block at the chosen bars, or after the clip that has the focus. */
const FINE = 'A block with a clip that begins inside a bar cannot have its clips cut yet.';
function copyClip(clip, length) {
  view.clipboard = { block: clip.block, length, ...act.clipContent(clip), target: documentTarget(S) };
  toast('Copied ' + clip.block + ' (' + saidLength(length, barBeats()) + '). Ctrl+V pastes it at the chosen bars, or after the clip that has the focus.');
}

// a clip inside a bar would be found by its number only: nothing is copied or taken away
function cutClip(clip, line, length) {
  if (act.clipContent(clip).fine) { toast('Nothing was cut. ' + FINE); return; }
  copyClip(clip, length);
  view.clipboard.cut = true;
  return act.deleteClip(clip, line, songBars);
}

// on a line a cut clip goes back to its place, or after it when it is there already; a copy goes to bar 1
function lineBar(line) {
  const c = view.clipboard;
  if (!c?.cut) return 1;
  const there = [c.last?.at, c.at].find((at) => line?.clips.some((x) => x.block === c.block && x.at === at));
  return there === undefined ? c.at : there + c.length;
}

function pasteHere(fallbackBar) {
  if (!view.clipboard) { toast('Nothing copied yet: pick a clip and press Ctrl+C.'); return; }
  if (!sameTarget(view.clipboard.target, documentTarget(S))) { toast(`The copied clip is from another song (${view.clipboard.target.path}). Copy a clip in this song.`); return; }
  return act.pasteClip(view.clipboard, S.range?.firstBar || fallbackBar, songBars);
}

/** The Playlist as an editor of edit-acts.js: the same copy, paste and delete as the keys of a clip. */
const clipAt = (node) => node.closest?.('.pl-clip')?.editClip;
function clipWhy(what, node) {
  if (what === 'undo' || what === 'redo') return null;
  if (what === 'selectAll') return 'The Playlist has no Select all: drag over the clips to choose them.';
  if (what !== 'copy' && !editable()) return 'This song cannot be changed now.';
  if (what === 'paste') return view.clipboard ? null : 'Nothing copied yet: pick a clip and copy it first.';
  return clipAt(node) ? null : 'Choose a clip first.';
}
async function clipRun(what, node) {
  if (what === 'undo' || what === 'redo') { const store = await import('./store.js'); await store[what](); return; }
  if (what === 'paste') { const at = clipAt(node); pasteHere(at ? at.clip.at + at.length : 1); return; }
  const { clip, line, length } = clipAt(node);
  if (what === 'cut') { cutClip(clip, line, length); return; }
  if (what === 'copy') copyClip(clip, length); else act.deleteClip(clip, line, songBars);
}
registerEditor({ rank: 2, owns: (node) => Boolean(node.closest?.('#b-playlist, .pl-scroll')), why: clipWhy, run: clipRun });

function splitHere(clip) {
  const st = playerState();
  const bar = st.duration && st.take === masterTake() ? songBarAt(st.time, songPlaces(), firstBarOf(st.take)) : (S.range?.firstBar || null);
  if (!bar) { toast('Put the playhead or the chosen bars inside the clip, then split.'); return; }
  return act.splitClip(clip, bar, songBars);
}

/** The items of the menu of a clip of the Playlist, in any order: the plan `playlist-clip` puts them in place. */
function clipItems(e, clip, line, hit) {
  const empty = reasonOf(clip);
  // where the mouse is in the clip, on the grid: a cut inside a bar needs a place that can be pointed at
  const box = hit?.getBoundingClientRect?.(), under = box && typeof e?.clientX === 'number' && act.finePlaces() ? onGrid(axis.barAt(axis.x(clip.at) + e.clientX - box.left)) : null;
  const cutAt = under !== null && under > clip.at + 1e-6 && under < clip.at + (clip.length || 1) - 1e-6 ? under : null;
  const written = line?.noteSides.find((x) => x.instrument === (clip.source || clip.block))?.steps.find((x) => nodeOf(x)?.tpl === 'midi-clip');
  const noteBlock = written || (nodeOf(clip.block)?.tpl === 'midi-clip' ? clip.block : null);
  const items = [
    ...(noteBlock ? [{ label: 'Notes in the piano roll', fn: () => openMidiNotesForBlock(nodeOf(noteBlock)) }] : []),
    { label: 'Select the block', fn: () => { select(clip.block); notify(); } },
    { label: 'Show on the board', fn: () => nodeOf(clip.block) && focusNode(nodeOf(clip.block)) },
    { label: 'Show in the source editor', fn: () => nodeOf(clip.block) && gotoSource(nodeOf(clip.block)) },
  ];
  const others = model.lines.filter((l) => l !== line);
  if (line) {
    items.push(
      ...(empty ? [ed({ label: 'Repeat the notes here', title: empty, fn: () => act.fillClip(clip) })] : []),
      ...(cutAt ? [ed({ label: `Split at ${saidSpot(cutAt, barBeats())}`, title: 'The second clip goes on where the first one stops', fn: () => act.splitClip(clip, cutAt, songBars) })] : []),
      ed({ label: 'Split at the playhead or chosen bars', title: 'The second part starts its source again from its beginning', fn: () => splitHere(clip) }),
      ...(act.placesRepeat() ? [
        ed({ label: 'Repeat the pattern after it', title: 'Repeats this clip', fn: () => duplicateClips(clip) }),
        ed({ label: 'Go on in the notes after it', title: 'Plays the notes that come after this clip. Without notes it is silent', fn: () => act.continueClip(clip, songBars) }),
        ed({ label: 'Make unique: notes of its own', title: 'Gives this clip its own copy of the notes and the instrument, on a new line', fn: () => act.makeUnique(clip, line) }),
      ] : [
        ed({ label: 'Repeat: add another part after this one', title: 'A second part goes on in the notes', fn: () => act.continueClip(clip, songBars) }),
        ed({ label: 'Repeat with the same notes', title: 'Repeats this clip', fn: () => duplicateClips(clip) }),
        ed({ label: 'Copy as a new block', fn: () => act.copyClipAsBlock(clip, line) }),
      ]),
      { label: 'Copy', hint: 'Ctrl+C', fn: () => copyClip(clip, clip.length || songBars - clip.at + 1) },
      ed({ label: 'Paste clip', hint: 'Ctrl+V', disabled: !view.clipboard, reason: view.clipboard ? '' : 'Nothing copied yet', fn: () => pasteHere(clip.at + (clip.length || 1)) }),
      ...(model.lines.length > 1 ? [{ label: 'Move to line', children: others.map((l) => ed({ label: l.name, fn: () => act.moveClipToLine(clip, line, l, songBars) })) }] : []),
      ed({ label: 'Delete', danger: true, fn: () => act.deleteClip(clip, line, songBars) }),
    );
  }
  return items;
}

// ------------------------------------------------------------------------------------------------ routing

function gutterCell(line) {
  const cell = el('div', { className: 'pl-gutter' });
  const route = act.routeOf(line);
  const port = el('button', { type: 'button', className: 'pl-port', 'data-line': line.id, title: route ? `${line.name} goes to ${route.to}. Drag to another bus to re-route.` : 'Not connected to a bus', 'aria-label': `Route of ${line.name}${route ? `, now to ${route.to}` : ''}` });
  port.onpointerdown = (e) => routeDrag(e, line);
  port.onkeydown = (e) => { if (e.key === 'Enter' && editable()) { const r = port.getBoundingClientRect(); showMenu(r.right, r.top, busTargets(line).map((b) => ({ label: `Route to ${b}`, fn: () => act.rerouteLine(line, b) }))); } };
  cell.append(port, el('span', { className: 'pl-dest', textContent: route ? route.to : '—' }));
  return cell;
}

function routeDrag(e, line) {
  if (e.button !== 0 || !editable()) return;
  e.preventDefault();
  const rows = $('#b-playlist .pl-rows');
  const rail = el('div', { className: 'pl-rail' }, busTargets(line).map((b) => el('button', { type: 'button', className: 'pl-bus', 'data-bus': b, textContent: b })));
  rail.style.left = `${labelWidth() + GUTTER}px`;
  rows.append(rail);
  const move = () => {};
  const up = async (ev) => {
    removeEventListener('pointermove', move);
    removeEventListener('pointerup', up);
    const target = document.elementFromPoint(ev.clientX, ev.clientY)?.closest?.('[data-bus]');
    rail.remove();
    if (target) await act.rerouteLine(line, target.dataset.bus);
  };
  addEventListener('pointermove', move);
  addEventListener('pointerup', up);
}

/** The cables: from the port of each line to its bus label, dashed for sends and sidechain keys. They live in one wrapper so they move with the rows. */
function cables() {
  const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
  svg.setAttribute('class', 'pl-cables');
  svg.setAttribute('aria-hidden', 'true');
  return svg;
}

function drawCables() {
  const svg = $('#b-playlist .pl-cables');
  const rows = $('#b-playlist .pl-rows');
  if (!svg || !rows || !model) return;
  const base = rows.getBoundingClientRect();
  svg.setAttribute('width', String(labelWidth() + GUTTER));
  svg.setAttribute('height', String(rows.scrollHeight));
  svg.style.left = ($('#b-playlist .pl-scroll')?.scrollLeft || 0) + 'px';
  const portOf = (lineId) => { const p = rows.querySelector(`.pl-port[data-line="${lineId}"]`); if (!p) return null; const r = p.getBoundingClientRect(); return { x: r.left - base.left + r.width / 2, y: r.top - base.top + r.height / 2 }; };
  const busRow = (name) => {
    const r = rows.querySelector(`.pl-row[data-block="${CSS.escape(name)}"]`);
    if (!r) return null;
    const b = r.getBoundingClientRect();
    return { x: labelWidth() + GUTTER - 6, y: b.top - base.top + b.height / 2 };
  };
  let html = '';
  const path = (a, b, cls) => `<path class="${cls}" d="M${a.x},${a.y} C${a.x + 60},${a.y} ${b.x - 60},${b.y} ${b.x},${b.y}"/>`;
  const colours = ['#5b8def', '#e0833a', '#4fae8b', '#b565d9', '#d9a441', '#d95f7a'];
  const own = () => document.documentElement.hasAttribute('data-native');   // the themes of Serendipity: a line in the colour of its block
  model.lines.forEach((line, i) => {
    const a = portOf(line.id), route = act.routeOf(line);
    const b = route ? busRow(route.to) : null;
    if (a && b) html += path(a, b, `cable c${i % colours.length}`);
    else if (a) html += `<circle cx="${a.x}" cy="${a.y}" r="3" class="cable off"/>`;
  });
  for (const k of model.links.keys) { const a = portOf(k.fromLine), b = portOf(k.toLine); if (a && b) html += path({ x: a.x, y: a.y }, { x: b.x, y: b.y }, 'cable key'); }
  for (const s of model.links.sends) { const a = portOf(s.fromLine), b = s.toLine ? portOf(s.toLine) : null; if (a && b) html += path(a, b, 'cable send'); }
  svg.innerHTML = html;
}

// ------------------------------------------------------------------------------------------------ dock and playhead

/** The last change of the song text as lines that went (-) and lines that came (+), kept short. */
function editsList() {
  const prev = S.undo?.at(-1);
  const change = typeof prev === 'string' ? lastChange(prev, activeDoc()?.text) : null;
  if (!change) return null;
  const box = el('details', { className: 'pl-edits' }, [el('summary', { textContent: 'Last change: line ' + change.line + ', ' + change.removed.length + ' removed, ' + change.added.length + ' added' })]);
  box.append(el('pre', { textContent: [...change.removed.map((l) => '- ' + l), ...change.added.map((l) => '+ ' + l)].join('\n') }));
  return box;
}

function dock() {
  const d = el('div', { className: 'pl-dock' });
  const id = S.sel;
  const n = id ? nodeOf(id) : null;
  const edits = editsList();
  if (!n) { d.append(el('span', { className: 'note', textContent: frame() ? 'Tap a clip to choose it, then drag it or its end. Long press it for its menu.'
    : 'Select a line, a clip or a block to see it here. Parameters, takes and variants are edited in Properties.' }), ...(edits ? [edits] : [])); return d; }
  const line = model.lines.find((l) => l.chain.includes(id) || l.sources.some((s) => s.block === id) || l.lanes.includes(id));
  const keys = model.links.keys.filter((k) => k.toBlock === id || k.fromBlock === id);
  d.append(
    ...(line ? [graphSvg(line)] : []),
    el('b', { textContent: n.title }), el('span', { className: 'pl-type', textContent: n.tpl }),
    el('span', { className: 'note', textContent: line ? `on the line ${line.name}` : 'not on a line' }),
    ...keys.map((k) => el('span', { className: 'note', textContent: k.toBlock === id ? `sidechain key from ${k.fromBlock}` : `keys ${k.toBlock}` })),
    el('button', { type: 'button', textContent: 'Open in Nodes', onclick: () => focusNode(n) }),
    el('button', { type: 'button', textContent: 'Open in Source', onclick: () => gotoSource(n) }),
    ...(n.tpl === 'midi-clip' ? [el('button', { type: 'button', textContent: 'Edit the notes', onclick: () => openMidiNotesForBlock(n) })] : []),
    ...(edits ? [edits] : []),
  );
  return d;
}

/** The small graph of the selected line (nodes from the notes to the bus); a click on a node selects its block. */
function graphSvg(line) {
  const g = lineGraph(line, model.links.keys.filter((k) => k.toLine === line.id));
  const ns = 'http://www.w3.org/2000/svg';
  const svg = document.createElementNS(ns, 'svg');
  svg.setAttribute('class', 'pl-graph');
  svg.setAttribute('role', 'group');
  svg.setAttribute('aria-label', 'Graph of the line ' + line.name);
  svg.setAttribute('width', String(g.width + 8));
  svg.setAttribute('height', String(g.height + 8));
  svg.setAttribute('viewBox', '-4 -4 ' + (g.width + 8) + ' ' + (g.height + 8));
  const at = new Map(g.nodes.map((n) => [n.id, n]));
  for (const e of g.edges) {
    const a = at.get(e.from), b = at.get(e.to);
    const p = document.createElementNS(ns, 'path');
    p.setAttribute('d', 'M' + (a.x + a.w) + ',' + (a.y + a.h / 2) + ' C' + (a.x + a.w + 14) + ',' + (a.y + a.h / 2) + ' ' + (b.x - 14) + ',' + (b.y + b.h / 2) + ' ' + b.x + ',' + (b.y + b.h / 2));
    p.setAttribute('class', 'pl-edge' + (e.dashed ? ' dashed' : ''));
    svg.append(p);
  }
  for (const n of g.nodes) {
    const group = document.createElementNS(ns, 'g');
    group.setAttribute('class', 'pl-gnode ' + n.kind);
    group.setAttribute('tabindex', '0');
    group.setAttribute('role', 'button');
    group.setAttribute('aria-label', n.label + ' (' + n.kind + ')');
    const rect = document.createElementNS(ns, 'rect');
    rect.setAttribute('x', n.x); rect.setAttribute('y', n.y); rect.setAttribute('width', n.w); rect.setAttribute('height', n.h); rect.setAttribute('rx', 4);
    const text = document.createElementNS(ns, 'text');
    text.setAttribute('x', n.x + 6); text.setAttribute('y', n.y + n.h / 2 + 4);
    text.textContent = n.label.length > 14 ? n.label.slice(0, 13) + '…' : n.label;
    group.append(rect, text);
    const target = n.block || n.id;
    const pick = () => { select(target); notify(); };
    group.onclick = pick;
    group.onkeydown = (ev) => { if (ev.key === 'Enter' || ev.key === ' ') { ev.preventDefault(); pick(); } };
    svg.append(group);
  }
  return svg;
}

function updatePlayhead(st) {
  const head = $('#pl-playhead');
  if (!head || !model) return;
  const show = st.take && st.take === masterTake() && st.duration > 0;
  if (many.choice === 'sounding') {
    const bar = show ? 1 + barsFromStart(st.time, songPlaces(), firstBarOf(st.take)) : 1;
    // looked at four times a bar, and not while something in the rows is held
    if (Math.floor(bar * 4) !== view.soundingAt && !document.querySelector('#b-playlist :active') && readSounding(bar)) { renderPlaylist(); return; }
  }
  head.style.display = show ? 'block' : 'none';
  if (show) head.style.left = leftOf(1 + barsFromStart(st.time, songPlaces(), firstBarOf(st.take)));
  const loop = $('#pl-loop');
  if (loop) {
    if (st.loopRegion && st.duration) {
      loop.style.display = 'block';
      const [from, to] = st.loopRegion.map((part) => axis.x(1 + barsFromStart(part * st.duration, songPlaces(), firstBarOf(st.take))));
      loop.style.left = `${from}px`; loop.style.width = `${to - from}px`;
    } else loop.style.display = 'none';
  }
}

// Duplicate and Deselect of the page (Ctrl+B and Ctrl+D in the Nectar keys) are these while the Playlist has the keys
setTimeout(() => keymap.commandsOf?.('playlist', { active: hasKeys, duplicate: () => duplicateClips(), deselect: deselectClips }), 0);
