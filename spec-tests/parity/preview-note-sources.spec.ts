import { test, expect } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { freshServer, openApp } from '../../web/tests/support';

// #2018 review 3: notes the browser twins cannot play as the build does keep the built take. A MIDI file in a 3/4 song (the build reads it in bars of
// 4 quarter notes) is named in the preview fallback line. The clip-controller case is in preview-note-sources.test.mjs: the document route sends no
// `sections` per block, so `hasSections` stays false in the Studio and the synth 2.0 twin is not reached from the browser.
const song = `composition "Note sources" { ample 1  tempo 120  meter 3/4  master-seed 17 }

midi performance {
  file source.mid
  track all
  bars 2
}

synth plain {
  wave triangle
  gain -12 dB
  from performance.notes -> notes
}

midi-clip steer {
  notes "1:0:2:60:100 2:0:2:64:100"
  bars 2
  cc "74=auto(1:0, 2:127)"
}

synth two {
  from steer.notes -> notes
  osc 1 { wave saw }
  filter 1 { cutoff 300 Hz }
  mod 1 { from cc74  to filter1.cutoff  amount 60 % }
}

mixer mix {
  from plain.audio -> audio1
  from two.audio -> audio2
}

master master {
  from mix.audio -> audio
}
`;

const midi = Buffer.from('4d546864000000060000000101e04d54726b0000000400ff2f00', 'hex');
freshServer({ song, env: { AMPLE_EXPERIMENTAL: 'sections' }, prepare: (_cli, folder) => fs.writeFileSync(path.join(folder, 'source.mid'), midi) });

test('a MIDI file in 3/4 and a clip with controllers keep the built take in the browser preview', async ({ page }) => {
  test.setTimeout(120_000);
  await openApp(page, { reset: false });
  const midiReads: string[] = [];
  page.on('request', (request) => { if (request.url().includes('/api/midi/notes')) midiReads.push(request.url()); });
  await page.click('#btn-play-options');
  await page.getByRole('menuitem', { name: /Play preview/ }).click();
  const toast = page.locator('#toast');
  await expect(toast).toContainText('Client mix preview', { timeout: 90_000 });
  await expect(toast).toContainText('performance: the build reads the MIDI file of performance in bars of 4 quarter notes');
  expect(midiReads).toHaveLength(0);
  await page.click('#btn-stop');
});
