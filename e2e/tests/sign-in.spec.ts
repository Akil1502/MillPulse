import { expect, test } from '@playwright/test';

test('a page asked for while signed out opens after signing in', async ({ page }) => {
  await page.goto('/maintenance');
  await expect(page).toHaveURL(/\/sign-in\?returnUrl=%2Fmaintenance/);

  await page.getByRole('button', { name: /Murugan/ }).click();

  await expect(page).toHaveURL(/\/maintenance$/);
  await expect(page.getByRole('heading', { name: 'Work orders' })).toBeVisible();
});

test('a wrong password is refused without saying whether the account exists', async ({ page }) => {
  await page.goto('/sign-in');
  await page.getByLabel('Username').fill('nobody-by-this-name');
  await page.getByLabel('Password').fill('not-the-password');
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();

  await expect(page.getByRole('alert')).toContainText('Wrong username or password');
  await expect(page).toHaveURL(/\/sign-in/);
});

test('the sign-in page speaks Tamil too', async ({ page }) => {
  await page.goto('/sign-in');

  await page.getByRole('button', { name: 'தமிழ்' }).click();

  await expect(page.getByRole('heading', { level: 1 })).toHaveText('உள்நுழையுங்கள்');
  await expect(page.getByLabel('கடவுச்சொல்')).toBeVisible();
});

test('signing out ends the session', async ({ page }) => {
  await page.goto('/sign-in');
  await page.getByRole('button', { name: /Senthil/ }).click();
  await expect(page.getByRole('button', { name: 'Sign out' })).toBeVisible();

  await page.getByRole('button', { name: 'Sign out' }).click();

  await expect(page).toHaveURL(/\/sign-in/);
  expect((await page.request.get('/api/auth/me')).status()).toBe(401);
});

test('the page comes with headers that stop framing and outside scripts', async ({ request }) => {
  const response = await request.get('/');
  const headers = response.headers();

  expect(response.ok()).toBe(true);
  expect(headers['content-security-policy']).toContain("script-src 'self'");
  expect(headers['content-security-policy']).toContain("frame-ancestors 'none'");
  expect(headers['x-frame-options']).toBe('DENY');
  expect(headers['x-content-type-options']).toBe('nosniff');
});
