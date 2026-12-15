import test from 'node:test';
import assert from 'node:assert/strict';
import { convolutionWorkingSetBytes, mapConvolutionImpulse, processConvolutionBuffer } from '../clientside-convolution.mjs';
import { PLATFORM } from '../sample-math.mjs';

test('single-sample impulse preserves the input after 16-bit PCM conversion', () => {
  const input = new Float32Array(9000); input[0] = .5; input[4500] = -.25;
  const output = processConvolutionBuffer([input], Float32Array.of(1), { mix: '100', predelay: '0', level: '0' }, 48000, PLATFORM)[0];
  assert.ok(Math.abs(output[0] - .5) <= 1 / 32768);
  assert.ok(Math.abs(output[4500] + .25) <= 1 / 32768);
});

test('convolution applies predelay to the wet signal', () => {
  const input = new Float32Array(9000); input[0] = .5;
  const output = processConvolutionBuffer([input], Float32Array.of(1), { mix: '100', predelay: '1', level: '0' }, 1000, PLATFORM)[0];
  assert.equal(output[0], 0);
  assert.ok(Math.abs(output[1] - .5) <= 1 / 32768);
});

test('convolution working-set estimate reflects FFT size and channel count', () => {
  assert.ok(convolutionWorkingSetBytes(9000, 2, 2000) > convolutionWorkingSetBytes(9000, 1, 2000));
  assert.ok(convolutionWorkingSetBytes(9000, 1, 10000) > convolutionWorkingSetBytes(9000, 1, 2000));
});

test('impulse mapping averages channels, resamples and normalizes to unit energy', () => {
  const impulse = mapConvolutionImpulse([Float32Array.of(1, 0), Float32Array.of(0, 1)], 2, 4, { length: '3', normalize: 'on' });
  assert.equal(impulse.length, 4);
  assert.ok(Math.abs(impulse.reduce((sum, sample) => sum + sample * sample, 0) - 1) < 1e-6);
});

// review 3 of #2023: the browser twins gave the impulse unit energy at their own rate (48 kHz live, 22.05 kHz in the build preview), the build at 44.1 kHz,
// so the wet sound was 1.0 dB louder live and 1.4 dB quieter in the preview. With the impulse at the build's rate the wet level is the build's.
test('an impulse made at another rate gives the wet level of the build (unit energy at 44.1 kHz)', async () => {
  const { BUILD_RATE } = await import('../clientside-convolution.mjs');
  const shape = (t) => Math.exp(-t / 0.012) * Math.cos(2 * Math.PI * 90 * t);   // smooth, so every rate holds the same response
  const at = (rate) => Float32Array.from({ length: Math.round(rate * 0.06) }, (_, i) => shape(i / rate));
  const response = (h, rate, hz = 330) => {
    let re = 0, im = 0;
    h.forEach((v, n) => { re += v * Math.cos(2 * Math.PI * hz * n / rate); im -= v * Math.sin(2 * Math.PI * hz * n / rate); });
    return Math.hypot(re, im);
  };
  const params = { length: '3', normalize: 'on' };
  const build = mapConvolutionImpulse([at(BUILD_RATE)], BUILD_RATE, BUILD_RATE, params);
  for (const rate of [48000, 22050]) {
    const twin = mapConvolutionImpulse([at(rate)], rate, rate, params, [at(BUILD_RATE)]);
    const db = 20 * Math.log10(response(twin, rate) / response(build, BUILD_RATE));
    assert.ok(Math.abs(db) < 0.05, `${rate} Hz: the wet level is ${db.toFixed(2)} dB from the build`);
  }
  // without the impulse at the build's rate it stays unit energy at its own rate (the 44.1 kHz twin of the vectors)
  assert.deepEqual(mapConvolutionImpulse([at(BUILD_RATE)], BUILD_RATE, BUILD_RATE, params, [at(BUILD_RATE)]).map((v) => Math.round(v * 1e6)), build.map((v) => Math.round(v * 1e6)));
});
