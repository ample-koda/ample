import { test, expect } from '@playwright/test';
import { addTemplateBlock, freshServer, openApp } from '../../web/tests/support';

// long names too: they are the ones that do not fit
freshServer();

// Far out a card is its name: every letter of it lies inside the card and inside the name's own box.
for (const k of [0.1, 0.2, 0.3, 0.4]) {
  test(`at ${k * 100}% the names are not cut`, async ({ page }) => {
    await openApp(page);
    for (const name of ['hook_sparse_variation', 'safety_limiter_2']) await addTemplateBlock(page, 'reverb', name);
    await expect(page.locator('#cv .node .nh .t').first()).toBeVisible();
    await page.evaluate(async (zoom) => {
      const S = (await import('/app/store.js' as string)).S;
      S.view = { ...S.view, k: zoom };
      (await import('/app/canvas.js' as string)).applyView();
    }, k);
    const cut = () => page.locator('#cv .node .nh .t').evaluateAll((names) => names.flatMap((t) => {
      const ink = document.createRange();
      ink.selectNodeContents(t);
      const card = t.closest('.node')!.getBoundingClientRect(), own = t.getBoundingClientRect(), r = ink.getBoundingClientRect();
      const inside = (box: DOMRect) => r.top >= box.top - 0.5 && r.bottom <= box.bottom + 0.5;
      return inside(card) && inside(own) ? [] : [`${t.textContent} ${r.top.toFixed(1)}-${r.bottom.toFixed(1)} card ${card.top.toFixed(1)}-${card.bottom.toFixed(1)}`
        + ` own ${own.top.toFixed(1)}-${own.bottom.toFixed(1)}`];
    }));
    await expect.poll(cut).toEqual([]);
    if (k >= 0.2 && k < 0.4) {
      // read again when the board was just drawn anew: a card that was taken away has no size (NaN)
      const size = () => page.locator('#cv .node .nh .t').first().evaluate((t) => parseFloat(getComputedStyle(t).fontSize));
      await expect.poll(async () => (await size()) * k, 'the name is as large on the screen as the other words').toBeGreaterThan(10.5);
    }
  });
}

test('far out a press on a card is a press on its name, not on a button that is not in sight', async ({ page }) => {
  await openApp(page);
  await page.evaluate(async () => {
    const S = (await import('/app/store.js' as string)).S;
    S.view = { ...S.view, k: 0.3 };
    (await import('/app/canvas.js' as string)).applyView();
  });
  const wrong = () => page.locator('#cv .node').evaluateAll((cards) => cards.flatMap((card) => {
    const r = card.getBoundingClientRect(), found: string[] = [];
    for (const x of [0.25, 0.5, 0.75]) {
      for (const y of [0.25, 0.5, 0.75]) {
        const top = document.elementFromPoint(r.left + r.width * x, r.top + r.height * y);
        if (top && card.contains(top) && !top.closest('.t')) found.push(`${(card as HTMLElement).dataset.id} ${top.className}`);
      }
    }
    return found;
  }));
  await expect(page.locator('#cv .node').first()).toBeVisible();
  await expect.poll(wrong).toEqual([]);
  // a press chooses the block, and a drag of the name moves it
  const card = page.locator('#cv .node').first(), before = (await card.boundingBox())!;
  await card.click();
  await expect(card).toHaveClass(/\bsel\b/);
  await page.mouse.move(before.x + before.width / 2, before.y + before.height / 2);
  await page.mouse.down();
  await page.mouse.move(before.x + before.width / 2 + 60, before.y + before.height / 2 + 40, { steps: 5 });
  await page.mouse.up();
  await expect.poll(async () => (await card.boundingBox())!.x).toBeGreaterThan(before.x + 30);
});
