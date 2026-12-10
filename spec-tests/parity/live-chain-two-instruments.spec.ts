import { test, expect } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { freshServer, openApp } from '../../web/tests/support';

// Fuse (the web live chain) with a synth 2.0 and a sampler 2.0 fed by a midi-clip: the synth 2.0 is made in the browser by its 2.0 twin (previewSynth2),
// with or without a take; the sampler 2.0 has no browser twin yet, so it plays its built take, and without one the chain refuses with "Build <id> first" (#2040).
const song = `composition "Fuse two" { ample 1  tempo 120  master-seed 5 }

midi-clip lead_notes at 1 for 2 {
  notes "1:0:1:57:96 1:2:2:60:90 2:0:2:64:90"
}

midi-clip chop_notes at 1 for 2 {
  notes "1:0:0.5:60:90 1:1:0.5:62:80 2:0:0.5:64:90 2:2:0.5:60:80"
}

synth lead {
  from lead_notes.notes -> notes
  gain -12 dB
  osc 1 { wave saw }
  amp { attack 5 ms  release 120 ms }
}

sampler chopped {
  file samples/pluck.wav
  root 60
  from chop_notes.notes -> notes
  play { reverse on }
}

volume lead_level {
  from lead.audio -> audio
  gain -3 dB
}

volume chop_level {
  from chopped.audio -> audio
  gain -3 dB
}

mixer mix {
  from lead_level.audio -> audio1
  from chop_level.audio -> audio2
}

master master {
  from mix.audio -> audio
}
`;

function toneWav(seconds = 2) {
  const rate = 44100, frames = Math.round(rate * seconds), wav = Buffer.alloc(44 + frames * 2);
  wav.write('RIFF', 0); wav.writeUInt32LE(wav.length - 8, 4); wav.write('WAVE', 8); wav.write('fmt ', 12);
  wav.writeUInt32LE(16, 16); wav.writeUInt16LE(1, 20); wav.writeUInt16LE(1, 22); wav.writeUInt32LE(rate, 24);
  wav.writeUInt32LE(rate * 2, 28); wav.writeUInt16LE(2, 32); wav.writeUInt16LE(16, 34); wav.write('data', 36); wav.writeUInt32LE(frames * 2, 40);
  for (let i = 0; i < frames; i++) wav.writeInt16LE(Math.round(Math.sin(i * 2 * Math.PI * 261.63 / rate) * Math.exp(-i / 9000) * 12000), 44 + i * 2);
  return wav;
}

freshServer({
  song, env: { AMPLE_EXPERIMENTAL: 'sections' },
  prepare: (_cli, folder) => { fs.mkdirSync(path.join(folder, 'samples'), { recursive: true }); fs.writeFileSync(path.join(folder, 'samples', 'pluck.wav'), toneWav(0.5)); },
});

test('@audio Fuse makes a synth 2.0 with its 2.0 twin, plays a sampler 2.0 from its take, and asks for a build when there is none', async ({ page }, info) => {
  await openApp(page, { reset: false });
  await expect.poll(() => page.evaluate(() => (window as any).AMPLE_STATE.doc.diagnostics.filter((d: any) => d.severity === 'error').length)).toBe(0);
  // the route that feeds the browser carries the sections, so the planner sees a 2.0 block
  const sections = await page.evaluate(() => import('/app/store.js').then((s) => Object.fromEntries(s.flat().nodes.map((n: any) => [n.title, n.hasSections]))));
  expect(sections).toMatchObject({ lead: true, chopped: true, lead_level: false });
  const ids = await page.evaluate(() => import('/app/store.js').then((s) => Object.fromEntries(s.flat().nodes.map((n: any) => [n.title, n.id]))));

  const wav = toneWav(4);
  await page.route('**/api/takes/**/download*', (route) => route.fulfill({ status: 200, contentType: 'audio/wav', body: wav }));
  // the built takes are set by hand: none at first, then the two instruments
  await page.evaluate(({ lead, chopped }) => import('/app/store.js').then((s) => {
    Object.defineProperty(s.S.build, 'takes', {
      get: () => new Proxy({}, { get: (_, key) => ((window as any).__built && (key === lead || key === chopped) ? `take-${String(key)}` : undefined) }),
      set: () => {},
    });
  }), ids);

  // no take: the sampler 2.0 is refused with a reason that names it, and nothing plays (no 1.x voice is made in its place)
  for (const [target, instrument] of [[ids.chop_level, ids.chopped]]) {
    const plan = await page.evaluate((t) => import('/app/live-chain.js').then((m) => m.chainPlanOf(t)), target);
    expect(plan.ok).toBe(false);
    expect(plan.reason).toContain(`Build ${instrument} first`);
    expect(await page.evaluate((t) => import('/app/live-chain.js').then((m) => m.startChain(t)), target)).toBe(false);
    await expect(page.locator('#toast')).toHaveText(`Build ${instrument} first.`);
    expect((await page.evaluate(() => import('/app/live-chain.js').then((m) => m.chainState()))).active).toBe(false);
  }
  // no take: the synth 2.0 still plays, made in the browser by its 2.0 twin
  const leadPlan = await page.evaluate((t) => import('/app/live-chain.js').then((m) => m.chainPlanOf(t)), ids.lead_level);
  expect(leadPlan.ok).toBe(true);
  expect(leadPlan.items.find((i: any) => i.id === ids.lead)).toMatchObject({ kind: 'local', voice: 'synth2' });
  expect(await page.evaluate((t) => import('/app/live-chain.js').then((m) => m.startChain(t)), ids.lead_level)).toBe(true);
  const alone = await page.evaluate(() => import('/app/live-chain.js').then((m) => m.chainState()));
  expect(alone.items.find((i: any) => i.id === ids.lead)?.kind).toBe('local');
  await expect.poll(() => page.evaluate((t) => import('/app/live-chain.js').then((m) => m.chainLevels(t)?.left ?? 0), ids.lead_level), { timeout: 8000 }).toBeGreaterThan(0.01);
  await page.screenshot({ path: info.outputPath('fuse-two-no-take.png') });
  await page.evaluate(() => import('/app/live-chain.js').then((m) => m.stopChain?.()));
  await expect.poll(() => page.evaluate(() => import('/app/live-chain.js').then((m) => m.chainState().active))).toBe(false);

  // with the takes: the sampler 2.0 is a source (its take), the synth 2.0 is still made in the browser
  await page.evaluate(() => { (window as any).__built = true; });
  expect(await page.evaluate((t) => import('/app/live-chain.js').then((m) => m.startChain(t)), ids.mix)).toBe(true);
  const state = await page.evaluate(() => import('/app/live-chain.js').then((m) => m.chainState()));
  expect(state.active).toBe(true);
  await expect(page.locator('#toast')).not.toHaveClass(/(^|\s)on(\s|$)/);   // the refusal of the no-take step closed when the chain started
  const kinds = Object.fromEntries(state.items.map((i: any) => [i.id, i.kind]));
  expect(kinds[ids.lead]).toBe('local');
  expect(kinds[ids.chopped]).toBe('source');
  expect(state.items.filter((i: any) => i.kind === 'local').map((i: any) => i.id)).toEqual([ids.lead]);
  await expect.poll(() => page.evaluate((t) => import('/app/live-chain.js').then((m) => m.chainLevels(t)?.left ?? 0), ids.mix), { timeout: 8000 }).toBeGreaterThan(0.01);
  await expect(page.locator('.livechain')).toContainText('Fuse');
  await page.screenshot({ path: info.outputPath('fuse-two-with-takes.png') });
  await page.evaluate(() => import('/app/live-chain.js').then((m) => m.stopChain?.()));
});
