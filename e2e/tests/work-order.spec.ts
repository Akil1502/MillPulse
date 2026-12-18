import { expect, test } from '@playwright/test';
import { signInAs } from './demo';

test('a work order raised on the floor is done by maintenance and lands in the audit log', async ({ browser }) => {
  const run = Date.now();
  const title = `Check belt tension ${run}`;
  const notes = `Belt re-tensioned and checked (${run}).`;

  // Senthil, a shift supervisor, raises it from a machine on the live floor.
  const supervisorContext = await browser.newContext();
  const supervisor = await supervisorContext.newPage();
  await signInAs(supervisor, 'Senthil');
  await supervisor.locator('mp-machine-tile button').first().click();
  const drawer = supervisor.locator('aside.drawer');
  await drawer.getByRole('textbox', { name: 'Raise a work order' }).fill(title);
  await drawer.getByRole('button', { name: 'Raise' }).click();
  await expect(drawer.getByRole('status')).toContainText(/Work order \d+ raised/);

  // Murugan, a fitter, starts it and marks it done, in his own browser.
  const fitterContext = await browser.newContext();
  const fitter = await fitterContext.newPage();
  await signInAs(fitter, 'Murugan', '/maintenance');
  const open = fitter.locator('li.order').filter({ hasText: title });
  await open.getByRole('button', { name: 'Start work' }).click();
  await open.getByRole('button', { name: 'Complete' }).click();
  await open.getByLabel('What was done').fill(notes);
  await open.getByRole('button', { name: 'Mark done' }).click();
  const done = fitter.getByRole('region', { name: 'Done work orders' }).locator('li.order').filter({ hasText: title });
  await expect(done).toContainText('by Murugan');

  // Senthil sees both steps in the audit log, with who did them.
  await supervisor.getByRole('link', { name: 'Audit log' }).click();
  const entries = supervisor.getByRole('region', { name: 'Audit entries' }).getByRole('row');
  await expect(entries.filter({ hasText: 'Raised a work order' }).filter({ hasText: title })).toContainText('Senthil');
  await expect(entries.filter({ hasText: 'Started a work order' }).filter({ hasText: title })).toContainText('Murugan');
  await expect(entries.filter({ hasText: notes })).toContainText('Completed a work order');

  await supervisorContext.close();
  await fitterContext.close();
});
