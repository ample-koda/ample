import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { valueDetails, valueHover, instrumentOf } from '../value-hover.mjs';

const read = (path) => JSON.parse(readFileSync(new URL(`../../../${path}`, import.meta.url), 'utf8'));
const { cases } = read('spec-tests/value-hover/cases.json');

// the parameters of a block as /api/templates gives them to the page: the template's fields
const unitsOf = (block) => {
  if (!block) return null;
  const params = read(`spec/templates/${block}.json`).parameters;
  return (name) => {
    const p = params.find((x) => x.name === name);
    return p ? { unit: p.unit ?? null, units: p.units ?? null, min: p.min ?? null, max: p.max ?? null } : null;
  };
};

test('every case of the shared table gives its text and its details (twin of ValueHoverTests)', () => {
  const wrong = [];
  for (const c of cases) {
    const index = c.line.indexOf(c.on);
    assert.ok(index >= 0, c.name);
    const version = c.version ?? 2;
    const plain = valueHover(c.line, index, c.block, unitsOf(c.block), version);
    const d = valueDetails(c.line, index, { blockType: c.block, unitOf: unitsOf(c.block), version, ...(c.context ?? {}) });
    if ((d?.text ?? null) !== c.expect) wrong.push(`${c.name}: expected ${c.expect}, got ${d?.text ?? null}`);
    if (!c.context && plain !== c.expect) wrong.push(`${c.name} (one line): expected ${c.expect}, got ${plain}`);
    if (c.detail) {
      const got = d && { title: d.title, play: d.play, rows: d.rows };
      try { assert.deepEqual(got, c.detail); } catch { wrong.push(`${c.name}: details ${JSON.stringify(got)}`); }
    }
  }
  assert.deepEqual(wrong, []);
});

test('the instrument of a block: itself, through a note step, or none (twin of ValueHover.InstrumentOf)', () => {
  const tpl = (type) => read(`spec/templates/${type}.json`);
  const blocks = [
    { name: 'lead', type: 'midi-clip', froms: [] },
    { name: 'up', type: 'transpose', froms: ['lead'] },
    { name: 'keys', type: 'piano', froms: ['up'] },
    { name: 'alone', type: 'midi-clip', froms: [] },
  ];
  assert.deepEqual(instrumentOf(blocks, tpl, blocks[0]), { name: 'keys', type: 'piano' });
  assert.deepEqual(instrumentOf(blocks, tpl, blocks[2]), { name: 'keys', type: 'piano' });
  assert.equal(instrumentOf(blocks, tpl, blocks[3]), null);
});
