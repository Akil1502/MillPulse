import { Page, expect } from '@playwright/test';

/** The demo accounts the server seeds when Auth:Demo is on. */
export type DemoPerson = 'Kavitha' | 'Murugan' | 'Senthil' | 'Lakshmi';

/** Signs in with a demo account's button, from the sign-in page or from wherever the app sent us. */
export async function signInAs(page: Page, person: DemoPerson, path = '/'): Promise<void> {
  await page.goto(path);
  await expect(page).toHaveURL(/\/sign-in/);
  await page.getByRole('button', { name: new RegExp(person) }).click();
  await expect(page).not.toHaveURL(/\/sign-in/);
}
