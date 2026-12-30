// The menu bar of the web Studio and the menu of Serendipity must not drift apart: every entry of MainWindow.xaml is in the web menu or in NOT_IN_BROWSER.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { MENUS, NOT_IN_BROWSER, access, pathName } from '../menubar-plan.mjs';

const read = (file) => readFileSync(new URL(file, import.meta.url), 'utf8');

/** The entries of the main menu of the native Studio as paths "Menu > Submenu > Entry". */
function nativePaths() {
  const xaml = read('../../../src/Ample.Serendipity/MainWindow.xaml');
  const menu = xaml.slice(xaml.indexOf('<Menu x:Name="MainMenu"'), xaml.indexOf('</Menu>', xaml.indexOf('<Menu x:Name="MainMenu"')));
  const tags = menu.matchAll(/<MenuItem(?=[\s>/])((?:"[^"]*"|[^">])*?)(\/?)>|<\/MenuItem>/g);
  const stack = [], paths = [];
  for (const [tag, attributes, selfClosing] of tags) {
    if (tag === '</MenuItem>') { stack.pop(); continue; }
    const header = /(?:^|\s)Header="([^"]*)"/.exec(attributes)?.[1];
    const name = header === undefined ? null : pathName(header);
    const named = name !== null && name !== '»' && name !== '(none yet)';
    if (named) paths.push([...stack.filter(Boolean), name].join(' > '));
    if (!selfClosing) stack.push(named ? name : null);
  }
  return paths;
}

function webPaths(rows, inside, out = []) {
  for (const row of rows) {
    if (row === '-') continue;
    const path = `${inside} > ${pathName(row.label)}`;
    out.push(path);
    if (row.sub) webPaths(row.sub, path, out);
  }
  return out;
}
// the rows of Options > Theme are made from the themes of the page
const themes = [...read('../../app/theme-boot.js').matchAll(/\['[a-z-]+', '([^']+)'\]/g)].map((m) => `Options > Theme > ${m[1]}`);
const web = [...MENUS.flatMap((menu) => [pathName(menu.label), ...webPaths(menu.rows, pathName(menu.label))]), ...themes];

test('every entry of the native main menu is in the web menu, or is listed with its reason', () => {
  const native = nativePaths();
  assert.ok(native.length > 150, `only ${native.length} entries were read from MainWindow.xaml`);
  const missing = native.filter((path) => !web.includes(path) && !NOT_IN_BROWSER[path]);
  assert.deepEqual(missing, []);
});

test('the list of what a browser cannot do names only native entries that are not in the web menu', () => {
  const native = nativePaths();
  for (const [path, reason] of Object.entries(NOT_IN_BROWSER)) {
    assert.ok(native.includes(path), `${path} is not in MainWindow.xaml`);
    assert.ok(!web.includes(path), `${path} is in the web menu and in the list of what is not there`);
    assert.ok(reason.length > 10, path);
  }
});

test('the menus stand in the order of the native Studio, and Help after them', () => {
  const tops = [...new Set(nativePaths().filter((p) => !p.includes(' > ')))];
  assert.deepEqual(MENUS.map((m) => pathName(m.label)), [...tops, 'Help']);   // sample-compare-ok: the names of the menus
});

test('the access letter of a menu is its own, and every row names something that exists', () => {
  const letters = MENUS.map((m) => access(m.label).letter);
  assert.equal(new Set(letters).size, letters.length, `two menus share a letter: ${letters}`);
  const actions = read('../../app/menubar-actions.js'), keymap = read('../../app/keymap.js');
  const rows = (list) => list.flatMap((r) => (r === '-' ? [] : [r, ...(r.sub ? rows(r.sub) : [])]));
  for (const row of MENUS.flatMap((m) => rows(m.rows))) {
    const name = row.act ?? row.dyn;
    if (name) assert.match(actions, new RegExp(`(^  |[{,] )${name.replace(/\d+$/, '')}`, 'm'), `no action ${name}`);
    if (row.cmd) assert.ok(keymap.includes(`add('${row.cmd}'`) || keymap.includes(`id: '${row.cmd}'`), `no command ${row.cmd}`);
  }
});
