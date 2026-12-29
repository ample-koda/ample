// The Studio-style layout of Remix: menus, the hint panel, the build segment, the fold of the transport bar and the theme.
// The logic that needs no DOM is in studio.mjs (and tested there); this file only wires the elements of index.html.
import { COMPACT_QUERY, FOLD_ORDER, PANEL_KEY, PHONE_QUERY, THEME_KEY, clampPanel, firstLine, fillPercent, foldCount, hintFrom, playLabel, runText, themeOf } from './studio.mjs';

const $ = (selector, root = document) => root.querySelector(selector);

/**
 * @param {{ audio: HTMLAudioElement, building: () => boolean, songName: () => string, songText?: () => string, reportLink: () => (string|null) }} host
 */
export function createStudio(host) {
  const { audio } = host;
  const root = document.documentElement;
  const hintLine = $('#rx-hintline'), songLabel = $('#rx-song'), segment = $('.rx-segment'), bar = $('#rx-transport');
  let progress = null, starting = false, hovered = '';

  // ---- theme
  const applyTheme = (name) => {
    const theme = themeOf(name);
    root.dataset.rxTheme = theme;
    for (const item of document.querySelectorAll('[data-theme-pick]')) {
      const on = item.dataset.themePick === theme;
      item.setAttribute('role', 'menuitemradio');
      item.setAttribute('aria-checked', String(on));
      $('.rx-mark', item).textContent = on ? '●' : '';
    }
    return theme;
  };
  let stored = null;
  try { stored = localStorage.getItem(THEME_KEY); } catch { /* storage blocked: the theme is for this visit only */ }
  applyTheme(stored);
  const pickTheme = (name) => { const theme = applyTheme(name); try { localStorage.setItem(THEME_KEY, theme); } catch { /* as above */ } window.dispatchEvent(new Event('resize')); };

  // ---- on a phone (upright or on its side) Listen is the Live choice of the bar (remix-compact.js), the bars of Live sit next to it,
  // and the status of Listen goes to the hint panel
  const listenRow = $('#lite-listen'), listenZone = $('#rx-listenzone'), listenStatus = $('#lite-listen-status');
  const listenRange = $('#lite-listen-range'), listenStatusParent = listenStatus.parentElement;
  const phoneQuery = matchMedia(COMPACT_QUERY);
  // only while Live listens: "Stopped" says nothing that the Live choice does not show already
  const listenNote = () => (phoneQuery.matches && $('#lite-listen-play')?.getAttribute('aria-pressed') === 'true' ? listenStatus.textContent : '');
  const placeListen = () => {
    if (phoneQuery.matches) document.getElementById('rx-rangerow')?.append(listenRange);   // a row of its own under the play row
    else listenStatusParent.insertBefore(listenRange, listenStatus);
    listenZone.hidden = !phoneQuery.matches || listenRow.hidden;
    render();
  };
  // ---- the run state, the build segment and the hint panel
  const livePlays = () => document.getElementById('lite-listen')?.dataset.playing === 'true';
  const playing = () => !audio.paused && !audio.ended;
  const paused = () => audio.paused && !audio.ended && audio.currentTime > 0;
  const hasSound = () => !!(audio.currentSrc || audio.src);
  const length = () => (hasSound() && Number.isFinite(audio.duration) ? audio.duration : 0);
  const state = () => runText({
    building: host.building(), progress, starting, playing: playing(), paused: paused(), note: host.status() || listenNote(), builtIn: host.builtIn(),
    length: length(), song: host.songText?.() ?? '',
  });
  const playText = $('#rx-play-label'), hintPanel = $('#rx-hint'), buildButton = $('#lite-build');
  const render = () => {
    const building = host.building();
    segment.dataset.state = starting ? 'starting' : building ? 'building' : 'idle';
    segment.style.setProperty('--rx-fill', fillPercent(progress));
    songLabel.textContent = host.songName() || 'AMPLE Remix';
    const now = state();
    hintLine.textContent = hovered || now;
    hintPanel.dataset.state = /^Ready/.test(now) ? 'ready' : /^Not built/.test(now) ? 'idle' : 'busy';
    // the big button of a phone says what a press does: build, play or pause (the build segment is not shown there)
    if (playText) playText.textContent = playLabel({ building, progress, playing: playing(), live: livePlays(), fresh: buildButton?.dataset.fresh === '1' && hasSound() });
  };
  audio.addEventListener('playing', () => { starting = false; render(); });
  for (const type of ['pause', 'ended', 'emptied', 'durationchange', 'loadedmetadata']) audio.addEventListener(type, render);

  // a phone has no hover: a tap would put the help of a button where the state of the song belongs
  const hover = (event) => { if (phoneQuery.matches) return; hovered = hintFrom(event.target, null); render(); };
  document.addEventListener('mouseover', hover);
  document.addEventListener('focusin', hover);
  document.addEventListener('mouseleave', () => { hovered = ''; render(); });
  document.addEventListener('focusout', (event) => { if (!event.relatedTarget) { hovered = ''; render(); } });

  // ---- menus
  const menus = [...document.querySelectorAll('.rx-menu')];
  const dropOf = (menu) => $('.rx-drop', menu) ?? $('#lite-export-menu', menu);
  const buttonOf = (menu) => $('button[aria-haspopup="menu"]', menu);
  const closeAll = (except = null) => {
    for (const menu of menus) {
      if (menu === except) continue;
      const drop = dropOf(menu), button = buttonOf(menu);
      if (drop && !drop.hidden) { drop.hidden = true; button?.setAttribute('aria-expanded', 'false'); }
    }
  };
  const itemsOf = (drop) => [...drop.querySelectorAll('[role^="menuitem"]:not([hidden]):not(:disabled)')];
  const open = (menu) => {
    closeAll(menu);
    for (const item of menu.querySelectorAll('[data-needs]')) item.hidden = !!$(item.dataset.needs)?.hidden;
    const drop = dropOf(menu), button = buttonOf(menu);
    if (!drop || !button || !drop.hidden) return;
    if (menu.id === 'rx-more-wrap') fillMore();
    drop.hidden = false; button.setAttribute('aria-expanded', 'true');
  };
  for (const menu of menus) {
    const button = buttonOf(menu), drop = $('.rx-drop', menu);
    if (!button || !drop) continue;   // the Export menu has its own handlers in lite.js
    button.addEventListener('click', (event) => {
      event.stopPropagation();
      if (drop.hidden) { open(menu); itemsOf(drop)[0]?.focus(); } else closeAll();
    });
    drop.addEventListener('click', (event) => {
      const item = event.target.closest('[role^="menuitem"]');
      if (!item) return;
      if (item.dataset.themePick) pickTheme(item.dataset.themePick);
      closeAll();
      if (item.dataset.click) $(item.dataset.click)?.click();
    });
    drop.addEventListener('keydown', (event) => {
      const items = itemsOf(drop), at = items.indexOf(document.activeElement);
      if (event.key === 'ArrowDown') { event.preventDefault(); items[(at + 1) % items.length]?.focus(); }
      else if (event.key === 'ArrowUp') { event.preventDefault(); items[(at - 1 + items.length) % items.length]?.focus(); }
    });
  }
  // a click anywhere else closes a menu; the capture phase sees it also where a handler stops it (the Export button)
  document.addEventListener('click', (event) => { if (!menus.some((menu) => menu.contains(event.target))) closeAll(); }, true);
  document.addEventListener('keydown', (event) => {
    if (event.key !== 'Escape') return;
    const openMenu = menus.find((menu) => { const drop = $('.rx-drop', menu); return drop && !drop.hidden; });
    if (openMenu) { closeAll(); buttonOf(openMenu)?.focus(); }
  });
  // the Export menu opens on its own button: close the others when it does
  $('#lite-export-btn')?.addEventListener('click', () => closeAll($('#lite-export-wrap')), true);
  // moving along the bar with the arrow keys while a menu is open
  bar.ownerDocument.querySelector('#lite-bar')?.addEventListener('keydown', (event) => {
    if (event.key !== 'ArrowLeft' && event.key !== 'ArrowRight') return;
    const order = menus.filter((menu) => buttonOf(menu) && $('.rx-drop', menu) && menu.closest('#lite-bar'));
    const current = order.findIndex((menu) => !$('.rx-drop', menu).hidden);
    if (current < 0) return;
    event.preventDefault();
    const next = order[(current + (event.key === 'ArrowRight' ? 1 : -1) + order.length) % order.length];
    open(next); itemsOf($('.rx-drop', next))[0]?.focus();
  });

  // ---- Report a problem: only where the server has an address
  const mail = host.reportLink();
  for (const link of document.querySelectorAll('.rx-report')) { if (mail) { link.href = mail; link.hidden = false; } }

  // ---- the views of the bar: Remix has the piano roll (a clip of the song), mirrored from the button of the file bar
  const notes = $('#lite-notes'), viewNotes = $('#rx-view-notes');
  const syncNotes = () => { viewNotes.disabled = notes.hidden; };
  new MutationObserver(syncNotes).observe(notes, { attributes: true, attributeFilter: ['hidden'] });
  viewNotes.onclick = () => notes.click();
  syncNotes();

  // ---- the fold: views, then toggles, then the meter go into the » menu when the bar is too narrow
  const more = $('#rx-more-wrap'), moreMenu = $('#rx-more-menu');
  const zone = (name) => $(`[data-fold="${name}"]`, bar);
  const phone = matchMedia(PHONE_QUERY);
  let folded = 0;
  function fillMore() {
    moreMenu.textContent = '';
    const add = (label, run, disabled = false) => {
      const item = document.createElement('button');
      item.type = 'button'; item.setAttribute('role', 'menuitem'); item.textContent = label; item.disabled = disabled;
      item.onclick = () => { closeAll(); run(); };
      moreMenu.append(item);
    };
    const hidden = new Set(FOLD_ORDER.slice(0, folded));
    if (hidden.has('views')) add('Notes', () => viewNotes.click(), viewNotes.disabled);
    if (hidden.has('toggles')) {
      add(audio.loop ? 'Loop: on' : 'Loop: off', () => $('#rx-loop').click());
      add('Download the sound', () => $('#rx-download').click(), $('#rx-download').disabled);
    }
    if (hidden.has('meter')) add(audio.muted ? 'Unmute' : 'Mute', () => $('#rx-mute').click());
  }
  function fit() {
    for (const name of FOLD_ORDER) zone(name).hidden = false;
    more.hidden = true;
    folded = 0;
    if (phone.matches) return;   // a phone wraps the bar instead
    const parts = [...bar.children].filter((child) => !child.hidden && !child.classList.contains('lite-gap'));
    const gap = parseFloat(getComputedStyle(bar).columnGap) || 0, pad = parseFloat(getComputedStyle(bar).paddingLeft) + parseFloat(getComputedStyle(bar).paddingRight);
    const widths = {};
    let fixed = pad;
    for (const child of parts) {
      const name = child.dataset?.fold;
      const width = child === $('#rx-hint') ? parseFloat(getComputedStyle(child).minWidth) || 0 : child.getBoundingClientRect().width;
      if (name) widths[name] = width + gap; else fixed += width + gap;
    }
    const chevron = 36 + gap;
    const count = foldCount(bar.clientWidth, fixed, widths, chevron);
    folded = count;
    FOLD_ORDER.forEach((name, index) => { zone(name).hidden = index < count; });
    more.hidden = count === 0;
  }
  new ResizeObserver(fit).observe(bar);
  phone.addEventListener('change', fit);
  document.fonts?.ready.then(fit);
  // the Listen controls move into the bar on a phone: count again what fits, the width of the bar itself does not change by it
  const placeAndFit = () => { placeListen(); fit(); };
  placeAndFit();
  phoneQuery.addEventListener('change', placeAndFit);
  new MutationObserver(placeAndFit).observe(listenRow, { attributes: true, attributeFilter: ['hidden'] });
  new MutationObserver(render).observe(listenStatus, { childList: true, characterData: true, subtree: true });
  render();

  // The splitter above the bottom panel: drag, arrow keys, double-click for the default; the height is kept.
  const foot = document.getElementById('lite-foot');
  const split = document.getElementById('rx-split');
  if (foot && split) {
    const tabs = foot.querySelector('.lite-tabs');
    const bounds = () => {
      const top = (document.getElementById('lite-main')?.getBoundingClientRect().top ?? 0) + window.scrollY;
      return { min: (tabs?.offsetHeight ?? 32) + 2, total: window.innerHeight - top };
    };
    const setHeight = (value, keep) => {
      const height = clampPanel(value, bounds());
      if (height === null) { document.body.style.removeProperty('--rx-foot-h'); split.removeAttribute('aria-valuenow'); }
      else { document.body.style.setProperty('--rx-foot-h', `${height}px`); split.setAttribute('aria-valuenow', String(height)); }
      if (keep) { try { height === null ? localStorage.removeItem(PANEL_KEY) : localStorage.setItem(PANEL_KEY, String(height)); } catch { /* storage blocked */ } }
      return height;
    };
    const current = () => Math.round(foot.getBoundingClientRect().height);
    let saved = null;
    try { saved = localStorage.getItem(PANEL_KEY); } catch { /* storage blocked: the height is for this visit only */ }
    if (saved !== null) setHeight(saved, false);
    let drag = null;
    split.addEventListener('pointerdown', (event) => {
      drag = { y: event.clientY, h: current() };
      split.setPointerCapture(event.pointerId);
      event.preventDefault();
    });
    split.addEventListener('pointermove', (event) => { if (drag) setHeight(drag.h + drag.y - event.clientY, false); });
    const end = () => { if (drag) { drag = null; setHeight(current(), true); } };
    split.addEventListener('pointerup', end);
    split.addEventListener('pointercancel', end);
    split.addEventListener('dblclick', () => setHeight(null, true));
    split.addEventListener('keydown', (event) => {
      const step = event.shiftKey ? 80 : 20;
      const delta = { ArrowUp: step, ArrowDown: -step }[event.key];
      if (delta !== undefined) { event.preventDefault(); setHeight(current() + delta, true); }
      else if (event.key === 'Home') { event.preventDefault(); setHeight(0, true); }
      else if (event.key === 'End') { event.preventDefault(); setHeight(99999, true); }
    });
    window.addEventListener('resize', () => { const now = document.body.style.getPropertyValue('--rx-foot-h'); if (now) setHeight(parseFloat(now), false); });
  }

  return {
    /** The progress of the running build, 0 to 1 (null: none). */
    progress(value) { progress = Number.isFinite(value) ? value : null; render(); },
    /** The build is done and the sound is about to start: the pink band moves until it does. */
    starting(on) { starting = !!on; render(); },
    refresh: render,
    fit,
    hint: (text) => { hovered = firstLine(text); render(); },
  };
}
