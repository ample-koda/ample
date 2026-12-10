import test from 'node:test';
import { readFileSync } from 'node:fs';
import assert from 'node:assert/strict';
import { eqAudio } from '../clientside-eq.mjs';

// the same measured gains as tests/Ample.Engine.Tests/EqTwoTests.cs
const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/eq.json', import.meta.url), 'utf8')).sections;
const RATE = 16000, LENGTH = 2 * RATE;
const tone = (hz, amp) => Float32Array.from({ length: LENGTH }, (_, i) => Math.round(amp * Math.sin(2 * Math.PI * hz * i / RATE)) / 32768);
const rms = (x) => Math.sqrt(x.slice(LENGTH / 2).reduce((s, v) => s + v * v, 0) / (LENGTH / 2));
const gain = async (params, hz, amp = 8000) => {
  const t = tone(hz, amp), out = await eqAudio({ sampleRate: RATE, channels: [t, t] }, params, undefined, { tempo: 120, beatsPerBar: 4, firstBar: 1 }, { specs });
  return 20 * Math.log10(rms(out.channels[0]) / rms(t));
};
const near = (value, lo, hi) => assert.ok(value >= lo && value <= hi, `${value} not in ${lo}..${hi}`);

test('eq 2.0: a Q for each band, the centre of the mid band, the output gain', async () => {
  near(await gain({ mid: '6 dB', $sections: 'mid { hz 1000 Hz  q 0.8 }' }, 1000), 5.8, 6.2);
  const wide = await gain({ mid: '6 dB', $sections: 'mid { hz 1000 Hz  q 0.8 }' }, 2000), narrow = await gain({ mid: '6 dB', $sections: 'mid { hz 1000 Hz  q 4 }' }, 2000);
  assert.ok(wide > narrow + 1.5);
  const flat = await gain({ low: '6 dB', low_hz: '400 Hz', $sections: 'low { q 0.7071 }' }, 300), bump = await gain({ low: '6 dB', low_hz: '400 Hz', $sections: 'low { q 3 }' }, 300);
  assert.ok(Math.abs(bump - flat) > 1);
  near(await gain({ high: '6 dB', high_hz: '3000 Hz', $sections: 'high { q 0.7071 }' }, 7000), 5, 6.2);
  near(await gain({ mid: '6 dB', low_hz: '250 Hz', high_hz: '4000 Hz', $sections: 'mid { q 2 }' }, 1000), 5.8, 6.2);
  near(await gain({ mid: '6 dB', $sections: 'mid { hz 1000 Hz }\noutput { gain -6 dB }' }, 1000, 4000), -0.3, 0.3);
  near(await gain({ $sections: 'output { gain 4 dB }' }, 300, 4000), 3.95, 4.05);
});

test('eq 2.0: a band section gives the same sound as the flat options, and the Q of a band can follow a curve', async () => {
  for (const [flat, section, hz] of [
    [{ low: '6 dB', low_hz: '400 Hz' }, 'low { gain 6 dB  hz 400 Hz }', 300],
    [{ high: '-5 dB', high_hz: '5000 Hz' }, 'high { gain -5 dB  hz 5000 Hz }', 7000],
    [{ mid: '4 dB' }, 'mid { gain 4 dB }', 1000],
  ]) assert.equal(await gain({ ...flat, $sections: '' }, hz), await gain({ $sections: section }, hz));
  const still = await gain({ mid: '6 dB', $sections: 'mid { hz 2000 Hz  q 0.8 }' }, 4000);
  assert.equal(await gain({ mid: '6 dB', $sections: 'mid { hz 2000 Hz  q auto(1:0.8, 2:0.8) }' }, 4000), still);
  assert.ok(await gain({ mid: '6 dB', $sections: 'mid { hz 2000 Hz  q auto(1:6, 2:6) }' }, 4000) < still - 1);
});
