// The tempo lane of the arrangement, with the meter flags, and the tempo box: the tempos and meters of the song as chips on its bars. A chip is dragged to
// another bar, opened to change its value and deleted; a click in an empty place offers a new one there. Every change is one edit of the text and one Undo;
// what the song cannot have is refused by the server with the reason, and the chip stays where it was. @ample:tempo-lane
import { entryText, meterAt, TEMPO_RANGE } from '../lib/song-timeline.mjs';
import { inForce, laneItems, movedText, readMeter, tempoBoxTip, tempoBoxValue, tempoEntryText } from '../lib/tempo-lane.mjs';
import { numberField } from './numfield.js';
import { songPlaces } from './song-time.js';
import { S, readOnly, songEdits } from './store.js';
import { ask, el, showMenu, toast } from './ui.js';

const DRAG = 4;   // pixels before a press is a drag
const closed = () => readOnly() || Boolean(S.moduleStack?.length);   // an open module has no tempo of its own
const chipId = (view, kind, bar) => `${view}-${kind}-${bar}`;
const write = (from, to) => songEdits([{ type: 'timeline.set', from, to }]);

/** Writes an entry in the place of another and puts the keyboard back on its chip. */
async function change(view, entry, text, bar) {
  if (await write(entry ? entryText(entry) : '', text)) document.getElementById(chipId(view, entry?.kind ?? text.slice(0, 5), bar))?.focus({ preventScroll: true });
}

const field = (label, input) => el('label', { className: 'tempo-lane-field' }, [el('span', { textContent: label }), input]);
const number = (value, min, max, step = 1) => el('input', { type: 'number', value: String(value), min: String(min), max: String(max), step: String(step) });

async function tempoDialog(view, item, bar) {
  const entry = item?.entry ?? null, start = Boolean(item && !entry);
  const tempo = number(item ? item.label : tempoBoxValue(songPlaces(), bar), TEMPO_RANGE[0], TEMPO_RANGE[1], 'any');
  const at = number(bar, 1, 65536), over = number(entry?.over ?? 0, 0, 65536);
  const more = start ? [] : [field('From bar', at), field('Bars to get there (0 is at once)', over)];
  const buttons = [{ label: 'Cancel', value: null }, ...(entry ? [{ label: 'Delete', value: 'delete' }] : []), { label: entry || start ? 'Change' : 'Add', value: 'ok', primary: true }];
  const chosen = await ask(start ? 'The tempo the song starts with' : `Tempo from bar ${bar}`, 'Beats per minute.', buttons, [field('Tempo', tempo), ...more]);
  if (chosen === 'delete') { await write(entryText(entry), ''); return; }
  if (chosen !== 'ok') return;
  const value = Number(tempo.value), place = Number(at.value), bars = Number(over.value);
  if (!tempo.value || !(value >= TEMPO_RANGE[0] && value <= TEMPO_RANGE[1])) { toast(`The tempo must be between ${TEMPO_RANGE[0]} and ${TEMPO_RANGE[1]}.`); return; }
  if (!Number.isInteger(place) || place < 1 || !Number.isInteger(bars) || bars < 0) { toast('Bars are whole numbers, from 1; the way to a tempo takes 0 bars or more.'); return; }
  if (start) await songEdits([{ type: 'timeline.tempo', bar: 1, tempo: value }]);
  else await change(view, entry, tempoEntryText({ tempo: value, bar: place, over: bars, entry }), place);
}

async function meterDialog(view, item, bar) {
  const entry = item?.entry ?? null, start = Boolean(item && !entry);
  const meter = el('input', { type: 'text', value: item?.label ?? '3/4', size: 6 }), at = number(bar, 1, 65536);
  const buttons = [{ label: 'Cancel', value: null }, ...(entry ? [{ label: 'Delete', value: 'delete' }] : []), { label: entry || start ? 'Change' : 'Add', value: 'ok', primary: true }];
  const text = 'The beats of a bar and their note value: 3/4, 7/8. The top number is 1 to 16, the bottom number 2, 4, 8 or 16.';
  const chosen = await ask(start ? 'The meter the song starts with' : `Meter from bar ${bar}`, text, buttons, [field('Meter', meter), ...(start ? [] : [field('From bar', at)])]);
  if (chosen === 'delete') { await write(entryText(entry), ''); return; }
  if (chosen !== 'ok') return;
  const read = readMeter(meter.value), place = Number(at.value);
  if (!read) { toast('That is no meter: the top number is 1 to 16 and the bottom number is 2, 4, 8 or 16.'); return; }
  if (!Number.isInteger(place) || place < 1) { toast('Bars are whole numbers, from 1.'); return; }
  if (start) await songEdits([{ type: 'timeline.meter', bar: 1, top: read[0], bottom: read[1] }]);
  else await change(view, entry, entryText(meterAt(place, read[0], read[1])), place);
}

const open = (view, item) => (item.kind === 'meter' ? meterDialog : tempoDialog)(view, item, item.entry?.bar ?? 1);

function chipOf(view, item, axis) {
  const { entry, kind } = item, bar = entry?.bar ?? 1;
  const help = entry && !closed() ? ' Drag it to another bar; Enter changes it, Delete takes it away, the arrow keys move it.' : closed() ? '' : ' Enter changes it.';
  const chip = el('button', {
    type: 'button', id: chipId(view, kind, bar), className: `tempo-chip ${kind}${entry ? '' : ' first'}${item.beside ? ' beside' : ''}`,
    textContent: item.label, title: item.tip + help, 'aria-label': item.tip + help,
    'data-entry': entry ? entryText(entry) : 'start',
  });
  chip.style.left = `${axis.x(item.place)}px`;
  let press = null;
  chip.onclick = () => { if (!closed()) open(view, item); };
  if (!entry || closed()) return chip;
  chip.onkeydown = (event) => {
    if (event.key === 'Delete' || event.key === 'Backspace') { event.preventDefault(); write(entryText(entry), ''); return; }
    const step = { ArrowLeft: -1, ArrowRight: 1 }[event.key];
    if (!step) return;
    event.preventDefault();
    const text = movedText(entry, entry.bar + step);
    if (text) change(view, entry, text, Math.max(1, entry.bar + step));
  };
  chip.oncontextmenu = (event) => {
    event.preventDefault(); event.stopPropagation();
    showMenu(event.clientX, event.clientY, [{ label: 'Change…', fn: () => open(view, item) }, { label: 'Delete', fn: () => write(entryText(entry), '') }], { plan: 'plain' });
  };
  chip.onpointerdown = (event) => {
    if (event.button !== 0) return;
    event.stopPropagation();
    chip.setPointerCapture(event.pointerId);
    press = { x: event.clientX, bar: entry.bar, moved: false };
  };
  chip.onpointermove = (event) => {
    if (!press || (!press.moved && Math.abs(event.clientX - press.x) < DRAG)) return;
    press.moved = true;
    press.bar = Math.max(1, entry.bar + axis.moved(entry.bar, event.clientX - press.x));
    chip.style.left = `${axis.x(press.bar + (item.place - entry.bar))}px`;
  };
  const drop = (keep) => {
    const done = press;
    press = null;
    if (!done?.moved) return;
    chip.onclick = (event) => { event.preventDefault(); chip.onclick = () => open(view, item); };   // the click that ends a drag opens nothing
    const text = keep ? movedText(entry, done.bar) : null;
    if (!text) { chip.style.left = `${axis.x(item.place)}px`; return; }
    write(entryText(entry), text).then((ok) => { if (!ok) chip.style.left = `${axis.x(item.place)}px`; });
  };
  chip.onpointerup = () => drop(true);
  chip.onpointercancel = () => drop(false);
  return chip;
}

/** The lane on the bars of a view: { track, label }; view: the name its elements start with, one per view. */
export function tempoLane(axis, bars, view = 'tempo-lane') {
  const width = axis.width(1, bars);
  const track = el('div', { className: 'tempo-lane', id: view, role: 'group', 'aria-label': 'Tempos and meters of the song', style: `width:${width}px` });
  for (const item of laneItems(axis.places)) {
    if (item.until > item.place) {
      const glide = el('span', { className: 'tempo-glide', 'aria-hidden': 'true' });
      glide.style.left = `${axis.x(item.place)}px`;
      glide.style.width = `${axis.x(item.until) - axis.x(item.place)}px`;
      track.append(glide);
    }
    track.append(chipOf(view, item, axis));
  }
  const add = (event, bar) => showMenu(event.clientX, event.clientY, [
    { label: `Tempo from bar ${bar}…`, fn: () => tempoDialog(view, null, bar) },
    { label: `Meter from bar ${bar}…`, fn: () => meterDialog(view, null, bar) },
  ], { plan: 'plain' });
  const offer = (event) => {
    if (event.target !== track || closed()) return;
    event.preventDefault();
    add(event, Math.min(bars, axis.barIn(event.clientX - track.getBoundingClientRect().left)));
  };
  track.onclick = offer;
  track.oncontextmenu = offer;
  const label = el('div', { className: 'tlabel tempo-lane-label' }, [el('span', { textContent: 'Tempo' })]);
  if (!closed()) {
    const plus = el('button', { type: 'button', id: `${view}-add`, textContent: '+', title: 'A new tempo or meter from a bar on', 'aria-label': 'Add a tempo or a meter' });
    plus.onclick = () => { const r = plus.getBoundingClientRect(); add({ clientX: r.left, clientY: r.bottom }, S.range?.firstBar ?? 1); };
    label.append(plus);
  }
  return { track, label };
}

let box = null;

/** The tempo box: the tempo of the bar the cursor is in (the first of the chosen bars, or the bar that plays), and what a new number there changes. */
export function tempoBox() {
  const holder = el('span', { id: 'tempo-box', className: 'tempo-box' });
  box = { holder, bar: 0, value: '' };
  updateTempoBox(null);
  return holder;
}

/** Follows the cursor: `playing` is the place that sounds now, or null. The box someone types in keeps its bar and its number. */
export function updateTempoBox(playing) {
  if (!box || box.holder.contains(document.activeElement)) return;
  const places = songPlaces(), bar = Math.max(1, Math.floor(playing ?? S.range?.firstBar ?? 1)), value = tempoBoxValue(places, bar), tip = tempoBoxTip(places, bar);
  if (box.bar === bar && box.value === value && box.tip === tip) return;
  Object.assign(box, { bar, value, tip });
  // the box keeps the bar it was drawn for: an edit that is typed while the song plays on goes where it was begun
  const input = numberField({
    value, range: [...TEMPO_RANGE, 1], disabled: closed(), title: tip, onCommit: (text) => songEdits([{ type: 'timeline.tempo', bar, tempo: Number(text) }]),
  });
  input.querySelector('input').setAttribute('aria-label', `Tempo in bar ${bar}`);
  box.holder.dataset.bar = String(bar);
  box.holder.dataset.entry = inForce(places, bar, 'tempo') ? 'later' : 'start';
  box.holder.replaceChildren(el('span', { textContent: `Tempo, bar ${bar}` }), input);
}
