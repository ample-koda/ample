import test from 'node:test';
import assert from 'node:assert/strict';
import { PixelCanvas } from '../pixel-canvas.mjs';
import { drawScreen, drawTextScreen, screenModel } from '../device-screens.mjs';

// no letter is cut: the longest letters (accents and descenders) at every place of a text stay off the outer rows and columns, on every size of a device
const WORD = 'Å\u0301gjpqy ÉÅÇ', LONG = `${WORD} `.repeat(12);
const outer = (canvas) => {
  const { width, height } = canvas, found = [];
  for (let x = 0; x < width; x++) for (const y of [0, height - 1]) if (canvas.at(x, y)) found.push([x, y]);
  for (let y = 0; y < height; y++) for (const x of [0, width - 1]) if (canvas.at(x, y)) found.push([x, y]);
  return found;
};
// the drawings themselves may run to the edge: the curve and the line under a header; so those kinds are looked at in the rows of the header
const KINDS = ['rest', 'knob', 'bars', 'count', 'record', 'transport', 'splash', 'choice'];
for (const [width, height] of [[128, 64], [160, 80]]) for (const text of [WORD, LONG]) {
  const model = (kind) => screenModel({ kind, title: text, name: text, value: text, bars: [0.5], marked: 0, count: 4, playing: true, left: 1, right: 1, cells: Array(16).fill('Åg') });
  for (const kind of KINDS) test(`${kind}, ${width} x ${height}, ${text.length} signs: nothing on the outer rows and columns`, () => {
    const canvas = new PixelCanvas(width, height);
    drawScreen(canvas, model(kind), 1000);
    assert.deepEqual(outer(canvas), []);
  });
  // every place of a text that moves: it stays in its own window, so also off the edges
  for (const kind of ['rest', 'knob', 'bars', 'choice']) test(`${kind}, ${width} x ${height}, ${text.length} signs that move: nothing on the outer rows and columns`, () => {
    const canvas = new PixelCanvas(width, height), moving = { ...model(kind), scrolls: true, stage: 'playable', place: 'Song 3 / 12' };
    for (let age = 1900; age < 30_000; age += 350) {
      drawScreen(canvas, moving, age);
      assert.deepEqual(outer(canvas), []);
    }
  });
  for (const kind of ['perform', 'place', 'message', 'drums']) test(`${kind}, ${width} x ${height}, ${text.length} signs: the text is off the edges`, () => {
    const canvas = new PixelCanvas(width, height);
    drawScreen(canvas, model(kind), 1000);
    assert.deepEqual(outer(canvas).filter(([, y]) => y < 13 || y === height - 1 || (kind !== 'drums' && y > 14)), []);
  });
  test(`three lines of text, ${width} x ${height}, ${text.length} signs`, () => {
    const canvas = new PixelCanvas(width, height);
    drawTextScreen(canvas, text, text, text);
    assert.deepEqual(outer(canvas), []);
  });
}
