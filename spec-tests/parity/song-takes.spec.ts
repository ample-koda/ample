import { expect, test, type Page } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

// Build > Clear the takes of this song: the window names the song, the takes and the size before anything goes, and Cancel has the focus.
freshServer();
test.beforeEach(async ({ page }) => { await openApp(page, { reset: false }); });

const liveTakes = (page: Page) => page.evaluate(async () => {
  const { api } = await import('/app/api.js');
  return (await api.get('/api/takes')).filter((t: { tombstoned: boolean }) => !t.tombstoned).length;
});

async function openWindow(page: Page) {
  await page.locator('#menubar').getByRole('menuitem', { name: 'Build', exact: true }).click();
  await page.locator('#menu').getByRole('menuitem', { name: /^Clear the takes of this song/ }).click();
}

for (const theme of ['metal', 'neon', 'dark']) {
  test(`the takes go only after the window said what goes (${theme})`, async ({ page }) => {
    await page.evaluate(async (t) => (await import('/app/ui.js')).setTheme(t), theme);
    await page.evaluate(async () => {
      const { api } = await import('/app/api.js'), { S } = await import('/app/store.js');
      await api.post('/api/build', { path: S.path });
    });
    const before = await liveTakes(page);
    expect(before).toBeGreaterThan(0);

    await openWindow(page);
    const dialog = page.locator('#dlg');
    await expect(dialog).toContainText(/Clear the takes of \S+\.amplet/);
    await expect(dialog).toContainText(/This removes \d+ takes? of \S+ and frees [\d.]+ (KB|MB|GB) on disk\./);
    await expect(dialog.getByRole('button', { name: 'Cancel' })).toBeFocused();
    await page.screenshot({ path: `test-results/song-takes-${theme}.png` });
    await page.keyboard.press('Enter');   // Cancel
    await expect(dialog).toBeHidden();
    expect(await liveTakes(page)).toBe(before);

    await openWindow(page);
    await dialog.getByRole('button', { name: 'Clear the takes' }).click();
    await expect(page.locator('#toast')).toContainText(/Cleared the takes of .* freed/);
    expect(await liveTakes(page)).toBeLessThan(before);
  });
}
