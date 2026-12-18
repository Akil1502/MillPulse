import { expect, test } from '@playwright/test';
import { signInAs } from './demo';

test('the floor is live: readings travel from the simulator through MQTT and the hub to the page', async ({ page }) => {
  const errors: string[] = [];
  page.on('console', (message) => message.type() === 'error' && errors.push(message.text()));

  await signInAs(page, 'Senthil');

  await expect(page.locator('p.status[role="status"]')).toHaveText(/Live/, { timeout: 20_000 });
  // Machines show as offline until their first reading arrives; the simulator sends one a second.
  const tiles = page.locator('mp-machine-tile button');
  await expect(async () => {
    const all = await tiles.count();
    const offline = await page.locator('mp-machine-tile button[data-state="offline"]').count();
    expect(all).toBeGreaterThan(100);
    expect(offline).toBeLessThan(all / 2);
  }).toPass({ timeout: 30_000 });
  // The content security policy allows everything the app does: no refused scripts, styles or connections.
  expect(errors.filter((e) => /Content Security Policy|Refused to/i.test(e))).toEqual([]);
});

test('an operator sees only what an operator may do', async ({ page }) => {
  await signInAs(page, 'Kavitha');

  await expect(page.getByRole('navigation', { name: 'Main' })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Users' })).toHaveCount(0);
  await expect(page.getByRole('link', { name: 'Audit log' })).toHaveCount(0);
  await expect(page.locator('mp-demo-controls')).toHaveCount(0);
});

test('a manager manages accounts', async ({ page }) => {
  await signInAs(page, 'Lakshmi');

  await page.getByRole('link', { name: 'Users' }).click();

  await expect(page.getByRole('heading', { name: 'Users', level: 1 })).toBeVisible();
  await expect(page.getByRole('row').filter({ hasText: 'Kavitha' })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Create account' })).toBeVisible();
});
