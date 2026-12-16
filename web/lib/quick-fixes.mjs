// The quick actions of a place in the editor, as the menus show them (web Studio, Remix; the native Studio does the same in CodeEditor.AddQuickItems).
// One autofix keeps its own row; more than one go into one row "Auto fixes available (N)" with a submenu, at the place of the first one. Each row keeps its
// own action, so choosing the second fix applies the second edit. A suggestion (a fix the server does not mark as an autofix) stays a row of its own.

/** The title of the submenu row for `count` autofixes. */
export const autoFixGroupTitle = (count) => `Auto fixes available (${count})`;

/** Whether a code action of the language server is an autofix: a quick fix the server marks with data.autofix. */
export const isAutoFix = (action) => action?.kind === 'quickfix' && action?.data?.autofix === true;

/**
 * Groups menu items ({ label, run, autofix }) for a menu: with more than one autofix they become one item { label, children } at the place of the first;
 * otherwise the list is returned as it is (in a new array).
 */
export function groupAutoFixes(items = []) {
  const autos = items.filter((x) => x.autofix);
  if (autos.length < 2) return [...items];
  const out = [];
  for (const item of items) {
    if (!item.autofix) out.push(item);
    else if (item === autos[0]) out.push({ label: autoFixGroupTitle(autos.length), children: autos });
  }
  return out;
}
