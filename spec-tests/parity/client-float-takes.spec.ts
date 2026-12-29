import { expect, test } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { api, freshServer, openApp } from '../../web/tests/support';
import { FLOAT_TAKE_SONGS } from '../../web/lib/test/float-take-songs.mjs';
import { PIECE, pieceHashes } from '../../web/lib/test/tracker-tempo-songs.mjs';

// The preview of a song of one tempo is the build, in the precision of the takes of the song: floats from ample 3 on, 16 bit with `takes 16`. What the CLI built stands in
// spec-tests/float-takes/one-tempo.json (node tools/gen-float-take-vectors.mjs).
const here = path.dirname(fileURLToPath(import.meta.url));
const { cases } = JSON.parse(fs.readFileSync(path.join(here, '../float-takes/one-tempo.json'), 'utf8'));
freshServer({ song: FLOAT_TAKE_SONGS[0].song, prepare: (_cli, folder) => fs.cpSync(path.join(here, '../tracker-block/fixtures'), path.join(folder, 'trackers'), { recursive: true }) });

for (const bits of [32, 16]) {
  test(`the preview of a song with takes of ${bits} bits is the build to the bit`, async ({ page }) => {
    test.setTimeout(300_000);
    await openApp(page, { reset: false });
    for (const [i, { name, song }] of FLOAT_TAKE_SONGS.entries()) {
      if (FLOAT_TAKE_SONGS[i].bits !== bits) continue;
      const wanted = cases.find((c: any) => c.name === name);
      expect(wanted?.song, `${name}: node tools/gen-float-take-vectors.mjs`).toBe(song);
      const { version } = await api('/api/doc?path=song.amplet');
      await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', text: song, baseVersion: version } });
      await page.goto(page.url().split('?')[0]);
      await page.waitForSelector('body[data-ready="1"]');
      await expect.poll(() => page.evaluate(() => (window as any).AMPLE_STATE?.doc?.text)).toBe(song);
      const made = await page.evaluate(async () => {
        const preview = await import('/app/clientside-preview.js' as string);
        await preview.buildAndPlayClientPreview();
        const blob: Blob | null = preview.exportClientMix({ depth: 32, limiter: false, dither: false });
        (document.querySelector('#btn-stop') as HTMLElement)?.click();
        const bytes = new Uint8Array(await blob!.arrayBuffer());
        let text = '';
        for (let at = 0; at < bytes.length; at += 32_768) text += String.fromCharCode(...bytes.subarray(at, at + 32_768));
        return { wav: btoa(text), said: document.querySelector('#toast')?.textContent ?? '' };
      });
      expect(made.said, name).not.toMatch(/server blocks|Taken from the build/);
      const wav = Buffer.from(made.wav, 'base64'), channels = wav.readUInt16LE(22), at = wav.indexOf('data') + 8;
      const sound = new Float32Array(Uint8Array.from(wav.subarray(at)).buffer), frames = sound.length / channels;
      // a preview with two equal sides is the build of one channel
      const own = channels === wanted.channels ? sound
        : Float32Array.from({ length: frames * wanted.channels },
        (_, k) => sound[channels * Math.trunc(k / wanted.channels) + (channels > 1 ? k % wanted.channels : 0)]);
      expect(frames, name).toBe(wanted.frames);
      const pieces = pieceHashes(bits === 32 ? own : own.map((v) => Math.sign(v) * Math.floor(Math.abs(v) * 32768 + 0.5) / 32768), wanted.channels);
      const wrong = pieces.findIndex((h, k) => h !== wanted.pieces[k]);
      expect(wrong, `${name}: another sound from frame ${wrong * PIECE} on`).toBe(-1);
    }
  });
}
