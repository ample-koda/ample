import { test, expect, Page } from '@playwright/test';
import { freshServerPerTest, openApp, srcText, setSrc } from '../../web/tests/support';

// Text that was thrown away does not come back, whatever was still on its way at that moment. Each case holds one request back, so that it happens every time and not once in a while:
// the page is left between the choice of the person and the answer of the server, or an older write lands after it.
freshServerPerTest();

const TYPED = 'typed by the test';
const NL = String.fromCharCode(10);

/** Holds the requests of one kind back until `go`. `sent`: the server has it already, only its answer waits. */
async function hold(page: Page, method: string, path: string, { sent = false } = {}) {
  let go: () => void = () => {}, seen: () => void = () => {}, on = true;
  const released = new Promise<void>((r) => { go = () => { on = false; r(); }; }), arrived = new Promise<void>((r) => { seen = r; });
  await page.route((url) => url.pathname === path, async (route) => {
    if (!on || route.request().method() !== method) { await route.fallback(); return; }
    const answer = sent ? await route.fetch() : null;
    seen();
    await released;
    // the page may be gone by now
    await (answer ? route.fulfill({ response: answer }) : route.continue()).catch(() => {});
  });
  return { arrived, go: () => go() };
}

async function type(page: Page, more = `# ${TYPED}`) {
  await page.click('#vs-source');
  await expect.poll(() => srcText(page)).toMatch(/composition/);
  await setSrc(page, `${await srcText(page)}${NL}${more}${NL}`);
}

const applied = (page: Page) => expect.poll(() => page.evaluate(async () => (await import('/app/store.js' as string)).S.doc.text)).toContain(TYPED);

const stored = (page: Page) => page.evaluate((typed) => Object.entries(localStorage)
  .filter(([key, value]) => /^ample\.(work|source-draft):/.test(key) && JSON.parse(String(value)).text.includes(typed)).map(([key]) => key), TYPED);

async function comesBackClean(page: Page) {
  await page.reload();
  await page.click('#vs-source');
  await expect.poll(() => srcText(page)).toMatch(/composition/);
  await page.waitForTimeout(700);   // a copy that is put back is there by now
  expect(await srcText(page)).not.toContain(TYPED);
  expect(await page.evaluate(async () => (await (await import('/app/api.js' as string)).api.get('/api/doc?path=song.amplet')).text)).not.toContain(TYPED);
  expect(await stored(page)).toEqual([]);
}

const revert = async (page: Page) => {
  await page.click('#se-revert');
  await page.locator('#dlg button:has-text("Revert")').click();
};

for (const [name, method, path, sent] of [
  ['the server has not heard of it', 'POST', '/api/doc/revert', false],
  ['the answer of the server is on its way', 'POST', '/api/doc/revert', true],
  ['the song is being read again', 'GET', '/api/doc', false],
] as const) {
  test(`the page is left after Revert while ${name}`, async ({ page }) => {
    await openApp(page, { reset: false });
    await type(page);
    await applied(page);
    const held = await hold(page, method, path, { sent });
    await revert(page);
    await held.arrived;
    const reload = comesBackClean(page);
    held.go();
    await reload;
  });
}

test('Revert while the typed text is on its way to the server: the text does not land after it', async ({ page }) => {
  await openApp(page, { reset: false });
  await page.click('#vs-source');
  const held = await hold(page, 'PUT', '/api/doc');
  await type(page);
  await held.arrived;
  await revert(page);
  await page.waitForTimeout(500);
  held.go();
  await expect(page.locator('#toast')).toContainText('Reverted');
  await expect.poll(() => srcText(page)).not.toContain(TYPED);
  await page.waitForTimeout(2500);   // the text goes to the server by itself 0.5 and 1.5 s after typing
  expect(await srcText(page)).not.toContain(TYPED);
  await comesBackClean(page);
});

test('Revert in the row of tabs also takes text that was typed and not applied out of the editor', async ({ page }) => {
  await openApp(page, { reset: false });
  await type(page, `drums {{ # ${TYPED}`);
  await page.waitForTimeout(700);
  await page.locator('.tab').first().click({ button: 'right' });
  await page.locator('#menu .menu-item-with-icon').filter({ hasText: /^Revert…$/ }).evaluate((el) => (el as HTMLElement).click());
  await expect.poll(() => srcText(page)).not.toContain(TYPED);
  await page.waitForTimeout(2000);
  expect(await srcText(page)).not.toContain(TYPED);
  await comesBackClean(page);
});

// The song is read again when the server says it changed, and that can be before the answer to the Revert is in. The editor had followed the
// song by then, and the answer put its own copy of the applied text back: the editor showed text that the song and the file no longer had.
for (const [name, open] of [
  ['the save menu', async (page: Page) => { await page.locator('#se .savectl .savemore').click(); await page.locator('#menu div', { hasText: /^Revert changes$/ }).last().click(); }],
  ['the row of tabs', async (page: Page) => {
    await page.locator('.tab').first().click({ button: 'right' });
    await page.locator('#menu .menu-item-with-icon').filter({ hasText: /^Revert…$/ }).evaluate((el) => (el as HTMLElement).click());
  }],
] as const) {
  test(`Revert in ${name} of text that was applied: the editor shows the saved text when the song is read before the answer is in`, async ({ page }) => {
    await openApp(page, { reset: false });
    await type(page);
    await page.locator('#se-apply').click();
    await applied(page);
    const held = await hold(page, 'POST', '/api/doc/revert', { sent: true });
    await open(page);
    const confirm = page.locator('#dlg-btns button', { hasText: /^Revert$/ });
    if (await confirm.isVisible().catch(() => false)) await confirm.click();
    await held.arrived;
    // the server has reverted; the page hears of it and reads the song again, before the answer
    await page.evaluate(async () => (await import('/app/store.js' as string)).reloadDoc());
    held.go();
    await expect.poll(() => page.evaluate(async () => (await import('/app/store.js' as string)).S.doc.text)).not.toContain(TYPED);
    await page.waitForTimeout(1500);   // what is put back is there by now
    expect(await srcText(page)).not.toContain(TYPED);
    await expect(page.locator('#se .savectl .savedot')).toHaveText('');
    await comesBackClean(page);
  });
}

test('Revert when the song cannot be read again at once: the editor takes the saved text as soon as it can be read', async ({ page }) => {
  await openApp(page, { reset: false });
  await type(page);
  await page.locator('#se-apply').click();
  await applied(page);
  let refused = 0, on = false;
  await page.route((url) => url.pathname === '/api/doc', async (route) => {
    if (!on || route.request().method() !== 'GET' || refused >= 2) { await route.fallback(); return; }
    refused++;
    await route.fulfill({ status: 500, json: { detail: 'not now' } });
  });
  on = true;
  await page.locator('#se .savectl .savemore').click();
  await page.locator('#menu div', { hasText: /^Revert changes$/ }).last().click();
  const confirm = page.locator('#dlg-btns button', { hasText: /^Revert$/ });
  if (await confirm.isVisible().catch(() => false)) await confirm.click();
  await expect.poll(() => refused).toBeGreaterThan(0);
  await expect.poll(() => srcText(page), { timeout: 15000 }).not.toContain(TYPED);
  await page.waitForTimeout(1500);   // what is put back is there by now
  expect(await srcText(page)).not.toContain(TYPED);
  await comesBackClean(page);
});

for (const how of ['by itself', 'with Ctrl+Enter']) {
  test(`text that went into the song ${how} and was undone is not back after a reload`, async ({ page }) => {
    await openApp(page, { reset: false });
    await type(page);
    await page.waitForTimeout(400);   // the draft of this browser is there before the song has the text
    if (how !== 'by itself') {
      await page.locator('#se-ta').evaluate((ta) => ta.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', ctrlKey: true, bubbles: true })));
      await expect(page.locator('#toast')).toContainText('Applied');
    }
    await applied(page);
    await page.waitForTimeout(600);
    await page.evaluate(async () => { await (await import('/app/store.js' as string)).undo(); });
    await expect.poll(() => srcText(page)).not.toContain(TYPED);
    await comesBackClean(page);
  });
}

for (const kind of ['work', 'source-draft']) test(`the server was started again: what it had and lost comes back from ${kind}`, async ({ page }) => {
  await openApp(page, { reset: false });
  await type(page);
  await applied(page);
  await expect.poll(async () => (await stored(page)).some((key) => key.startsWith(`ample.${kind}:`))).toBe(true);
  await page.waitForTimeout(600);
  // what a server that was started again looks like to the page: the saved text, and another opening
  await page.evaluate((prefix) => {
    const key = Object.keys(localStorage).find((k) => k.startsWith(prefix))!;
    sessionStorage.setItem('kept', JSON.stringify([key, { ...JSON.parse(localStorage.getItem(key)!), applied: 'before', opening: 'before' }]));
  }, `ample.${kind}:`);
  await page.evaluate(async () => { await (await import('/app/api.js' as string)).api.post('/api/doc/revert', { path: 'song.amplet' }); });
  await page.addInitScript(() => {
    const kept = sessionStorage.getItem('kept');
    if (!kept) return;
    const [key, record] = JSON.parse(kept);
    for (const k of Object.keys(localStorage)) if (/^ample\.(work|source-draft):/.test(k)) localStorage.removeItem(k);
    localStorage.setItem(key, JSON.stringify(record));
    sessionStorage.removeItem('kept');
  });
  await page.reload();
  await page.click('#vs-source');
  await expect.poll(() => srcText(page)).toContain(TYPED);
});

test('the page is left while an Undo is on its way: what was undone does not come back', async ({ page }) => {
  await openApp(page, { reset: false });
  await type(page);
  await applied(page);
  await page.waitForTimeout(600);
  const held = await hold(page, 'PUT', '/api/doc', { sent: true });
  page.evaluate(async () => { (await import('/app/store.js' as string)).undo(); }).catch(() => {});
  await held.arrived;
  const reload = comesBackClean(page);
  held.go();
  await reload;
});

test('a Revert that the server refuses keeps the typed text and its copy', async ({ page }) => {
  await openApp(page, { reset: false });
  await type(page);
  await applied(page);
  await page.route('**/api/doc/revert', (route) => route.fulfill({ status: 500, json: { detail: 'no' } }));
  await revert(page);
  await expect(page.locator('#toast')).toContainText('no');
  expect(await srcText(page)).toContain(TYPED);
  await expect.poll(async () => (await stored(page)).length).toBeGreaterThan(0);
});
