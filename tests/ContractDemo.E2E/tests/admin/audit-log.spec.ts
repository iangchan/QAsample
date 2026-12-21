import { randomUUID } from 'node:crypto';
import { type APIRequestContext } from '@playwright/test';
import { test, expect } from '@fixtures/test';
import { newContract } from '@data/newContract';
import { newUser } from '@data/newUser';
import { authFile, displayNames, users, type Role } from '@data/users';
import { type AuditEntry, ContractsApi } from '@helpers/contractsApi';
import { requireEnv } from '@helpers/env';
import { closeAll, sessionAs } from '@helpers/sessions';
import { ContractDetailsPage } from '@pages/ContractDetailsPage';
import { LoginPage } from '@pages/LoginPage';
import { AuditLogPage } from '@pages/admin/AuditLogPage';

/**
 * The audit trail (spec §8): what is recorded (AU-01), what an entry holds (AU-02), that nothing
 * can change it (AU-03) and that it never holds a password (AU-04). Also who may read it: a
 * contract's history (spec §3) and the Admin-only global log (RB-08).
 *
 * Contract history is read through the API, oldest first, so a test sees exactly its own
 * contract's entries. The global log is newest first, so an entry a test has just caused is on
 * its first page, even with other tests adding entries in parallel.
 */
test.use({ storageState: authFile('admin') });

const signInFailed = 'auth.sign_in_failed';

async function api(request: APIRequestContext, role: Role | string): Promise<ContractsApi> {
  const userName = role in users ? users[role as Role] : role;
  return ContractsApi.signIn(request, userName, requireEnv('SEED_PASSWORD'));
}

/** An entry's Changes, parsed. */
function changesOf(entry: AuditEntry | undefined): unknown {
  return entry?.changes ? JSON.parse(entry.changes) : null;
}

test.describe('Contract history records every step, who took it and what changed (AU-01, AU-02)', () => {
  test('a contract sent back for changes, then rejected after one of two approvals', async ({ request }) => {
    const author = await api(request, 'author');
    const reviewer = await api(request, 'reviewer');
    const approver = await api(request, 'approver');
    const approver2 = await api(request, 'approver2');
    const started = Date.now();

    const input = newContract({ value: 50_000 });
    let contract = await author.create(input);
    contract = await author.submit(contract);
    contract = await reviewer.returnForChanges(contract, 'The end date should match the quote.');
    contract = await author.update(contract, { ...input, title: `${input.title} (revised)` });
    contract = await author.submit(contract);
    contract = await reviewer.forward(contract);
    contract = await approver.approve(contract);
    contract = await approver2.reject(contract, 'Over the approved budget.');

    const history = await author.history(contract);
    const step = (action: string) => history.find((e) => e.action === action);

    expect(history.map((e) => e.action)).toEqual([
      'contract.created',
      'contract.submitted',
      'contract.returned',
      'contract.updated',
      'contract.submitted',
      'contract.forwarded',
      'contract.approval_recorded',
      'contract.rejected',
    ]);
    expect(history.map((e) => e.actorDisplayName).slice(0, 7)).toEqual([
      displayNames.author,
      displayNames.author,
      displayNames.reviewer,
      displayNames.author,
      displayNames.author,
      displayNames.reviewer,
      displayNames.approver,
    ]);
    expect(step('contract.rejected')?.actorUserId, 'a second Approver rejected it').not.toBe(step('contract.approval_recorded')?.actorUserId);

    await test.step('every entry has an actor, a time and its own request ID (AU-02)', async () => {
      for (const entry of history) {
        expect.soft(entry.actorUserId, `${entry.action}: actor`).toBeTruthy();
        expect.soft(entry.correlationId, `${entry.action}: request ID`).toMatch(/^[0-9a-f]{32}$/);
        const at = Date.parse(entry.timestamp);
        expect.soft(at, `${entry.action}: time`).toBeGreaterThan(started - 60_000);
        expect.soft(at, `${entry.action}: time`).toBeLessThan(Date.now() + 60_000);
      }
      expect(new Set(history.map((e) => e.correlationId)).size, 'one request per step').toBe(history.length);
    });

    await test.step('what changed, in readable values', async () => {
      expect.soft(changesOf(history[0])).toMatchObject({ after: { Title: input.title, ContractType: 'Services', Status: 'Draft' } });
      expect.soft(changesOf(history[1])).toEqual({ from: 'Draft', to: 'InReview' });
      expect.soft(changesOf(step('contract.returned'))).toEqual({ from: 'InReview', to: 'Draft', comment: 'The end date should match the quote.' });
      // Only the field that changed, with its value before and after.
      expect.soft(changesOf(step('contract.updated'))).toEqual({ Title: { From: input.title, To: `${input.title} (revised)` } });
      expect.soft(changesOf(step('contract.forwarded'))).toEqual({ from: 'InReview', to: 'PendingApproval' });
      expect.soft(changesOf(step('contract.approval_recorded'))).toEqual({ round: 1, approvals: 1, required: 2 });
      expect.soft(changesOf(step('contract.rejected'))).toEqual({ from: 'PendingApproval', to: 'Draft', comment: 'Over the approved budget.' });
    });
  });

  test('an approval that starts the contract, then termination: both steps of the one approval share its request ID', async ({ request }) => {
    const author = await api(request, 'author');
    const contract = await author.createActive(newContract(), await api(request, 'reviewer'), await api(request, 'approver'));
    await (await api(request, 'approver')).terminate(contract, 'The supplier went out of business.');

    const history = await author.history(contract);
    const approved = history.find((e) => e.action === 'contract.approved');
    const activated = history.find((e) => e.action === 'contract.activated');
    const terminated = history.find((e) => e.action === 'contract.terminated');

    expect(activated?.correlationId, 'approved and activated in one request').toBe(approved?.correlationId);
    expect(activated?.actorDisplayName).toBe(displayNames.approver);
    expect(changesOf(approved)).toEqual({ from: 'PendingApproval', to: 'Approved' });
    expect(changesOf(activated)).toEqual({ from: 'Approved', to: 'Active' });
    expect(terminated?.actorDisplayName).toBe(displayNames.approver);
    expect(changesOf(terminated)).toEqual({ from: 'Active', to: 'Terminated', reason: 'The supplier went out of business.' });
  });

  test('a deleted draft is gone, but its deletion stays in the global log', async ({ request, auditLogPage }) => {
    const author = await api(request, 'author');
    const contract = await author.create(newContract());
    await author.delete(contract);

    expect((await author.send('GET', `/api/v1/contracts/${contract.id}`)).status()).toBe(404);
    await auditLogPage.gotoAction('contract.deleted');
    const row = auditLogPage.rowsFor('contract.deleted').filter({ hasText: contract.id });
    await expect(row).toHaveCount(1);
    await expect(auditLogPage.cells(row).who).toHaveText(displayNames.author);
    await expect(auditLogPage.cells(row).entity).toHaveText(`Contract ${contract.id}`);
  });
});

test.describe('User administration and sign-ins are recorded (AU-01)', () => {
  test('creating a user, changing their roles, deactivating and reactivating them', async ({ page, newUserPage, userListPage, userEditPage, auditLogPage }) => {
    const user = newUser(['Viewer']);
    await newUserPage.goto();
    await newUserPage.create(user);
    await expect(userListPage.flashSuccess).toHaveText(`User ${user.userName} created.`);

    await userListPage.open(user.userName);
    const userId = new URL(page.url()).pathname.split('/').pop() ?? '';
    await userEditPage.setRoles(['Reviewer', 'Approver']);
    await expect(userEditPage.flashSuccess).toHaveText('Roles updated.');
    await userEditPage.toggleActive.click();
    await expect(userEditPage.flashSuccess).toHaveText('User deactivated.');
    await userEditPage.toggleActive.click();
    await expect(userEditPage.flashSuccess).toHaveText('User reactivated.');

    for (const [action, changes] of [
      ['user.created', [`"${user.userName}"`, `"${user.displayName}"`, '"Viewer"']],
      ['user.roles_changed', ['"from":["Viewer"]', '"to":["Approver","Reviewer"]']],
      ['user.deactivated', []],
      ['user.reactivated', []],
    ] as const) {
      await test.step(action, async () => {
        await auditLogPage.gotoAction(action);
        const row = auditLogPage.rowsFor(action).filter({ hasText: userId });
        await expect(row).toHaveCount(1);
        const cells = auditLogPage.cells(row);
        await expect(cells.who).toHaveText(displayNames.admin);
        await expect(cells.entity).toHaveText(`User ${userId}`);
        for (const text of changes) {
          await expect(cells.changes).toContainText(text);
        }
      });
    }

    await test.step('the new user\'s password is not in the log (AU-04)', async () => {
      await auditLogPage.gotoAction('user.created');
      await expect(auditLogPage.list).not.toContainText(user.password);
    });
  });

  test('a sign-in, failed sign-ins and the lockout they cause', async ({ browser, baseURL, page, newUserPage, userListPage, auditLogPage }) => {
    const user = newUser(['Viewer']);
    await newUserPage.goto();
    await newUserPage.create(user);
    await userListPage.open(user.userName);
    const userId = new URL(page.url()).pathname.split('/').pop() ?? '';

    const signedOut = await browser.newContext({ baseURL, storageState: { cookies: [], origins: [] } });
    const login = new LoginPage(await signedOut.newPage());
    await login.goto();
    await login.signIn(user.userName, user.password);
    await expect(login.nav.currentUser).toBeVisible();
    await signedOut.clearCookies();
    await login.goto();
    // AUTH-05: the fifth failure locks the account.
    for (let attempt = 1; attempt <= 5; attempt++) {
      await login.signIn(user.userName, `wrong-password-${attempt}`);
      await expect(login.error).toBeVisible();
    }
    await signedOut.close();

    for (const [action, count] of [
      ['auth.sign_in_succeeded', 1],
      [signInFailed, 5],
      ['auth.locked_out', 1],
    ] as const) {
      await test.step(`${action}: ${count}`, async () => {
        await auditLogPage.gotoAction(action);
        const rows = auditLogPage.rowsFor(action).filter({ hasText: userId });
        await expect(rows).toHaveCount(count);
        await expect(auditLogPage.cells(rows.first()).who).toHaveText(user.displayName);
        await expect(auditLogPage.cells(rows.first()).changes).toContainText(`"${user.userName}"`);
      });
    }
  });
});

test.describe('The audit log page (Admin only)', () => {
  test('filters by entity and by action, and says how many entries match', async ({ auditLogPage }) => {
    await auditLogPage.goto();
    await expect(auditLogPage.heading).toBeVisible();
    await expect(auditLogPage.resultCount).toHaveText(/^\d+ entries$/);

    await test.step('entity: User', async () => {
      await auditLogPage.entityFilter.selectOption('User');
      await auditLogPage.apply.click();
      await expect(auditLogPage.entityFilter).toHaveValue('User');
      await expect(auditLogPage.rows.first()).toBeVisible();
      const entities = await auditLogPage.rows.locator('td:nth-child(4)').allTextContents();
      expect(entities.filter((e) => !e.trim().startsWith('User ')), 'only user entries').toEqual([]);
    });

    await test.step('entity: Contract, action: contract.created', async () => {
      await auditLogPage.entityFilter.selectOption('Contract');
      await auditLogPage.actionFilter.fill('contract.created');
      await auditLogPage.apply.click();
      await expect(auditLogPage.actionFilter).toHaveValue('contract.created');
      await expect(auditLogPage.rows.first()).toBeVisible();
      await expect(auditLogPage.rowsNotFor('contract.created')).toHaveCount(0);
    });

    await test.step('an action nothing has', async () => {
      await auditLogPage.actionFilter.fill('no.such.action');
      await auditLogPage.apply.click();
      await expect(auditLogPage.resultCount).toHaveText('0 entries');
      await expect(auditLogPage.rows).toHaveCount(0);
    });
  });

  test('shows 50 entries a page, and paging keeps the filters', async ({ request, auditLogPage }) => {
    // Make sure there are more than 50 contract.created entries to page through.
    await auditLogPage.gotoAction('contract.created');
    const existing = Number((await auditLogPage.resultCount.textContent())?.split(' ')[0]);
    const author = await api(request, 'author');
    for (let i = existing; i <= 50; i++) {
      await author.create(newContract());
    }

    await auditLogPage.gotoAction('contract.created');
    await expect(auditLogPage.rows).toHaveCount(50);
    await expect(auditLogPage.pagination).toContainText('Page 1 of');
    await expect(auditLogPage.previousPage).toHaveClass(/disabled/);

    await auditLogPage.nextPage.click();
    await expect(auditLogPage.pagination).toContainText('Page 2 of');
    await expect(auditLogPage.actionFilter).toHaveValue('contract.created');
    await expect(auditLogPage.rows.first()).toBeVisible();
    await expect(auditLogPage.rowsNotFor('contract.created')).toHaveCount(0);
  });

  test('is closed to anyone who is not an Admin, and the API has no global log (RB-08)', async ({ browser, baseURL, request }) => {
    for (const role of ['viewer', 'author', 'reviewer', 'approver'] as const) {
      const session = await sessionAs(browser, baseURL, role);
      const auditLog = new AuditLogPage(session.page);
      await auditLog.goto();
      await expect.soft(auditLog.list, `${role} sees no audit log`).toHaveCount(0);
      await session.context.close();
    }

    const admin = await api(request, 'admin');
    for (const path of ['/api/v1/audit', '/api/v1/admin/audit']) {
      expect.soft((await admin.send('GET', path)).status(), `GET ${path} as an Admin`).toBe(404);
    }
  });
});

test.describe('Who may read a contract\'s history (spec §3)', () => {
  test('its owner, Reviewers, Approvers and Admins; not Viewers or other Authors', async ({ request }) => {
    const owner = await api(request, 'author');
    const contract = await owner.submit(await owner.create(newContract()));
    const path = `/api/v1/contracts/${contract.id}/audit`;

    const expected: [string, number][] = [
      ['author', 200],
      ['reviewer', 200],
      ['approver', 200],
      ['admin', 200],
      ['viewer', 403],
      ['author2', 403],
    ];
    for (const [who, status] of expected) {
      expect.soft((await (await api(request, who)).send('GET', path)).status(), who).toBe(status);
    }
  });

  test('a draft\'s history is hidden like the draft itself (RB-04)', async ({ request }) => {
    const draft = await (await api(request, 'author')).create(newContract());

    expect((await (await api(request, 'reviewer')).send('GET', `/api/v1/contracts/${draft.id}/audit`)).status()).toBe(404);
  });

  test('the contract page shows History to its owner and a Reviewer, not to a Viewer', async ({ browser, baseURL, request }) => {
    const owner = await api(request, 'author');
    const contract = await owner.submit(await owner.create(newContract()));

    const sessions = [];
    for (const [role, shown] of [['author', true], ['reviewer', true], ['viewer', false]] as const) {
      const session = await sessionAs(browser, baseURL, role);
      sessions.push(session);
      const details = new ContractDetailsPage(session.page);
      await details.gotoContract(contract.id);
      await expect(details.status, `${role} opens it`).toHaveText('In Review');
      await expect.soft(details.historyRows.first(), `${role}: History`).toBeVisible({ visible: shown });
    }
    await closeAll(...sessions);
  });

  test('pages of 1 to 100 entries', async ({ request }) => {
    const owner = await api(request, 'author');
    const contract = await owner.create(newContract());
    const path = `/api/v1/contracts/${contract.id}/audit`;

    expect.soft((await owner.send('GET', `${path}?pageSize=100`)).status()).toBe(200);
    expect.soft((await owner.send('GET', `${path}?pageSize=101`)).status()).toBe(400);
    expect.soft((await owner.send('GET', `${path}?pageSize=0`)).status()).toBe(400);
    expect.soft((await owner.send('GET', `${path}?page=0`)).status()).toBe(400);
  });
});

test.describe('Nothing can change or delete an entry (AU-03)', () => {
  test('the API offers no way to change a contract\'s history', async ({ request }) => {
    const owner = await api(request, 'author');
    const admin = await api(request, 'admin');
    const contract = await owner.create(newContract());
    const before = await owner.history(contract);
    const path = `/api/v1/contracts/${contract.id}/audit`;

    for (const [who, client] of [['owner', owner], ['admin', admin]] as const) {
      for (const method of ['POST', 'PUT', 'PATCH', 'DELETE'] as const) {
        const status = (await client.send(method, path, {})).status();
        expect.soft([404, 405], `${method} as ${who}`).toContain(status);
      }
      const status = (await client.send('DELETE', `${path}/${before[0].id}`)).status();
      expect.soft([404, 405], `DELETE one entry as ${who}`).toContain(status);
    }

    expect(await owner.history(contract)).toEqual(before);
  });

  test('the audit log page only reads: no links, buttons or forms besides the filter', async ({ page, auditLogPage }) => {
    await auditLogPage.goto();
    await expect(auditLogPage.rows.first()).toBeVisible();

    await expect(auditLogPage.list.locator('a, button, form, input, select, textarea')).toHaveCount(0);
    await expect(page.locator('main form')).toHaveCount(1);
    await expect(page.locator('main form')).toHaveAttribute('method', 'get');
  });
});

test.describe('Failed sign-ins never record what was typed (AU-04)', () => {
  // Someone who types their password in the user name box by mistake must not leave it in the
  // log for every Admin to read. Only a matched account's own user name is recorded.

  test('a user name that matches no account leaves no audit entry, from the sign-in page or the API (AU-01)', async ({ browser, baseURL, page }) => {
    // It isn't about anyone, so it goes to the application logs instead.
    const typedInUi = `Typed-Pa55word-${randomUUID()}`;
    const typedInApi = `Typed-Pa55word-${randomUUID()}`;

    const signedOut = await browser.newContext({ baseURL, storageState: { cookies: [], origins: [] } });
    const loginPage = new LoginPage(await signedOut.newPage());
    await loginPage.goto();
    await loginPage.signIn(typedInUi, 'any-password');
    await expect(loginPage.error).toBeVisible();

    await expect(async () => {
      const response = await signedOut.request.post('/api/v1/auth/token', { data: { userName: typedInApi, password: 'any-password' } });
      expect(response.status(), 'refused (429 means the sign-in limit: retry)').toBe(401);
    }).toPass({ timeout: 70_000, intervals: [10_000] });
    await signedOut.close();

    const auditLog = new AuditLogPage(page);
    await auditLog.gotoAction(signInFailed);
    await expect(auditLog.resultCount).toBeVisible();
    await expect(auditLog.list).not.toContainText(typedInUi);
    await expect(auditLog.list).not.toContainText(typedInApi);
    // Not just these two: no failed sign-in without an account is in the log at all.
    await expect(auditLog.rowsFor(signInFailed).filter({ hasText: 'Anonymous' })).toHaveCount(0);
  });

  test('a user name that matches an account records the account\'s own name, not the text typed', async ({ browser, baseURL, page }) => {
    // Typed in capitals with spaces around it: the account is found anyway (names are
    // case-insensitive and trimmed), and the entry shows how the account spells its name.
    // A seeded demo account, exempt from lockout (AUTH-05), so a wrong password locks nothing.
    const typed = `  ${users.reviewer.toUpperCase()}  `;

    const signedOut = await browser.newContext({ baseURL, storageState: { cookies: [], origins: [] } });
    const loginPage = new LoginPage(await signedOut.newPage());
    await loginPage.goto();
    await loginPage.signIn(typed, 'wrong-password');
    await expect(loginPage.error).toBeVisible();
    await signedOut.close();

    const auditLog = new AuditLogPage(page);
    await auditLog.gotoAction(signInFailed);
    const entry = auditLog.cells(auditLog.rowsFor(signInFailed).filter({ hasText: users.reviewer }).first());
    await expect(entry.changes).toContainText(`"${users.reviewer}"`);
    await expect(auditLog.list).not.toContainText(users.reviewer.toUpperCase());
  });
});
