import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { MENU_PLANS } from '../menu-plan.gen.mjs';
import { actionsOf, arrange, hintOf, match, matches, named, rowNames, SEARCH_FROM, tidy } from '../thing-menu.mjs';

const cases = JSON.parse(readFileSync(new URL('../../../spec-tests/menus/arrange.json', import.meta.url), 'utf8')).cases;
const item = (i) => (i === '-' ? '-' : typeof i === 'string' ? { label: i, fn() {} }
  : i.colour ? { colour: { now: null, own: false, set() {} } } : i.head ? { head: i.head } : { label: i.name, fn() {}, children: i.children?.map(item) });

for (const c of cases) {
  test(`arrange: ${c.name}`, () => assert.deepEqual(rowNames(arrange(c.plan, c.items.map(item))), c.rows));
}

test('tidy takes the keys out of a name and writes the dots as one sign', () => {
  assert.deepEqual(tidy('Rename... (F2)'), { name: 'Rename…', keys: 'F2' });
  assert.deepEqual(tidy('Open (double-click)'), { name: 'Open (double-click)', keys: '' });
  assert.deepEqual(tidy('Ungroup (Ctrl+Shift+G)'), { name: 'Ungroup', keys: 'Ctrl+Shift+G' });
});

test('match and named: a star is any text and comes back in the new name', () => {
  assert.deepEqual(match('Help for *', 'Help for synth'), ['synth']);
  assert.equal(match('Help for *', 'Helping'), null);
  assert.deepEqual(match('a/b', 'a/b'), []);
  assert.equal(named('Joins of the *', ['bass']), 'Joins of the bass');
  assert.equal(named('Plain', []), 'Plain');
});

test('hintOf finds a help by its name, with a star too, and ignores the dots at the end', () => {
  assert.equal(hintOf('Rename…'), 'Gives it another name');
  assert.equal(hintOf('Help for synth'), 'Opens the manual');
  assert.equal(hintOf('Nothing like this'), undefined);
});

test('the search field is there from nine actions, with the keys of the items left alone', () => {
  const few = arrange('rack-row', ['Open', 'Delete'].map(item));
  assert.equal(few.search, false);
  const many = arrange('plain', Array.from({ length: SEARCH_FROM }, (_, i) => item(`Thing ${i}`)));
  assert.equal(many.search, true);
  assert.equal(many.actions.length, SEARCH_FROM);
});

test('an item no line names is reported as unplanned, and an item with its own info keeps it', () => {
  const made = arrange('rack-row', [{ label: 'Open', fn() {}, info: 'My own help' }, item('Odd one')]);
  assert.deepEqual(made.unplanned, ['Odd one']);
  assert.equal(made.rows.find((r) => r.name === 'Open').info, 'My own help');
});

test('matches: every word must be in the name or the list it is in; the best match is first', () => {
  const { actions } = arrange('rack-row', ['Open', 'Piano roll', 'Rename…', 'Delete', 'Board', 'Mixer', 'Show in the text', 'Duplicate', 'Mute', { colour: true }].map(item));
  assert.equal(matches(actions, 'mi')[0].name, 'Mixer');
  assert.deepEqual(matches(actions, 'show source').map((a) => a.name), ['Source']);
  assert.deepEqual(matches(actions, 'color').map((a) => a.name), ['Colour…', 'Reset colour']);
  assert.deepEqual(matches(actions, '  '), []);
  assert.equal(matches(actions, 'zzz').length, 0);
});

test('a head becomes the caption of a plan that has one, and is dropped by a plan that has none', () => {
  const cap = arrange('control', [{ head: 'Volume: 3 dB' }, item('Type value...')]);
  assert.deepEqual(cap.rows.map((r) => r.type), ['caption', 'item']);
  assert.deepEqual(actionsOf(cap.rows).map((a) => a.name), ['Type value…']);
  assert.deepEqual(arrange('rack-row', [{ head: 'Synth' }, item('Open')]).rows.map((r) => r.name), ['Open']);
  assert.deepEqual(arrange('plain', [{ head: 'Synth' }, item('Open')]).rows.map((r) => r.type), ['caption', 'item']);
});

test('the colour row has a sample and a reset that is grey while the colour is the one of its kind', () => {
  const { rows } = arrange('rack-row', [{ colour: { now: '#336699', own: false, set() {} } }]);
  const [pick, reset] = rows[0].buttons;
  assert.equal(pick.sample, '#336699');
  assert.equal(reset.item.disabled, true);
  const own = arrange('rack-row', [{ colour: { now: '#336699', own: true, set() {} } }]).rows[0].buttons[1];
  assert.equal(own.item.disabled, false);
});

test('an item with a checked state gives a button that is on', () => {
  const { rows } = arrange('rack-row', [{ label: 'Mute', fn() {}, checked: true }, item('Duplicate')]);
  assert.equal(rows[0].buttons[0].on, true);
  assert.equal(rows[0].buttons[1].on, false);
});

test('every icon button of every plan has an icon name', () => {
  for (const lines of Object.values(MENU_PLANS)) {
    for (const l of lines.filter((x) => x.kind === 'icons')) for (const b of l.inside) assert.ok(b.icon, `${l.from}/${b.from}`);
  }
});
