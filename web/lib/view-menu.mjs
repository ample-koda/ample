// How the views of the web Studio use the menu shell (menu-shell.mjs): a view marks the things that have a menu and wires one element once; the shell then opens the menu
// with a right click, Shift+F10, the menu key and a long press. `data-unplanned` on #menu lists the rows of the view that no line of the plan names (the specs read it).
import { arrange } from './thing-menu.mjs';
import { openThingMenu, wireThingMenu } from './menu-shell.mjs';

const nearest = (event) => (event?.target instanceof Element ? event.target.closest('[data-thing-menu]') : null);

/** Notes in #menu which of the items no line of the plan names. */
export function noteUnplanned(plan, items) {
  const menu = document.querySelector('#menu');
  if (menu) menu.dataset.unplanned = arrange(plan, items ?? []).unplanned.join(' | ');
}

/** Opens a menu now (for a view that already has its own event, like a button): the same as openThingMenu, with the note of unplanned rows. */
export function openView(plan, thing, event, items, options = {}) {
  noteUnplanned(plan, items);
  return openThingMenu(plan, thing, event, items, options);
}

/** Marks an element as a thing with a menu. `itemsOf(event, element)` gives its items when the menu opens (an event of a key or a long press has no real position). */
export function markThing(element, plan, itemsOf) {
  element.dataset.thingMenu = plan;
  element._thingItems = itemsOf;
  return element;
}

/**
 * Wires a stable element once for the plans of the things inside it. The nearest marked thing decides which plan answers, so a clip in a line opens the menu of the clip.
 * `options` go to the shell; give `readOnly` as a getter to follow the song.
 */
export function wireThings(root, plans, options = {}) {
  const offs = plans.map((plan) => wireThingMenu(root, plan,
    (event) => {
      const hit = nearest(event);
      if (!hit || hit.dataset.thingMenu !== plan || !root.contains(hit) || !hit._thingItems) return null;
      // a long press on a small button or a port shows its tooltip (mobile.js), it is not a thing
      const tip = event.type === 'long-press' ? event.target.closest?.('button[title], .port[title]') : null;
      return tip && tip !== hit ? null : hit;
    },
    (hit, event) => { const items = hit._thingItems(event, hit); noteUnplanned(plan, items); return items; },
    options));
  return () => offs.forEach((off) => off());
}

const wired = new WeakMap();
/** `wireThings` for the plans an element has not got yet: for a root that stays while a view draws its contents again. */
export function wireOnce(root, plans, options = {}) {
  const done = wired.get(root) ?? new Set();
  wired.set(root, done);
  const fresh = plans.filter((plan) => !done.has(plan));
  fresh.forEach((plan) => done.add(plan));
  if (fresh.length > 0) wireThings(root, fresh, options);
}
