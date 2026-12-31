import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { expect, test } from '@playwright/test';
import { freshServer, launchUrl } from '../../web/tests/support';

// What the Lite page loads only when it is asked for (the tracker window, its export window, the editor, the threads that read a module and make sound) is started here in a browser,
// on the server of the public Lite. The list is read from the source, so a window that is loaded late tomorrow is in it by itself. On 2026-12-31 the page opened as always and the tracker
// window did not: a module that it imports was not on the list of files that serve --lite-only gives. tracker-remix.spec.ts works in that window; lite-allowlist.test.mjs reads the list.
freshServer({ liteOnly: true });

type Late = { kind: 'module' | 'worker' | 'worklet'; url: string };
const WEB = fileURLToPath(new URL('../../web', import.meta.url));

function loadedLate(): Late[] {
  const seen = new Set<string>(), todo = ['/remix/lite.js'], late = new Map<string, Late>();
  while (todo.length) {
    const url = todo.pop()!;
    if (seen.has(url) || !/\.m?js$/.test(url)) continue;
    seen.add(url);
    const source = fs.readFileSync(path.join(WEB, url), 'utf8'), to = (text: string) => new URL(text, `http://x${url}`).pathname;
    for (const m of source.matchAll(/(?:from|import)\s*(\(?)\s*['"](\.{0,2}\/[^'"]+)['"]/g)) {
      todo.push(to(m[2]));
      if (m[1]) late.set(to(m[2]), { kind: 'module', url: to(m[2]) });
    }
    for (const m of source.matchAll(/(new Worker|addModule)\(\s*new URL\(\s*['"]([^'"]+)['"]/g)) {
      todo.push(to(m[2]));
      late.set(to(m[2]), { kind: m[1] === 'addModule' ? 'worklet' : 'worker', url: to(m[2]) });
    }
  }
  return [...late.values()].sort((a, b) => a.url.localeCompare(b.url));
}

test('everything that the Lite page loads late is there on the server of the public Lite', async ({ page }) => {
  const late = loadedLate(), refused: string[] = [];
  for (const url of ['/remix/lite-tracker.js', '/app/tracker/export.js', '/vendor/codemirror-ample.js', '/lib/tracker-host/parse-worker.js', '/lib/tracker-host/sound-worklet.mjs']) {
    expect(late.map((l) => l.url), 'the source is no longer read as it is written').toContain(url);
  }
  page.on('response', (r) => { if (r.status() >= 400 && !r.url().endsWith('/favicon.ico')) refused.push(`${r.status()} ${new URL(r.url()).pathname}`); });
  await page.goto(new URL('/remix/', launchUrl()).toString());
  await page.waitForSelector('html[data-lite-ready="true"]', { timeout: 45_000 });
  const wrong = await page.evaluate(async (list) => {
    const found: string[] = [];
    for (const { kind, url } of list) {
      try {
        if (kind === 'module') await import(url);
        else if (kind === 'worklet') await new OfflineAudioContext(1, 128, 44100).audioWorklet.addModule(url);
        else {
          // a module thread that lacks an import gives an error and no more; one that starts says nothing, so it is given a second
          const worker = new Worker(url, { type: 'module' });
          await new Promise<void>((done, fail) => { worker.onerror = (e) => fail(new Error(e.message || 'the thread does not start')); setTimeout(done, 1000); }).finally(() => worker.terminate());
        }
      } catch (error) { found.push(`${kind} ${url}: ${(error as Error).message}`); }
    }
    return found;
  }, late);
  expect([...wrong, ...refused]).toEqual([]);
});
