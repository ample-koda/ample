// The web side of the shared vectors of the history views (spec-tests/history-model). The C# side is HistoryModelTests in Ample.Storage.Tests.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { diffStats, lineDiff } from '../../app/diff.js';
import {
  comparableNodes, compareRefs, fmtTime, histModel, lineChain, lineChildren, lineParent, shortId, visibleNodes,
} from '../../app/history-model.js';
import { goTargets } from '../history-go.mjs';
import { peekSongs } from '../peek-songs.mjs';

const vectors = (name) => JSON.parse(readFileSync(new URL(`../../../spec-tests/history-model/${name}`, import.meta.url), 'utf8'));
const ids = (nodes) => nodes.map((n) => n.nodeId);

for (const { name, history, expect } of vectors('histories.json')) {
  test(`history model: ${name}`, () => {
    const m = histModel(history);
    const names = m.lines.map((l) => l.name);
    const each = (rule) => Object.fromEntries(names.map((line) => [line, rule(line)]));
    assert.deepEqual(names, expect.lines);
    assert.equal(m.hereId ?? null, expect.here);
    assert.equal(m.studioId ?? null, expect.studio);
    assert.deepEqual(Object.fromEntries(history.nodes.map((n) => [n.nodeId, m.lineOf.get(n.nodeId) ?? null])), expect.lineOf);
    assert.deepEqual(Object.fromEntries(m.tagsAt), expect.tagsAt);
    assert.deepEqual(ids(visibleNodes(m, false)), expect.recent);
    assert.deepEqual(ids(visibleNodes(m, true)), expect.advanced);
    assert.deepEqual(each((line) => lineParent(m, line)), expect.parent);
    assert.deepEqual(each((line) => lineChain(m, line)), expect.chain);
    assert.deepEqual(each((line) => lineChildren(m, line, false)), expect.children);
    assert.deepEqual(each((line) => lineChildren(m, line, true)), expect.childrenWithDropped);
    assert.deepEqual(ids(comparableNodes(history.nodes)), expect.comparable);
    for (const { a, b, refs } of expect.compareRefs) assert.deepEqual(compareRefs(m, a, b), refs, `${a} and ${b}`);
    for (const { node, ...target } of expect.go) assert.deepEqual(goTargets(history.lines, node, history.current), target, node);
  });
}

test('the short id, the time and the songs of a revision', () => {
  const texts = vectors('texts.json');
  for (const { id, text } of texts.shortId) assert.equal(shortId(id), text);
  const zone = process.env.TZ;
  try {
    for (const { at, zone: tz, text } of texts.time) {
      process.env.TZ = tz ?? 'UTC';
      assert.equal(fmtTime(at), text, `${at} in ${tz}`);
    }
  } finally {
    if (zone === undefined) delete process.env.TZ;
    else process.env.TZ = zone;
  }

  for (const { paths, current, songs } of texts.peekSongs) {
    assert.deepEqual(peekSongs(Object.fromEntries(paths.map((p) => [p, ''])), current), songs);
  }
});

test('the added and removed lines of a comparison', () => {
  for (const { before, after, ...counts } of vectors('diff-counts.json')) {
    assert.deepEqual(diffStats(lineDiff(before, after)), counts, JSON.stringify([before, after]));
  }
});
