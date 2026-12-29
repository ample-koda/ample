// The tempo on the bar on top (issue 29): drag, wheel, type, tap, menu. While it is dragged only the number moves; the song is written once, when it is let go, because another tempo makes almost
// every sound again. A song with later tempos has no one tempo: the box then says that it is the first one, and shows the one that plays while the song plays.
import { S, readOnly, songEdits, subscribe } from './store.js';
import { el, showMenu, toast } from './ui.js';
import { createTap, draggedTempo, readTempo, tempoText } from '../lib/tempo-line.mjs';
import { SongPlaces } from '../lib/song-places.mjs';

const WHEEL_MS = 300;
const locked = () => readOnly() || S.moduleStack.length > 0 || !S.doc?.project;
const written = () => Number(S.doc?.project?.tempo) || 120;

/** Writes the tempo of the song (the first one): one step of Undo. Resolves to whether the song has it. */
export async function writeTempo(tempo) {
  if (locked()) return false;
  return tempo === written() || Boolean(await songEdits([{ type: 'song.tempo', tempo }]));
}

export function tempoBox() {
  const number = el('b', { className: 'tb-number' }), unit = el('small', { textContent: 'BPM' });
  const box = el('div', { id: 'tb-tempo', className: 'tb-tempo', role: 'spinbutton', tabIndex: 0, 'aria-label': 'Tempo', 'aria-valuemin': '20', 'aria-valuemax': '300' }, [number, unit]);
  const tap = el('button', { type: 'button', id: 'tb-tap', className: 'tb-tap', textContent: 'Tap', title: 'Tap the beat: the tempo follows your taps', 'aria-label': 'Tap the tempo' });
  const taps = createTap();
  let shown = written(), drag = null, wheel = 0, tapTimer = 0, opened = { path: null, tempo: 0 }, playing = null;
  const later = () => Boolean(S.doc?.project?.timeline?.some((e) => e.kind === 'tempo'));
  const off = () => locked() || (later() && playing !== null);   // while a song with later tempos plays, the number is that of the bar that plays: no number of the song
  const show = (tempo) => { shown = tempo; number.textContent = Number.isInteger(tempo) ? `${tempo}.0` : tempoText(tempo);
    box.setAttribute('aria-valuenow', tempoText(tempo)); box.setAttribute('aria-valuetext', `${tempoText(tempo)} BPM`); };
  const paint = () => {
    if (S.path !== opened.path && S.doc?.project) opened = { path: S.path, tempo: written() };
    const many = later(), closed = off();
    if (!drag && !wheel && !tapTimer && !box.querySelector('input')) show(many && playing !== null ? new SongPlaces(S.doc.project).tempoAt(playing) : written());
    box.classList.toggle('later', many); box.classList.toggle('off', closed); box.setAttribute('aria-disabled', String(closed)); tap.disabled = closed;
    unit.textContent = many && playing === null ? 'BPM at bar 1' : 'BPM';
    box.title = locked() ? 'The tempo cannot be changed here: the song is read-only, or a module is open.' : closed
      ? 'The tempo of the bar that plays. This song has later tempos: stop to change the first one.' : many
      ? 'The tempo at bar 1. This song has later tempos: change those in the tempo lane.' : 'The tempo of the song. Drag to change it, or press Enter to type. Hold Ctrl for tenths.';
  };
  const commit = async (tempo) => { if (!(await writeTempo(tempo))) show(written()); paint(); };
  box.onpointerdown = (event) => {
    if (event.button !== 0 || off() || event.target.tagName === 'INPUT') return;
    box.setPointerCapture(event.pointerId); box.focus({ preventScroll: true }); event.preventDefault();
    show(written());
    drag = { y: event.clientY, from: shown };
  };
  box.onpointermove = (event) => { if (drag) show(draggedTempo(drag.from, drag.y - event.clientY, event.ctrlKey)); };
  const end = (keep) => { const was = drag; drag = null; if (!was) return; if (keep && shown !== was.from) commit(shown); else { show(was.from); paint(); } };
  box.onpointerup = () => end(true);
  box.onpointercancel = box.onlostpointercapture = () => end(false);
  box.addEventListener('wheel', (event) => {
    if (document.activeElement !== box || off() || drag) return;
    event.preventDefault();
    show(draggedTempo(wheel ? shown : written(), event.deltaY < 0 ? 4 : -4, event.ctrlKey));
    clearTimeout(wheel); wheel = setTimeout(() => { wheel = 0; commit(shown); }, WHEEL_MS);
  }, { passive: false });
  const type = () => {
    if (off() || box.querySelector('input')) return;
    const input = el('input', { type: 'text', inputMode: 'decimal', value: tempoText(written()), 'aria-label': 'Tempo in beats per minute' }),
      error = el('span', { className: 'tb-error', role: 'alert' });
    let done = false;
    const finish = (apply) => {
      if (done) return;
      if (apply) {
        const { tempo, error: why } = readTempo(input.value);
        if (why) { error.textContent = why; input.setAttribute('aria-invalid', 'true'); box.append(error); return; }
        done = true; box.replaceChildren(number, unit); show(tempo); commit(tempo);
      } else { done = true; box.replaceChildren(number, unit); show(written()); paint(); }
      box.focus({ preventScroll: true });
    };
    input.onkeydown = (event) => { event.stopPropagation(); if (event.key === 'Enter') { event.preventDefault(); finish(true); } else if (event.key === 'Escape') {
      event.preventDefault(); finish(false); } };
    input.onblur = () => finish(false);
    box.replaceChildren(input); input.focus(); input.select();
  };
  box.ondblclick = type;
  box.onkeydown = (event) => {
    if (event.target !== box) return;
    if (event.key === 'Escape' && drag) { event.preventDefault(); end(false); return; }
    if (event.key === 'Enter') { event.preventDefault(); type(); return; }
    const up = event.key === 'ArrowUp' ? 1 : event.key === 'ArrowDown' ? -1 : 0;
    if (!up || off()) return;
    event.preventDefault(); event.stopPropagation();
    show(draggedTempo(wheel ? shown : written(), up * 4, event.ctrlKey));
    clearTimeout(wheel); wheel = setTimeout(() => { wheel = 0; commit(shown); }, WHEEL_MS);
  };
  // the taps show their tempo at once and are written when they stop: every tap would build the song again
  tap.onclick = () => {
    const tempo = taps.hear(performance.now());
    if (tempo === null) { toast('Tap on.'); return; }
    show(tempo);
    clearTimeout(tapTimer); tapTimer = setTimeout(() => { tapTimer = 0; taps.reset(); commit(shown); }, 2000);
  };
  box.oncontextmenu = (event) => {
    event.preventDefault();
    const r = box.getBoundingClientRect();
    showMenu(event.clientX || r.left, event.clientY || r.bottom, [
      { label: 'Type a tempo…', hint: 'Enter', disabled: off(), fn: type },
      { label: `Back to ${tempoText(opened.tempo)}`, title: 'The tempo when this song was opened', disabled: off() || opened.tempo === written(), fn: () => commit(opened.tempo) },
      '-', { label: 'Tempo changes over the song…', fn: showTempoLane },
    ], { plan: 'plain' });
  };
  subscribe(paint);
  paint();
  return { box, tap, /** The place that plays, or null. */ at(bar) { if (bar !== playing) { playing = bar; if (S.doc?.project?.timeline?.length) paint(); } } };
}

/** Shows the lane with the later tempos: it stands above the ruler of the arrangement. */
function showTempoLane() {
  document.querySelector('#btabs button[data-t="arr"]:not(.on)')?.click();
  requestAnimationFrame(() => (document.querySelector('.tempo-lane button') ?? document.querySelector('.tempo-lane'))?.focus?.());
}
