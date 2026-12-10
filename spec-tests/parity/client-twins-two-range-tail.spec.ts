import { test, expect } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { freshServer, openApp } from '../../web/tests/support';

// A range preview of bar 2: tail_echo hears a pluck of bar 1 (in the build its echoes ring into bar 2, because the take of an effect before the mixer starts
// at its own start), so it plays its built take; dry_echo hears nothing before bar 2, so its twin is the build and it plays here. Before, both played their
// twins and the echoes of bar 1 were missing (#2027 follow-up review).
const song = `composition "Range tails" { ample 1  tempo 120  master-seed 7 }

midi-clip early_notes at 1 for 3 {
  notes "1:2:0.5:69:90 1:3:0.5:72:90 3:0:0.5:69:90"
}

midi-clip late_notes at 1 for 3 {
  notes "2:0:0.5:69:90 2:2:0.5:72:90 3:0:0.5:69:90"
}

sampler early {
  file samples/pluck.wav
  root 60
  from early_notes.notes -> notes
  amp { attack 2 ms  release 100 ms }
}

sampler late {
  file samples/pluck.wav
  root 60
  from late_notes.notes -> notes
  amp { attack 2 ms  release 100 ms }
}

delay tail_echo {
  from early.audio -> audio
  feedback 70%
  mix 50%
  echo { mode pingpong  left 1/4  right 1/4 }
}

delay dry_echo {
  from late.audio -> audio
  feedback 70%
  mix 50%
  echo { mode pingpong  left 1/4  right 1/4 }
}

mixer mix {
  from tail_echo.audio -> audio1
  from dry_echo.audio -> audio2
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

test('in a range, an effect that hears sound before the range plays its built take and one that does not plays its twin', async ({ page }) => {
  await page.addInitScript(() => {
    (window as any).__wavs = [];
    const make = URL.createObjectURL.bind(URL);
    URL.createObjectURL = (item: any) => { if (item instanceof Blob && item.type === 'audio/wav') (window as any).__wavs.push(item); return make(item); };
  });
  await openApp(page, { reset: false });
  await expect.poll(() => page.evaluate(() => (window as any).AMPLE_STATE.doc.diagnostics.filter((d: any) => d.severity === 'error').length)).toBe(0);
  await page.evaluate(() => { (window as any).AMPLE_STATE.range = { firstBar: 2, bars: 1 }; });
  await page.click('#btn-play-options');
  await page.getByRole('menuitem', { name: /Play preview/ }).click();
  await expect.poll(async () => page.evaluate(() => (window as any).__wavs.length), { timeout: 60000 }).toBeGreaterThan(0);
  const toast = page.locator('#toast');
  await expect(toast).toContainText('2.0 twins:');
  const text = await toast.innerText();
  expect(text).toContain('server blocks: tail_echo.');
  expect(text).toContain('tail_echo: the sound before the range rings into it through this delay');
  expect(/2\.0 twins: ([^.]+)\./.exec(text)?.[1].split(', ').sort()).toEqual(['dry_echo', 'late']);   // early is in the take of tail_echo
  // one bar at 120 bpm
  const seconds = await page.evaluate(async () => {
    const bytes = new DataView(await (window as any).__wavs.at(-1).arrayBuffer());
    return bytes.getUint32(40, true) / bytes.getUint32(28, true);
  });
  expect(seconds).toBeCloseTo(2, 2);
  await page.click('#btn-stop');
});
