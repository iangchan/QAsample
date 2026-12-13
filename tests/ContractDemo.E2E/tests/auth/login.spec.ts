import { test, expect } from '@fixtures/test';
import { users } from '@data/users';
import { requireEnv } from '@helpers/env';

/** AUTH-07: the one message for every failed sign-in, whatever the reason. */
const invalidCredentials = 'Invalid user name or password.';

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

    await expect(loginPage.error).toHaveText(invalidCredentials);
    await expect(loginPage.heading).toBeVisible();
  });

  test('a wrong password gets the same message as an unknown user, so it doesn\'t reveal the account exists (AUTH-07)', async ({ loginPage }) => {
    // A seeded demo account: exempt from lockout (AUTH-05), so a wrong password here locks nothing.
    await loginPage.signIn(users.reviewer, 'wrong-password');

    await expect(loginPage.error).toHaveText(invalidCredentials);
    await expect(loginPage.userNameError).toBeEmpty();
    await expect(loginPage.passwordError).toBeEmpty();
    await expect(loginPage.heading).toBeVisible();
  });

  test('both fields are required', async ({ page, loginPage }) => {
    await loginPage.signIn('', '');

    await expect(loginPage.userNameError).toHaveText('The User name field is required.');
    await expect(loginPage.passwordError).toHaveText('The Password field is required.');
    await expect(page.getByText(invalidCredentials)).toHaveCount(0);
    await expect(loginPage.heading).toBeVisible();
  });

  test('a password alone, or a user name alone, is not enough', async ({ loginPage }) => {
    await loginPage.signIn(users.author, '');
    await expect(loginPage.passwordError).toHaveText('The Password field is required.');
    await expect(loginPage.userNameError).toBeEmpty();
    await expect(loginPage.userName).toHaveValue(users.author);

    await loginPage.signIn('', 'some-password');
    await expect(loginPage.userNameError).toHaveText('The User name field is required.');
    await expect(loginPage.passwordError).toBeEmpty();
  });
});
