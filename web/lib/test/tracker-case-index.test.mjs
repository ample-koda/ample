// The list of the songs: nothing of the public test cases, of the effects and of the behaviours is left out (CaseIndexTests.cs does the same in C#).
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { trackerEffects } from '../tracker/index.mjs';
import { TrackerEffect } from '../tracker/model/cell.mjs';
import { TrackerFormat } from '../tracker/model/enums.mjs';
import { quirkNames } from '../tracker/model/quirk.mjs';
import { corpusJson } from './tracker-fixtures.mjs';

const index = corpusJson('cases/index.json'), inventory = corpusJson('effects.json');

test('KP-13 every public test case has a song of our own', () => {
  const all = new Set(index.cases);
  for (const [format, songs] of Object.entries({ it: 125, xm: 80, mod: 23, s3m: 22 })) {
    assert.equal(new Set(index.upstream[format]).size, songs, format);
    for (const name of index.upstream[format]) assert.ok(all.has(`${format}/${name}`), name);
  }
});

test('KP-12 every effect of a format has a song, and one for the 0 that repeats', () => {
  for (const [name, format] of Object.entries(TrackerFormat)) {
    for (const info of trackerEffects.for(format)) {
      const key = `${name.toLowerCase()} ${info.letter.replace(/[xy]+$/, '')}`, row = inventory.effects[key];
      assert.ok(row && row.songs.length > 0, `no song has ${key}`);
      if (!info.memory.includes('repeats') || info.effect === TrackerEffect.ExtraFinePortamento) continue;
      assert.ok(row.params.includes('zero'), `no song has ${key} with 0`);
    }
  }
});

test('KP-13 every behaviour has a song or a reason why not', () => {
  for (const word of quirkNames()) assert.notEqual(word in inventory.quirks, word in inventory.silent, word);
});
