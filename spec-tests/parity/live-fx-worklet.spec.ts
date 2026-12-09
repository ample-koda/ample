import { test, expect } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

// The ample-fx AudioWorklet (flanger, phaser, EQ, parametric EQ) loads in a real AudioWorkletGlobalScope, registers its processor, makes sound and stays up while its knobs turn.
freshServer();
test('the fx worklet registers, makes sound and survives knob turns without a processor error', async ({ page }) => {
  await openApp(page, { reset: false });
  const r = await page.evaluate(async () => {
    const rate = 48000, frames = rate, report: Record<string, unknown> = {};
    const turns: Record<string, [Record<string, string>, Record<string, string>]> = {
      flanger: [{ depth: '2', feedback: '50' }, { depth: '3', feedback: '80' }],
      phaser: [{ stages: '4' }, { stages: '8' }],
      eq: [{ low: '0', high: '0' }, { low: '9', high: '-9', low_hz: '400' }],
      peq: [{}, { band1_gain: '9', band3_gain: '-9', band3_type: 'peak', band6_hz: '9000' }],
    };
    for (const [kind, [first, second]] of Object.entries(turns)) {
      const context = new OfflineAudioContext(2, frames, rate);
      await context.audioWorklet.addModule('/lib/fx-worklet.mjs');
      const noise = context.createBuffer(2, frames, rate);
      let seed = 12345;
      for (let c = 0; c < 2; c++) { const d = noise.getChannelData(c); for (let i = 0; i < frames; i++) { seed = (seed * 1664525 + 1013904223) >>> 0; d[i] = (seed / 4294967296 - 0.5) * 0.5; } }
      const source = context.createBufferSource(); source.buffer = noise;
      const node = new AudioWorkletNode(context, 'ample-fx', { numberOfInputs: 2, numberOfOutputs: 1, outputChannelCount: [2], channelCount: 2, channelCountMode: 'explicit', processorOptions: { kind, params: first } });
      let failed = false; node.onprocessorerror = () => { failed = true; };
      const sweep = context.createBuffer(1, frames, rate); const s = sweep.getChannelData(0); for (let i = 0; i < frames; i++) s[i] = Math.sin(2 * Math.PI * 2 * i / rate);
      const lfo = context.createBufferSource(); lfo.buffer = sweep;
      source.connect(node, 0, 0); lfo.connect(node, 0, 1); node.connect(context.destination);
      source.start(); lfo.start();
      context.suspend(0.5).then(() => { node.port.postMessage({ params: second }); context.resume(); });
      const out = await context.startRendering();
      let energy = 0, finite = true; const l = out.getChannelData(0);
      for (let i = 0; i < frames; i++) { if (!Number.isFinite(l[i])) finite = false; energy += l[i] * l[i]; }
      let late = 0; for (let i = frames / 2; i < frames; i++) late += l[i] * l[i];
      report[kind] = { energy, late, finite, failed };
    }
    // what the worklet scope lacks, and what the seed hash does there when something calls it (a probe module, not the fx worklet)
    const context = new OfflineAudioContext(1, 128, rate);
    const code = `import { hash64 } from '${location.origin}/lib/note-random.mjs';
class P extends AudioWorkletProcessor { constructor() { super(); let hashed; try { hashed = String(hash64('a')); } catch (e) { hashed = 'throws ' + e.name; }
  this.port.postMessage({ types: ['TextEncoder','TextDecoder','performance','setTimeout','crypto','fetch','document','window'].map((n) => n + ':' + typeof globalThis[n]), hashed }); }
  process() { return false; } }
registerProcessor('probe', P);`;
    const url = URL.createObjectURL(new Blob([code], { type: 'text/javascript' }));
    let probe: unknown = 'module did not load';
    try {
      await context.audioWorklet.addModule(url);
      const node = new AudioWorkletNode(context, 'probe');
      probe = await new Promise((resolve) => { node.port.onmessage = (e) => resolve(e.data); node.connect(context.destination); context.startRendering(); setTimeout(() => resolve('no message'), 3000); });
    } catch (e) { probe = String(e); }
    report.probe = probe;
    return report;
  });
  test.info().annotations.push({ type: 'probe', description: JSON.stringify(r.probe) });
  for (const kind of ['flanger', 'phaser', 'eq', 'peq']) {
    const k = r[kind] as { energy: number; late: number; finite: boolean; failed: boolean };
    expect(k.failed, kind).toBe(false);
    expect(k.finite, kind).toBe(true);
    expect(k.energy, kind).toBeGreaterThan(1);
    expect(k.late, kind).toBeGreaterThan(0.1);
  }
});
