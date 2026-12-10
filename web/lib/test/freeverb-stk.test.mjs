import assert from 'node:assert/strict';
import test from 'node:test';
import { FreeverbStkModel, freeverbProcess, stkCoefficients, stkLength } from '../clientside-reverb-freeverb.mjs';

// the test signal of the reference driver (tests/Ample.Engine.Tests/ReverbFreeverbStkTests.cs): a 16-bit noise burst on each side, then silence
function signal(length = 88200) {
  const l = new Float64Array(length), r = new Float64Array(length);
  for (let i = 0; i < length; i++) {
    l[i] = i < 22050 ? ((((i * 7919) % 2001) - 1000) * 16) / 32768 : 0;
    r[i] = i < 11025 ? ((((i * 104729) % 1999) - 999) * 9) / 32768 : 0;
  }
  return [l, r];
}

// FNV-1a 64 over the bits of the left and the right double of every frame, as the driver does
function hash(l, r) {
  let h = 0xcbf29ce484222325n;
  const view = new DataView(new ArrayBuffer(8));
  const add = (v) => {
    view.setFloat64(0, v, true);
    for (let k = 0; k < 8; k++) h = ((h ^ BigInt(view.getUint8(k))) * 0x100000001b3n) & 0xffffffffffffffffn;
  };
  for (let i = 0; i < l.length; i++) { add(l[i]); add(r[i]); }
  return h.toString(16).padStart(16, '0');
}

// STK 6aacd35 (FreeVerb, Delay, OnePole, Stk) built with g++ 13 gives these; the C# test pins the same numbers
const CASES = [
  [44100, { roomSize: 0.75, damping: 0.25, mix: 0.75, width: 1 }, 0, '32272831acb14317', 0.084617405862010053],
  [44100, { roomSize: 0.5, damping: 0.5, mix: 0.75, width: 1 }, 0, 'cef3e1a7a4bca6b2', 0.091091989715553462],
  [44100, { roomSize: 0.9, damping: 0.2, mix: 0.4, width: 0.3 }, 0, 'be09934d3a9de7ec', 0.10444643722749847],
  [44100, { roomSize: 0.7, damping: 0.6, mix: 1, width: 0.8 }, 30000, '1cd14776fca03af3', 0.06451999286709019],
  [48000, { roomSize: 0.75, damping: 0.25, mix: 0.75, width: 1 }, 0, '8adad6543c0e291b', -0.13160330167417744],
  [22050, { roomSize: 0.6, damping: 0.3, mix: 0.5, width: 0.5 }, 0, 'bc3ec61a9c2d5555', 0.18963976814287362],
];

test('the stk flavour gives the doubles of STK bit for bit', () => {
  for (const [rate, k, freezeAt, expected, at12345] of CASES) {
    const [l, r] = signal();
    const [yl, yr] = freeverbProcess({ ...k, flavour: 'stk' }, l, r, rate, (i) => (freezeAt > 0 && i >= freezeAt ? 1 : 0));
    assert.equal(hash(yl, yr), expected, `${rate} ${JSON.stringify(k)}`);
    assert.equal(yl[12345], at12345);
  }
});

test('lengths and the mix quirk of update()', () => {
  assert.equal(stkLength(1617, 48000), 1760);
  assert.equal(stkLength(225, 22050), 112);
  const c = stkCoefficients({ roomSize: 0.5, damping: 0.5, width: 1, mix: 0.5 }, false);
  assert.ok(Math.abs(c.wet1 - 0.6) < 1e-15 && Math.abs(c.dry - 0.625) < 1e-15);
});

test('a turn keeps the tail and clear empties the room', () => {
  const [l, r] = signal(20000);
  const m = new FreeverbStkModel(44100);
  for (let i = 0; i < 20000; i++) m.next(l[i], r[i], false);
  m.configure({ roomSize: 0.9, damping: 0.1, width: 1, mix: 1 });
  assert.notEqual(m.next(0, 0, false)[0], 0);
  m.clear();
  for (let i = 0; i < 3000; i++) assert.equal(m.next(0, 0, false)[0], 0);
});
