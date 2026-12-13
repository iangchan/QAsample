import { type Browser } from '@playwright/test';
import { test, expect } from '@fixtures/test';
import { isoDate, newContract } from '@data/newContract';
import { newUser, type NewUserData } from '@data/newUser';
import { authFile, displayNames, roles, users, type Role } from '@data/users';
import { ContractsApi } from '@helpers/contractsApi';
import { requireEnv } from '@helpers/env';
import { ContractListPage } from '@pages/ContractListPage';
import { DashboardPage, dashboardSections, type DashboardSection } from '@pages/DashboardPage';
import { LoginPage } from '@pages/LoginPage';
import { NewUserPage } from '@pages/admin/NewUserPage';

/**
 * Dashboard (spec §9.3, UI-05): how many contracts wait on me; my drafts, awaiting my
 * review/approval and expiring soon, each with its total and a "View all" link.
 *
 * Two kinds of test, as for the user list (case study 0004):
 * - completeness: every role sees exactly the sections its work needs, and no list hides
 *   work without saying so;
 * - transitions: a contract the test creates moves between the lists and counts as it's worked.
 * Contracts are arranged through the API; what's asserted is what the dashboard shows. This is
 * the only spec that creates contracts, so the counts it compares before and after are stable.
 */

/** The sections each role's dashboard shows. Everyone sees what's expiring soon. */
const sectionsFor: Record<Role, DashboardSection[]> = {
  viewer: ['expiring'],
  author: ['drafts', 'expiring'],
  reviewer: ['review', 'expiring'],
  approver: ['approval', 'expiring'],
  admin: ['expiring'],
};

/** The sections that hold work waiting on the user, and so make up the "waiting on you" count. */
const queues: DashboardSection[] = ['drafts', 'review', 'approval'];

const DASHBOARD_ROWS = 5;

/** Opens a signed-out browser context, signs in through the UI and returns the dashboard. */
async function signInElsewhere(browser: Browser, baseURL: string | undefined, userName: string, password: string) {
  const context = await browser.newContext({ baseURL, storageState: { cookies: [], origins: [] } });
  const page = await context.newPage();
  const login = new LoginPage(page);
  await login.goto();
  await login.signIn(userName, password);
  const dashboard = new DashboardPage(page);
  await expect(dashboard.displayName).toBeVisible();
  return { context, page, dashboard };
}

/** Opens a browser context signed in as one of the seeded roles, on the dashboard. */
async function dashboardAs(browser: Browser, baseURL: string | undefined, role: Role) {
  const context = await browser.newContext({ baseURL, storageState: authFile(role) });
  const page = await context.newPage();
  const dashboard = new DashboardPage(page);
  await dashboard.goto();
  return { context, page, dashboard };
}

/** Creates a user through the admin UI, in its own admin context. */
async function createUser(browser: Browser, baseURL: string | undefined, user: NewUserData) {
  const context = await browser.newContext({ baseURL, storageState: authFile('admin') });
  const newUserPage = new NewUserPage(await context.newPage());
  await newUserPage.goto();
  await newUserPage.create(user);
  await expect(newUserPage.flashSuccess).toHaveText(`User ${user.userName} created.`);
  await context.close();
}

/** Each visible section's rows, total and "showing" note agree; hidden sections are absent. */
async function expectSections(dashboard: DashboardPage, visible: DashboardSection[]) {
  for (const section of dashboardSections) {
    if (!visible.includes(section)) {
      await expect.soft(dashboard.section(section), `${section} section`).toHaveCount(0);
      continue;
    }

    await expect.soft(dashboard.section(section), `${section} section`).toBeVisible();
    const total = await dashboard.total(section);
    const shown = await dashboard.rows(section).count();
    expect.soft(shown, `${section}: rows shown`).toBe(Math.min(total, DASHBOARD_ROWS));
    // UI-05: never hide work silently.
    await expect.soft(dashboard.more(section), `${section}: "showing N of M"`).toHaveCount(total > shown ? 1 : 0);
    await expect.soft(dashboard.viewAll(section), `${section}: View all`).toHaveCount(total > 0 ? 1 : 0);
  }

  const queued = visible.filter((s) => queues.includes(s));
  if (queued.length === 0) {
    await expect.soft(dashboard.waiting, 'waiting on you').toHaveCount(0);
  } else {
    let sum = 0;
    for (const section of queued) {
      sum += await dashboard.total(section);
    }
    expect.soft(await dashboard.waitingTotal(), 'waiting on you = sum of my lists').toBe(sum);
  }
}

test.describe('Dashboard sections', () => {
  for (const role of roles) {
    test(`${role} sees their name and only the sections for their role`, async ({ browser, baseURL }) => {
      const { context, dashboard } = await dashboardAs(browser, baseURL, role);

      await expect(dashboard.displayName).toHaveText(displayNames[role]);
      await expectSections(dashboard, sectionsFor[role]);
      await context.close();
    });
  }

  test('a user with two roles sees the sections of both (Author + Approver)', async ({ browser, baseURL }) => {
    const { context, dashboard } = await signInElsewhere(browser, baseURL, 'author.approver', requireEnv('SEED_PASSWORD'));

    await expect(dashboard.displayName).toHaveText('Dana Dual-Role');
    await expectSections(dashboard, ['drafts', 'approval', 'expiring']);
    await context.close();
  });

  test('a new Author with no contracts has nothing waiting', async ({ browser, baseURL }) => {
    const author = newUser(['Author']);
    await createUser(browser, baseURL, author);
    const { context, dashboard } = await signInElsewhere(browser, baseURL, author.userName, author.password);

    await expect(dashboard.waiting).toHaveText('0 contracts are waiting on you.');
    await expect(dashboard.count('drafts')).toHaveText('0');
    await expect(dashboard.emptyMessage('drafts')).toHaveText('You have no drafts.');
    await expect(dashboard.viewAll('drafts')).toHaveCount(0);
    await expect(dashboard.unread).toHaveCount(0);
    await context.close();
  });
});

test.describe('Expiring soon (BR-08)', () => {
  test.use({ storageState: authFile('viewer') });

  test('lists only Active contracts, soonest end date first', async ({ dashboardPage }) => {
    await dashboardPage.goto();

    const rows = dashboardPage.rows('expiring');
    await expect(rows.first()).toBeVisible();
    for (const status of await rows.getByTestId('contract-status').allTextContents()) {
      expect.soft(status).toBe('Active');
    }

    const endDates = await rows.locator('td:nth-child(5)').allTextContents();
    expect(endDates).toEqual([...endDates].sort());
  });

  test('View all opens every expiring contract in the contract list', async ({ dashboardPage, contractListPage }) => {
    await dashboardPage.goto();
    const total = await dashboardPage.total('expiring');

    await dashboardPage.viewAll('expiring').click();

    await expect(contractListPage.resultCount).toHaveText(`${total} contract${total === 1 ? '' : 's'}`);
    for (const status of await contractListPage.column('contract-status')) {
      expect.soft(status).toBe('Active');
    }
  });
});

test.describe('Dashboard follows a contract through review and approval (UI-05)', () => {
  test('the contract moves between the lists and the counts as it is worked', async ({ browser, baseURL, request }) => {
    test.setTimeout(150_000);

    // A new Author, so their drafts and "waiting on you" hold only what this test creates.
    const author = newUser(['Author']);
    await createUser(browser, baseURL, author);
    const owner = await signInElsewhere(browser, baseURL, author.userName, author.password);
    const reviewer = await dashboardAs(browser, baseURL, 'reviewer');
    const approver = await dashboardAs(browser, baseURL, 'approver');
    const otherAuthor = await dashboardAs(browser, baseURL, 'author');
    const viewer = await dashboardAs(browser, baseURL, 'viewer');

    const password = requireEnv('SEED_PASSWORD');
    const asOwner = await ContractsApi.signIn(request, author.userName, author.password);
    const asReviewer = await ContractsApi.signIn(request, users.reviewer, password);
    const asApprover = await ContractsApi.signIn(request, users.approver, password);

    const reviewBefore = await reviewer.dashboard.total('review');
    const approvalBefore = await approver.dashboard.total('approval');

    // Ends in 5 days with 30 days' notice, so once Active it's expiring soon.
    let contract = await asOwner.create(newContract({ endDate: isoDate(5) }));
    const ref = contract.referenceNumber;

    await test.step('Draft: waits on its owner only (SR-05)', async () => {
      await owner.dashboard.goto();
      await expect(owner.dashboard.row('drafts', ref).getByTestId('contract-status')).toHaveText('Draft');
      await expect(owner.dashboard.count('drafts')).toHaveText('1');
      await expect(owner.dashboard.waiting).toHaveText('1 contract is waiting on you.');
      await otherAuthor.dashboard.goto();
      await expect(otherAuthor.dashboard.row('drafts', ref)).toHaveCount(0);
    });

    contract = await asOwner.submit(contract);
    await test.step('In review: off the owner\'s list, onto the Reviewer\'s', async () => {
      await owner.dashboard.goto();
      await expect(owner.dashboard.row('drafts', ref)).toHaveCount(0);
      await expect(owner.dashboard.waiting).toHaveText('0 contracts are waiting on you.');

      await reviewer.dashboard.goto();
      await expect(reviewer.dashboard.count('review')).toHaveText(String(reviewBefore + 1));
      await reviewer.dashboard.viewAll('review').click();
      const list = new ContractListPage(reviewer.page);
      await expect(list.queueFilter).toHaveValue('Review');
      await expect(list.row(ref).getByTestId('contract-status')).toHaveText('In review');
    });

    contract = await asReviewer.forward(contract);
    await test.step('Pending approval: off the Reviewer\'s list, onto the Approver\'s', async () => {
      await reviewer.dashboard.goto();
      await expect(reviewer.dashboard.count('review')).toHaveText(String(reviewBefore));
      await expect(reviewer.dashboard.row('review', ref)).toHaveCount(0);

      await approver.dashboard.goto();
      await expect(approver.dashboard.count('approval')).toHaveText(String(approvalBefore + 1));
      await approver.dashboard.viewAll('approval').click();
      const list = new ContractListPage(approver.page);
      await expect(list.queueFilter).toHaveValue('Approval');
      await expect(list.row(ref).getByTestId('contract-status')).toHaveText('Pending approval');
    });

    contract = await asApprover.approve(contract);
    await test.step('Active: off the Approver\'s list, the owner is told, and it shows as expiring soon', async () => {
      await approver.dashboard.goto();
      await expect(approver.dashboard.count('approval')).toHaveText(String(approvalBefore));
      await owner.dashboard.goto();
      await expect(owner.dashboard.unread).toContainText('1 unread notification');
      await viewer.dashboard.goto();
      await expect(viewer.dashboard.row('expiring', ref).getByTestId('contract-status')).toHaveText('Active');
    });

    for (const { context } of [owner, reviewer, approver, otherAuthor, viewer]) {
      await context.close();
    }
  });
});

test.describe('Past contracts and search (SR-01)', () => {
  test.use({ storageState: authFile('viewer') });

  test('the dashboard links to past contracts: only expired and terminated ones', async ({ dashboardPage, contractListPage }) => {
    await dashboardPage.goto();
    await dashboardPage.pastContracts.click();

    await expect(contractListPage.rows.first()).toBeVisible();
    for (const status of await contractListPage.column('contract-status')) {
      expect.soft(['Expired', 'Terminated']).toContain(status);
    }
  });

  test('filters combine to find an old contract, as for an audit', async ({ contractListPage }) => {
    await contractListPage.goto();
    await contractListPage.statusFilter.selectOption(['Expired', 'Terminated']);
    await contractListPage.ownerFilter.selectOption({ label: 'Arlo Author' });
    await contractListPage.endFrom.fill('2020-01-01');
    await contractListPage.endTo.fill(isoDate(0));
    await contractListPage.applyFilters.click();

    await expect(contractListPage.rows.first()).toBeVisible();
    for (const owner of await contractListPage.column('contract-owner')) {
      expect.soft(owner).toBe('Arlo Author');
    }
    for (const status of await contractListPage.column('contract-status')) {
      expect.soft(['Expired', 'Terminated']).toContain(status);
    }
    for (const end of await contractListPage.column('contract-end')) {
      expect.soft(end >= '2020-01-01' && end <= isoDate(0), `ends ${end}`).toBe(true);
    }
    // The filters stay applied, so the search can be refined.
    await expect(contractListPage.ownerFilter.locator('option:checked')).toHaveText('Arlo Author');
  });

  test('deactivated owners can still be chosen, so their contracts stay findable', async ({ contractListPage }) => {
    await contractListPage.goto();

    await expect(contractListPage.ownerFilter.locator('option', { hasText: 'Abby Author (deactivated)' })).toHaveCount(1);
  });

  test('a date range that ends before it begins is rejected', async ({ contractListPage }) => {
    await contractListPage.goto();
    await contractListPage.endFrom.fill(isoDate(0));
    await contractListPage.endTo.fill(isoDate(-1));
    await contractListPage.applyFilters.click();

    await expect(contractListPage.filterErrors).toContainText('The end date range ends before it begins.');
    // The form keeps what was typed, so the user can correct it.
    await expect(contractListPage.endFrom).toHaveValue(isoDate(0));
    await expect(contractListPage.endTo).toHaveValue(isoDate(-1));
    await expect(contractListPage.rows.first()).toBeVisible();
  });
});
