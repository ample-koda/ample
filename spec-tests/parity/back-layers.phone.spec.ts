import { expect, test, type Page } from '@playwright/test';
import { freshServer, openApp } from '../../web/tests/support';

// Every window that is no <dialog> is one step of Back on a phone, and Esc closes it too: Back takes that one away and nothing else, and the Studio stays.
freshServer();
test.beforeEach(async ({ page }) => { await openApp(page, { reset: false }); });

const run = (page: Page, code: string) => page.evaluate(`(async () => { ${code} })()`);
const drawer = (page: Page) => page.locator('#work.dr-L #left');

const view = { active: true, busy: false, image: '', width: 100, height: 100, title: 'Sign in' };
const LAYERS: { name: string; layer: string; open: (page: Page) => Promise<unknown> }[] = [
  { name: 'the channel rack', layer: '#rack-window', open: (p) => run(p, "(await import('/app/rack.js')).toggleRackWindow()") },
  { name: 'the list of all effects', layer: '#fxpick', open: (p) => run(p, "(await import('/app/effect-picker.js')).openEffectPicker(20, 80, { choose() {} })") },
  { name: 'the card of a missing sound pack', layer: '#packs-card', open: async (p) => {
    await p.route('**/api/packs/missing*', (route) => route.fulfill({ json: { packs: [{ id: 'free/x/kit', title: 'A kit', known: true, blocks: ['drums'] }] } }));
    await run(p, "await (await import('/app/packs-card.js')).offerPacks({ again() {}, play() {}, force: true })");
  } },
  { name: 'the browser of the assistant', layer: '#browser-view', open: async (p) => {
    await p.route('**/api/ai/browser/view', (route) => route.fulfill({ json: view }));
    await run(p, "(await import('/app/browser-view.js')).watchBrowserView()");
  } },
  { name: 'the first question', layer: '#fr', open: (p) => run(p, "(await import('/app/first-run.js')).askWorkflow()") },
  { name: 'the player of a port', layer: '.port-preview', open: (p) => run(p,
    "(await import('/app/port-preview.js')).openPortPreview(document.querySelector('#cv'), { block: 'chords', role: 'notes', type: 'notes', title: 'chords', dir: 'out' })") },
  { name: 'the sound of a channel', layer: '.sqsound', open: (p) => run(p, "(await import('/app/sound-box.js')).openSoundBox('kick', document.querySelector('#cv'), [])") },
];

for (const { name, layer, open } of LAYERS) {
  test(`Back closes ${name} and nothing under it, and so does Esc`, async ({ page }) => {
    const at = page.url();
    await page.locator('#lip-left').tap();
    await expect(drawer(page)).toBeVisible();
    await open(page);
    await expect(page.locator(layer)).toBeVisible();
    await page.goBack();
    await expect(page.locator(layer)).toBeHidden();
    await expect(drawer(page)).toBeVisible();
    expect(page.url()).toBe(at);
    if (layer !== '#browser-view') {   // that one stays hidden for a minute once it was closed
      await open(page);
      await expect(page.locator(layer)).toBeVisible();
      await page.locator(layer).locator('input, button:enabled').first().press('Escape');   // from inside, where the focus is
      await expect(page.locator(layer)).toBeHidden();
      await expect(drawer(page)).toBeVisible();
    }
  });
}

test('Back closes the sound of the keyboard and leaves the keyboard', async ({ page }) => {
  await run(page, "(await import('/app/keys-dock.js')).openKeysDock()");
  await page.locator('.keys-sound').click();
  await expect(page.locator('.keys-sound-pop')).toBeVisible();
  await page.goBack();
  await expect(page.locator('.keys-sound-pop')).toHaveCount(0);
  await expect(page.locator('#keys-dock')).toBeVisible();
});

test('Back closes the advanced settings of a conversation and leaves the conversation', async ({ page }) => {
  const task = { id: 'mock2', status: 'ready', identity: 'Codex', modeLabel: 'Auto', prompt: 'x', thought: '', queueAhead: 0, canMessage: true, approvals: [], changes: [], checks: [],
    logSeq: 1, log: [{ seq: 1, kind: 'info', text: 'hello' }], model: null, effort: null, compacting: false, compactions: 0, context: { used: 0, window: 0, percent: null },
    build: { status: 'none', message: '', version: 0, progress: { done: 0, running: [] } }, clips: [] };
  await page.route('**/api/ai/models', (route) => route.fulfill({ json: { default: 'm', models: [], usage: {} } }));
  await page.route(/\/api\/ai\/tasks\/mock2(\?.*)?$/, (route) => route.fulfill({ json: task }));
  await run(page, "(await import('/app/ai.js')).openAiTask('mock2')");
  await page.locator('#ai-advanced').click();
  await expect(page.locator('#ai-advanced-panel')).toBeVisible();
  await page.goBack();
  await expect(page.locator('#ai-advanced-panel')).toBeHidden();
  await expect(page.locator('#ai-advanced')).toBeVisible();
});
