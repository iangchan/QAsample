import { type Browser } from '@playwright/test';
import { test, expect } from '@fixtures/test';
import { newUser, type NewUserData } from '@data/newUser';
import { authFile, seededAccounts, users } from '@data/users';
import { DashboardPage } from '@pages/DashboardPage';
import { LoginPage } from '@pages/LoginPage';
import { type NewUserPage } from '@pages/admin/NewUserPage';
import { type UserListPage } from '@pages/admin/UserListPage';

/**
 * Admin › Users (spec §3, RB-01, RB-05, RB-07, DM-02, AUTH-04).
 *
 * Tests that change users work on ones they create with newUser(), which keeps them
 * parallel-safe and repeatable; seeded accounts are never changed. The seed is read where
 * it's the point: the list test uses its matrix of every role and status (SD-01), and DM-02
 * is about the seeded demo accounts.
 */
test.use({ storageState: authFile('admin') });

/** Creates a user through the UI and leaves the browser on the user list. */
async function createUser(newUserPage: NewUserPage, userListPage: UserListPage, user: NewUserData) {
  await newUserPage.goto();
  await newUserPage.create(user);
  await expect(userListPage.flashSuccess).toHaveText(`User ${user.userName} created.`);
}

/** Signs a user in from a separate, signed-out browser context; returns that context's page objects. */
async function signInElsewhere(browser: Browser, baseURL: string | undefined, user: NewUserData) {
  const context = await browser.newContext({ baseURL, storageState: { cookies: [], origins: [] } });
  const page = await context.newPage();
  const login = new LoginPage(page);
  await login.goto();
  await login.signIn(user.userName, user.password);
  return { context, page, login, dashboard: new DashboardPage(page) };
}

test.describe('User list', () => {
  // Every role and status combination is displayed correctly. The seed holds an active and
  // a deactivated account for each role and for Author + Approver (SD-01). How the list
  // follows a change of status is the RB-07 test's job.
  test('shows every role and status combination', async ({ userListPage }) => {
    await userListPage.goto();
    await expect(userListPage.heading).toBeVisible();

    for (const account of seededAccounts) {
      await expect.soft(userListPage.roles(account.userName), `${account.userName} roles`).toHaveText(account.roles);
      await expect.soft(userListPage.status(account.userName), `${account.userName} status`).toHaveText(account.status);
    }
  });

  test('is closed to anyone who is not an Admin (RB-03)', async ({ browser, baseURL }) => {
    const context = await browser.newContext({ baseURL, storageState: authFile('author') });
    const page = await context.newPage();

    await page.goto('/admin/users');

    await expect(page.getByTestId('user-list')).toHaveCount(0);
    await context.close();
  });
});

test.describe('Create user', () => {
  test('creates a user who can then sign in @smoke', async ({ newUserPage, userListPage, browser, baseURL }) => {
    const user = newUser(['Author']);

    await createUser(newUserPage, userListPage, user);

    await expect(userListPage.roles(user.userName)).toHaveText('Author');
    await expect(userListPage.status(user.userName)).toHaveText('Active');

    const other = await signInElsewhere(browser, baseURL, user);
    await expect(other.dashboard.nav.currentUser).toHaveText(user.displayName);
    await other.context.close();
  });

  test('requires at least one role (RB-01)', async ({ newUserPage }) => {
    await newUserPage.goto();
    await newUserPage.create(newUser([]));

    await expect(newUserPage.rolesError).toHaveText('Select at least one role.');
    await expect(newUserPage.heading).toBeVisible();
  });

  test('rejects a password that contains the user name (AUTH-04)', async ({ newUserPage }) => {
    const user = newUser(['Viewer']);
    user.password = `My-${user.userName}-secret`;

    await newUserPage.goto();
    await newUserPage.create(user);

    await expect(newUserPage.passwordError).toHaveText("The password can't contain the user name.");
  });

  // Users are people, so their addresses are on public, dotted domains. A dotless domain
  // ("intranet", "localhost") only names a single machine or a local network.
  for (const domain of ['example', 'localhost']) {
    test(`rejects an email address on a dotless domain (@${domain})`, async ({ newUserPage, userListPage }) => {
      const user = newUser(['Viewer']);
      user.email = `${user.userName}@${domain}`;

      await newUserPage.goto();
      await newUserPage.create(user);

      await expect(newUserPage.emailError).not.toBeEmpty();
      await expect(newUserPage.heading).toBeVisible();
      await expect(userListPage.flashSuccess).toHaveCount(0);
    });
  }

  test('rejects a user name that is already taken', async ({ newUserPage, userListPage }) => {
    const existing = newUser(['Viewer']);
    await createUser(newUserPage, userListPage, existing);

    await newUserPage.goto();
    await newUserPage.create(newUser(['Viewer'], { userName: existing.userName }));

    await expect(newUserPage.userNameError).toContainText(existing.userName);
    await expect(newUserPage.heading).toBeVisible();
  });
});

test.describe('Edit user', () => {
  test("changes a user's roles", async ({ newUserPage, userListPage, userEditPage }) => {
    const user = newUser(['Viewer']);
    await createUser(newUserPage, userListPage, user);

    await userListPage.open(user.userName);
    await userEditPage.setRoles(['Reviewer', 'Approver']);

    await expect(userEditPage.flashSuccess).toHaveText('Roles updated.');
    await expect(userEditPage.role('Viewer')).not.toBeChecked();
    await expect(userEditPage.role('Reviewer')).toBeChecked();
    await expect(userEditPage.role('Approver')).toBeChecked();

    await userListPage.goto();
    await expect(userListPage.roles(user.userName)).toHaveText('Approver, Reviewer');
  });

  test('rejects removing every role (RB-01)', async ({ newUserPage, userListPage, userEditPage }) => {
    const user = newUser(['Viewer']);
    await createUser(newUserPage, userListPage, user);

    await userListPage.open(user.userName);
    await userEditPage.setRoles([]);

    await expect(userEditPage.flashError).toHaveText('Select at least one role.');
    await expect(userEditPage.role('Viewer')).toBeChecked();
  });

  test('granting Admin opens the admin pages to that user', async ({ newUserPage, userListPage, userEditPage, browser, baseURL }) => {
    const user = newUser(['Viewer']);
    await createUser(newUserPage, userListPage, user);

    await userListPage.open(user.userName);
    await userEditPage.setRoles(['Viewer', 'Admin']);
    await expect(userEditPage.flashSuccess).toHaveText('Roles updated.');

    const other = await signInElsewhere(browser, baseURL, user);
    await expect(other.dashboard.nav.adminUsers).toBeVisible();
    await other.context.close();
  });

  test("an Admin can't change their own roles or deactivate themselves (RB-05)", async ({ userListPage, userEditPage }) => {
    await userListPage.goto();
    await userListPage.open(users.admin);

    await expect(userEditPage.selfNotice).toBeVisible();
    await expect(userEditPage.role('Admin')).toBeDisabled();
    await expect(userEditPage.saveRoles).toBeDisabled();
    await expect(userEditPage.toggleActive).toBeDisabled();
  });

  test("demo accounts can't be changed (DM-02)", async ({ userListPage, userEditPage }) => {
    // Read-only check on a seeded demo account (DM-01).
    await userListPage.goto();
    await userListPage.open('viewer2');

    await expect(userEditPage.demoNotice).toBeVisible();
    await expect(userEditPage.saveRoles).toBeDisabled();
    await expect(userEditPage.toggleActive).toBeDisabled();
  });
});

test.describe('Deactivate user (RB-07)', () => {
  test("a deactivated user can't sign in, and can again once reactivated", async ({ newUserPage, userListPage, userEditPage, browser, baseURL }) => {
    const user = newUser(['Viewer']);
    await createUser(newUserPage, userListPage, user);
    await expect(userListPage.status(user.userName)).toHaveText('Active');

    // Deactivate: the user page and the user list both show it, and sign-in is refused.
    await userListPage.open(user.userName);
    await userEditPage.toggleActive.click();
    await expect(userEditPage.flashSuccess).toHaveText('User deactivated.');
    await expect(userEditPage.status).toHaveText('Deactivated');

    await userListPage.goto();
    await expect(userListPage.status(user.userName)).toHaveText('Deactivated');

    const blocked = await signInElsewhere(browser, baseURL, user);
    await expect(blocked.login.error).toBeVisible();
    await blocked.context.close();

    // Reactivate: both pages show Active again, and sign-in works.
    await userListPage.open(user.userName);
    await userEditPage.toggleActive.click();
    await expect(userEditPage.flashSuccess).toHaveText('User reactivated.');
    await expect(userEditPage.status).toHaveText('Active');

    await userListPage.goto();
    await expect(userListPage.status(user.userName)).toHaveText('Active');

    const allowed = await signInElsewhere(browser, baseURL, user);
    await expect(allowed.dashboard.nav.currentUser).toHaveText(user.displayName);
    await allowed.context.close();
  });

  test('an Admin account can be deactivated while another Admin is active (RB-06)', async ({ newUserPage, userListPage, userEditPage, browser, baseURL }) => {
    // The signed-in admin stays active, so this user is never the last active Admin.
    const admin = newUser(['Admin']);
    await createUser(newUserPage, userListPage, admin);
    await userListPage.open(admin.userName);

    await userEditPage.toggleActive.click();

    await expect(userEditPage.flashSuccess).toHaveText('User deactivated.');
    await expect(userEditPage.status).toHaveText('Deactivated');
    await expect(userEditPage.role('Admin')).toBeChecked();

    const blocked = await signInElsewhere(browser, baseURL, admin);
    await expect(blocked.login.error).toBeVisible();
    await blocked.context.close();
  });

  test('deactivating a user ends their open session within a minute', async ({ newUserPage, userListPage, userEditPage, browser, baseURL }) => {
    test.setTimeout(180_000);
    const user = newUser(['Viewer']);
    await createUser(newUserPage, userListPage, user);

    const other = await signInElsewhere(browser, baseURL, user);
    await expect(other.dashboard.nav.currentUser).toHaveText(user.displayName);

    await userListPage.goto();
    await userListPage.open(user.userName);
    await userEditPage.toggleActive.click();
    await expect(userEditPage.status).toHaveText('Deactivated');

    // The security stamp is rechecked at most once a minute; allow a little over that.
    await expect(async () => {
      await other.page.goto('/');
      await expect(other.login.heading).toBeVisible({ timeout: 1_000 });
    }).toPass({ timeout: 90_000, intervals: [5_000] });
    await other.context.close();
  });
});
