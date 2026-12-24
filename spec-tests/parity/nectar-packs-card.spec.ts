import { test, expect, type Page } from '@playwright/test';
import { api, freshServer, openApp } from '../../web/tests/support';

// The card of a sound pack that is not on this computer (issue 60). Which packs a song misses comes from the real server; only the download is played by the test, because a
// test never fetches a pack from the internet.
freshServer();

const PACK = 'no-such-pack-in-the-world';
const drums = (name: string, kit: string) => `drums ${name} at 1 for 1 {\n  kit ${kit}\n  pattern kick:x...x...x...x...\n}\n`;
const HEAD = 'composition "Packs" { ample 4  tempo 120  master-seed 1 }\n';
const missing = `${HEAD}${drums('loud', `pack:free/${PACK}/kit`)}${drums('here', 'ample-circuit')}`
  + 'mixer console {\n  inputs 2\n  gains "0 0"\n  from loud.audio -> audio1\n  from here.audio -> audio2\n}\nmaster out {\n  from console.audio -> audio\n}\n';

async function openSong(page: Page, text: string) {
  await openApp(page, { reset: true });
  const doc = await api('/api/doc?path=song.amplet');
  await api('/api/doc', { method: 'PUT', body: { path: 'song.amplet', text, baseVersion: doc.version } });
  await page.reload();
  await page.waitForSelector('body[data-ready="1"]');
}
const songText = async () => (await api('/api/doc?path=song.amplet')).text;
const offer = (page: Page) => page.evaluate(async () => {
  const played: string[] = [];
  Object.assign(window, { playedInTest: played });
  const { offerPacks } = await import('/app/packs-card.js');
  return offerPacks({ again: async () => { played.push('again'); }, play: async (take: string) => { played.push(take); }, force: true });
});
const played = (page: Page) => page.evaluate(() => (window as unknown as { playedInTest: string[] }).playedInTest);

test('the label at the top opens the card, which names the block and the pack and offers no download of a pack AMPLE does not know', async ({ page }) => {
  await openSong(page, missing);
  await page.locator('#btn-build').click();
  await expect(page.locator('#b-failed')).toHaveText('1 pack missing', { timeout: 60000 });
  await page.locator('#b-failed').click();
  const card = page.locator('#packs-card');
  await expect(card).toContainText('This song needs one sound pack');
  await expect(card).toContainText(`The block loud plays ${PACK}`);
  await expect(card).toContainText('not on AMPLE’s own list');
  await expect(page.locator('#packs-get')).toBeHidden();
  await page.locator('#packs-later').click();
  await expect(card).toHaveCount(0);
});

test('Play without builds the rest, plays it and changes no character of the song', async ({ page }) => {
  await openSong(page, missing);
  expect(await offer(page)).toBe(true);
  await page.locator('#packs-without').click();
  await expect(page.locator('#packs-step')).toContainText('Playing without loud', { timeout: 60000 });
  expect((await played(page)).length).toBe(1);
  expect(await songText()).toBe(missing);
});

test('a pack of the own list is fetched with its progress, a failure can be tried again, and then the song builds', async ({ page }) => {
  await openSong(page, missing);
  let asked = 0, polls = 0;
  const wanted: string[] = [];
  await page.route('**/api/packs/missing*', (route) => route.fulfill({ json: { packs: [{ id: 'known-pack', title: 'Known drums', bytes: 52428800, known: true, blocks: ['loud'] }] } }));
  await page.route('**/api/packs/install', async (route) => {
    if (route.request().method() === 'POST') {
      asked++; polls = 0;
      wanted.push(route.request().postDataJSON().pack);
      await route.fulfill({ json: { pack: 'known-pack', state: 'running', step: 'Downloading', percent: 10 } });
      return;
    }
    polls++;
    const end = asked === 1 ? { state: 'failed', step: 'No connection. Try again.', percent: null } : { state: 'ready', step: 'The sound pack is installed.', percent: 100 };
    await route.fulfill({ json: { pack: 'known-pack', ...(polls < 2 ? { state: 'running', step: 'Downloading', percent: 60 } : end) } });
  });
  expect(await offer(page)).toBe(true);
  await expect(page.locator('#packs-card')).toContainText('Known drums (50 MB)');
  await page.locator('#packs-get').click();
  await expect(page.locator('#packs-step')).toContainText('Downloading');
  await expect(page.locator('#packs-step')).toHaveText('No connection. Try again.');
  await expect(page.locator('#packs-get')).toHaveText('Try again');
  expect(await played(page)).toEqual([]);
  await page.locator('#packs-get').click();
  await expect(page.locator('#packs-card')).toHaveCount(0);
  expect(await played(page)).toEqual(['again']);
  expect(wanted).toEqual(['known-pack', 'known-pack']);   // a name, never an address
  expect(await songText()).toBe(missing);
});

test('a song that has every sound gets no card', async ({ page }) => {
  await openApp(page, { reset: true });
  await openSong(page, `${HEAD}${drums('here', 'ample-circuit')}master out {\n  from here.audio -> audio\n}\n`);
  expect(await offer(page)).toBe(false);
  await expect(page.locator('#packs-card')).toHaveCount(0);
});
