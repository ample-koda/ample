import { expect, Page, test } from '@playwright/test';
import { freshServer, launchUrl } from '../../web/tests/support';

// Typing into the Remix editor key by key at the pace of a person (a key every 5 ms is already faster than anybody types): every character lands where the caret
// was, also while the language server answers and the page draws. Not at "no pause": there CodeMirror 6 itself (stock, no AMPLE code; proved on a bare editor,
// 6 of 100 lines wrong) reads the page's text between two keys that arrive less than 2 ms apart, so the tests that only need a text in use insertText (#3330).
freshServer({ env: { AMPLE_LITE_BUILDS_PER_MINUTE: '500', AMPLE_LITE_BUILDS_PER_HOUR: '5000' } });

const liteUrl = () => launchUrl().replace('/#token=', '/remix/#token=');
async function openDemo(page: Page) {
  await page.goto(liteUrl());
  await page.waitForSelector('html[data-lite-ready="true"]');
  await page.evaluate(() => new Promise<void>((resolve) => { const r = indexedDB.deleteDatabase('ample-remix'); r.onsuccess = r.onerror = r.onblocked = () => resolve(); }));
  await page.reload();
  await page.waitForSelector('html[data-lite-ready="true"]');
  await page.click('#lite-demos-btn');
  await page.locator('#lite-demo-list li[data-demo="hello-melody"] button').click();
  await expect(page.locator('#lite-demo-dialog')).toBeHidden();
  await expect(page.locator('#lite-filename')).not.toHaveText('');
}
const editorText = (page: Page) => page.locator('#lite-editor .cm-content').innerText();

for (const delay of [5, 20]) {
  test(`typing key by key with a ${delay} ms pause puts every character in place`, async ({ page }) => {
    await openDemo(page);
    const bad: string[] = [];
    for (let i = 0; i < 30; i++) {
      await page.locator('#lite-editor .cm-content').click();
      await page.keyboard.press('Control+End');
      const before = await editorText(page);
      const word = `# my change ${i}`;
      await page.keyboard.type(`\n${word}`, { delay });
      await page.waitForTimeout(50);   // lets the 160 ms watch of the editor, the language server and the redraws come in between the lines
      const after = await editorText(page);
      if (after !== `${before}\n${word}`) bad.push(`${i}: ${JSON.stringify(after.slice(before.length))}`);
    }
    expect(bad).toEqual([]);
  });
}

test('a text that goes in at once (insertText) is exactly where the caret was', async ({ page }) => {
  await openDemo(page);
  for (let i = 0; i < 30; i++) {
    await page.locator('#lite-editor .cm-content').click();
    await page.keyboard.press('Control+End');
    const before = await editorText(page);
    await page.keyboard.insertText(`\n# my change ${i}`);
    const flat = (t: string) => t.replace(/\n+/g, '\n').trimEnd();   // innerText of an empty last line is not the same before and after the text came in
    expect(flat(await editorText(page))).toBe(`${flat(before)}\n# my change ${i}`);
  }
});
