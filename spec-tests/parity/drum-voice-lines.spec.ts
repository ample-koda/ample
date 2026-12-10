import { test, expect } from '@playwright/test';
import { freshServer, node, openApp } from '../../web/tests/support';

// Issue 1838: the step editor shows what each voice line makes when the lines are evaluated together, as the build does: a line may follow the voice of another line.
freshServer({
  song: 'composition "lines" { ample 1  tempo 100  master-seed 3 }\ndrums kit at 1 for 2 {\n  pattern kick:x...x...x...x...\n'
    + '  hat = every(1/8)\n  ghost = hat | shift(1/16)\n}\n',
});

test('a voice line that follows another line shows the grid the build plays', async ({ page }) => {
  await openApp(page, { reset: false });
  await node(page, 'kit').locator('.nh .t').click();
  const lines = page.locator('.seqlines p');
  await expect(lines).toHaveCount(2);
  await expect(lines.nth(0)).toHaveText('hat = every(1/8)  →  x.x.x.x.x.x.x.x. (generated)');
  await expect(lines.nth(1)).toHaveText('ghost = hat | shift(1/16)  →  .x.x.x.x.x.x.x.x (generated)');
  await expect(page.locator('.seqlines .seqerr')).toHaveCount(0);
});
