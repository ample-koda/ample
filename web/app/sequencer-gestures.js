// The gestures of the sequencer: painting steps with a drag, dragging a clip over bars and tracks, a sound file over the tracks. While a drag runs only classes change; the song is
// written once, when the button comes up. Escape puts everything back and writes nothing. The meaning of the buttons is in lib/rack-gestures.mjs. @ample:sequencer
import { el } from './ui.js';
import { behaviour } from './workflow.js';
import { clickValue, isOn, nameWidth, paintLabel, paintValue, rightClick, shiftDrag, stepAt, stepsBetween, strength, trackAt } from '../lib/rack-gestures.mjs';

export const mouseScheme = () => behaviour('mouse.scheme');

/** The label beside the mouse. */
let tag = null;
export function showTag(event, text, bad = false) {
  tag ??= el('div', { className: 'drag-tag', role: 'status' });
  if (!tag.isConnected) document.body.append(tag);
  tag.textContent = text;
  tag.classList.toggle('bad', bad);
  tag.style.left = `${Math.min(event.clientX + 14, innerWidth - tag.offsetWidth - 6)}px`;
  tag.style.top = `${Math.max(4, event.clientY - 30)}px`;
}
export const hideTag = () => tag?.remove();

/**
 * One drag: move and end get the event; Escape, a lost pointer or a button that came up unseen ends it with cancel. The window is listened to and the pointer is not captured: a captured
 * pointer gives its click to what holds it, and then a plain click on a step would be lost.
 * @param {PointerEvent} event the press
 * @param {{ move: (event: PointerEvent) => void, end: (event: PointerEvent) => void, cancel: () => void }} on
 */
export function follow(event, { move, end, cancel }) {
  const held = event.button === 2 ? 2 : 1, own = (e) => e.pointerId === event.pointerId;
  const stop = () => {
    removeEventListener('pointermove', moved, true);
    removeEventListener('pointerup', up, true);
    removeEventListener('pointercancel', lost, true);
    removeEventListener('keydown', key, true);
    hideTag();
  };
  const lost = (e) => { if (e && !own(e)) return; stop(); cancel(); };
  const moved = (e) => { if (!own(e)) return; if (e.buttons && !(e.buttons & held)) lost(); else move(e); };
  const up = (e) => { if (!own(e)) return; stop(); end(e); };
  const key = (e) => { if (e.key !== 'Escape') return; e.preventDefault(); e.stopPropagation(); lost(); };
  addEventListener('pointermove', moved, true);
  addEventListener('pointerup', up, true);
  addEventListener('pointercancel', lost, true);
  addEventListener('keydown', key, true);
}

/**
 * A sweep of the right button that wipes the clips it touches, one step when the button comes up; Escape wipes nothing.
 * @param {PointerEvent} event the press @param {{ clipAt: (x: number, y: number) => HTMLElement | null, done: (clips: HTMLElement[]) => void, none?: () => void }} on none: the button came up
 * and no clip was touched
 */
export function sweepClips(event, { clipAt, done, none = () => {} }) {
  const gone = new Set();
  let x = event.clientX, y = event.clientY;
  const take = (clip) => { if (clip) { gone.add(clip); clip.classList.add('wiping'); } };
  take(clipAt(x, y));
  follow(event, {
    move: (e) => {
      // every place between the last one and this one, so a quick mouse skips no clip
      const steps = Math.max(1, Math.ceil(Math.hypot(e.clientX - x, e.clientY - y) / 6));
      for (let i = 1; i <= steps; i++) take(clipAt(x + (e.clientX - x) * i / steps, y + (e.clientY - y) * i / steps));
      x = e.clientX; y = e.clientY;
      if (gone.size) showTag(e, `delete ${gone.size} clip${gone.size === 1 ? '' : 's'}`);
    },
    end: () => { if (gone.size) done([...gone]); else none(); },
    cancel: () => gone.forEach((clip) => clip.classList.remove('wiping')),
  });
}

/**
 * Makes the steps of one row answer to the mouse, the wheel and the keyboard.
 * @param {HTMLElement} row the row; its steps are `.seqc` with data-bar, data-step and data-value
 * Painting with a drag and clearing with the right button belong to the Nectar scheme; draws gives them to a view that is new, in both schemes.
 * @param {{ step: (cell: {bar: number, step: number}, value: string | null) => void, paint: (cells: {bar: number, step: number}[], value: string) => void }} write
 */
export function wireSteps(row, write, { draws = false } = {}) {
  const cells = [...row.querySelectorAll('.seqc')];
  const placeOf = (cell) => ({ bar: Number(cell.dataset.bar), step: Number(cell.dataset.step) });
  let painted = false;   // the click that follows a drag is no click
  row.addEventListener('contextmenu', (event) => { if ((draws || mouseScheme() === 'nectar') && event.target.closest('.seqc')) { event.preventDefault(); event.stopPropagation(); } });
  row.addEventListener('pointerdown', (event) => {
    const first = event.target.closest('.seqc');
    painted = false;
    if (!draws && mouseScheme() !== 'nectar') return;   // the AMPLE scheme: a click is all there is
    // a finger taps (the order of the strengths, as before) and scrolls: it does not paint
    if (!first || first.disabled || event.pointerType === 'touch' || (event.button === 0 && event.shiftKey)) return;
    const value = paintValue({ button: event.button, first: first.dataset.value, scheme: mouseScheme() });
    if (value === null) return;
    const boxes = cells.map((cell) => cell.getBoundingClientRect());
    let last = cells.indexOf(first);
    const begin = last, over = new Set([last]);
    const mark = () => cells.forEach((cell, i) => {
      cell.classList.toggle('paint-on', over.has(i) && value !== '.');
      cell.classList.toggle('paint-off', over.has(i) && value === '.');
    });
    const clear = () => cells.forEach((cell) => cell.classList.remove('paint-on', 'paint-off'));
    if (event.button === 2) mark();
    follow(event, {
      move: (e) => {
        const at = stepAt(e.clientX, boxes);
        if (at < 0 || (at === last && !painted)) return;
        painted = true;
        for (const i of stepsBetween(last, at)) over.add(i);
        last = at;
        mark();
        showTag(e, paintLabel([...over], value));
      },
      end: () => {
        clear();
        if (!painted && event.button !== 2) return;   // one step with the left button: the click does it
        const changed = [...over].sort((a, b) => a - b).filter((i) => isOn(cells[i].dataset.value) !== (value !== '.'));
        if (changed.length) write.paint(changed.map((i) => placeOf(cells[i])), value);
        else if (begin === last) painted = false;
      },
      cancel: () => { painted = true; clear(); },
    });
  });
  for (const cell of cells) {
    cell.onclick = (event) => {
      if (painted && event.detail !== 0) { painted = false; return; }
      const value = clickValue({ first: cell.dataset.value, scheme: event.pointerType === 'touch' ? 'ample' : mouseScheme(), shift: event.shiftKey, key: event.detail === 0 });
      if (value !== undefined) write.step(placeOf(cell), value);
    };
    cell.addEventListener('keydown', (event) => {
      if (event.key !== 'Delete' && event.key !== 'Backspace') return;
      event.preventDefault(); event.stopPropagation();   // the Delete of the page is for the chosen clip
      if (isOn(cell.dataset.value)) write.step(placeOf(cell), '.');
    });
    // the wheel over a step that sounds changes its strength; elsewhere, and in the AMPLE scheme, it scrolls
    cell.addEventListener('wheel', (event) => {
      if (cell.disabled || mouseScheme() !== 'nectar' || !isOn(cell.dataset.value) || event.ctrlKey) return;
      event.preventDefault();
      const next = strength(cell.dataset.value, event.deltaY < 0 ? 1 : -1);
      cell.dataset.value = next;   // the next turn counts on before the answer is there
      write.step(placeOf(cell), next);
    }, { passive: false });
  }
}

/** What a right click on a clip does here: `delete` or `menu`. A menu key is no right click. */
export function clipRightClick(event, clip, locked, touch = false) {
  const box = clip.getBoundingClientRect();
  if (event.button !== 2) return 'menu';
  return rightClick({ scheme: mouseScheme(), touch, alt: event.altKey, onName: event.clientX - box.left <= nameWidth(box.width), locked });
}

/**
 * Drags a clip of the sequencer over the bars and the tracks. The clip follows the mouse, a dashed outline stays where it was, and the track it would land on is marked.
 * @param {PointerEvent} event the press on the clip
 * @param {{ clip: HTMLElement, at: number, track: number, most: number, barAt: (dx: number) => number, xOf: (bar: number) => number, lanes: HTMLElement[],
 *   drop: (to: { at: number, track: number, copy: boolean }) => void, back: () => void }} drag
 */
export function dragClip(event, { clip, at, track, most, barAt, xOf, lanes, drop, back }) {
  const startX = event.clientX, own = lanes.find((lane) => Number(lane.dataset.track) === track);
  const boxes = lanes.map((lane) => { const box = lane.getBoundingClientRect(); return { track: Number(lane.dataset.track), top: box.top, bottom: box.bottom }; });
  const shift = shiftDrag({ scheme: mouseScheme(), view: 'sequencer' });
  const home = boxes.find((box) => box.track === track)?.top ?? 0;
  let to = { at, track, copy: false }, ghost = null, extra = null;
  const tidy = () => {
    ghost?.remove(); extra?.remove();
    clip.classList.remove('dragging', 'copying');
    clip.style.transform = '';
    lanes.forEach((lane) => lane.classList.remove('drop-track'));
  };
  follow(event, {
    move: (e) => {
      if (!ghost && Math.hypot(e.clientX - startX, e.clientY - event.clientY) < 4) return;
      if (!ghost) {
        ghost = clip.cloneNode(true);
        ghost.className = 'sqclip ghost';
        ghost.removeAttribute('tabindex'); ghost.removeAttribute('data-clip'); ghost.setAttribute('aria-hidden', 'true');
        own?.append(ghost);
        clip.classList.add('dragging');
      }
      const held = e.shiftKey || (to.copy && shift === 'copy');   // letting go of Shift keeps the copy
      const next = trackAt(e.clientY, boxes, most);
      to = { at: held && shift === 'same-bar' ? at : barAt(e.clientX - startX), track: next, copy: held && shift === 'copy' };
      clip.classList.toggle('copying', to.copy);
      ghost.classList.toggle('stays', to.copy);
      clip.style.left = `${xOf(to.at)}px`;
      const lane = boxes.find((box) => box.track === next);
      if (!lane && !extra) { extra = el('div', { className: 'sqtrack empty new-track' }); extra.dataset.track = String(next); lanes.at(-1)?.after(extra); }
      if (lane && extra) { extra.remove(); extra = null; }
      clip.style.transform = `translateY(${(lane?.top ?? boxes.at(-1).bottom) - home}px)`;
      lanes.forEach((x) => x.classList.toggle('drop-track', Number(x.dataset.track) === next));
      showTag(e, `${to.copy ? 'copy to ' : ''}bar ${to.at} · track ${next}`);
    },
    end: () => {
      const moved = to.copy || to.at !== at || to.track !== track;
      if (moved) drop(to);
      tidy();
      if (!moved) back();
    },
    cancel: () => { tidy(); clip.style.left = `${xOf(at)}px`; back(); },
  });
}
