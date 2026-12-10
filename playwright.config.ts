import { defineConfig } from '@playwright/test';

// Slow machine: AMPLE_PW_SLOW=1 raises the test timeout to 180 s; PLAYWRIGHT_TIMEOUT_MS=<ms> sets it exactly. Default 45 s.
const testTimeout = Number(process.env.PLAYWRIGHT_TIMEOUT_MS) || (process.env.AMPLE_PW_SLOW === '1' ? 180000 : 45000);

export default defineConfig({
  testDir: 'spec-tests/parity',
  testMatch: '*.spec.ts',
  globalSetup: './web/tests/global-setup.ts',
  workers: 1,
  timeout: testTimeout,
  expect: { timeout: 10000 },
  reporter: [['list']],
  use: { viewport: { width: 1400, height: 900 }, trace: 'off' },
  projects: [
    { name: 'chromium', testIgnore: '**/*.phone.spec.ts', grepInvert: /@slow/, use: { browserName: 'chromium' } },
    { name: 'slow', testIgnore: '**/*.phone.spec.ts', grep: /@slow/, use: { browserName: 'chromium' } },
    // phone viewport with touch (mobile-ui plan): npx playwright test --project=phone
    { name: 'phone', testMatch: '*.phone.spec.ts', use: { browserName: 'chromium', viewport: { width: 390, height: 844 }, hasTouch: true, isMobile: true, deviceScaleFactor: 2 } },
  ],
});
