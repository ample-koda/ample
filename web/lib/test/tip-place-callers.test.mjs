import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync } from 'node:fs';
import { EDGE, overlaps } from '../tip-place.mjs';
import { placePopup } from '../../app/value-details.js';
import { placeQuickList } from '../../app/note-view.js';

// Every caller of placeTip in the web editor and Remix runs the same cases (twin of TipPlacementCallersTests): the hover and value popups and the error and
// time tips (placePopup), and the quick-action list and the question before a big expansion (placeQuickList). A popup never covers its line, keeps the
// edge of the window and is capped (it scrolls) when it fits neither below nor above.
const box = (w, h) => ({ offsetWidth: w, offsetHeight: h, style: {}, dataset: {} });
const callers = [
  ['placePopup', (el, line, token) => placePopup(el, { line, token })],
  ['placeQuickList', (el, line, token) => placeQuickList(el, { ...line, left: token.left, right: token.right })],
];

test('every caller keeps a popup off its line and inside the window, capped when it fits neither side', () => {
  globalThis.innerWidth = 640; globalThis.innerHeight = 480;
  for (const [name, place] of callers) {
    for (let y = 0; y + 16 <= 480; y += 16) {
      for (const [w, h] of [[180, 60], [300, 250], [260, 470], [900, 900]]) {
        const line = { top: y, bottom: y + 16 }, token = { left: 100, right: 124, top: y, bottom: y + 16 };
        const el = box(w, h);
        place(el, line, token);
        const top = parseFloat(el.style.top), left = parseFloat(el.style.left);
        const tall = el.style.maxHeight ? parseFloat(el.style.maxHeight) : h, wide = el.style.maxWidth ? parseFloat(el.style.maxWidth) : w;
        const at = `${name} ${w}x${h} at ${y}`;
        assert.ok(!overlaps({ left, top, right: left + wide, bottom: top + tall }, { left: 0, right: 640, ...line }), `covers the line: ${at}`);
        assert.ok(top >= EDGE - 0.5 && top + tall <= 480 - EDGE + 0.5, `leaves the window or its edge: ${at} (${top}, ${tall})`);
      }
    }
  }
});

test('placeTip is called only by the callers above', () => {
  const dir = new URL('../../app/', import.meta.url);
  const users = readdirSync(dir).filter((f) => f.endsWith('.js') && /\bplaceTip\(/.test(readFileSync(new URL(f, dir), 'utf8')));
  assert.deepEqual(users.sort(), ['note-view.js', 'value-details.js']);
});
