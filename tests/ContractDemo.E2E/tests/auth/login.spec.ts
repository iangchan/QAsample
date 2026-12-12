import { test, expect } from '@fixtures/test';
import { users } from '@data/users';
import { requireEnv } from '@helpers/env';

// No storageState here: these tests start signed out.
test.describe('Sign in', () => {
  test.beforeEach(async ({ loginPage }) => {
    await loginPage.goto();
  });

  test('valid credentials open the dashboard @smoke', async ({ loginPage, dashboardPage }) => {
    await loginPage.signIn(users.author, requireEnv('SEED_PASSWORD'));

    await expect(dashboardPage.displayName).toBeVisible();
    await expect(dashboardPage.nav.currentUser).toBeVisible();
  });

  test('unknown user sees an error and stays on sign-in', async ({ loginPage }) => {
    // A user that doesn't exist, so repeated runs never trip the lockout on a real account.
    await loginPage.signIn('no.such.user', 'wrong-password');

    await expect(loginPage.error).toBeVisible();
    await expect(loginPage.heading).toBeVisible();
  });
});
