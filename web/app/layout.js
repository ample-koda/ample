// Panels: show or hide, resize, remember per project. @ample:layout

import { initPanelSwipe } from './panel-swipe.js';
import { $ } from './ui.js';
import { lowerWindows, windowOverPanel } from './window-chrome.js';
import { resizedByKey } from '../lib/keyboard-resize.mjs';
import { frame } from './phone-frame.js';
import { LOW_TABLET, TABLET } from '../lib/screens.mjs';

/** A panel toggle is on or off for the eye (the class) and for assistive technology (aria-pressed). */
const setOn = (selector, on) => { const button = $(selector); button.classList.toggle('on', on); button.setAttribute('aria-pressed', String(on)); };

// the sizes and which panels are open, per layout: the lanes of Nectar start with the side panels and the bottom panel closed, and closing one there changes nothing in AMPLE
const KEYS = { ample: 'ample.layout', nectar: 'ample.layout.nectar' };
const FIRST = { ample: { min: !frame() && matchMedia(LOW_TABLET).matches }, nectar: { noL: true, noR: true, min: true } };
let which = 'ample';

function load() { try { return JSON.parse(localStorage.getItem(KEYS[which]) || 'null') || { ...FIRST[which] }; } catch { return { ...FIRST[which] }; } }
function store(v) { try { localStorage.setItem(KEYS[which], JSON.stringify(v)); } catch { /* storage may be blocked */ } }

let showLeft = () => {}, reload = () => {};
/** Forgets the sizes and the closed panels of both layouts and shows them as at the start. */
export function resetPanels() {
  for (const key of Object.values(KEYS)) { try { localStorage.removeItem(key); } catch { /* storage may be blocked */ } }
  reload();
}   // set by initLayout
/** Shows the panels as they were left in a layout: 'ample' or 'nectar' (the behaviour `layout`). */
export function usePanelLayout(name) { if (KEYS[name] && name !== which) { which = name; reload(); } }
/** Opens the left panel when it is closed; an open one stays open (a click on its button would close it). On a narrow screen it slides in as a drawer. */
export function openLeft() { showLeft(); }

export function initLayout() {
  const work = $('#work');
  const bottom = $('#bottom');
  const saved = load();
  const narrow = matchMedia('(max-width:900px)');
  const tablet = matchMedia(TABLET);
  const drawersOn = () => narrow.matches || tablet.matches || Boolean(frame());   // a narrow screen, a tablet or a phone, also one lying down that is wide
  const apply = () => {
    work.classList.toggle('noL', !!saved.noL);
    work.classList.toggle('noR', !!saved.noR);
    bottom.classList.toggle('min', !!saved.min);
    if (saved.bh) bottom.style.setProperty('--bh', `${saved.bh}px`);
    // an inline width (from dragging the grip) beats the .noL/.noR class, so a hidden sidebar must set its column to 0 here
    work.style.setProperty('--lw', saved.noL ? '0px' : saved.lw ? `${saved.lw}px` : '');
    work.style.setProperty('--rw', saved.noR ? '0px' : saved.rw ? `${saved.rw}px` : '');
    document.body.classList.toggle('noH', !!saved.noH && !frame());   // a phone has no lip, so its bar cannot be hidden
    $('#lip-top').textContent = saved.noH ? '▾' : '▴';
    $('#lip-top').setAttribute('aria-expanded', String(!saved.noH));
    const drawers = drawersOn();   // the button says whether the drawer is open
    setOn('#tg-left', drawers ? work.classList.contains('dr-L') : !saved.noL);
    setOn('#tg-right', drawers ? work.classList.contains('dr-R') : !saved.noR);
    setOn('#tg-bottom', !saved.min);
    $('#b-mixer').classList.toggle('mix-host', tablet.matches && !frame());   // low: the strips of the lanes, with a fader that is whole
    if (drawers) document.body.dataset.sides = ''; else delete document.body.dataset.sides;
    $('#b-min').textContent = saved.min ? '▴' : '▾';
    $('#lip-left').textContent = (drawers ? !work.classList.contains('dr-L') : saved.noL) ? '▸' : '◂';   // on a drawer the arrow points where the panel comes from
    $('#lip-left').setAttribute('aria-expanded', String(drawers ? work.classList.contains('dr-L') : !saved.noL));
    $('#lip-right').textContent = (drawers ? !work.classList.contains('dr-R') : saved.noR) ? '◂' : '▸';
    $('#lip-right').setAttribute('aria-expanded', String(drawers ? work.classList.contains('dr-R') : !saved.noR));
  };
  const resized = () => window.dispatchEvent(new Event('resize'));
  // the panel may take what is under the header, banner and tab bar, but the canvas keeps 200 px: --bmax follows the real top of the work area
  // a tablet has higher rows of buttons and a status bar under the panel, and the board keeps about 170 px without them;
  // a panel that the person sized there may take more, for long faders
  const kept = () => (tablet.matches && !frame() ? (saved.bh ? 110 : 210) + ($('#statusbar')?.offsetHeight ?? 0) : 200);
  const fit = () => { const room = Math.max(120, Math.round(innerHeight - $('#work').getBoundingClientRect().top - kept())); bottom.style.setProperty('--bmax', `${room}px`); return room; };
  window.addEventListener('resize', fit);
  const flip = (k) => { saved[k] = !saved[k]; store(saved); apply(); resized(); };
  // a tab of the bottom panel opened by the code (a failed block, Project files): the panel is open in the saved state too, else the next ▾ only flipped it back
  // to open and did nothing, and a reload showed it folded (bug 24)
  document.addEventListener('ample:bottom-open', () => { if (saved.min) { saved.min = false; store(saved); apply(); resized(); } });
  // on a narrow screen the sidebars are not columns: the same buttons open them as a drawer over the canvas (not remembered)
  const back = document.createElement('div');
  back.id = 'drawer-back';
  work.append(back);
  const drawer = (name) => {
    const open = work.classList.contains(name);
    work.classList.remove('dr-L', 'dr-R');
    if (!open) { work.classList.add(name); lowerWindows(); }
    const l = work.classList.contains('dr-L'), r = work.classList.contains('dr-R');
    setOn('#tg-left', l);
    setOn('#tg-right', r);
    $('#lip-left').setAttribute('aria-expanded', String(l));
    $('#lip-right').setAttribute('aria-expanded', String(r));
    back.hidden = !(l || r);
    $('#lip-left').textContent = l ? '◂' : '▸';   // the arrow says which way the panel goes
    $('#lip-right').textContent = r ? '▸' : '◂';
  };
  back.hidden = true;
  back.onclick = () => { work.classList.remove('dr-L', 'dr-R'); back.hidden = true; apply(); };
  document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && !e.defaultPrevented && !back.hidden && !windowOverPanel()) back.click(); });
  for (const query of [narrow, tablet]) query.addEventListener('change', () => { if (!drawersOn()) back.click(); apply(); });
  document.addEventListener('ample:frame', () => { if (!drawersOn()) back.click(); else apply(); });
  reload = () => {
    for (const key of Object.keys(saved)) delete saved[key];
    Object.assign(saved, load());
    bottom.style.removeProperty('--bh');
    apply();
    resized();
  };
  const openSide = () => (work.classList.contains('dr-L') ? 'L' : work.classList.contains('dr-R') ? 'R' : '');
  initPanelSwipe({ on: drawersOn, open: openSide, set: (name) => { if (name !== openSide()) { if (name) drawer(`dr-${name}`); else back.click(); } } });
  showLeft = () => {
    if (drawersOn()) { if (!work.classList.contains('dr-L')) drawer('dr-L'); } else if (saved.noL) flip('noL');
  };
  const side = (key, name) => () => (drawersOn() ? drawer(name) : flip(key));
  $('#tg-left').onclick = side('noL', 'dr-L');
  $('#tg-right').onclick = side('noR', 'dr-R');
  // the edge controls do what the buttons of the menu do: on a narrow screen they open and close the drawer
  $('#lip-left').onclick = side('noL', 'dr-L');
  $('#lip-right').onclick = side('noR', 'dr-R');
  $('#lip-top').onclick = () => flip('noH');
  // the tab sits right under the top bar: follow its height (it changes with the window width)
  const header = document.querySelector('header');
  const follow = () => document.documentElement.style.setProperty('--hh', `${header.offsetHeight}px`);
  new ResizeObserver(follow).observe(header);
  follow();
  $('#tg-bottom').onclick = () => flip('min');
  // the block palette only adds blocks: the files of the project have one place, the Project panel (issue 127)
  $('#open-project-panel').onclick = async () => { const { setBottomTab } = await import('./panels.js'); setBottomTab('project'); };
  $('#b-min').onclick = () => flip('min');
  // full screen: only where the browser allows it (not in Safari on an iPhone)
  const fs = $('#btn-fs');
  if (document.fullscreenEnabled) {
    fs.hidden = false;
    const sync = () => { const on = !!document.fullscreenElement; document.body.classList.toggle('fs-on', on); fs.setAttribute('aria-pressed', String(on)); resized(); };
    document.addEventListener('fullscreenchange', sync);
    fs.onclick = () => { (document.fullscreenElement ? document.exitFullscreen() : document.documentElement.requestFullscreen()).catch(() => {}); };
  }
  const grip = $('#bgrip');
  // keyboard: the handle is a separator that can be focused; Up makes the panel taller, Down shorter (Shift: four steps), Home and End go to the least and the most
  grip.setAttribute('role', 'separator'); grip.setAttribute('tabindex', '0'); grip.setAttribute('aria-orientation', 'horizontal');
  grip.setAttribute('aria-label', 'Resize the bottom panel');
  const announceHeight = () => {
    grip.setAttribute('aria-valuemin', '120');
    grip.setAttribute('aria-valuemax', String(fit()));
    grip.setAttribute('aria-valuenow', String(Math.round(bottom.getBoundingClientRect().height)));
  };
  grip.onfocus = announceHeight;
  grip.onkeydown = (e) => {
    const size = resizedByKey(bottom.getBoundingClientRect().height, e.key, { min: 120, max: fit(), grow: 'ArrowUp', shrink: 'ArrowDown', shift: e.shiftKey });
    if (size === null) return;
    e.preventDefault();
    saved.bh = size; saved.min = false; bottom.classList.remove('min'); bottom.style.setProperty('--bh', `${size}px`);
    store(saved); resized(); announceHeight();
  };
  grip.onpointerdown = (e) => {
    grip.setPointerCapture(e.pointerId);
    const y0 = e.clientY, h0 = bottom.getBoundingClientRect().height;
    let frame = 0, nextY = y0;
    const move = (y) => { saved.bh = Math.max(120, Math.min(fit(), Math.round(h0 + (y0 - y)))); saved.min = false; bottom.classList.remove('min'); bottom.style.setProperty('--bh', `${saved.bh}px`); };
    grip.onpointermove = (ev) => {
      nextY = ev.clientY;
      if (!frame) frame = requestAnimationFrame(() => { frame = 0; move(nextY); });
    };
    const end = (ev) => { if (frame) cancelAnimationFrame(frame); frame = 0; move(ev.clientY); grip.onpointermove = grip.onpointerup = grip.onpointercancel = null; store(saved); resized(); };
    grip.onpointerup = end;
    grip.onpointercancel = end;
  };
  const resizeSide = (id, prop, dir) => {
    const handle = $(id);
    const panel = dir === 'l' ? $('#left') : $('#right');
    handle.setAttribute('role', 'separator'); handle.setAttribute('tabindex', '0'); handle.setAttribute('aria-orientation', 'vertical');
    handle.setAttribute('aria-label', dir === 'l' ? 'Resize the block library' : 'Resize the properties');
    const announceWidth = () => {
      handle.setAttribute('aria-valuemin', '160');
      handle.setAttribute('aria-valuemax', '560');
      handle.setAttribute('aria-valuenow', String(Math.round(panel.getBoundingClientRect().width)));
    };
    handle.onfocus = announceWidth;
    handle.onkeydown = (e) => {
      // the library grows to the right, the properties to the left
      const [grow, shrink] = dir === 'l' ? ['ArrowRight', 'ArrowLeft'] : ['ArrowLeft', 'ArrowRight'];
      const size = resizedByKey(panel.getBoundingClientRect().width, e.key, { min: 160, max: 560, grow, shrink, shift: e.shiftKey });
      if (size === null) return;
      e.preventDefault();
      saved[prop] = size; apply(); store(saved); resized(); announceWidth();
    };
    handle.onmousedown = (e) => e.preventDefault();   // no native drag of a library item or a text selection may start under the handle (it cancels the pointer)
    handle.onpointerdown = (e) => {
      handle.setPointerCapture(e.pointerId);
      const x0 = e.clientX, w0 = (dir === 'l' ? $('#left') : $('#right')).getBoundingClientRect().width;
      handle.onpointermove = (ev) => {
        saved[prop] = Math.max(160, Math.min(560, Math.round(w0 + (dir === 'l' ? 1 : -1) * (ev.clientX - x0))));
        apply();
      };
      handle.onpointerup = () => { handle.onpointermove = null; store(saved); resized(); };
    };
  };
  resizeSide('#lgrip', 'lw', 'l');
  resizeSide('#rgrip', 'rw', 'r');
  apply();
  fit();
  resized();
}
