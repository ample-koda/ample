/**
 * Keeps the keyboard on "the same control" when a view is redrawn. A control is known by what it is
 * (tag, type, id, label, data-* that name it) plus its place among the controls that look the same,
 * not by its index among all controls, so a control that appears or disappears before it does not move the focus
 * to a neighbour.
 */
export const FOCUSABLE = 'button,input,select,textarea,[tabindex]';

// data-* that describe the state of a control (a step's value, a count) change with the edit itself, and so do titles;
// they are not part of what the control is
const STATE_DATA = new Set(['value', 'state', 'on', 'selected', 'active', 'checked', 'pressed', 'count']);
// a control whose label or data-* change with an edit (a clip that says its bars) has a name of its own in data-focus-name: that is what it is then
const nameSignature = (tagName, name) => JSON.stringify([String(tagName || '').toLowerCase(), 'name', name]);
const signatureOf = (node) => (node.dataset?.focusName ? nameSignature(node.tagName, node.dataset.focusName) : JSON.stringify([
  String(node.tagName || '').toLowerCase(), node.type || '', node.id || '',
  node.getAttribute?.('aria-label') || '', node.getAttribute?.('name') || '',
  Object.entries(node.dataset || {}).filter(([key]) => !STATE_DATA.has(key)).sort(([a], [b]) => (a < b ? -1 : 1)),
]));
const usable = (node) => !node.disabled && node.getAttribute?.('tabindex') !== '-1';

/**
 * The identity of `active` inside `root`: { signature, nth }
 * (nth counts the usable controls with the same signature before it), or null.
 */
export function focusKeyOf(root, active) {
  if (!active || !root.contains(active) || !usable(active)) return null;
  const signature = signatureOf(active);
  const same = [...root.querySelectorAll(FOCUSABLE)].filter((node) => usable(node) && signatureOf(node) === signature);
  const nth = same.indexOf(active);
  return nth < 0 ? null : { signature, nth };
}

/**
 * The control a key points at in the redrawn `root`: the same place among the same kind;
 * when there are fewer now, the last one of that kind. null when none is left.
 */
export function findByFocusKey(root, key) {
  if (!key) return null;
  const same = [...root.querySelectorAll(FOCUSABLE)].filter((node) => usable(node) && signatureOf(node) === key.signature);
  return same[Math.min(key.nth, same.length - 1)] ?? null;
}

/**
 * The key of the control Tab (step 1) or Shift+Tab (step -1) would reach from `active`,
 * so a redraw during the move can put the focus where the move was going.
 */
export function neighbourKey(root, active, step) {
  const list = [...root.querySelectorAll(FOCUSABLE)].filter((node) => usable(node) || node === active), at = list.indexOf(active);
  const target = at < 0 ? null : list.slice(at + step, at + step + 1).find(usable);
  return target ? focusKeyOf(root, target) : null;
}

const placesOf = (root) => [...root.querySelectorAll('[data-place]')].map((node) => ({ name: node.dataset.focusName, place: node.dataset.place }));

/**
 * The name that a thing with a place has after an edit. The clips of a block are numbered in the order of their bars, so a clip that is moved past another one, or that stands behind one
 * that is deleted, gets another number. The one that stands where it stood is the same; else it is the one that came on a new place. null when it is gone: a neighbour never takes over.
 * @param {{ name: string, place: string }[]} before
 * @param {{ name: string, place: string }[]} now
 */
export function followPlace(before, now, name) {
  const place = before.find((x) => x.name === name)?.place, stays = now.find((x) => x.place === place);
  if (stays) return stays.name;
  const had = new Set(before.map((x) => x.place)), fresh = new Set(now.filter((x) => !had.has(x.place)).map((x) => x.name));
  if (fresh.size === 1) return [...fresh][0];
  return fresh.has(name) ? name : null;
}

/** Remembers the control that has the keyboard before a view is emptied; the function it gives back finds it in the new drawing (null: there was none, or it is gone). */
export function rememberFocus(root, active) {
  const key = focusKeyOf(root, active);
  if (!key) return () => null;
  if (!active.dataset?.place) return () => findByFocusKey(root, key);
  const { tagName, dataset: { focusName } } = active, before = placesOf(root);
  return () => {
    const name = followPlace(before, placesOf(root), focusName);
    return name === null ? null : findByFocusKey(root, { signature: nameSignature(tagName, name), nth: key.nth });
  };
}
