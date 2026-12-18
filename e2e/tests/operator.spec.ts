import { expect, test } from '@playwright/test';
import { signInAs } from './demo';

test('on a phone, an operator opens the stop-reasons page in Tamil', async ({ page }) => {
  await signInAs(page, 'Kavitha', '/operator');

  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Stop reasons');
  await page.getByRole('button', { name: 'தமிழ்' }).click();

  await expect(page.getByRole('heading', { level: 1 })).toHaveText('நிறுத்தக் காரணங்கள்');
  await expect(page.getByText('Kavitha', { exact: false })).toBeVisible();
});
