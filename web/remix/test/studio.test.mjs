import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { FOLD_ORDER, clock, fillPercent, firstLine, foldCount, hintFrom, hintOf, lcdInfo, lcdTime, runText, songFacts, themeOf } from '../studio.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const element = (attrs, parent = null) => ({ getAttribute: (name) => attrs[name] ?? null, parentElement: parent });

test('the hint of an element: data-hint, else the first line of the title, else of the aria-label', () => {
  assert.equal(hintOf(element({ 'data-hint': 'one', title: 'two', 'aria-label': 'three' })), 'one');
  assert.equal(hintOf(element({ title: 'first line\nsecond line', 'aria-label': 'three' })), 'first line');
  assert.equal(hintOf({ ...element({ 'aria-label': 'Stop' }), tagName: 'BUTTON' }), 'Stop');
  assert.equal(hintOf(element({ 'aria-label': 'Editor' })), '', 'the label of a region is no hint');
  assert.equal(hintOf({ ...element({ 'aria-label': 'Position', role: 'slider' }) }), 'Position');
  assert.equal(hintOf(element({})), '');
  assert.equal(hintOf(null), '');
  assert.equal(firstLine('a\r\nb'), 'a');
});

test('the hint comes from the nearest element up the tree that has one', () => {
  const group = element({ title: 'the group' });
  const inner = element({}, group);
  assert.equal(hintFrom(inner, null), 'the group');
  assert.equal(hintFrom(inner, inner), '', 'the search stops at the root');
  assert.equal(hintFrom(element({}), null), '');
});

test('the run state text', () => {
  assert.equal(runText(), 'Not built');
  assert.equal(runText({ song: 'composition "x" { ample 1  tempo 175 }' }), 'Not built · 175 BPM');
  assert.equal(runText({ song: 'composition "x" { tempo 96  meter 3/4 }' }), 'Not built · 96 BPM · 3/4');
  assert.equal(runText({ length: 82.3, builtIn: '3', song: 'composition "x" { tempo 175 }' }), 'Ready · 1:22', 'after a build: the length, never "of 0:00"');
  assert.equal(runText({ building: true, progress: 0.52 }), 'Building · 52 %');
  assert.equal(runText({ building: true }), 'Building');
  assert.equal(runText({ building: true, progress: 0 }), 'Building');
  assert.equal(runText({ building: true, progress: 7 }), 'Building · 100 %');
  assert.equal(runText({ starting: true, building: true }), 'Starting');
  assert.equal(runText({ playing: true }), 'Playing');
  assert.equal(runText({ paused: true }), 'Paused');
  assert.equal(runText({ playing: true, builtIn: '46.38' }), 'Playing \u00b7 built in 46.38 s');
  assert.equal(runText({ note: 'The build did not work.' }), 'The build did not work.');
  assert.equal(runText({ note: 'Building... 53 s' }), 'Not built', 'an old progress line is not a message');
  assert.equal(runText({ note: 'Stopped', builtIn: '3' }), 'Stopped');
});

test('the display: time, length, tempo and meter', () => {
  assert.equal(lcdTime(0), '0:00.000');
  assert.equal(lcdTime(75.5), '1:15.500');
  assert.equal(lcdTime(NaN), '0:00.000');
  assert.equal(lcdTime(-3), '0:00.000');
  assert.equal(lcdTime(59.9999), '0:59.999');
  assert.equal(clock(125.9), '2:05');
  assert.equal(lcdInfo(82.286), '/ 1:22.286');
  assert.equal(lcdInfo(0), '/ —', 'nothing built: a dash, never "of 0:00"');
  assert.equal(lcdInfo(NaN), '/ —');
  assert.deepEqual(songFacts('synth a { tempo 99 }'), { tempo: null, meter: null }, 'only the composition line counts');
});

test('the fold order is views, then toggles, then the meter', () => {
  assert.deepEqual(FOLD_ORDER, ['views', 'toggles', 'meter']);
  const widths = { views: 100, toggles: 90, meter: 120 };
  assert.equal(foldCount(1000, 500, widths), 0, 'it fits: nothing folds');
  assert.equal(foldCount(810, 500, widths), 0, 'exactly full');
  assert.equal(foldCount(809, 500, widths), 1, 'one short: the views fold and the » button takes its room');
  assert.equal(foldCount(746, 500, widths), 1);
  assert.equal(foldCount(745, 500, widths), 2, 'then the toggles');
  assert.equal(foldCount(656, 500, widths), 2);
  assert.equal(foldCount(655, 500, widths), 3, 'then the meter');
  assert.equal(foldCount(10, 500, widths), 3, 'never more than three');
});

test('the fill of the build segment', () => {
  assert.equal(fillPercent(0.5), '50%');
  assert.equal(fillPercent(2), '100%');
  assert.equal(fillPercent(null), '0%');
  assert.equal(fillPercent(-1), '0%');
});

test('an unknown theme is Neon', () => {
  assert.equal(themeOf('dark'), 'dark');
  assert.equal(themeOf('neon'), 'neon');
  assert.equal(themeOf('light'), 'neon');
  assert.equal(themeOf(null), 'neon');
});

test('studio.css has no colour literal below the components marker, and both themes define the same properties', () => {
  const css = fs.readFileSync(path.join(here, '..', 'studio.css'), 'utf8');
  const marker = css.indexOf('/* ---- components');
  assert.ok(marker > 0, 'the marker line is missing');
  const components = css.slice(marker);
  const literal = /#[0-9a-fA-F]{3,8}\b|\brgba?\(|\bhsla?\(|\bhwb\(|\blab\(|\boklch\(|\b(?:white|black|red|green|blue|gray|grey|yellow|orange|pink|purple)(?![-\w])/g;
  assert.deepEqual(components.match(literal) ?? [], [], 'a raw colour in a component rule: use a --rx-* property');
  // the same check must be able to fail
  assert.ok(literal.test('a { color: #fff; }'.replace(/^/, '')));
  const names = (block) => new Set([...block.matchAll(/(--rx-[a-z0-9-]+):/g)].map((m) => m[1]));
  const neon = css.slice(css.indexOf(':root,'), css.indexOf('html[data-rx-theme="dark"]'));
  const dark = css.slice(css.indexOf('html[data-rx-theme="dark"]'), marker);
  assert.deepEqual([...names(neon)].sort(), [...names(dark)].sort(), 'every --rx-* property is defined in both themes');
  const used = new Set([...components.matchAll(/var\((--rx-[a-z0-9-]+)/g)].map((m) => m[1]));
  const setByScript = ['--rx-fill', '--rx-foot-h'];   // set by studio.js
  for (const name of used) if (!setByScript.includes(name)) assert.ok(names(neon).has(name), `${name} is used but not defined`);
});
