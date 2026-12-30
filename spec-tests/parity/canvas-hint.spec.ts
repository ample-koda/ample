import { test, expect } from '@playwright/test';
import { openApp } from '../../web/tests/support';

// The gestures at the foot of the board and the zoom buttons share that edge: neither may lie over the other, at any width of the window.
test('the help of the board and the zoom buttons never overlap', async ({ page }) => {
  await openApp(page);
  // a browser zoomed to 75 % gives a window of 1920 or 1707 wide
  for (const [width, height] of [[1920, 1200], [1440, 900], [1280, 900], [1024, 768], [820, 1180], [844, 390], [390, 844]]) {
    await page.setViewportSize({ width, height });
    if (width === 844) await page.locator('#vs-blocks').click({ force: true }).catch(() => {});
    const overlap = () => page.evaluate(() => {
      const hint = document.querySelector('#hint') as HTMLElement;
      hint.hidden = false;
      if (!hint.offsetParent) return 'the help is not shown';
      const a = hint.getBoundingClientRect(), b = document.querySelector('#zoomctl')!.getBoundingClientRect();
      const x = Math.min(a.right, b.right) - Math.max(a.left, b.left), y = Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top);
      return x > 0 && y > 0 ? `they overlap by ${Math.round(x)} by ${Math.round(y)}` : '';
    });
    await expect.poll(overlap, { message: `${width} by ${height}` }).toBe('');
  }
});
