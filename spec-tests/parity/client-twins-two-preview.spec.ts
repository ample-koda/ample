import { test, expect } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { freshServer, openApp } from '../../web/tests/support';

// The browser twins of synth 2.0, sampler 2.0 and delay 2.0 play in the Studio page: /api/doc sends the sections of each block (graph.js hasSections) and the
// quoted notes of a clip, also tied pieces, are read as the engine reads them. Before, all three came from the server.
const song = `composition "Twins" { ample 1  tempo 120  master-seed 5 }

midi-clip lead_notes at 1 for auto {
  notes "1:0:1:57:96 1:2:2:60:90;tie=1 2:0:2:60:90;tie=1 2:2:1:64:90"
}

midi-clip pluck_notes at 1 for auto {
  notes "1:0:0.5:69:90 1:1:0.5:72:80 2:0:0.5:76:90 2:2:0.5:72:80"
}

synth lead {
  from lead_notes.notes -> notes
  gain -12 dB
  osc 1 { wave saw }
  filter 1 { type lowpass  cutoff 1500 Hz }
  amp { attack 5 ms  release 120 ms }
}

sampler pluck {
  file samples/pluck.wav
  root 60
  from pluck_notes.notes -> notes
  amp { attack 2 ms  release 100 ms }
}

delay echo {
  from pluck.audio -> audio
  feedback 30%
  mix 30%
  echo { mode pingpong  left 1/8  right 1/8 }
}

mixer mix {
  from lead.audio -> audio1
  from echo.audio -> audio2
}

master master {
  from mix.audio -> audio
}
`;

function pluckWav() {
  const rate = 44100, frames = 22050, data = Buffer.alloc(frames * 2), wav = Buffer.alloc(44 + data.length);
  wav.write('RIFF', 0); wav.writeUInt32LE(wav.length - 8, 4); wav.write('WAVE', 8); wav.write('fmt ', 12);
  wav.writeUInt32LE(16, 16); wav.writeUInt16LE(1, 20); wav.writeUInt16LE(1, 22); wav.writeUInt32LE(rate, 24);
  wav.writeUInt32LE(rate * 2, 28); wav.writeUInt16LE(2, 32); wav.writeUInt16LE(16, 34); wav.write('data', 36); wav.writeUInt32LE(data.length, 40);
  for (let i = 0; i < frames; i++) data.writeInt16LE(Math.round(Math.sin(i * 2 * Math.PI * 261.63 / rate) * Math.exp(-i / 6000) * 12000), i * 2);
  data.copy(wav, 44);
  return wav;
}

freshServer({
  song, env: { AMPLE_EXPERIMENTAL: 'sections' },
  prepare: (_cli, folder) => { fs.mkdirSync(path.join(folder, 'samples'), { recursive: true }); fs.writeFileSync(path.join(folder, 'samples', 'pluck.wav'), pluckWav()); },
});

test('synth 2.0, sampler 2.0 and delay 2.0 play their browser twins', async ({ page }) => {
  await openApp(page, { reset: false });
  await expect.poll(() => page.evaluate(() => (window as any).AMPLE_STATE.doc.diagnostics.filter((d: any) => d.severity === 'error').length)).toBe(0);
  const kinds = await page.evaluate(() => Object.fromEntries((window as any).AMPLE_STATE.doc.blocks.map((b: any) => [b.name, (b.sections || []).map((s: any) => s.kind)])));
  expect(kinds).toMatchObject({ lead: ['osc', 'filter', 'amp'], pluck: ['amp'], echo: ['echo'], lead_notes: [] });
  const builds: unknown[] = [];
  page.on('request', (request) => { if (request.url().includes('/api/build') && request.method() === 'POST') builds.push(request.postDataJSON()); });
  await page.click('#btn-play-options');
  await page.getByRole('menuitem', { name: /Play preview/ }).click();
  await expect.poll(async () => page.evaluate(() => (window as any).AMPLE_PLAYER.state().playing), { timeout: 60000 }).toBe(true);
  const toast = page.locator('#toast');
  await expect(toast).toContainText('2.0 twins:');
  const text = await toast.innerText();
  expect(/2\.0 twins: ([^.]+)\./.exec(text)?.[1].split(', ').sort()).toEqual(['echo', 'lead', 'pluck']);
  expect(text).not.toContain('unsupported audio came from server blocks');
  expect(text).not.toContain('Local instrument fallback');
  expect(builds).toHaveLength(0);
  await page.click('#btn-stop');
});
