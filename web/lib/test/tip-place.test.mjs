import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { placeTip, overlaps } from '../tip-place.mjs';

const { cases } = JSON.parse(readFileSync(new URL('../../../spec-tests/tip-placement/cases.json', import.meta.url), 'utf8'));
const input = (c) => ({ size: { w: c.size[0], h: c.size[1] }, line: { top: c.line[0], bottom: c.line[1] },
  token: { left: c.token[0], right: c.token[1], top: c.line[0], bottom: c.line[1] }, view: { left: c.view[0], top: c.view[1], right: c.view[2], bottom: c.view[3] } });

test('every case of the shared table is placed as written (twin of TipPlacementTests)', () => {
  for (const c of cases) {
    const p = placeTip(input(c));
    assert.deepEqual([p.left, p.top, p.side, p.maxWidth, p.maxHeight], c.expect, c.name);
  }
});

test('a popup never covers the hovered line (below or above) nor the token with its margin, and a way off the token stays free', () => {
  const view = { left: 0, top: 0, right: 640, bottom: 480 };
  for (let y = 0; y + 16 <= 480; y += 16) {
    for (let x = 0; x + 24 <= 640; x += 40) {
      for (const size of [{ w: 180, h: 60 }, { w: 300, h: 250 }, { w: 260, h: 470 }, { w: 900, h: 900 }]) {
        const line = { top: y, bottom: y + 16 }, token = { left: x, right: x + 24, top: y, bottom: y + 16 };
        const p = placeTip({ size, line, token, view });
        const box = { left: p.left, top: p.top, right: p.left + (p.maxWidth ?? size.w), bottom: p.top + (p.maxHeight ?? size.h) };
        const where = `${JSON.stringify(size)} at ${x},${y}: ${JSON.stringify(p)}`;
        assert.ok(!overlaps(box, { left: token.left - 8, right: token.right + 8, top: token.top, bottom: token.bottom }), `covers the token: ${where}`);
        assert.ok(!overlaps(box, { left: view.left, right: view.right, ...line }), `covers the line: ${where}`);
        const steps = [[0, -16], [0, 16], [-8, 0], [8, 0]].map(([dx, dy]) => ({ left: token.left + dx, right: token.right + dx, top: token.top + dy, bottom: token.bottom + dy }));
        assert.ok(steps.some((s) => !overlaps(box, s)), `no free way off the token: ${where}`);
      }
    }
  }
});
