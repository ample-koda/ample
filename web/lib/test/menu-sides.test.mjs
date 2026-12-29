import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { MENU_PLANS } from '../menu-plan.gen.mjs';

const sides = readFileSync(new URL('../menu-sides.txt', import.meta.url), 'utf8').split('\n').filter((l) => l.trim() && !l.startsWith('#'))
  .map((l) => l.split('|').map((p) => p.trim()));

const namesOf = (lines) => lines.flatMap((l) => (l.inside ? [l.kind === 'submenu' ? l.to : null, ...namesOf(l.inside)] : [l.to])).filter(Boolean);

test('every line of menu-sides.txt names a plan and a row of it, a side and a reason', () => {
  assert.ok(sides.length > 0);
  for (const [plan, row, side, why] of sides) {
    assert.ok(plan in MENU_PLANS, `no plan ${plan}`);
    assert.ok(namesOf(MENU_PLANS[plan]).includes(row), `plan ${plan} has no row ${row}`);
    assert.ok(['native only', 'web only'].includes(side), `${plan}/${row}: side ${side}`);
    assert.ok(why.length > 8, `${plan}/${row}: no reason`);
  }
});

test('a row is listed once per plan', () => {
  const keys = sides.map(([plan, row]) => `${plan}/${row}`);
  assert.equal(new Set(keys).size, keys.length);
});
