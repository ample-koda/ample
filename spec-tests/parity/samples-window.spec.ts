import { expect, test, type Page } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

// The window Choose a sample (Serendipity's SamplesWindow): the sample sets of the project with voices, layers and round robins, to hear and to use.
freshServer();

// a silent WAV of a tenth of a second, put into the project by the route of an upload
async function kit(page: Page) {
  await page.evaluate(async () => {
    const { getToken } = await import('/app/api.js' as string);
    const bytes = new Uint8Array(44 + 800), view = new DataView(bytes.buffer);
    const word = (at: number, text: string) => [...text].forEach((c, i) => view.setUint8(at + i, c.charCodeAt(0)));
    word(0, 'RIFF'); view.setUint32(4, 836, true); word(8, 'WAVE'); word(12, 'fmt '); view.setUint32(16, 16, true); view.setUint16(20, 1, true);
    view.setUint16(22, 1, true); view.setUint32(24, 8000, true); view.setUint32(28, 8000, true); view.setUint16(32, 1, true); view.setUint16(34, 8, true);
    word(36, 'data'); view.setUint32(40, 800, true); bytes.fill(128, 44);
    for (const name of ['kick_v1_r1', 'kick_v1_r2', 'kick_v2_r1', 'snare']) {
      const answer = await fetch(`/api/project/upload?dir=kits/mine&name=${name}.wav`,
        { method: 'POST', headers: { 'X-Ample-Token': getToken(), 'Content-Type': 'application/octet-stream' }, body: bytes });
      if (!answer.ok) throw new Error(await answer.text());
    }
  });
}

test('a set of the project shows its voices, layers and round robins, and goes into the chosen block', async ({ page }) => {
  await openApp(page);
  await kit(page);
  await page.evaluate(async () => (await import('/app/store.js' as string)).select('drums'));
  await page.getByRole('menuitem', { name: 'Tools', exact: true }).click();
  await page.getByRole('menuitem', { name: /^Choose a sample/ }).click();
  const box = page.locator('#samples-window');
  await expect(box.getByRole('option', { name: 'kits/mine (2)' })).toBeVisible();
  await expect(box.locator('.sw-files p')).toHaveText('2 voice(s); up to 2 layer(s) and 2 round robin(s).');
  await expect(box.locator('.sw-files tbody tr')).toHaveText(['▶kick22', '▶snare11']);
  const heard = page.waitForResponse(/\/api\/(project\/audio|sampleset\/file)/);
  await box.getByRole('button', { name: 'Hear kick' }).click();
  expect((await heard).ok()).toBe(true);
  await box.getByRole('button', { name: 'Use this set for the chosen block' }).click();
  await expect(box.locator('.sw-status')).toHaveText('drums kit is kits/mine now.');
  await expect.poll(() => page.evaluate(async () => (await import('/app/store.js' as string)).S.doc.text)).toContain('kits/mine');
  await box.getByRole('tab', { name: 'Packs' }).click();
  await expect(box.getByRole('searchbox', { name: 'Search pack files' })).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(box).toHaveCount(0);
});
