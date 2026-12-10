import test from 'node:test';
import assert from 'node:assert/strict';
import { readChoke } from '../drum-kit-play.mjs';
import { chokeWithoutSelf } from '../drum-grid.mjs';

// the browser twin of DrumChoke.Rules: self after the colon names the voice of its rule; spaces after : and , do not matter
test('self is the voice of its rule, as in the build', () => {
  assert.deepEqual([...readChoke('open: self, hat; crash: SELF')], [['open', ['open', 'hat']], ['crash', ['crash']]]);
  assert.deepEqual([...readChoke('open: self, hat; crash: self')], [...readChoke('"open:open,hat; crash:crash"'.replace(/"/g, ''))]);
});

test('the ample 1 step leaves self out of a kit as it leaves the own name out (DrumChoke.WithoutSelf)', () => {
  assert.equal(chokeWithoutSelf('crash: self, ride'), 'crash:ride');
  assert.equal(chokeWithoutSelf('open: self; crash:crash'), '""');
  assert.equal(chokeWithoutSelf('open:hat'), 'open:hat');
});
