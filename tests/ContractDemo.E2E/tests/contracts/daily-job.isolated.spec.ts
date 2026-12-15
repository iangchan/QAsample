import { type APIRequestContext } from '@playwright/test';
import { test, expect } from '@fixtures/test';
import { addDays, isoDate, newContract } from '@data/newContract';
import { baseURL } from '@data/environment';
import { savedSessions, users } from '@data/users';
import { type Contract, ContractsApi, type ContractInput } from '@helpers/contractsApi';
import { requireEnv } from '@helpers/env';
import { closeAll, saveSession, signInAs, type Session } from '@helpers/sessions';
import { TestHooks } from '@helpers/testHooks';
import { ContractDetailsPage } from '@pages/ContractDetailsPage';
import { NotificationsPage } from '@pages/NotificationsPage';

/**
 * What happens as dates pass (spec §6.2, §6.3): activation on the start date, the expiring-soon
 * notice, expiry and auto-renewal, all done by the daily job (JOB-01).
 *
 * Isolated (npm run test:isolated): the tests move the app's clock, which every replica and
 * every other test shares (TH-04), and the daily job processes every contract, not just these.
 * The data is reset first, and each test works on its own stretch of dates far apart from the
 * others', because the job runs at most once per date (JOB-02).
 */

test.describe.configure({ mode: 'serial' });

const password = () => requireEnv('SEED_PASSWORD');

let request: APIRequestContext;
let hooks: TestHooks;
let api: { owner: ContractsApi; dualOwner: ContractsApi; reviewer: ContractsApi; approver: ContractsApi };
let ui: { owner: Session; dualOwner: Session; reviewer: Session; approver: Session; approver2: Session };

test.beforeAll(async ({ playwright, browser }, testInfo) => {
  testInfo.setTimeout(300_000);
  request = await playwright.request.newContext({ baseURL });
  hooks = new TestHooks(request, requireEnv('TEST_HOOKS_KEY'));

  // Another isolated test may just have used up this machine's sign-in allowance (AUTH-06).
  await expect(async () => {
    const response = await request.post('/api/v1/auth/token', { data: { userName: users.viewer, password: password() } });
    expect(response.status(), 'sign-in allowed again').toBe(200);
  }).toPass({ timeout: 120_000, intervals: [5_000] });

  await hooks.resetClock();
  await hooks.reset();

  // The reset re-created every user, which signed out the sessions auth.setup.ts saved. Save
  // them again, so specs run afterwards without setup (UI mode, a single spec) still work.
  for (const session of savedSessions) {
    await saveSession(browser, baseURL, session);
  }

  // Signed in once for the whole file, to stay well inside the sign-in limit.
  api = {
    owner: await ContractsApi.signIn(request, users.author, password()),
    dualOwner: await ContractsApi.signIn(request, 'author.approver', password()),
    reviewer: await ContractsApi.signIn(request, users.reviewer, password()),
    approver: await ContractsApi.signIn(request, users.approver, password()),
  };
  ui = {
    owner: await signInAs(browser, baseURL, users.author, password()),
    dualOwner: await signInAs(browser, baseURL, 'author.approver', password()),
    reviewer: await signInAs(browser, baseURL, users.reviewer, password()),
    approver: await signInAs(browser, baseURL, users.approver, password()),
    approver2: await signInAs(browser, baseURL, 'approver2', password()),
  };
});

test.afterAll(async () => {
  await hooks?.resetClock();
  if (ui) await closeAll(...Object.values(ui));
  await request?.dispose();
});

/** Sets the app's clock to noon UTC on a date. */
async function today(date: string): Promise<void> {
  await hooks.setClock(new Date(`${date}T12:00:00Z`));
}

/** Moves the clock to a date and runs the daily job for it. */
async function runJobOn(date: string): Promise<void> {
  await today(date);
  await hooks.runDailyJob();
}

async function approved(owner: ContractsApi, input: ContractInput): Promise<Contract> {
  return owner.createActive(input, api.reviewer, api.approver);
}

async function details(session: Session, contract: Contract): Promise<ContractDetailsPage> {
  const page = new ContractDetailsPage(session.page);
  await page.gotoContract(contract.id);
  return page;
}

async function inbox(session: Session): Promise<NotificationsPage> {
  const page = new NotificationsPage(session.page);
  await page.goto();
  return page;
}

test('an approved contract that starts later becomes Active on its start date (LC-07)', async () => {
  const day0 = isoDate(100);
  await today(day0);
  const contract = await approved(api.owner, newContract({ startDate: addDays(day0, 3), endDate: addDays(day0, 368) }));

  await expect((await details(ui.owner, contract)).status).toHaveText('Approved');
  await expect((await inbox(ui.owner)).about(contract.referenceNumber, 'contract.approved')).toContainText(`${contract.referenceNumber} was approved.`);

  await runJobOn(addDays(day0, 2));
  await expect((await details(ui.owner, contract)).status, 'the day before it starts').toHaveText('Approved');

  await runJobOn(addDays(day0, 3));
  const page = await details(ui.owner, contract);
  await expect(page.status, 'on its start date').toHaveText('Active');
  await expect(page.history('contract.activated')).toHaveCount(1);
});

test('expiring soon: the owner and every Approver are told once, however often the job runs (BR-08, BR-09, JOB-02)', async () => {
  const day0 = isoDate(200);
  await today(day0);
  // 20-day term with 10 days' notice: expiring soon from day 10. The owner is also an Approver.
  const contract = await approved(api.dualOwner, newContract({ startDate: day0, endDate: addDays(day0, 20), renewalNoticeDays: 10, renewalType: 'Manual' }));
  const ref = contract.referenceNumber;
  const message = `${ref} ends on ${addDays(day0, 20)}.`;

  await runJobOn(addDays(day0, 9));
  await expect((await details(ui.approver, contract)).expiringBadge, 'day 9').toHaveCount(0);
  await expect((await inbox(ui.approver)).about(ref, 'contract.expiring_soon'), 'day 9').toHaveCount(0);

  await runJobOn(addDays(day0, 10));
  await expect((await details(ui.approver, contract)).expiringBadge, 'day 10').toBeVisible();
  for (const [session, who] of [[ui.dualOwner, 'the owner (also an Approver)'], [ui.approver, 'approver1'], [ui.approver2, 'approver2']] as const) {
    const notices = (await inbox(session)).about(ref, 'contract.expiring_soon');
    await expect.soft(notices, who).toHaveCount(1);
    await expect.soft(notices, who).toContainText(message);
  }
  await expect.soft((await inbox(ui.reviewer)).about(ref, 'contract.expiring_soon'), 'a Reviewer').toHaveCount(0);

  await test.step('running the job again the same day, or the next day, sends no more', async () => {
    await hooks.runDailyJob();
    await runJobOn(addDays(day0, 11));
    await expect((await inbox(ui.approver)).about(ref, 'contract.expiring_soon')).toHaveCount(1);
    await expect((await inbox(ui.dualOwner)).about(ref, 'contract.expiring_soon')).toHaveCount(1);
  });
});

test('a contract with no renewal expires the day after its end date, and the owner is told (LC-10)', async () => {
  const day0 = isoDate(300);
  await today(day0);
  const contract = await approved(api.owner, newContract({ startDate: day0, endDate: addDays(day0, 5), renewalType: 'None', renewalNoticeDays: 0 }));

  await runJobOn(addDays(day0, 5));
  await expect((await details(ui.owner, contract)).status, 'on its end date').toHaveText('Active');

  await runJobOn(addDays(day0, 6));
  const page = await details(ui.owner, contract);
  await expect(page.status, 'the day after').toHaveText('Expired');
  // Recorded by the job itself, with no user as the actor (JOB-04, AU-01).
  const expired = (await api.owner.history(contract)).find((e) => e.action === 'contract.expired');
  expect(expired?.actorUserId).toBeNull();
  expect(expired?.changes ? JSON.parse(expired.changes) : null).toEqual({ from: 'Active', to: 'Expired' });
  await expect((await inbox(ui.owner)).about(contract.referenceNumber, 'contract.expired')).toHaveText(new RegExp(`${contract.referenceNumber} has expired\\.`));
  // Expired is final (LC-13).
  await expect((await details(ui.approver, contract)).noActions).toBeVisible();
});

test('auto-renewal extends the term by its original length instead of expiring (BR-06)', async () => {
  const day0 = isoDate(400);
  await today(day0);
  const contract = await approved(api.owner, newContract({ startDate: day0, endDate: addDays(day0, 30), renewalType: 'Auto', renewalNoticeDays: 5 }));

  await runJobOn(addDays(day0, 31));
  let page = await details(ui.owner, contract);
  await expect(page.status).toHaveText('Active');
  await expect(page.endDate).toHaveText(addDays(day0, 60));
  await expect(page.history('contract.auto_renewed')).toHaveCount(1);

  await test.step('the next renewal adds the original 30 days again, not the grown term', async () => {
    await runJobOn(addDays(day0, 61));
    page = await details(ui.owner, contract);
    await expect(page.endDate).toHaveText(addDays(day0, 90));
  });
  await expect((await inbox(ui.owner)).about(contract.referenceNumber, 'contract.expired')).toHaveCount(0);
});

test('once its end date has passed, a contract can\'t be forwarded or approved, only returned to Draft (BR-11)', async () => {
  const day0 = isoDate(600);
  await today(day0);
  const end = addDays(day0, 5);
  const toForward = await api.owner.submit(await api.owner.create(newContract({ startDate: day0, endDate: end })));
  const toApprove = await api.owner.submit(await api.owner.create(newContract({ startDate: day0, endDate: end })));

  const refusal = 'The contract\'s end date has passed. Return it to Draft and correct the dates.';

  // On the end date itself both steps are still allowed. The pages stay open overnight.
  await today(end);
  const forwarding = await details(ui.reviewer, toForward);
  await expect(forwarding.action('forward'), 'Forward, on the end date').toBeVisible();
  await api.reviewer.forward(toApprove);
  const approving = new ContractDetailsPage(ui.approver.page);
  await approving.gotoContract(toApprove.id);
  await expect(approving.action('approve'), 'Approve, on the end date').toBeVisible();

  await today(addDays(end, 1));

  await test.step('the day after, a Reviewer\'s page opened earlier can\'t forward it', async () => {
    await forwarding.forward();
    await expect(forwarding.flashError).toHaveText(refusal);
    await expect(forwarding.status).toHaveText('In review');
    await expect(forwarding.history('contract.forwarded')).toHaveCount(0);
  });

  await test.step('nor can an Approver\'s page approve one already forwarded', async () => {
    await approving.approve();
    await expect(approving.flashError).toHaveText(refusal);
    await expect(approving.status).toHaveText('Pending approval');
    await expect(approving.approvalDecisions).toHaveCount(0);
  });

  await test.step('pages opened now no longer offer Forward or Approve: only the way back to Draft', async () => {
    await expect.poll(async () => (await details(ui.reviewer, toForward)).offeredActions(), { message: 'Reviewer' }).toEqual(['return']);
    await expect.poll(async () => (await details(ui.approver, toApprove)).offeredActions(), { message: 'Approver' }).toEqual(['reject']);
  });

  await test.step('the API refuses both with 409', async () => {
    for (const [who, contract, action] of [[api.reviewer, toForward, 'forward'], [api.approver, toApprove, 'approve']] as const) {
      const response = await who.send('POST', `/api/v1/contracts/${contract.id}/${action}`, {});
      expect.soft(response.status(), action).toBe(409);
      expect.soft(await response.json(), action).toMatchObject({ code: 'contract.end_date_passed' });
    }
  });

  await test.step('returned to Draft, the owner can correct the dates', async () => {
    const page = await details(ui.reviewer, toForward);
    await page.returnForChanges('The end date has passed; please correct the dates.');
    await expect(page.flashSuccess).toBeVisible();
    const owner = await details(ui.owner, toForward);
    await expect(owner.status).toHaveText('Draft');
    await expect(owner.action('edit')).toBeVisible();
  });
});

test('auto-renewal stops at the 10-year limit: the contract expires instead (BR-06)', async () => {
  const day0 = isoDate(500);
  await today(day0);
  // A 6-year term: one renewal would make it 12 years.
  const end = addDays(day0, 6 * 365);
  const contract = await approved(api.owner, newContract({ startDate: day0, endDate: end, renewalType: 'Auto', renewalNoticeDays: 30 }));

  await runJobOn(addDays(end, 1));
  const page = await details(ui.owner, contract);
  await expect(page.status).toHaveText('Expired');
  await expect(page.endDate).toHaveText(end);
});
