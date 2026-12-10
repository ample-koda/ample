// The compact layouts of Remix (a phone upright, a phone on its side; the CSS is in studio.css and lite.css): the ⋯ row of the top bar, the volume row,
// the Live choice, the file row, the log drawer and the "Wrap lines" choice of the editor (that one is on every layout).
import { COMPACT_QUERY, PHONE_QUERY } from './studio.mjs';

export const WRAP_KEY = 'ample-remix.wrap';
export const LINES_KEY = 'ample-remix.lines';

const $ = (selector) => document.querySelector(selector);

/**
 * @param {{ editor: () => ({ setWrap?: (on: boolean) => void } | null) }} host
 */
export function createCompact(host) {
  const body = document.body, compact = matchMedia(COMPACT_QUERY);
  const flag = (name, on, button) => { body.classList.toggle(name, on); button?.setAttribute('aria-expanded', String(on)); };

  // ---- the ⋯ button of a phone held upright: File, Demos, Export and Help in a row under the top bar
  const menuButton = $('#rx-phone-menu');
  const setMenus = (open) => flag('rx-menus-open', open, menuButton);
  menuButton.onclick = () => setMenus(!body.classList.contains('rx-menus-open'));
  $('#lite-demos-btn').addEventListener('click', () => setMenus(false));
  document.addEventListener('click', (event) => {
    if (event.target.closest?.('#lite-bar .rx-drop [role^="menuitem"], #lite-export-menu [role="menuitem"]')) setMenus(false);
  });

  // ---- Volume: a row with the slider under the play row
  const volume = $('#rx-vol-btn');
  volume.onclick = () => flag('rx-vol-open', !body.classList.contains('rx-vol-open'), volume);

  // ---- Live: one choice for the Listen button and its target (they stay in the page, hidden, and do the work)
  const live = $('#rx-live'), listenPlay = $('#lite-listen-play'), listenTarget = $('#lite-listen-target');
  const listening = () => listenPlay.getAttribute('aria-pressed') === 'true';
  // a choice only arms Live (the Listen button's on state): Play starts it and stops it again; a song that already plays goes on into Live from where it is
  const syncLive = () => {
    live.value = listening() ? listenTarget.value : 'off';
    body.classList.toggle('rx-live-off', live.value === 'off');   // the bars of a range show only while Live is on
  };
  live.onchange = () => {
    const want = live.value;
    if (want === 'off') { if (listening()) listenPlay.click(); }
    else {
      if (listenTarget.value !== want) { listenTarget.value = want; listenTarget.dispatchEvent(new Event('change')); }
      if (!listening()) listenPlay.click();
    }
    setTimeout(syncLive, 0);
  };
  new MutationObserver(syncLive).observe(listenPlay, { attributes: true, attributeFilter: ['aria-pressed'] });
  syncLive();

  // ---- the file row: Files opens the file browser (a screen of its own)
  const filesToggle = $('#lite-files-toggle'), filesButton = $('#rx-files-btn');
  filesButton.onclick = () => filesToggle.click();
  new MutationObserver(() => filesButton.setAttribute('aria-expanded', filesToggle.getAttribute('aria-expanded') ?? 'false'))
    .observe(filesToggle, { attributes: true, attributeFilter: ['aria-expanded'] });

  // ---- the log drawer: the tab row is a bar at the bottom; a tab opens its pane over the editor, the open tab closes it again
  const tabs = $('#lite-console .lite-tabs');
  const setDrawer = (open) => body.classList.toggle('rx-drawer-open', open);
  let before = null;
  tabs.addEventListener('click', (event) => {
    const tab = event.target.closest('[role="tab"]');
    before = tab ? tab.getAttribute('aria-selected') === 'true' : null;
  }, true);
  tabs.addEventListener('click', () => {
    if (before === null || !compact.matches) return;
    setDrawer(!(body.classList.contains('rx-drawer-open') && before));
  });
  // a problem that is chosen goes to its line: the drawer gets out of the way
  $('#lite-problems').addEventListener('click', (event) => { if (compact.matches && event.target.closest('li')) setDrawer(false); });
  document.addEventListener('pointerdown', (event) => {
    if (body.classList.contains('rx-drawer-open') && !event.target.closest?.('#lite-foot, dialog')) setDrawer(false);
  });
  // Escape closes the drawer, and the ⋯ row when no menu of it is open (seen before the menus close themselves: the capture phase)
  document.addEventListener('keydown', (event) => {
    if (event.key !== 'Escape') return;
    if (body.classList.contains('rx-drawer-open')) setDrawer(false);
    if (body.classList.contains('rx-menus-open') && !document.querySelector('#lite-bar .rx-drop:not([hidden]), #lite-export-menu:not([hidden])')) setMenus(false);
  }, true);

  // ---- Wrap lines: off by default on a wide screen, on by default on a phone; a choice is kept per kind of screen
  const wrap = $('#rx-wrap'), wrapItem = $('#rx-wrap-item');
  const key = () => `${WRAP_KEY}.${compact.matches ? 'phone' : 'wide'}`;
  const wanted = () => {
    let kept = null;
    try { kept = localStorage.getItem(key()); } catch { /* storage blocked: the default */ }
    return kept === '1' ? true : kept === '0' ? false : compact.matches;
  };
  const showWrap = () => {
    wrapItem?.setAttribute('aria-checked', String(wrap.checked));
    const mark = wrapItem?.querySelector('.rx-mark');
    if (mark) mark.textContent = wrap.checked ? '●' : '';
    host.editor()?.setWrap?.(wrap.checked);
    host.editor()?.setCompactGutter?.(compact.matches);
  };
  const applyWrap = () => { wrap.checked = wanted(); showWrap(); };
  wrap.onchange = () => {
    try { localStorage.setItem(key(), wrap.checked ? '1' : '0'); } catch { /* as above */ }
    showWrap();
  };
  if (wrapItem) wrapItem.onclick = () => { wrap.checked = !wrap.checked; wrap.dispatchEvent(new Event('change')); };

  // ---- Line numbers (with the fold gutter): off by default on a phone held upright, so the code starts at the left edge; on elsewhere.
  // The choice is kept per kind of screen (upright, on its side, wide).
  const phone = matchMedia(PHONE_QUERY), linesItem = $('#rx-lines-item');
  const linesKey = () => `${LINES_KEY}.${phone.matches ? 'phone' : compact.matches ? 'side' : 'wide'}`;
  const showLines = (on) => {
    body.classList.toggle('rx-gutters-off', !on);
    linesItem?.setAttribute('aria-checked', String(on));
    const mark = linesItem?.querySelector('.rx-mark');
    if (mark) mark.textContent = on ? '●' : '';
  };
  const linesWanted = () => {
    let kept = null;
    try { kept = localStorage.getItem(linesKey()); } catch { /* storage blocked: the default */ }
    return kept === '1' ? true : kept === '0' ? false : !phone.matches;
  };
  const applyLines = () => showLines(linesWanted());
  if (linesItem) linesItem.onclick = () => {
    const on = !body.classList.contains('rx-gutters-off') ? false : true;
    try { localStorage.setItem(linesKey(), on ? '1' : '0'); } catch { /* as above */ }
    showLines(on);
  };
  phone.addEventListener('change', applyLines);
  applyLines();

  // the key row over the on-screen keyboard: only while the text has focus on a phone; tapping it keeps the focus (and the keyboard)
  const keys = $('#rx-keys'), inText = () => !!document.activeElement?.closest?.('#lite-editor .cm-content');
  const placeKeys = () => {
    if (!keys || keys.hidden) return;
    const vv = window.visualViewport;
    const covered = vv ? Math.max(0, window.innerHeight - (vv.offsetTop + vv.height)) : 0;
    keys.style.bottom = covered + 'px';
    body.style.setProperty('--keys-cover', covered + keys.offsetHeight + 'px');
    host.editor()?.revealCaret?.(keys.getBoundingClientRect().top);
  };
  const showKeys = () => {
    if (!keys) return;
    const on = compact.matches && inText();
    keys.hidden = !on;
    body.classList.toggle('rx-keys-open', on);
    if (on) placeKeys(); else body.style.removeProperty('--keys-cover');
  };
  if (keys) {
    for (const type of ['pointerdown', 'mousedown']) keys.addEventListener(type, (event) => event.preventDefault());
    keys.addEventListener('click', (event) => {
      const key = event.target.closest('button')?.dataset.key, editor = host.editor();
      if (!key || !editor) return;
      if (key === 'suggest') editor.complete?.();
      else if (key === 'tab') editor.indent?.();
      else if (key === 'braces') editor.insertPair?.('{ ', ' }');
      else if (key === 'quotes') editor.insertPair?.('"', '"');
      else if (key === 'undo') editor.undo?.();
      requestAnimationFrame(placeKeys);
    });
    document.addEventListener('focusin', showKeys);
    document.addEventListener('focusout', () => setTimeout(showKeys, 0));
    window.visualViewport?.addEventListener('resize', placeKeys);
    window.visualViewport?.addEventListener('scroll', placeKeys);
  }

  compact.addEventListener('change', () => {
    showKeys();
    applyLines();
    applyWrap();
    if (!compact.matches) { setDrawer(false); setMenus(false); flag('rx-vol-open', false, volume); }
  });
  applyWrap();
  return { applyWrap, setDrawer };
}
