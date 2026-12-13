import { test as setup, expect } from '@fixtures/test';
import { authFile, extraSessions, roles, userNameOf, type SavedSession } from '@data/users';
import { requireEnv } from '@helpers/env';

/**
 * Runs once before the browser projects (see `dependencies` in playwright.config.ts).
 * Resets the data, then signs in once per role and saves each session to playwright/.auth/<host>/ (data/users.ts authFile).
 * Specs reuse a session with: test.use({ storageState: authFile('author') })
 */
setup.describe.configure({ mode: 'serial' });

setup('reset test data', async ({ request, testHooks }) => {
  // Dev scales to zero and its serverless database auto-pauses, so the first request
  // can take a minute or two. Wait until the app reports ready, then reset.
  setup.setTimeout(180_000);

  await expect(async () => {
    const response = await request.get('/health/ready', { timeout: 30_000 });
    expect(response.ok()).toBeTruthy();
  }).toPass({ timeout: 150_000, intervals: [5_000] });

  await testHooks.reset();
});

for (const session of [...roles, ...(Object.keys(extraSessions) as SavedSession[])]) {
  setup(`sign in as ${session}`, async ({ page, loginPage }) => {
    await loginPage.goto();
    await loginPage.signIn(userNameOf(session), requireEnv('SEED_PASSWORD'));
    await expect(loginPage.nav.currentUser).toBeVisible();

    await page.context().storageState({ path: authFile(session) });
  });
}
