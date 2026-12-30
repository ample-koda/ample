import { expect, test } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

// The theme is in Options and in Settings (B3): both say the same, and a choice works at once.
freshServer();

test('Settings shows the theme, changes it at once and follows the Options menu', async ({ page }) => {
  await openApp(page, { reset: false });
  await page.getByRole('menuitem', { name: 'Options' }).click();
  await page.getByRole('menuitem', { name: /Settings/ }).click();
  const theme = page.locator('#wf-theme');
  await expect(theme).toHaveValue('metal');
  await expect(theme.locator('option')).toHaveText(['AMPLE Metal', 'AMPLE Neon', 'AMPLE Dark', 'Light', 'High contrast', 'Follow the system']);
  await theme.focus();
  await theme.selectOption('neon');
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'neon');
  await expect(theme).toBeFocused();
  await page.evaluate(async () => (await import('/app/ui.js' as string)).setTheme('dark'));
  await expect(theme).toHaveValue('dark');
  await page.locator('#workflow-settings').getByRole('button', { name: 'Close' }).click();
  await expect(page.locator('#workflow-settings')).toHaveCount(0);
});
