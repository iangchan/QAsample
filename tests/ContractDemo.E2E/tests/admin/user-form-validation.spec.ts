import { randomBytes } from 'node:crypto';
import { test, expect } from '@fixtures/test';
import { newUser, type NewUserData } from '@data/newUser';
import { authFile } from '@data/users';
import { type UserField } from '@pages/admin/NewUserPage';

/*
 * The New User form enforces each field's rules (spec §4.2 User, RB-01, AUTH-04, AUTH-08).
 *
 * As with the contract form, every rule is checked twice:
 * - As a user meets it: the error appears on the right field, and only there, and no user is
 *   created. Whether the browser or the server catches it is the app's choice.
 * - On the server, with the browser's checks skipped, for the exact message: the server is what
 *   actually protects the data.
 * The limits themselves are accepted.
 *
 * Rules user-management.spec.ts already covers through the form: at least one role, a password
 * containing the user name, a dotless email domain, and a user name already taken.
 */

test.use({ storageState: authFile('admin') });

type Rule = { name: string; user: Partial<NewUserData>; field: UserField; message: string };

const rules: Rule[] = [
  { name: 'User name is required', user: { userName: '' }, field: 'username', message: 'The User Name field is required.' },
  { name: 'User name shorter than 3 characters', user: { userName: 'ab' }, field: 'username', message: 'User name must be 3–100 characters.' },
  { name: 'User name longer than 100 characters', user: { userName: 'u'.repeat(101) }, field: 'username', message: 'User name must be 3–100 characters.' },
  { name: 'User name with a space', user: { userName: 'ada lovelace' }, field: 'username', message: 'User name can only contain letters, digits, and . _ @ -' },
  { name: 'Display name is required', user: { displayName: '' }, field: 'display-name', message: 'The Display Name field is required.' },
  { name: 'Display name of only spaces counts as empty', user: { displayName: '    ' }, field: 'display-name', message: 'The Display Name field is required.' },
  { name: 'Display name longer than 100 characters', user: { displayName: 'd'.repeat(101) }, field: 'display-name', message: 'Display name is required (at most 100 characters).' },
  { name: 'Email is required', user: { email: '' }, field: 'email', message: 'The Email field is required.' },
  { name: 'Email without an @', user: { email: 'ada.example.com' }, field: 'email', message: 'Enter an email address on a full domain, like name@example.com.' },
  { name: 'Email with nothing after the @', user: { email: 'ada@' }, field: 'email', message: 'Enter an email address on a full domain, like name@example.com.' },
  { name: 'Password is required', user: { password: '' }, field: 'password', message: 'The Password field is required.' },
  { name: 'Password shorter than 12 characters (AUTH-04)', user: { password: 'p'.repeat(11) }, field: 'password', message: 'Password must be 12–200 characters.' },
  { name: 'Password longer than 200 characters', user: { password: 'p'.repeat(201) }, field: 'password', message: 'Password must be 12–200 characters.' },
];

function breaking(rule: Rule): NewUserData {
  return { ...newUser(['Viewer']), ...rule.user };
}

/** Too long to type: the field stops at its limit, which has its own test. */
const overlong = new Set(['User name longer than 100 characters', 'Display name longer than 100 characters', 'Password longer than 200 characters']);

test('text fields stop at their maximum length', async ({ newUserPage }) => {
  await newUserPage.goto();
  await newUserPage.fill(newUser(['Viewer'], { userName: 'u'.repeat(150), displayName: 'd'.repeat(150), password: 'p'.repeat(250) }));

  await expect(newUserPage.userName).toHaveValue('u'.repeat(100));
  await expect(newUserPage.displayName).toHaveValue('d'.repeat(100));
  await expect(newUserPage.password).toHaveValue('p'.repeat(200));
});

test.describe('New user form: each rule, as a user meets it', () => {
  for (const rule of rules.filter((r) => !overlong.has(r.name))) {
    test(rule.name, async ({ newUserPage, userListPage }) => {
      await newUserPage.goto();
      await newUserPage.create(breaking(rule));

      await expect(newUserPage.error(rule.field)).not.toBeEmpty();
      expect((await newUserPage.shownErrors()).map((e) => e.split(':')[0]), 'fields with an error').toEqual([rule.field]);
      await expect(newUserPage.heading).toBeVisible();
      await expect(userListPage.flashSuccess).toHaveCount(0);
    });
  }
});

test.describe('New user form: each rule, on the server', () => {
  for (const rule of rules) {
    test(rule.name, async ({ newUserPage, userListPage }) => {
      await newUserPage.goto();
      await newUserPage.createSkippingBrowserChecks(breaking(rule));

      await expect(newUserPage.error(rule.field)).toHaveText(rule.message);
      expect(await newUserPage.shownErrors(), 'only the broken field has an error').toEqual([`${rule.field}: ${rule.message}`]);
      await expect(userListPage.flashSuccess).toHaveCount(0);
    });
  }

  test('a role the form doesn\'t offer is refused (RB-01)', async ({ newUserPage, userListPage }) => {
    await newUserPage.goto();
    await newUserPage.createSkippingBrowserChecks(newUser(['Viewer']), ['Superuser']);

    await expect(newUserPage.error('roles')).toHaveText('Unknown role \'Superuser\'.');
    await expect(userListPage.flashSuccess).toHaveCount(0);
  });

  test('an email address another user already has is refused', async ({ newUserPage, userListPage }) => {
    const existing = newUser(['Viewer']);
    await newUserPage.goto();
    await newUserPage.create(existing);
    await expect(userListPage.flashSuccess).toHaveText(`User ${existing.userName} created.`);

    await newUserPage.goto();
    await newUserPage.create(newUser(['Viewer'], { email: existing.email }));

    await expect(newUserPage.error('email')).toContainText(existing.email);
    await expect(userListPage.flashSuccess).toHaveCount(0);
  });

  test('every broken field is reported at once, and what was typed is kept (CT-06)', async ({ newUserPage }) => {
    const user = newUser([], { userName: '', email: 'ada@intranet', password: 'short' });

    await newUserPage.goto();
    await newUserPage.createSkippingBrowserChecks(user);

    expect(await newUserPage.shownErrors()).toEqual([
      'email: Enter an email address on a full domain, like name@example.com.',
      'password: Password must be 12–200 characters.',
      'roles: Select at least one role.',
      'username: The User Name field is required.',
    ]);
    await expect(newUserPage.displayName).toHaveValue(user.displayName);
    await expect(newUserPage.email).toHaveValue(user.email);
  });
});

test.describe('Edit user roles', () => {
  test('a role the form doesn\'t offer is refused, and the roles stay as they were (RB-01)', async ({ newUserPage, userListPage, userEditPage }) => {
    const user = newUser(['Viewer']);
    await newUserPage.goto();
    await newUserPage.create(user);
    await userListPage.open(user.userName);

    await userEditPage.saveWithExtraRole('Superuser');

    await expect(userEditPage.flashError).toHaveText('Unknown role \'Superuser\'.');
    await userListPage.goto();
    await expect(userListPage.roles(user.userName)).toHaveText('Viewer');
  });
});

test.describe('New user form: the limits themselves are accepted', () => {
  const chars = 'abcdefghijklmnopqrstuvwxyz0123456789';
  const random = (n: number) => Array.from(randomBytes(n), (b) => chars[b % chars.length]).join('');

  test('the shortest user name and password, and every allowed user name character', async ({ newUserPage, userListPage }) => {
    for (const userName of [random(3), `${random(6)}.A_9-x@y`]) {
      const user = newUser(['Viewer'], { userName, password: 'P'.repeat(12) });
      await newUserPage.goto();
      await newUserPage.create(user);
      await expect(userListPage.flashSuccess).toHaveText(`User ${userName} created.`);
    }
  });

  test('the longest user name, display name and password', async ({ page, newUserPage, userListPage }) => {
    const userName = `${'u'.repeat(90)}${random(10)}`;
    const displayName = `${'D'.repeat(90)}${random(10)}`;
    const user = newUser(['Viewer'], { userName, displayName, password: 'P'.repeat(200) });

    await newUserPage.goto();
    await newUserPage.create(user);

    await expect(userListPage.flashSuccess).toHaveText(`User ${userName} created.`);
    await expect(page.getByText(displayName)).toBeVisible();
  });
});
