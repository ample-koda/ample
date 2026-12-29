import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

// An AudioWorklet scope has no TextEncoder, TextDecoder, setTimeout, performance or DOM: a module that the worklets import and that uses one while it loads
// throws there, addModule still answers, and the processor is never registered ("The node name 'ample-fx' is not defined in AudioWorkletGlobalScope").
const WORKLET_NAMES = ['reverb', 'freeverb', 'kcybercity', 'alien', 'dynamics', 'distortion', 'lufs', 'bitcrusher', 'filter-pair', 'filter-model', 'fx', 'macro', 'basskit', 'orbitkick', 'nectar',
  'galactic', 'tape', 'ensemble'];
const WORKLETS = WORKLET_NAMES.map((n) => new URL(`../${n}-worklet.mjs`, import.meta.url));
const MISSING = /^(?:const|let|var)\s[^=]+=\s*(?:new\s+)?(?:TextEncoder|TextDecoder|AudioContext|OfflineAudioContext|MessageChannel|Worker)\b|^(?:window|document|self|navigator)\./m;

function reachable(entry) {
  const seen = new Map(), todo = [entry];
  while (todo.length) {
    const url = todo.pop();
    if (seen.has(url.href)) continue;
    const text = readFileSync(url, 'utf8');
    seen.set(url.href, text);
    for (const m of text.matchAll(/(?:from|import)\s*['"](\.[^'"]+)['"]/g)) todo.push(new URL(m[1], url));
  }
  return seen;
}

test('no module that a worklet imports uses a missing global while it loads', () => {
  for (const entry of WORKLETS) {
    const modules = reachable(entry);
    assert.ok(modules.size >= 1);
    for (const [href, text] of modules) assert.doesNotMatch(text, MISSING, `${href} is imported by ${entry.pathname.split('/').pop()}`);
  }
});

test('the fx worklet reaches the seed module that once made a TextEncoder at load', () => {
  assert.ok([...reachable(WORKLETS.find((u) => u.href.endsWith('/fx-worklet.mjs'))).keys()].some((href) => href.endsWith('/note-random.mjs')));
});
