import { test, expect } from '@playwright/test';
import { api, freshServer, openApp } from '../../web/tests/support';

// The analysis and the Doctor on a phone: opened from the More menu, nothing wider than the screen, buttons large enough to touch.
const SONG = `composition "demo" { ample 3 tempo 120 master-seed 1 }

midi-clip clip at 1 for 2 {
  chords Am F
}

synth lead at 1 for 2 {
  from clip.notes -> notes
}

import-audio gone {
  file "audio/a-very-long-name-that-does-not-fit-on-one-line-of-a-phone-at-all-and-goes-on.wav"
}

master master {
  from lead.audio -> audio
}
`;
freshServer({ song: SONG });

for (const [item, name] of [['Analyse the sound…', 'analysis'], ['Doctor…', 'doctor']]) {
  test(`${name} opens from the menu and fits 390 px`, async ({ page }) => {
    const text = name === 'analysis' ? SONG.replace(/import-audio gone \{[^}]*\}\n\n/, '') : SONG;
    const now = await api('/api/doc?path=song.amplet');
    await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', text, baseVersion: now.version } });
    if (name === 'analysis') await api('/api/build', { method: 'POST', body: { path: 'song.amplet' } });
    await openApp(page, { reset: false });
    await page.evaluate((text) => {
      const found = [...document.querySelectorAll<HTMLElement>('.mobile-menu [role="menuitem"], #mobile-menu [role="menuitem"], [role="menuitem"]')].filter((e) => e.textContent!.trim() === text);
      found.at(-1)!.click();
    }, item);
    const dialog = page.locator(`dialog.${name}`);
    await expect(dialog).toHaveJSProperty('open', true);
    if (name === 'analysis') {
      await dialog.getByRole('button', { name: 'Analyse', exact: true }).tap();
      await expect(dialog.locator('.analysis-status')).toHaveText('Done.', { timeout: 30000 });
    } else await expect(dialog.locator('.doctor-items li').first()).toBeVisible({ timeout: 15000 });
    const wide = await dialog.evaluate((d) => ({ dialog: d.scrollWidth - d.clientWidth, right: d.getBoundingClientRect().right, left: d.getBoundingClientRect().left }));
    expect(wide.dialog, 'nothing in the dialog is wider than the dialog').toBeLessThanOrEqual(1);
    expect(wide.left).toBeGreaterThanOrEqual(0);
    expect(wide.right).toBeLessThanOrEqual(390.5);
    for (const button of await dialog.getByRole('button').all()) {
      if (await button.isVisible()) expect((await button.boundingBox())!.height, await button.textContent() ?? '').toBeGreaterThanOrEqual(40);
    }
    if (process.env.AMPLE_LOOK) await page.screenshot({ path: `${process.env.AMPLE_LOOK}/${name}-phone.png` });
  });
}
