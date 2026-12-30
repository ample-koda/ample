import assert from 'node:assert/strict';
import test from 'node:test';
import { primaryDrag } from '../pointer-drag.mjs';

function rig(options = {}) {
  const seen = [], element = { captured: [], setPointerCapture(id) { if (options.noCapture) throw new Error('gone'); this.captured.push(id); } };
  primaryDrag(element, {
    start: (e) => { seen.push(`start ${e.clientX}`); return options.refuse ? false : undefined; },
    move: (e) => seen.push(`move ${e.clientX}`),
    end: (e, cancelled) => seen.push(`end ${cancelled}`),
  });
  const send = (type, event = {}) => element[`on${type}`]?.({ pointerId: 1, button: 0, clientX: 0, ...event });
  return { seen, element, send };
}

test('a drag with the main button starts, moves and ends once', () => {
  const { seen, element, send } = rig();
  send('pointerdown', { clientX: 5 });
  send('pointermove', { clientX: 9 });
  send('pointerup', { clientX: 9 });
  send('lostpointercapture');   // the browser lets go of the capture after the release
  assert.deepEqual(seen, ['start 5', 'move 9', 'end false']);
  assert.deepEqual(element.captured, [1]);
});

test('the right and the middle button start nothing', () => {
  for (const button of [1, 2, 5]) {
    const { seen, element, send } = rig();
    send('pointerdown', { button });
    send('pointermove', { clientX: 9 });
    send('pointerup');
    assert.deepEqual(seen, []);
    assert.deepEqual(element.captured, []);
  }
});

test('a move without a drag does nothing, before one and after one', () => {
  const { seen, send } = rig();
  send('pointermove', { clientX: 3 });
  send('pointerdown');
  send('pointerup');
  send('pointermove', { clientX: 7 });
  assert.deepEqual(seen, ['start 0', 'end false']);
});

for (const how of ['pointercancel', 'lostpointercapture']) {
  test(`${how} ends the drag as cancelled, and a later move or release does nothing`, () => {
    const { seen, send } = rig();
    send('pointerdown');
    send('pointermove', { clientX: 4 });
    send(how);
    send('pointermove', { clientX: 8 });
    send('pointerup');
    assert.deepEqual(seen, ['start 0', 'move 4', 'end true']);
    send('pointerdown', { clientX: 2 });   // and the next drag is a new one
    send('pointerup');
    assert.deepEqual(seen.slice(3), ['start 2', 'end false']);
  });
}

test('another pointer neither moves nor ends the drag, and does not take it over', () => {
  const { seen, send } = rig();
  send('pointerdown', { clientX: 1 });
  send('pointerdown', { pointerId: 2, clientX: 50 });
  send('pointermove', { pointerId: 2, clientX: 60 });
  send('pointercancel', { pointerId: 2 });
  send('pointermove', { clientX: 3 });
  send('pointerup');
  assert.deepEqual(seen, ['start 1', 'move 3', 'end false']);
});

test('a start that is refused begins no drag, and a pointer that cannot be captured still drags', () => {
  const refused = rig({ refuse: true });
  refused.send('pointerdown');
  refused.send('pointermove', { clientX: 9 });
  assert.deepEqual(refused.seen, ['start 0']);
  const loose = rig({ noCapture: true });
  loose.send('pointerdown');
  loose.send('pointermove', { clientX: 9 });
  loose.send('pointerup');
  assert.deepEqual(loose.seen, ['start 0', 'move 9', 'end false']);
});

// Pins: a drag that could not be captured misses a release outside the element; it kept the element for good, and no press began a drag again
test('after a drag without capture whose release was missed, the next press ends it as cancelled and begins', () => {
  const { seen, send } = rig({ noCapture: true });
  send('pointerdown', { clientX: 1 });
  send('pointermove', { clientX: 4 });
  send('pointerdown', { clientX: 20 });   // the release never came
  send('pointermove', { clientX: 25 });
  send('pointerup');
  assert.deepEqual(seen, ['start 1', 'move 4', 'end true', 'start 20', 'move 25', 'end false']);
});

// Pins: without capture a release outside the element is never told; the next move over the element, with no button held, went on dragging.
// With capture a move without the main button means that another button is still held (the browser sends no pointerup then): that is a release.
for (const noCapture of [true, false]) {
  test(`a move that says the main button is up ends the drag and moves nothing: ${noCapture ? 'cancelled without capture' : 'a release with capture'}`, () => {
    const { seen, send } = rig({ noCapture });
    send('pointerdown', { clientX: 1, buttons: 1 });
    send('pointermove', { clientX: 4, buttons: 1 });
    send('pointermove', { clientX: 9, buttons: 0 });   // back over the element after a release outside it
    send('pointermove', { clientX: 12, buttons: 0 });
    send('pointerup');
    assert.deepEqual(seen, ['start 1', 'move 4', `end ${noCapture}`]);
    send('pointerdown', { clientX: 30, buttons: 1 });   // and the next press drags again
    send('pointermove', { clientX: 33, buttons: 1 });
    send('pointerup', { buttons: 0 });
    assert.deepEqual(seen.slice(3), ['start 30', 'move 33', 'end false']);
  });
}

test('a move with another button held beside the main one still drags, and one that tells no buttons does too', () => {
  const { seen, send } = rig();
  send('pointerdown', { buttons: 1 });
  send('pointermove', { clientX: 2, buttons: 3 });
  send('pointermove', { clientX: 5 });
  send('pointerup');
  assert.deepEqual(seen, ['start 0', 'move 2', 'move 5', 'end false']);
});
