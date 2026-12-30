// The lanes view: channel rack, playlist, mixer and sounds in one picture (the behaviour `layout` = nectar). It only holds the four places; what is in them is drawn by the
// views that also draw it elsewhere: mountRack(host), mountPlaylist(host), mountMixer(host) and mountSounds(host), each giving back { update(), dispose() }.
// Which parts are open and how big is kept in the browser; the song is never touched. @ample:layout
import { $, el, toast } from './ui.js';
import { subscribe } from './store.js';
import { behaviour, onBehaviour } from './workflow.js';
import { registerView, setView, V } from './views.js';
import { usePanelLayout } from './layout.js';
import { frame as phoneFrame } from './phone-frame.js';
import { resizedByKey } from '../lib/keyboard-resize.mjs';
import { cleanParts, mixerHeightIn, onePartIn, PARTS, PART_TITLES, STACK_BELOW, toggledPart } from '../lib/nectar-parts.mjs';

const KEPT = 'ample.layout.lanes';
const read = () => { try { return cleanParts(JSON.parse(localStorage.getItem(KEPT) || 'null')); } catch { return cleanParts(null); } };
let state = read();
const keep = () => { try { localStorage.setItem(KEPT, JSON.stringify(state)); } catch { /* storage may be blocked */ } };

const MOUNTS = {
  rack: ['./sequencer.js', 'mountRack'],
  playlist: ['./playlist.js', 'mountPlaylist'],
  mixer: ['./mixer-view.js', 'mountMixer'],
  browser: ['./sound-browser.js', 'mountSounds'],
};
const mounted = new Map();   // part -> what its mount gave back
const mounting = new Set();
const work = () => $('#nectar-work');
const bodyOf = (part) => $(`#nectar-${part}`);
const sectionOf = (part) => $(`#nectar-${part}-part`);
// one part at a time: a phone, or a work area with no room for more (onePartIn)
const phone = () => Boolean(phoneFrame()) || onePartIn({ width: work().clientWidth, height: work().clientHeight, touch: matchMedia('(pointer: coarse)').matches });
const shown = (part) => state[part] && (!phone() || state.one === part);

/** Whether the lanes are the layout of the person (or of the open project) now. */
export const lanesOn = () => behaviour('layout') === 'nectar';
/** Whether the rack, the Playlist and the mixer are places of the work area: in the lanes, and on a phone in every workflow, where one view shows at a time. */
export const partsInPlace = () => lanesOn() || Boolean(phoneFrame());
/** The part that was used last: it has Delete, the arrows and the keys of its own. null when the lanes are not in view. */
export const activePart = () => (V.mode === 'nectar' ? state.active : null);

async function mount(part) {
  if (mounted.has(part) || mounting.has(part)) return;
  mounting.add(part);
  const host = bodyOf(part), [file, name] = MOUNTS[part];
  try {
    const module = await import(file);
    if (typeof module[name] !== 'function') throw new Error(`${PART_TITLES[part]} is not part of this AMPLE yet.`);
    const made = await module[name](host);
    if (!lanesOn() && !phoneFrame()) { made?.dispose?.(); return; }   // another workflow was chosen while it was made
    mounted.set(part, made ?? {});
  } catch (error) {
    console.error('lanes', part, error);
    host.replaceChildren(el('p', { className: 'note', role: 'status', textContent: error.message || String(error) }));
  } finally { mounting.delete(part); }
}
function unmount() {
  for (const [part, made] of mounted) { made.dispose?.(); bodyOf(part).replaceChildren(); }
  mounted.clear();
}

let frame = 0;
/** One redraw per frame, and only of the parts that are in view. */
function updateSoon() {
  if (frame || V.mode !== 'nectar') return;
  frame = requestAnimationFrame(() => {
    frame = 0;
    if (V.mode !== 'nectar') return;
    for (const part of PARTS) if (shown(part)) mounted.get(part)?.update?.();
  });
}

function paint() {
  const host = work(), one = phone();
  host.classList.toggle('one', one);
  host.classList.toggle('stacked', !one && host.clientWidth < STACK_BELOW);   // too narrow to stand side by side: the rack above the playlist
  for (const part of PARTS) {
    sectionOf(part).hidden = !shown(part);
    sectionOf(part).classList.toggle('active', state.active === part);
  }
  host.classList.toggle('no-top', !shown('rack') && !shown('playlist'));
  host.classList.toggle('no-rack', !shown('rack'));
  host.classList.toggle('no-playlist', !shown('playlist'));
  host.classList.toggle('no-mixer', !shown('mixer'));
  host.classList.toggle('no-browser', !shown('browser'));
  host.style.setProperty('--rack-share', String(state.rackShare));
  host.style.setProperty('--browser-w', `${state.browserWidth}px`);
  host.style.setProperty('--mixer-h', `${mixerHeightIn(state, host.clientHeight || 900)}px`);
  for (const button of host.querySelectorAll('.nectar-choose button')) {
    const on = one ? state.one === button.dataset.part : state[button.dataset.part];
    button.classList.toggle('on', on);
    button.setAttribute('aria-pressed', String(on));
  }
  if (V.mode === 'nectar') for (const part of PARTS) if (shown(part)) mount(part).then(updateSoon);
  if (one) document.dispatchEvent(new CustomEvent('ample:lanes', { detail: state.one }));
}
function change(next) { state = next; keep(); paint(); updateSoon(); }

/** The parts of the lanes as they were at first. */
export function resetLanes() { change(cleanParts(null)); }

/** The key of a part (F5, F6, F9): shows the lanes when another view is open; in the lanes it hides a part that is in view and brings a hidden one back with the keys. */
export function togglePart(part) {
  if (V.mode !== 'nectar') { if (setView('nectar')) change({ ...state, [part]: true, active: part, one: part }); }
  else if (phone() && state.one !== part) showPart(part);   // one part at a time: another one takes its place
  else if (!phone()) change(toggledPart(state, part));
  if (state.active === part) focusPart(part);
}
/** Shows a part and gives it the keys; it never hides one. */
export function showPart(part) {
  if (!PARTS.includes(part)) throw new RangeError(`There is no part ${part}.`);
  if (V.mode !== 'nectar' && !setView('nectar')) return;
  change({ ...state, [part]: true, active: part, one: part });
  document.dispatchEvent(new CustomEvent('ample:place'));   // a view was asked for: nothing stays over it (phone-frame.js)
  focusPart(part);
}
function focusPart(part) { if (!sectionOf(part).contains(document.activeElement)) bodyOf(part).focus({ preventScroll: true }); }
function use(part) { if (state.active !== part) { state = { ...state, active: part }; keep(); for (const p of PARTS) sectionOf(p).classList.toggle('active', p === part); } }

/** A grip between two parts: dragged, or moved with the arrows. `read` gives the size now, `write` takes a new one. */
function grip(name, vertical, label, now, write, limits) {
  const node = el('div', { className: `nectar-grip ${name}`, role: 'separator', tabIndex: 0, 'aria-label': label, 'aria-orientation': vertical ? 'vertical' : 'horizontal' });
  const say = () => {
    const { min, max } = limits();
    node.setAttribute('aria-valuemin', String(min)); node.setAttribute('aria-valuemax', String(max)); node.setAttribute('aria-valuenow', String(Math.round(now())));
  };
  node.onfocus = say;
  node.onkeydown = (event) => {
    const [grow, shrink] = name === 'mixer' ? ['ArrowUp', 'ArrowDown'] : ['ArrowRight', 'ArrowLeft'];
    const size = resizedByKey(now(), event.key, { ...limits(), grow, shrink, shift: event.shiftKey });
    if (size === null) return;
    event.preventDefault(); event.stopPropagation();
    write(size); keep(); paint(); say();
  };
  node.onpointerdown = (event) => {
    if (event.button !== 0) return;
    event.preventDefault();
    node.setPointerCapture(event.pointerId);
    const start = vertical ? event.clientX : event.clientY, size = now(), sign = name === 'mixer' ? -1 : 1;
    const { min, max } = limits();
    const at = (ev) => Math.max(min, Math.min(max, size + (sign * ((vertical ? ev.clientX : ev.clientY) - start))));
    node.onpointermove = (ev) => { write(at(ev)); paint(); };
    const end = () => { node.onpointermove = node.onpointerup = node.onpointercancel = null; keep(); updateSoon(); };
    node.onpointerup = end; node.onpointercancel = end;
  };
  return node;
}

function build() {
  const host = work();
  for (const part of PARTS) {
    const hide = el('button', {
      type: 'button', className: 'nectar-hide', textContent: '✕', title: `Hide the ${PART_TITLES[part].toLowerCase()}`,
      onclick: () => change({ ...state, [part]: false, active: state.active === part ? 'rack' : state.active }),
    });
    sectionOf(part).prepend(el('div', { className: 'nectar-title' }, [el('h3', { textContent: PART_TITLES[part] }), hide]));
    bodyOf(part).tabIndex = -1;
    sectionOf(part).addEventListener('pointerdown', () => use(part), true);
    sectionOf(part).addEventListener('focusin', () => use(part));
  }
  const choose = el('div', { className: 'nectar-choose', role: 'group', 'aria-label': 'Parts of the song' }, PARTS.map((part) => el('button', {
    type: 'button', textContent: PART_TITLES[part], 'data-part': part, title: `Show or hide the ${PART_TITLES[part].toLowerCase()}`,
    onclick: () => change(phone() ? { ...state, [part]: true, one: part, active: part } : { ...state, [part]: !state[part], ...(state[part] ? {} : { active: part }) }),
  })));
  host.prepend(choose);
  const top = () => sectionOf('rack').getBoundingClientRect().width + sectionOf('playlist').getBoundingClientRect().width;
  host.append(
    grip('rack', true, 'Resize the channel rack', () => sectionOf('rack').getBoundingClientRect().width,
      (px) => { state = { ...state, rackShare: Math.min(0.8, Math.max(0.2, px / Math.max(1, top()))) }; },
      () => ({ min: 240, max: Math.max(240, Math.round(top() - 240)) })),
    grip('mixer', false, 'Resize the mixer', () => mixerHeightIn(state, host.clientHeight), (px) => { state = { ...state, mixerHeight: Math.round(px) }; },
      () => ({ min: 120, max: mixerHeightIn({ mixerHeight: 1e6 }, host.clientHeight) })),
    grip('browser', true, 'Resize the sounds', () => state.browserWidth, (px) => { state = { ...state, browserWidth: Math.round(px) }; }, () => ({ min: 160, max: 560 })),
  );
}

/** A key that nothing has taken goes to the part that was used last: a redraw of a part takes the focus away, and Delete must still reach it. */
const PART_KEYS = new Set(['Delete', 'Backspace', 'Enter', 'ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown']);
function handOn(event) {
  if (V.mode !== 'nectar' || event.defaultPrevented || event.target !== document.body || !PART_KEYS.has(event.key) || document.querySelector('dialog:modal')) return;
  const { key, code, ctrlKey, shiftKey, altKey, metaKey } = event;
  const taken = !bodyOf(state.active).dispatchEvent(new KeyboardEvent('keydown', { key, code, ctrlKey, shiftKey, altKey, metaKey, bubbles: false, cancelable: true }));
  if (taken) event.preventDefault();
}

let last = null;
function follow() {
  const on = lanesOn();
  if (on === last) return;
  const first = last === null;
  last = on;
  usePanelLayout(on ? 'nectar' : 'ample');
  $('#vs-nectar').hidden = !on;
  document.body.classList.toggle('nectar', on);
  if (on) { if (V.mode === 'blocks' && !first) setView('nectar'); } else { if (V.mode === 'nectar') setView('blocks'); unmount(); }
}

/** Called when the page has its song: the lanes are the first view in their layout. A song that cannot be read stays in the view that says so. */
export function startLanes() { if (lanesOn() && V.mode === 'blocks') setView('nectar'); }

export function initNectarLayout() {
  build();
  registerView('nectar', () => { paint(); updateSoon(); });
  subscribe(updateSoon);
  onBehaviour(() => { try { follow(); } catch (error) { toast(error.message); } });
  document.addEventListener('ample:show-part', (event) => showPart(event.detail));
  document.addEventListener('keydown', handOn);
  new ResizeObserver(() => { if (V.mode === 'nectar') paint(); }).observe(work());
  // a screen that stops being a phone goes back to the blocks when the lanes are not the layout of the person
  document.addEventListener('ample:frame', () => {
    if (V.mode !== 'nectar') return;
    if (!phoneFrame() && !lanesOn()) setView('blocks'); else paint();
  });
  follow();
}
