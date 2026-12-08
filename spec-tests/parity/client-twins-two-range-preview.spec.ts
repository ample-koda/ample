import { test, expect } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { freshServer, openApp } from '../../web/tests/support';

// A range preview of the song of client-twins-two-preview with a clip that writes a controller (so lead keeps its built take).
// Before, the mix refused inputs at two sample rates (a take is decoded at the page's rate, a twin renders at 44.1 kHz), and a range played the whole take.
const song = `composition "Twins" { ample 1  tempo 120  master-seed 5 }

midi-clip lead_notes at 1 for auto {
  cc "74=auto(1:0, 2:127)"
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

test('a range preview mixes a built take with the 2.0 twins, cut to the range', async ({ page }) => {
  await page.addInitScript(() => {
    (window as any).__wavs = [];
    const make = URL.createObjectURL.bind(URL);
    URL.createObjectURL = (item: any) => { if (item instanceof Blob && item.type === 'audio/wav') (window as any).__wavs.push(item); return make(item); };
  });
  await openApp(page, { reset: false });
  await expect.poll(() => page.evaluate(() => (window as any).AMPLE_STATE.doc.diagnostics.filter((d: any) => d.severity === 'error').length)).toBe(0);
  await page.evaluate(() => { (window as any).AMPLE_STATE.range = { firstBar: 1, bars: 1 }; });   // bar 1: nothing comes before it, so the delay keeps its twin
  await page.click('#btn-play-options');
  await page.getByRole('menuitem', { name: /Play preview/ }).click();
  await expect.poll(async () => page.evaluate(() => (window as any).__wavs.length), { timeout: 60000 }).toBeGreaterThan(0);
  const toast = page.locator('#toast');
  await expect(toast).toContainText('2.0 twins:');
  const text = await toast.innerText();
  // the clip of lead writes a controller, so lead plays its built take; the sampler and the delay play their twins in the same mix
  expect(text).toContain('server blocks: lead');
  expect(/2\.0 twins: ([^.]+)\./.exec(text)?.[1].split(', ').sort()).toEqual(['echo', 'pluck']);
  // one bar at 120 bpm: 2 s, not the whole song (the take of an instrument is made from bar 1 and cut here)
  const seconds = await page.evaluate(async () => {
    const bytes = new DataView(await (window as any).__wavs.at(-1).arrayBuffer());
    return bytes.getUint32(40, true) / bytes.getUint32(28, true);
  });
  expect(seconds).toBeCloseTo(2, 2);
  await page.click('#btn-stop');
});
