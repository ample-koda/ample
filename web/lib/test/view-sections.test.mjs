import test from 'node:test';
import assert from 'node:assert/strict';
import { freshName, sectionAt } from '../view-sections.mjs';

const list = [{ name: 'Intro', at: 1, length: 8 }, { name: 'Drop', at: 9, length: 16 }];

test('a fresh name is not in use, and a bar finds its section', () => {
  assert.equal(freshName([]), 'Section 1');
  assert.equal(freshName([{ name: 'Section 2', at: 1, length: 1 }]), 'Section 3');
  assert.equal(sectionAt(list, 9), 1);
  assert.equal(sectionAt(list, 8), 0);
  assert.equal(sectionAt(list, 30), -1);
});
