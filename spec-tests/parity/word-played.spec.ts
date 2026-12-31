import { expect, test } from '@playwright/test';
import { api, freshServerPerTest, node, openApp } from '../../web/tests/support';

// A word of a clip that is not written: Properties and the large window both show the word that is played, and looking at it writes nothing.
const WORDS = ['chord-symbols', 'level-decimals', 'level-curves'];
const text = async () => String((await api('/api/doc?path=song.amplet')).text);

for (const [version, shown] of [[4, ['full', 'exact', 'exact']], [3, Array(3).fill('ample-legacy-v0.3.1')]] as const) {
  test.describe(`ample ${version}`, () => {
    freshServerPerTest({ song: `composition "words" { ample ${version}  tempo 100  master-seed 3 }\nmidi-clip words at 1 for 4 {\n  notes 1:0:1:45:96\n}\n` });
    test('a clip shows the same word in Properties and in the large window', async ({ page }) => {
      await openApp(page, { reset: false });
      const before = await text();
      expect(before).toContain(`ample ${version}`);
      await node(page, 'words').evaluate((e: HTMLElement) => {
        for (const t of ['pointerdown', 'pointerup']) e.dispatchEvent(new PointerEvent(t, { bubbles: true, button: 0, pointerId: 1 }));
      });
      const right = page.locator('#right');
      await right.getByRole('tab', { name: 'Parameters' }).click();
      for (const [i, name] of WORDS.entries()) await expect(right.locator(`[data-koda-param="${name}"] select`)).toHaveValue(shown[i]);
      await right.getByRole('button', { name: 'Open advanced controls' }).click();
      const window = page.locator('dialog.studio-floating[open]');
      for (const [i, name] of WORDS.entries()) await expect(window.getByRole('combobox', { name })).toHaveValue(shown[i]);
      expect(await text()).toBe(before);
    });
  });
}
