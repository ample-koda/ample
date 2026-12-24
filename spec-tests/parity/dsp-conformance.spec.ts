import { test, expect } from '@playwright/test';
import fs from 'node:fs';
import { readVectors } from '../../web/lib/dsp-vectors-store.mjs';
import { freshServerPerTest, openApp } from '../../web/tests/support';

freshServerPerTest();

// Local preview 6.5: the live graphs (Web Audio nodes and worklets) against the vectors the real server engine made (web/lib/dsp-vectors/, tools/gen-dsp-vectors.mjs).
// The limits are the measured distances plus about 3 dB: a block may not get worse; when one gets better, lower its limit.
const LIVE_LIMITS_DB: Record<string, number> = {
  basskit: -150, 'basskit~inverted': -150,
  orbitkick: -150, 'orbitkick~brief': -150,
  reverb: -75, gate: -60, limiter: -78, deesser: -50, eq: -58, peq: -88, filter: -58, compressor: -70, delay: -58, distortion: -70, chorus: -55, flanger: -52, phaser: -62, pan: -81, width: -80, volume: -74, tremolo: -84,
  galactic: -150, 'galactic~small-dark': -150,
  tape: -150, 'tape~hot-dusty': -150,   // an exact worklet (tape-core.mjs): the distance is the float rounding of the graph
  'chorus~deep': -56, 'volume~auto': -60, 'volume~fadeout': -60, 'volume~fadein': -60, 'volume~lfo': -60, 'volume~fractional': -60, 'delay~odd': -58, 'filter~highpass': -54, 'filter~sweep': -66, 'filter~resonant': -86, 'filter~slope24': -86, 'pan~lfo': -79, 'pan~auto': -78,
};
const vectors = readVectors();

test('@audio live graphs against the server vectors', async ({ page }) => {
  page.on('console', (message) => { if (/worklet/i.test(message.text())) console.log('page:', message.text()); });
  page.on('pageerror', (error) => console.log('page error:', error.message));
  await openApp(page);
  const table = await page.evaluate(async (cases) => {
    const { renderLive, testSignal } = await import('/app/live-parity.js');
    const { impulseFixture } = await import('/lib/dsp-references.mjs');
    const raw = testSignal(0.4);
    const input = { sampleRate: raw.sampleRate, channels: raw.channels.map((c: Float32Array) => Float32Array.from(c, (v) => Math.max(-32768, Math.min(32767, Math.round(v * 32768))) / 32768)) };
    const out: Record<string, number> = {};
    for (const [type, entry] of Object.entries<any>(cases)) {
      if (entry.params.$sections !== undefined || entry.params.song !== undefined) continue;   // the 2.0 blocks with sections have no live graph yet
      if (['normalize', 'duck', 'trim', 'granular'].includes(type.split('~')[0])) continue;   // an offline render only (OFFLINE_REFERENCES), no live graph
      // a convolution gets the impulse of its vector (curves step 4d: mix and level follow curves live too)
      const impulse = type.split('~')[0] === 'convolution' ? Float32Array.from(impulseFixture(input.sampleRate), (v: number) => v / 32768) : null;
      const live = await renderLive(type.split('~')[0], { ...entry.params, takes: '16' }, input, entry.tempo, { impulse });   // the vector songs write takes 16, so the server made 16-bit takes; the live graph of an ample 3 block is float (#2849)
      let difference = 0, energy = 0;
      const first = Math.floor(input.sampleRate * 0.05);
      entry.channels.forEach((text: string, c: number) => {
        const bytes = Uint8Array.from(atob(text), (ch) => ch.charCodeAt(0)), ints = new Int16Array(bytes.buffer);
        const candidate = live.channels[Math.min(c, live.channels.length - 1)];
        for (let i = first; i < ints.length - live.latencySamples; i++) { const s = ints[i] / 32768, d = candidate[i + live.latencySamples] - s; difference += d * d; energy += s * s; }
      });
      out[type] = energy > 0 ? 10 * Math.log10(Math.max(difference, 1e-20) / energy) : NaN;
    }
    return out;
  }, vectors.cases);
  console.log('live vs server (dB below the server):', JSON.stringify(Object.fromEntries(Object.entries(table).map(([k, v]) => [k, Math.round(v * 10) / 10]))));
  // AMPLE_WRITE_CONFORMANCE=1 stores the measurement for tools/dsp-deviations.mjs (the table in docs/clientside-preview/conformance.md)
  if (process.env.AMPLE_WRITE_CONFORMANCE) fs.writeFileSync(new URL('../../web/lib/dsp-live-measured.json', import.meta.url), JSON.stringify(Object.fromEntries(Object.entries(table).map(([k, v]) => [k, Math.round(v * 10) / 10])), null, 1));
  for (const [type, db] of Object.entries(table)) {
    expect(Number.isFinite(db), type).toBe(true);
    if (type in LIVE_LIMITS_DB) expect(db, type).toBeLessThanOrEqual(LIVE_LIMITS_DB[type]);
  }
});
