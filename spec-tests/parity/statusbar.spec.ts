import { test, expect } from '@playwright/test';
import { openApp } from '../../web/tests/support';

// The places of Serendipity: the top bar says which project and whether the server is there, the panels have titles and the status line says what happened.
test.beforeEach(async ({ page }) => { await openApp(page); });

test('the status line says saved or not, the branch and the sound output, and keeps the last message', async ({ page }) => {
  await expect(page.locator('#sb-saved')).toHaveText('Saved');
  await expect(page.locator('#sb-branch')).toHaveText(/^Branch: \S+/);
  await expect(page.locator('#sb-audio')).not.toBeEmpty();
  await page.evaluate(() => import('/app/ui.js').then((m) => m.toast('<b>a message</b>')));
  await expect(page.locator('#sb-message')).toHaveAttribute('data-text', '<b>a message</b>');
  await page.evaluate(() => import('/app/store.js').then((s) => s.applyText(`${s.S.doc.text}\n# changed\n`)));
  await expect(page.locator('#sb-saved')).toHaveText('Unsaved changes');
});

test('the top bar has the search field, the connection and the project', async ({ page }) => {
  await expect(page.locator('#h-conn')).toHaveText('Connected');
  await expect(page.locator('#h-project')).not.toBeEmpty();
  await page.locator('#h-search').click();
  await expect(page.getByRole('textbox', { name: 'Command palette' })).toBeFocused();
});

test('the Error List shows the problems of the song and can leave a kind out', async ({ page }) => {
  await page.locator('#btabs [data-t="errors"]').click();
  await expect(page.locator('#bottom-title .panel-name')).toHaveText('Error List');
  await page.evaluate(() => import('/app/store.js').then((s) => s.applyText('composition "x" { ample 1 }\nnothing-like-this y {\n}\n')));
  const rows = page.locator('#b-errors tbody tr');
  await expect(rows.first()).toBeVisible();
  const errors = page.locator('#b-errors').getByRole('button', { name: /Errors$/ });
  await errors.click();
  await expect(errors).toHaveAttribute('aria-pressed', 'false');
  await expect(page.locator('#b-errors tbody tr.errl-error')).toHaveCount(0);
});

test('the panels have titles and the view tabs stand under the document', async ({ page }) => {
  await expect(page.locator('#left-title .panel-name')).toHaveText('Toolbox');
  await expect(page.locator('#right-title .panel-name')).toHaveText('Properties');
  const tabs = (await page.locator('#vswitch').boundingBox())!, area = (await page.locator('#canvaswrap').boundingBox())!;
  expect(Math.round(tabs.y + tabs.height)).toBe(Math.round(area.y + area.height));
});
