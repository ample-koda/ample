// The order, the names, the submenus and the rows of buttons of the right-click menus, with no DOM: a web twin of ThingMenu.Arrange and MenuPlan
// (src/Ample.Serendipity/Menus). A view gives its items in any order; `arrange` puts them in the order of the plan (ThingMenus.txt, read by
// tools/gen-menu-plan.mjs). spec-tests/menus/arrange.json holds the cases that both twins must give the same rows for.
import { MENU_HINTS, MENU_ICONS, MENU_PLANS } from './menu-plan.gen.mjs';
import { PLAIN_HINTS } from './plain-hints.mjs';

/** From how many actions a menu has a field to search in (ThingMenu.SearchFrom). */
export const SEARCH_FROM = 9;
/** How many matches the search shows (ThingMenu.Most). */
export const MOST = 9;

const KEYS_AT_END = /\s\(((?:Ctrl|Alt|Shift|F\d|Del|Enter|Esc)[^)]*)\)$/;
const escapeRegex = (text) => text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');

/** Takes the keys out of a name, and writes its dots as one sign (MenuPlan.Tidy). */
export function tidy(header) {
  const name = String(header).replaceAll('...', '…');
  const keys = KEYS_AT_END.exec(name);
  return keys ? { name: name.slice(0, keys.index), keys: keys[1] } : { name, keys: '' };
}

/** What the stars of a pattern stand for in a name, or null when the name is another one (MenuPlan.Match). */
export function match(pattern, name) {
  if (!pattern.includes('*')) return pattern === name ? [] : null;
  const found = new RegExp(`^${pattern.split('*').map(escapeRegex).join('(.*?)')}$`).exec(name);
  return found ? found.slice(1) : null;
}

/** The name an item gets: every star is what the star of the old name stood for (MenuPlan.Named). */
export function named(to, stars) {
  const parts = to.split('*');
  let made = parts[0];
  for (let i = 1; i < parts.length; i++) made += (i <= stars.length ? stars[i - 1] : '') + parts[i];
  return made;
}

/** The help of a row in the info text, or undefined (MenuPlan.HintOf). */
export function hintOf(name) {
  const plain = String(name).replace(/…+$/, '');
  const known = (table) => table.find(([n]) => n === plain) ?? table.find(([n]) => n.includes('*') && match(n, plain) !== null);
  return (known(MENU_HINTS) ?? known(PLAIN_HINTS))?.[1];
}

const labelOf = (item) => item.head ?? item.label ?? '';
const kidsOf = (item) => item.children ?? null;

/** The items of the view as a tree of entries, with the path of each (the names with their keys taken out). */
function entriesOf(items, path, above, into) {
  for (const item of items) {
    if (!item || item === '-') continue;
    const { name, keys } = item.colour ? { name: 'Colour…', keys: '' } : tidy(labelOf(item));
    const entry = { item, path: path + name, name, keys: item.keys ?? keys, tidied: name !== labelOf(item), above, used: false, top: above === null, children: kidsOf(item)?.length > 0 };
    into.push(entry);
    if (item.children) entriesOf(item.children, `${path}${name}/`, entry, into);
  }
  return into;
}

const gone = (entry) => entry.used || (entry.above !== null && gone(entry.above));
const hasKids = (entry, all) => all.some((e) => e.above === entry);
const isColour = (entry) => Boolean(entry.item.colour);

/** The row of an item: its name, its keys and the help; the children of a list of the view are rows too. */
function rowOf(entry, all, name = entry.name) {
  const item = entry.item;
  const kids = item.children ? item.children.map((k) => all.find((e) => e.item === k)).filter(Boolean) : null;
  const row = {
    type: item.head !== undefined ? 'caption' : kids ? 'submenu' : 'item',
    name, keys: entry.keys || item.hint || '', item,
    info: item.info ?? item.title ?? hintOf(name) ?? '',
  };
  if (kids) row.children = tidyLines(kids.filter((k) => !k.used).map((k) => rowOf(k, all)));   // what a line took elsewhere has left the list
  return row;
}

// no line at the start, at the end, or after another line (ThingMenu.Tidy)
function tidyLines(rows) {
  const out = [];
  for (const row of rows) {
    if (row.type === 'line' && (out.length === 0 || out[out.length - 1].type === 'line')) continue;
    out.push(row);
  }
  while (out.length > 0 && out[out.length - 1].type === 'line') out.pop();
  return out;
}

/** Takes the entries a plan line names: by its name in the code, or by the name it gets (a new view uses the shown name). */
function take(line, all) {
  const taken = [], heads = line.kind === 'caption' && all.some((e) => !gone(e) && e.item.head !== undefined);
  for (const entry of all) {
    if (gone(entry) || isColour(entry) || (entry.item.head !== undefined && line.kind !== 'caption')) continue;
    if (line.kind === 'caption' && entry.item.head === undefined && heads) continue;   // a view that gives a head: "MIDI Learn: another control" is no caption
    const stars = match(line.from, entry.path);
    const shown = stars ?? match(line.to, entry.path);
    if (shown === null) continue;
    entry.used = true;
    const name = stars !== null && (line.from !== line.to || entry.tidied) ? named(line.to, stars) : entry.name;
    taken.push({ entry, name, alone: line.alone == null ? null : named(line.alone, shown) });
  }
  return taken;
}

function iconOf(line) {
  const icon = line.icon ?? '';
  return icon.startsWith('"') ? { text: icon.replaceAll('"', ''), path: null } : { text: null, path: MENU_ICONS[icon] ?? null };
}

function iconRow(line, all) {
  const found = line.inside.flatMap((b) => take(b, all).map((t) => ({ ...t, line: b })));
  // one button alone is an ordinary item: a row is worth its place from two on
  if (found.length < 2) return found.map((f) => rowOf(f.entry, all, f.name));
  return [{
    type: 'icons', label: line.from,
    buttons: found.map((f) => ({ name: f.name, keys: f.entry.keys || f.entry.item.hint || '', item: f.entry.item, icon: f.line.icon ?? '', ...iconOf(f.line),
      on: Boolean(f.entry.item.checked), info: f.entry.item.info ?? f.entry.item.title ?? hintOf(f.name) ?? '' })),
  }];
}

function colourRow(all) {
  const found = all.find((e) => !gone(e) && isColour(e));
  if (!found) return [];
  found.used = true;
  const { now = null, own = false } = found.item.colour;
  return [{
    type: 'icons', label: 'Colour', colour: found.item.colour,
    buttons: [
      { name: 'Colour…', keys: '', item: found.item, icon: 'sample', sample: now, text: null, path: null, on: false, info: hintOf('Colour…') ?? '' },
      { name: 'Reset colour', keys: '', item: { label: 'Reset colour', disabled: !own, edits: found.item.edits, fn: () => found.item.colour.set(null) }, icon: 'reset', text: null,
        path: MENU_ICONS.reset, on: false, info: hintOf('Reset colour') ?? '' },
    ],
  }];
}

// a submenu with one item is that item, with a name that says enough on its own
function submenu(line, all) {
  const inside = [];
  for (const one of line.inside) {
    if (one.kind === 'line') inside.push({ row: { type: 'line' }, alone: null });
    else for (const t of take(one, all)) inside.push({ row: rowOf(t.entry, all, t.name), alone: t.alone, entry: t.entry });
  }
  const rows = tidyLines(inside.map((i) => i.row));
  if (rows.length === 0) return [];
  if (rows.length === 1 && rows[0].type !== 'line') {
    const only = inside.find((i) => i.row === rows[0]);
    if (only.alone) { rows[0].name = only.alone; rows[0].info = only.entry.item.info ?? only.entry.item.title ?? hintOf(only.alone) ?? ''; }
    return rows;
  }
  return [{ type: 'submenu', name: line.from, children: rows, info: hintOf(line.from) ?? '' }];
}

function made(lines, all) {
  const out = [];
  for (const line of lines) {
    if (line.kind === 'line') out.push({ type: 'line' });
    else if (line.kind === 'item') out.push(...take(line, all).map((t) => rowOf(t.entry, all, t.name)));
    else if (line.kind === 'caption') out.push(...take(line, all).map((t) => ({ ...rowOf(t.entry, all, t.name), type: 'caption' })));
    else if (line.kind === 'colour') out.push(...colourRow(all));
    else if (line.kind === 'icons') out.push(...iconRow(line, all));
    else out.push(...submenu(line, all));
  }
  return out;
}

// the items no line names: a list of the view whose items all have a place elsewhere is no item any more
function rest(all) {
  return all.filter((e) => e.top && !e.used && e.item.head === undefined && !(e.children && e.item.children.every((k) => all.find((x) => x.item === k).used)));
}

/**
 * Puts the items of a view in the order of a plan.
 * @param {string} plan The name of the plan (an unknown name keeps the order of the code, as `plain` does).
 * @param {Array} items The items of the view, in any order: `{ label, fn, disabled, hint, title, info, checked, children }`, `{ head }`, `{ colour: { now, own, set } }`, or `'-'`.
 * @returns {{ rows: Array, actions: Array, search: boolean, unplanned: string[] }}
 */
export function arrange(plan, items) {
  const lines = MENU_PLANS[plan] ?? [];
  const all = entriesOf(items, '', null, []);
  let rows;
  let unplanned = [];
  if (lines.length === 0) {
    // the order of the code, with the lines it has; names with their keys beside them
    rows = items.filter(Boolean).map((item) => {
      if (item === '-') return { type: 'line' };
      return rowOf(all.find((e) => e.item === item), all);
    });
    rows = tidyLines(rows);
  } else {
    rows = made(lines, all);
    const left = rest(all);
    unplanned = left.map((e) => e.path);
    const extra = left.map((e) => rowOf(e, all));
    if (extra.length > 0) {
      let at = rows.findIndex((r) => r.type !== 'line' && r.name?.startsWith('Help for'));
      if (at < 0) at = rows.map((r) => r.type).lastIndexOf('line');
      if (at < 0) at = rows.length;
      rows.splice(at, 0, ...extra);
    }
    rows = tidyLines(rows);
  }
  const actions = actionsOf(rows);
  return { rows, actions, search: actions.length >= SEARCH_FROM, unplanned };
}

/** What a menu offers, with what is in its submenus and rows (ThingMenu.Actions). */
export function actionsOf(rows, inside = '') {
  const out = [];
  for (const row of rows) {
    if (row.type === 'icons') {
      for (const b of row.buttons) out.push({ name: b.name, inside: row.label, keys: b.keys, hint: b.info, item: b.item, button: b });
    } else if (row.type === 'submenu') {
      out.push(...actionsOf(row.children, row.name));
    } else if (row.type === 'item' && row.name) {
      out.push({ name: row.name, inside, keys: row.keys, hint: row.info, item: row.item, row });
    }
  }
  return out;
}

/** The actions that match what was typed, the best first (ThingMenu.Matches). */
export function matches(actions, typed) {
  const words = String(typed).toLowerCase().split(' ').filter(Boolean);
  if (words.length === 0) return [];
  const rank = (name) => (name.startsWith(words[0]) ? 0 : (` ${name}`).includes(` ${words[0]}`) ? 1 : name.includes(words[0]) ? 2 : 3);
  return actions
    .map((action, index) => ({ action, index, name: action.name.toLowerCase() }))
    .filter((a) => words.every((w) => `${a.name} ${a.action.inside.toLowerCase()}`.replaceAll('colour', 'colour color').includes(w)))
    .sort((a, b) => rank(a.name) - rank(b.name) || a.index - b.index)
    .map((a) => a.action);
}

/** The rows of a menu as one string each, the way the native test reads them (ThingMenuTests.Rows). */
export function rowNames({ rows, search }) {
  const text = (r) => (r.type === 'line' ? '-' : r.type === 'icons' ? `${r.label}: ${r.buttons.map((b) => b.name).join(' ')}`.replace(/^[: ]+/, '')
    : r.type === 'submenu' ? `${r.name} > ${r.children.map(text).join(', ')}` : r.name);
  return [...(search ? ['(find)'] : []), ...rows.map(text)];
}
