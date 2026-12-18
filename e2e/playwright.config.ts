import { defineConfig, devices } from '@playwright/test';

/**
 * End-to-end tests against a running MillPulse, through a real browser: by default the container images started
 * with `docker compose up` (http://localhost:8080). They sign in with the demo accounts, so the server needs
 * Auth:Demo on. Set BASE_URL to test another address, and PLAYWRIGHT_CHANNEL=msedge (or chrome) to use a browser
 * that is already installed instead of Playwright's own.
 */
export default defineConfig({
  testDir: './tests',
  // One floor and one set of demo accounts, shared by every test.
  fullyParallel: false,
  workers: 1,
  forbidOnly: !!process.env['CI'],
  retries: process.env['CI'] ? 1 : 0,
  timeout: 60_000,
  expect: { timeout: 10_000 },
  reporter: process.env['CI'] ? [['list'], ['html', { open: 'never' }]] : 'list',
  use: {
    baseURL: process.env['BASE_URL'] ?? 'http://localhost:8080',
    channel: process.env['PLAYWRIGHT_CHANNEL'] || undefined,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    // Each test starts from a clean browser; the service worker's cache would only blur that.
    serviceWorkers: 'block',
  },
  projects: [
    { name: 'desktop', use: { ...devices['Desktop Chrome'] }, testIgnore: /operator/ },
    { name: 'phone', use: { ...devices['Pixel 7'] }, testMatch: /operator/ },
  ],
});
