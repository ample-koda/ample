// The review of a long ("endless") take in the Jam: what was played, as notes on a strip of bars; drag over it to choose the bars to keep, listen to the choice, and keep it (the clip gets longer when
// the choice is longer than the clip) or throw it away. The Jam gives the playing and the writing; this only shows the take and takes the choice. @ample:virtual-keyboard
import { el, redrawOnTheme } from './ui.js';
import { barAt, selectRows, takeBars } from '../lib/virtual-keys.mjs';
import { barBeats } from '../lib/meter.mjs';
import { BarTicks } from '../lib/bar-ticks.mjs';
import { editRange } from '../lib/take-range.mjs';

/**
 * @param {{ ppq: number, clipBars: () => number, preview: (rows: object[], bars: number, done: () => void) => (() => void), keep: (choice: { rows: object[], bars: number, extend: boolean }) => void }} options
 */
export function createTakeReview({
  ppq, time = () => BarTicks.ofBeats(barBeats(), ppq), clipBars, preview, keep, keepLabel = 'Keep', keepTitle = 'Write the chosen bars into the clip', showExtend = true,
  onDiscard = () => {}, onChoose = () => {}, tools = [], playText = '▶ Preview', discardText = 'Discard',
}) {
  const state = { notes: [], least: 1, also: '', bars: 1, from: 0, to: 1, drag: null, stopPreview: null, width: 640, height: 70 };
  const info = el('output', { className: 'mls-review-info', 'aria-live': 'polite' }), notice = el('p', { className: 'mls-review-note', hidden: true, 'aria-live': 'polite' });
  const warning = el('p', { className: 'mls-review-note warn', hidden: true });
  const many = (count, word) => `${count} ${word}${count === 1 ? '' : 's'}`;
  const canvas = el('canvas', { className: 'mls-review-strip', 'aria-label': 'The take: drag over the bars to keep, or click one bar. Use the bar fields for the keyboard', role: 'img', title: 'Drag over the bars to keep; click to choose one bar' });
  const play = el('button', { type: 'button', className: 'mls-btn', textContent: playText, title: 'Listen to the bars that are chosen' });
  const extend = el('input', { type: 'checkbox', checked: true, id: 'mls-review-extend' });
  const extendLabel = el('label', { className: 'mls-review-extend', title: 'When the chosen bars are longer than the clip, make the clip longer; otherwise they are cut at the end of the clip' }, [extend, ' Make the clip longer if needed']);
  const keepButton = el('button', { type: 'button', className: 'mls-btn mls-review-keep', textContent: keepLabel, title: keepTitle });
  const whole = el('button', { type: 'button', className: 'mls-btn', textContent: 'Whole take', title: 'Choose all of it' });
  const num = (label) => el('input', { type: 'number', min: '1', max: '1', step: '1', inputMode: 'numeric', className: 'mls-review-bar-input', 'aria-label': label });
  const fromInput = num('First bar to keep'), toInput = num('Last bar to keep');
  const range = el('span', { className: 'mls-review-range', role: 'group', 'aria-label': 'Bars to keep' }, ['Bars ', fromInput, ' to ', toInput]);
  const discard = el('button', { type: 'button', className: 'mls-btn', textContent: discardText, title: 'Throw the take away' });
  const bar = el('div', { className: 'mls-review-bar' }, [keepButton, discard, play, whole, range, ...tools, ...(showExtend ? [extendLabel] : [])]);
  const root = el('div', { className: 'mls-review', hidden: true, role: 'region', 'aria-label': 'Review of the take' }, [info, canvas, notice, warning, bar]);

  const stop = () => { state.stopPreview?.(); state.stopPreview = null; play.textContent = playText; };
  let told = '';   // the bars that onChoose was told
  const hide = () => { stop(); root.hidden = true; state.notes = []; };
  function describe() {
    const chosen = selectRows(state.notes, state.from, state.to, ppq, time()), longer = chosen.bars > clipBars();
    const over = longer ? ` · longer than the clip (${many(clipBars(), 'bar')})` : '', bars = `bar${chosen.bars === 1 ? '' : 's'} ${state.from + 1}–${state.to}`;
    const notes = [...(state.notes.length || !state.also ? [many(state.notes.length, 'note')] : []), ...(state.also ? [state.also] : [])].join(', ');
    info.textContent = `${notes} over ${many(state.bars, 'bar')}. Chosen: ${bars} (${many(chosen.rows.length, 'note')})${over}`;
    fromInput.max = toInput.max = String(state.bars); fromInput.value = String(state.from + 1); toInput.value = String(state.to);
    extendLabel.classList.toggle('needed', longer);
    if (`${state.from}-${state.to}` !== told) { told = `${state.from}-${state.to}`; onChoose(); }
  }
  redrawOnTheme(canvas, () => draw());
  function draw() {
    const dpr = window.devicePixelRatio || 1, w = Math.max(240, Math.floor(root.clientWidth || state.width)), h = state.height;
    if (canvas.width !== Math.round(w * dpr)) { canvas.width = Math.round(w * dpr); canvas.height = Math.round(h * dpr); canvas.style.width = w + 'px'; canvas.style.height = h + 'px'; }
    state.width = w;
    const g = canvas.getContext('2d'), styles = getComputedStyle(document.documentElement);
    const bars = time(), xOf = (tick) => (bars.barsAt(tick) - 1) / state.bars * w;
    g.setTransform(dpr, 0, 0, dpr, 0, 0);
    g.fillStyle = styles.getPropertyValue('--panel2').trim() || '#222'; g.fillRect(0, 0, w, h);
    const colour = (name, without) => styles.getPropertyValue(name).trim() || without, wide = w / state.bars, beats = barBeats();
    const line = (at, name) => { const x = Math.round(at * wide) + 0.5; g.strokeStyle = colour(name, '#888'); g.beginPath(); g.moveTo(x, 0); g.lineTo(x, h); g.stroke(); };
    g.globalAlpha = 0.2; g.fillStyle = colour('--acc', '#4ad6ff'); g.fillRect(state.from * wide, 0, (state.to - state.from) * wide, h); g.globalAlpha = 1;
    if (wide / beats >= 12) for (let b = 0; b < state.bars; b++) for (let beat = 1; beat < beats; beat++) line(b + beat / beats, '--line');
    for (let b = 0; b <= state.bars; b++) line(b, '--line-strong');
    const every = Math.max(1, Math.ceil(26 / wide));   // a number needs room
    g.fillStyle = colour('--dim', '#888'); g.font = '10px sans-serif'; g.textBaseline = 'top';
    for (let b = 0; b < state.bars; b += every) g.fillText(String(b + 1), b * wide + 3, 2);
    const pitches = state.notes.map((n) => n.pitch), lo = Math.min(...pitches, 60) - 1, hi = Math.max(...pitches, 60) + 1;
    g.fillStyle = styles.getPropertyValue('--acc').trim() || '#4ad6ff';
    for (const n of state.notes) g.fillRect(xOf(n.at), h - ((n.pitch - lo) / Math.max(1, hi - lo)) * (h - 22) - 8, Math.max(2, xOf(n.at + n.length) - xOf(n.at)), 5);
    // the end of the clip as it is now
    const clipX = Math.min(w - 1, clipBars() / state.bars * w);
    if (clipBars() < state.bars) { g.fillStyle = '#ff9f4a'; g.fillRect(clipX, 0, 2, h); }
  }
  /** What Keep will do, and what will sound different from what was heard. */
  function say(text, differs = '') { notice.textContent = text; notice.hidden = !text; warning.textContent = differs; warning.hidden = !differs; }
  /** Shows a take; keepText: other words on Keep; note: a line above the buttons; also: what is in it beside the notes ("1 knob"); least: the bars it has at least. */
  function show(notes, { keepText = keepLabel, note = '', also = '', least = 1 } = {}) {
    state.also = also; state.least = least;
    keepButton.textContent = keepText; say(note);
    state.notes = notes; state.bars = Math.max(least, takeBars(notes, ppq, time())); state.from = 0; state.to = state.bars;
    root.hidden = false; describe(); requestAnimationFrame(draw);
  }
  const barOfEvent = (event) => barAt(event.clientX - canvas.getBoundingClientRect().left, canvas.getBoundingClientRect().width, state.bars);
  canvas.onpointerdown = (event) => { stop(); canvas.setPointerCapture(event.pointerId); state.drag = { start: barOfEvent(event), moved: false }; };
  canvas.onpointermove = (event) => {
    if (!state.drag) return;
    const bar = barOfEvent(event);
    state.drag.moved ||= bar !== state.drag.start;
    state.from = Math.min(state.drag.start, bar); state.to = Math.max(state.drag.start, bar) + 1;
    describe(); draw();
  };
  canvas.onpointerup = () => {
    if (state.drag && !state.drag.moved) { state.from = state.drag.start; state.to = state.drag.start + 1; describe(); draw(); }   // a click chooses that one bar; Whole take is its own button
    state.drag = null;
  };
  const fromFields = (which) => () => {
    stop();
    const r = editRange(which, (which === 'from' ? fromInput : toInput).value, { from: state.from + 1, to: state.to }, state.bars);
    state.from = r.from - 1; state.to = r.to; describe(); draw();   // describe() also rewrites both fields, so a bad entry snaps back
  };
  fromInput.onchange = fromFields('from'); toInput.onchange = fromFields('to');
  for (const input of [fromInput, toInput]) input.onkeydown = (event) => { if (event.key === 'Escape') { describe(); event.stopPropagation(); } };   // Escape puts the chosen bar back in the field
  canvas.onpointercancel = () => { state.drag = null; };
  whole.onclick = () => { state.from = 0; state.to = state.bars; describe(); draw(); };
  /** Plays the chosen bars, or stops them; false when nothing was played in them. */
  const toggle = () => {
    if (state.stopPreview) { stop(); return true; }
    const chosen = selectRows(state.notes, state.from, state.to, ppq, time());
    if (!chosen.rows.length && !state.also) return false;
    play.textContent = '■ Stop';
    state.stopPreview = preview(chosen.rows, chosen.bars, () => { state.stopPreview = null; play.textContent = playText; });
    return true;
  };
  play.onclick = toggle;
  keepButton.onclick = () => {
    const chosen = selectRows(state.notes, state.from, state.to, ppq, time());
    stop(); keep({ ...chosen, from: state.from, to: state.to, extend: extend.checked }); hide();
  };
  discard.onclick = () => { hide(); onDiscard(); };
  new ResizeObserver(() => { if (!root.hidden) draw(); }).observe(root);
  /** The same take with other notes (another grid): the chosen bars stay. */
  function update(notes) {
    if (root.hidden) return;
    stop(); state.notes = notes; state.bars = Math.max(state.to, state.least, takeBars(notes, ppq, time())); describe(); draw();
  }
  return {
    element: root, show, update, hide, stop, toggle, setKeep(text) { keepButton.textContent = text; }, say,
    get from() { return state.from; }, get to() { return state.to; }, get open() { return !root.hidden; },
    get bars() { return state.to - state.from; }, get playing() { return state.stopPreview !== null; },
  };
}
