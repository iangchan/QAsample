import { type Browser } from '@playwright/test';
import { test, expect } from '@fixtures/test';
import { isoDate, newContract } from '@data/newContract';
import { newUser } from '@data/newUser';
import { authFile, displayNames, users, type Role, type SavedSession } from '@data/users';
import { type Contract, ContractsApi } from '@helpers/contractsApi';
import { requireEnv } from '@helpers/env';
import { closeAll, createUser, sessionAs, signInAs } from '@helpers/sessions';
import { DashboardPage } from '@pages/DashboardPage';
import { type ContractAction, ContractDetailsPage } from '@pages/ContractDetailsPage';

/**
 * The contract lifecycle through the web UI (spec §6): every transition, its rules, and who may
 * take it. Each test creates its own contracts. A contract is taken to the state a test needs
 * through the API, and the step under test is taken in the UI, as the user would.
 *
 * Who may act is checked by the actions each user's page offers, since the page shows only what
 * the user is allowed (BR-01, BR-02, BR-04). The API rejects the same actions (unit tests cover
 * the rules themselves); these tests check that the UI offers what the rules allow.
 *
 * Runs on the real clock. Transitions that depend on dates passing (activation on the start
 * date, expiry, auto-renewal, expiring-soon notices) move the shared clock, so they're in
 * daily-job.isolated.spec.ts.
 */

const password = () => requireEnv('SEED_PASSWORD');

async function api(request: Parameters<typeof ContractsApi.signIn>[0], role: Role | string): Promise<ContractsApi> {
  const userName = role in users ? users[role as Role] : role;
  return ContractsApi.signIn(request, userName, password());
}

/** A seeded account's saved session, open on one contract. */
async function openAs(browser: Browser, baseURL: string | undefined, saved: SavedSession, contract: Contract) {
  const session = await sessionAs(browser, baseURL, saved);
  const details = new ContractDetailsPage(session.page);
  await details.gotoContract(contract.id);
  return { ...session, details };
}

/** A user the test created (no saved session), open on one contract. */
async function openAsUser(browser: Browser, baseURL: string | undefined, userName: string, userPassword: string, contract: Contract) {
  const session = await signInAs(browser, baseURL, userName, userPassword);
  const details = new ContractDetailsPage(session.page);
  await details.gotoContract(contract.id);
  return { ...session, details };
}

function expectActions(details: ContractDetailsPage, expected: ContractAction[], who: string) {
  return expect.poll(() => details.offeredActions(), { message: `actions offered to ${who}` }).toEqual([...expected].sort());
}

test.describe('Draft (LC-01, LC-12, LC-15)', () => {
  test.use({ storageState: authFile('author') });

  test('an Author creates a draft in the UI, edits it, and only they and Admins can see it (RB-04)', async ({ browser, baseURL, contractFormPage, contractDetailsPage }) => {
    const input = newContract({ value: 12_345.67, startDate: isoDate(7), endDate: isoDate(372) });

    await contractFormPage.goto();
    await contractFormPage.submit(input);

    await expect(contractDetailsPage.flashSuccess).toHaveText(/^CTR-\d{4}-\d{4} created as a draft\.$/);
    const ref = (await contractDetailsPage.reference.textContent()) ?? '';
    await expect(contractDetailsPage.status).toHaveText('Draft');
    await expect(contractDetailsPage.title).toHaveText(input.title);
    await expect(contractDetailsPage.value).toHaveText('$12,345.67');
    await expect(contractDetailsPage.startDate).toHaveText(input.startDate);
    await expect(contractDetailsPage.endDate).toHaveText(input.endDate);
    await expect(contractDetailsPage.owner).toHaveText(displayNames.author);
    await expect(contractDetailsPage.requiredApprovals).toHaveText('1');
    await expectActions(contractDetailsPage, ['edit', 'submit', 'delete'], 'the owner');

    await test.step('the owner edits it while it is a draft', async () => {
      await contractDetailsPage.action('edit').click();
      await contractFormPage.submit({ title: `${input.title} (revised)` });
      await expect(contractDetailsPage.flashSuccess).toHaveText('Changes saved.');
      await expect(contractDetailsPage.title).toHaveText(`${input.title} (revised)`);
      await expect(contractDetailsPage.history('contract.created')).toHaveCount(1);
      await expect(contractDetailsPage.history('contract.updated')).toHaveCount(1);
    });

    await test.step('other users can\'t open it; an Admin can, but can\'t act on it', async () => {
      const contract = { id: await contractDetailsPage.contractId(), referenceNumber: ref, status: 'Draft' };
      for (const role of ['viewer', 'reviewer', 'approver'] as Role[]) {
        const other = await openAs(browser, baseURL, role, contract);
        await expect.soft(other.page.getByTestId('status-title'), `${role} opens the draft`).toHaveText('Not Found');
        await other.context.close();
      }
      const admin = await openAs(browser, baseURL, 'admin', contract);
      await expect(admin.details.status).toHaveText('Draft');
      await expect(admin.details.noActions).toBeVisible();
      await admin.context.close();
    });
  });

  test('the owner deletes a draft; it is gone from the list and its page (LC-12)', async ({ page, request, contractDetailsPage, contractListPage }) => {
    const contract = await (await api(request, 'author')).create(newContract());

    await contractDetailsPage.gotoContract(contract.id);
    await contractDetailsPage.deleteDraft();

    await expect(contractListPage.flashSuccess).toHaveText('Draft deleted.');
    await contractListPage.searchFor(contract.referenceNumber);
    await expect(contractListPage.row(contract.referenceNumber)).toHaveCount(0);
    await contractDetailsPage.gotoContract(contract.id);
    await expect(page.getByTestId('status-title')).toHaveText('Not Found');
  });

  test('a draft whose start date has passed can\'t be submitted (LC-02)', async ({ request, contractDetailsPage }) => {
    const contract = await (await api(request, 'author')).create(newContract({ startDate: isoDate(-1) }));

    await contractDetailsPage.gotoContract(contract.id);
    await contractDetailsPage.submitForReview();

    await expect(contractDetailsPage.flashError).toHaveText('The start date can\'t be in the past when submitting for review.');
    await expect(contractDetailsPage.status).toHaveText('Draft');
  });
});

test.describe('Review and approval (LC-02 to LC-07)', () => {
  test('a contract goes from Draft through review and one approval to Active', async ({ browser, baseURL, request }) => {
    const contract = await (await api(request, 'author')).create(newContract());
    const owner = await openAs(browser, baseURL, 'author', contract);
    const reviewer = await openAs(browser, baseURL, 'reviewer', contract);
    const approver = await openAs(browser, baseURL, 'approver', contract);

    await test.step('the owner submits it for review (LC-02)', async () => {
      await owner.details.submitForReview();
      await expect(owner.details.flashSuccess).toHaveText('Submitted for review.');
      await expect(owner.details.status).toHaveText('In Review');
      await expect(owner.details.noActions).toBeVisible();
    });

    await test.step('a Reviewer forwards it with a comment (LC-04)', async () => {
      await reviewer.details.gotoContract(contract.id);
      await expectActions(reviewer.details, ['forward', 'return'], 'the Reviewer');
      await reviewer.details.forward('Terms checked.');
      await expect(reviewer.details.flashSuccess).toHaveText('Forwarded for approval.');
      await expect(reviewer.details.status).toHaveText('Pending Approval');
      await expect(reviewer.details.reviewer).toHaveText(displayNames.reviewer);
      await expect(reviewer.details.reviewComments).toHaveCount(1);
      await expect(reviewer.details.reviewComments.first()).toContainText('forwarded for approval');
      await expect(reviewer.details.reviewComments.first()).toContainText('Terms checked.');
      await expect(reviewer.details.approvalProgress).toHaveText('0 of 1');
      await expect(reviewer.details.noActions).toBeVisible();
    });

    await test.step('an Approver approves it; it starts today, so it is Active at once (LC-06, LC-07)', async () => {
      await approver.details.gotoContract(contract.id);
      await expectActions(approver.details, ['approve', 'reject'], 'the Approver');
      await approver.details.approve('Approved within budget.');
      await expect(approver.details.flashSuccess).toHaveText('Approval recorded.');
      await expect(approver.details.status).toHaveText('Active');
      await expect(approver.details.approvalDecisions).toHaveCount(1);
      await expect(approver.details.approvalDecisions.first()).toContainText(`${displayNames.approver} — approved (round 1)`);
      await expectActions(approver.details, ['terminate'], 'the Approver once Active');
    });

    await test.step('its history records each step', async () => {
      await owner.details.gotoContract(contract.id);
      for (const action of ['contract.created', 'contract.submitted', 'contract.forwarded', 'contract.approved', 'contract.activated']) {
        await expect.soft(owner.details.history(action), action).toHaveCount(1);
      }
    });

    await closeAll(owner, reviewer, approver);
  });

  test('$49,999.99 needs one approval and $50,000.00 needs two (BR-03)', async ({ browser, baseURL, request }) => {
    const author = await api(request, 'author');
    const under = await author.create(newContract({ value: 49_999.99 }));
    const at = await author.create(newContract({ value: 50_000 }));

    const owner = await openAs(browser, baseURL, 'author', under);
    await expect.soft(owner.details.requiredApprovals, '$49,999.99').toHaveText('1');
    await owner.details.gotoContract(at.id);
    await expect.soft(owner.details.requiredApprovals, '$50,000.00').toHaveText('2');
    await owner.context.close();
  });

  test('two approvals must come from two different Approvers (BR-04)', async ({ browser, baseURL, request }) => {
    let contract = await (await api(request, 'author')).create(newContract({ value: 50_000 }));
    contract = await (await api(request, 'author')).submit(contract);
    contract = await (await api(request, 'reviewer')).forward(contract);

    const first = await openAs(browser, baseURL, 'approver', contract);
    await first.details.approve();
    await expect(first.details.flashSuccess).toHaveText('Approval recorded.');
    await expect(first.details.status).toHaveText('Pending Approval');
    await expect(first.details.approvalProgress).toHaveText('1 of 2');
    // An Approver can't approve the same contract twice, nor reject what they approved.
    await expect(first.details.noActions).toBeVisible();

    const second = await openAs(browser, baseURL, 'approver2', contract);
    await expectActions(second.details, ['approve', 'reject'], 'a second Approver');
    await second.details.approve();
    await expect(second.details.status).toHaveText('Active');
    await expect(second.details.approvalDecisions).toHaveCount(2);

    await closeAll(first, second);
  });

  test('two Approvers working from stale pages: the second click is refused, not applied twice', async ({ browser, baseURL, request }) => {
    let contract = await (await api(request, 'author')).create(newContract());
    contract = await (await api(request, 'author')).submit(contract);
    contract = await (await api(request, 'reviewer')).forward(contract);

    // Both open the contract while it still needs its one approval.
    const first = await openAs(browser, baseURL, 'approver', contract);
    const second = await openAs(browser, baseURL, 'approver2', contract);
    await expect(second.details.action('approve')).toBeVisible();

    await first.details.approve();
    await expect(first.details.status).toHaveText('Active');

    await second.details.approve();
    await expect(second.details.flashError).toBeVisible();
    await expect(second.details.status).toHaveText('Active');
    await expect(second.details.approvalDecisions).toHaveCount(1);

    await closeAll(first, second);
  });
});

test.describe('Sending a contract back (LC-03, LC-05, BR-05)', () => {
  test('a Reviewer must say what to change; the owner then edits and resubmits (LC-03)', async ({ browser, baseURL, request }) => {
    let contract = await (await api(request, 'author')).create(newContract());
    contract = await (await api(request, 'author')).submit(contract);
    const reviewer = await openAs(browser, baseURL, 'reviewer', contract);

    await reviewer.details.returnForChanges('');
    await expect(reviewer.details.flashError).toContainText('comment');
    await expect(reviewer.details.status).toHaveText('In Review');

    await reviewer.details.returnForChanges('The end date should match the quote.');
    // It's a draft again, which only its owner can see: the Reviewer goes to their dashboard (UI-07).
    const dashboard = new DashboardPage(reviewer.page);
    await expect(dashboard.flashSuccess).toHaveText(
      `${contract.referenceNumber}: Returned to the author for changes. It's a draft with its owner again, so it's no longer visible to you.`,
    );
    await expect(dashboard.displayName).toHaveText(displayNames.reviewer);
    await expect(dashboard.row('review', contract.referenceNumber)).toHaveCount(0);

    const owner = await openAs(browser, baseURL, 'author', contract);
    await expect(owner.details.status).toHaveText('Draft');
    await expect(owner.details.reviewComments.first()).toContainText('returned for changes');
    await expect(owner.details.reviewComments.first()).toContainText('The end date should match the quote.');
    await expectActions(owner.details, ['edit', 'submit', 'delete'], 'the owner of a returned draft');
    await owner.details.submitForReview();
    await expect(owner.details.status).toHaveText('In Review');

    await closeAll(reviewer, owner);
  });

  test('one rejection sends it back to Draft, even after an approval, and the next round starts from zero (BR-05)', async ({ browser, baseURL, request }) => {
    const author = await api(request, 'author');
    const reviewerApi = await api(request, 'reviewer');
    let contract = await author.create(newContract({ value: 75_000 }));
    contract = await author.submit(contract);
    contract = await reviewerApi.forward(contract);
    contract = await (await api(request, 'approver')).approve(contract);

    const rejecter = await openAs(browser, baseURL, 'approver2', contract);
    await expect(rejecter.details.approvalProgress).toHaveText('1 of 2');
    await rejecter.details.reject('');
    await expect(rejecter.details.flashError).toContainText('comment');
    await expect(rejecter.details.status).toHaveText('Pending Approval');

    await rejecter.details.reject('Value is over the approved budget.');
    const dashboard = new DashboardPage(rejecter.page);
    await expect(dashboard.flashSuccess).toHaveText(
      `${contract.referenceNumber}: Rejected and returned to Draft. It's a draft with its owner again, so it's no longer visible to you.`,
    );
    await expect(dashboard.row('approval', contract.referenceNumber)).toHaveCount(0);

    const owner = await openAs(browser, baseURL, 'author', contract);
    await expect(owner.details.status).toHaveText('Draft');
    await expect(owner.page.locator('[data-testid="approval-decision"][data-decision="Rejected"]')).toContainText('Value is over the approved budget.');
    await expect(owner.page.locator('[data-testid="approval-decision"][data-decision="Approved"]')).toHaveCount(1);

    // Resubmitted and forwarded: round 2, and the earlier approval no longer counts.
    contract = await author.submit(contract);
    contract = await reviewerApi.forward(contract);
    const approver = await openAs(browser, baseURL, 'approver', contract);
    await expect(approver.details.approvalProgress).toHaveText('0 of 2');
    await expectActions(approver.details, ['approve', 'reject'], 'the Approver who approved round 1');

    await closeAll(rejecter, owner, approver);
  });
});

test.describe('Separation of duties (BR-01, BR-02)', () => {
  test('an owner who is also an Approver can\'t approve or reject their own contract (BR-01)', async ({ browser, baseURL, request }) => {
    const owner = await api(request, 'author.approver');
    let contract = await owner.create(newContract());
    contract = await owner.submit(contract);
    contract = await (await api(request, 'reviewer')).forward(contract);

    const ownerPage = await openAs(browser, baseURL, 'authorApprover', contract);
    await expect(ownerPage.details.status).toHaveText('Pending Approval');
    await expect(ownerPage.details.noActions).toBeVisible();

    const approver = await openAs(browser, baseURL, 'approver', contract);
    await expectActions(approver.details, ['approve', 'reject'], 'another Approver');
    await approver.details.approve();

    // Nor terminate it once Active.
    await ownerPage.details.gotoContract(contract.id);
    await expect(ownerPage.details.status).toHaveText('Active');
    await expect(ownerPage.details.noActions).toBeVisible();

    await closeAll(ownerPage, approver);
  });

  test('the Reviewer who forwarded a contract can\'t also approve it, even as an Approver (BR-02)', async ({ browser, baseURL, request }) => {
    const reviewerApprover = newUser(['Reviewer', 'Approver']);
    await createUser(browser, baseURL, reviewerApprover);
    let contract = await (await api(request, 'author')).create(newContract());
    contract = await (await api(request, 'author')).submit(contract);

    const forwarder = await openAsUser(browser, baseURL, reviewerApprover.userName, reviewerApprover.password, contract);
    await forwarder.details.forward();
    await expect(forwarder.details.status).toHaveText('Pending Approval');
    await expect(forwarder.details.noActions).toBeVisible();

    const approver = await openAs(browser, baseURL, 'approver', contract);
    await expectActions(approver.details, ['approve', 'reject'], 'an Approver who didn\'t forward it');

    await closeAll(forwarder, approver);
  });
});

test.describe('Ending and renewing (LC-08, LC-09, LC-11, LC-13, BR-07, BR-10)', () => {
  async function activeContract(request: Parameters<typeof ContractsApi.signIn>[0], overrides: Parameters<typeof newContract>[0] = {}) {
    return (await api(request, 'author')).createActive(newContract(overrides), await api(request, 'reviewer'), await api(request, 'approver'));
  }

  test('an Approver terminates an active contract with a reason, and then nobody can act on it (LC-09, LC-13)', async ({ browser, baseURL, request }) => {
    const contract = await activeContract(request);
    const approver = await openAs(browser, baseURL, 'approver', contract);

    await approver.details.terminate('Too short');
    await expect(approver.details.flashError).toHaveText('A termination reason of 10–1000 characters is required.');
    await expect(approver.details.status).toHaveText('Active');

    await approver.details.terminate('Supplier ceased trading.');
    await expect(approver.details.flashSuccess).toHaveText('Contract terminated.');
    await expect(approver.details.status).toHaveText('Terminated');
    await expect(approver.details.terminationReason).toHaveText('Supplier ceased trading.');
    await expect(approver.details.noActions).toBeVisible();

    const owner = await openAs(browser, baseURL, 'author', contract);
    await expect(owner.details.noActions).toBeVisible();

    await closeAll(approver, owner);
  });

  test('an approved contract that hasn\'t started yet waits as Approved, and can be cancelled (LC-06, LC-08)', async ({ browser, baseURL, request }) => {
    const contract = await activeContract(request, { startDate: isoDate(10), endDate: isoDate(375) });
    const approver = await openAs(browser, baseURL, 'approver', contract);

    await expect(approver.details.status).toHaveText('Approved');
    await expectActions(approver.details, ['terminate'], 'an Approver');
    await approver.details.terminate('Project cancelled before the start date.');
    await expect(approver.details.status).toHaveText('Terminated');

    await approver.context.close();
  });

  test('an Approver renews a manual-renewal contract while it is expiring soon (BR-07)', async ({ browser, baseURL, request }) => {
    // Ends in 10 days with 30 days' notice: expiring soon from the start (BR-08).
    const contract = await activeContract(request, { endDate: isoDate(10), renewalType: 'Manual', renewalNoticeDays: 30 });
    const approver = await openAs(browser, baseURL, 'approver', contract);
    await expect(approver.details.expiringBadge).toBeVisible();
    await expectActions(approver.details, ['renew', 'terminate'], 'an Approver');

    await approver.details.renew(isoDate(10));
    await expect(approver.details.flashError).toHaveText('The new end date must be after the current end date.');
    await expect(approver.details.endDate).toHaveText(isoDate(10));

    await approver.details.renew(isoDate(375));
    await expect(approver.details.flashSuccess).toHaveText('Contract renewed.');
    await expect(approver.details.endDate).toHaveText(isoDate(375));
    await expect(approver.details.expiringBadge).toHaveCount(0);
    await expect(approver.details.history('contract.renewed')).toHaveCount(1);
    // No longer expiring soon, so no longer renewable.
    await expectActions(approver.details, ['terminate'], 'an Approver after renewing');

    await approver.context.close();
  });

  test('only manual-renewal contracts can be renewed by hand, and only by an Approver who isn\'t the owner (BR-01, BR-10)', async ({ browser, baseURL, request }) => {
    const none = await activeContract(request, { endDate: isoDate(10), renewalType: 'None', renewalNoticeDays: 30 });
    const auto = await activeContract(request, { endDate: isoDate(10), renewalType: 'Auto', renewalNoticeDays: 30 });

    const approver = await openAs(browser, baseURL, 'approver', none);
    await expect(approver.details.expiringBadge).toBeVisible();
    await expectActions(approver.details, ['terminate'], 'an Approver, renewal None');
    await approver.details.gotoContract(auto.id);
    await expectActions(approver.details, ['terminate'], 'an Approver, renewal Auto');

    const viewer = await openAs(browser, baseURL, 'viewer', none);
    await expect(viewer.details.status).toHaveText('Active');
    await expect(viewer.details.noActions).toBeVisible();

    await closeAll(approver, viewer);
  });
});
