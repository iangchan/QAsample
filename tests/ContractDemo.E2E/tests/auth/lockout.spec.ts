import { test, expect } from '@fixtures/test';
import { newUser } from '@data/newUser';
import { authFile } from '@data/users';
import { requireEnv } from '@helpers/env';
import { LoginPage } from '@pages/LoginPage';
import { DashboardPage } from '@pages/DashboardPage';

/**
 * AUTH-05: per-account lockout after 5 failed sign-ins, except for demo accounts.
 * Each test makes 6 sign-in attempts, well inside the per-IP limit (AUTH-06).
 */
const MAX_FAILURES = 5;

test.describe('Account lockout (AUTH-05)', () => {
  test.use({ storageState: authFile('admin') });

  test('locks an account after 5 failed sign-ins, even for the right password', async ({ browser, baseURL, newUserPage }) => {
    const user = newUser(['Viewer']);
    await newUserPage.goto();
    await newUserPage.create(user);
    await expect(newUserPage.flashSuccess).toHaveText(`User ${user.userName} created.`);

    const context = await browser.newContext({ baseURL, storageState: { cookies: [], origins: [] } });
    const login = new LoginPage(await context.newPage());
    await login.goto();
    for (let attempt = 1; attempt <= MAX_FAILURES; attempt++) {
      await login.signIn(user.userName, `wrong-password-${attempt}`);
      await expect(login.error).toBeVisible();
    }

    await login.signIn(user.userName, user.password);

    // AUTH-07: a locked account gets the same message as a wrong password.
    await expect(login.error).toHaveText('Invalid user name or password.');
    await expect(login.heading).toBeVisible();
    await context.close();
  });

  test('never locks a demo account, whose password is public', async ({ browser, baseURL }) => {
    // viewer2 is a seeded demo account (DM-01) that no other test signs in as, so locking it
    // (until the demo exemption works) disturbs nothing; the setup step's reset clears it.
    const context = await browser.newContext({ baseURL, storageState: { cookies: [], origins: [] } });
    const page = await context.newPage();
    const login = new LoginPage(page);
    await login.goto();
    for (let attempt = 1; attempt <= MAX_FAILURES; attempt++) {
      await login.signIn('viewer2', `wrong-password-${attempt}`);
      await expect(login.error).toBeVisible();
    }

    await login.signIn('viewer2', requireEnv('SEED_PASSWORD'));

    await expect(new DashboardPage(page).nav.currentUser).toBeVisible();
    await context.close();
  });
});
