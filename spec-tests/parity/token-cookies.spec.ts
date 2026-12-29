import { test, expect } from '@playwright/test';
import { launchUrl } from '../../web/tests/support';

// Every sign-in made a cookie with a new name and none expired: the Cookie header grew until nginx answered the language-server WebSocket (HTTP/1.1) with a 400.
// The page no longer keeps the token in a cookie (security finding 254): the old ones are all removed, and the server sets one HttpOnly key that expires.
test('a pile of old token cookies is cleaned when the page opens, the page sets none, the server sets one key that expires', async ({ page, context }) => {
  const url = new URL(launchUrl());
  const old = Array.from({ length: 30 }, (_, i) => ({ name: `ample-token-${50000 + i}-${String(i).padStart(16, '0')}`, value: 'x'.repeat(64), domain: url.hostname, path: '/' }));
  await context.addCookies(old);
  await page.goto(launchUrl());
  await page.waitForSelector('body[data-ready="1"]');
  const cookies = await context.cookies();
  expect(cookies.filter((c) => c.name.startsWith('ample-token-')), 'no cookie holds the token').toEqual([]);
  const keys = cookies.filter((c) => c.name.startsWith('ample-stream-'));
  expect(keys.map((c) => c.name)).toEqual([`ample-stream-${url.port}`]);
  expect(keys[0].httpOnly).toBe(true);
  expect(keys[0].expires).toBeGreaterThan(Date.now() / 1000 + 3 * 86400);   // it expires (a week)
});
