import { type Browser } from '@playwright/test';
import { test, expect } from '@fixtures/test';
import { isoDate, newContract } from '@data/newContract';
import { newUser, type NewUserData } from '@data/newUser';
import { users, type SavedSession } from '@data/users';
import { type Contract, ContractsApi } from '@helpers/contractsApi';
import { requireEnv } from '@helpers/env';
import { closeAll, createUser, sessionAs, signInAs, type Session } from '@helpers/sessions';
import { DashboardPage } from '@pages/DashboardPage';
import { ContractDetailsPage } from '@pages/ContractDetailsPage';
import { NotificationsPage, type NotificationType } from '@pages/NotificationsPage';

/**
 * In-app notifications (spec §6 "Effects", §9.3): each lifecycle step tells the people who must
 * act next, or the owner what happened, exactly once; nobody else.
 *
 * Other tests run in parallel and notify the same seeded Reviewers and Approvers, so assertions
 * about a seeded user look only at notifications about this test's contract. Owners are new
 * users the test creates, so their whole notification list and unread count are exact.
 * The date-driven notices (expiring soon, expired) are in daily-job.isolated.spec.ts.
 * Email notifications are a future feature (spec §1.2): for now they're in-app only.
 */

const password = () => requireEnv('SEED_PASSWORD');

type Inbox = Session & { notifications: NotificationsPage };

async function inboxAs(browser: Browser, baseURL: string | undefined, saved: SavedSession): Promise<Inbox> {
  const session = await sessionAs(browser, baseURL, saved);
  return { ...session, notifications: new NotificationsPage(session.page) };
}

async function inboxOf(browser: Browser, baseURL: string | undefined, userName: string, userPassword: string): Promise<Inbox> {
  const session = await signInAs(browser, baseURL, userName, userPassword);
  return { ...session, notifications: new NotificationsPage(session.page) };
}

/** Opens the inbox and checks how many notifications of a type it has about a contract. */
async function expectNotified(inbox: Inbox, contract: Contract, type: NotificationType, count: number, who: string) {
  await inbox.notifications.goto();
  await expect.soft(inbox.notifications.about(contract.referenceNumber, type), `${who}: ${type}`).toHaveCount(count);
}

/** A new Author who owns this test's contracts, so everything in their inbox is from this test. */
async function newOwner(browser: Browser, baseURL: string | undefined, request: Parameters<typeof ContractsApi.signIn>[0]) {
  const owner: NewUserData = newUser(['Author']);
  await createUser(browser, baseURL, owner);
  const api = await ContractsApi.signIn(request, owner.userName, owner.password);
  const inbox = await inboxOf(browser, baseURL, owner.userName, owner.password);
  return { owner, api, inbox };
}

test.describe('Who is told what (spec §6)', () => {
  test('each step tells the people who act next, once, and nobody else', async ({ browser, baseURL, request }) => {
    test.setTimeout(120_000);
    const { api: asOwner, inbox: owner } = await newOwner(browser, baseURL, request);
    const asReviewer = await ContractsApi.signIn(request, users.reviewer, password());
    const asApprover = await ContractsApi.signIn(request, users.approver, password());
    const reviewer = await inboxAs(browser, baseURL, 'reviewer');
    const approver = await inboxAs(browser, baseURL, 'approver');
    const approver2 = await inboxAs(browser, baseURL, 'approver2');
    const authorApprover = await inboxAs(browser, baseURL, 'authorApprover');
    const viewer = await inboxAs(browser, baseURL, 'viewer');
    const otherAuthor = await inboxAs(browser, baseURL, 'author');

    let contract = await asOwner.create(newContract());
    await expectNotified(reviewer, contract, 'contract.submitted', 0, 'a Reviewer, while it is a draft');

    contract = await asOwner.submit(contract);
    await test.step('submitted: every Reviewer is told (LC-02)', async () => {
      await expectNotified(reviewer, contract, 'contract.submitted', 1, 'a Reviewer');
      await expect(reviewer.notifications.about(contract.referenceNumber).first()).toContainText(`${contract.referenceNumber} was submitted for review.`);
      for (const [inbox, who] of [[approver, 'an Approver'], [viewer, 'a Viewer'], [otherAuthor, 'another Author'], [owner, 'the owner']] as const) {
        await expectNotified(inbox, contract, 'contract.submitted', 0, who);
      }
    });

    contract = await asReviewer.forward(contract);
    await test.step('forwarded: every Approver is told, not the Reviewer (LC-04)', async () => {
      for (const [inbox, who] of [[approver, 'approver1'], [approver2, 'approver2'], [authorApprover, 'author.approver']] as const) {
        await expectNotified(inbox, contract, 'contract.awaiting_approval', 1, who);
      }
      await expect(approver.notifications.about(contract.referenceNumber, 'contract.awaiting_approval')).toContainText(`${contract.referenceNumber} is awaiting approval.`);
      for (const [inbox, who] of [[reviewer, 'the Reviewer'], [viewer, 'a Viewer'], [owner, 'the owner']] as const) {
        await expectNotified(inbox, contract, 'contract.awaiting_approval', 0, who);
      }
    });

    contract = await asApprover.approve(contract);
    await test.step('approved: only the owner is told, and that it is now active (LC-06)', async () => {
      await expectNotified(owner, contract, 'contract.approved', 1, 'the owner');
      await expect(owner.notifications.about(contract.referenceNumber, 'contract.approved')).toContainText(`${contract.referenceNumber} was approved and is now active.`);
      for (const [inbox, who] of [[approver, 'the Approver'], [reviewer, 'the Reviewer'], [approver2, 'another Approver']] as const) {
        await expectNotified(inbox, contract, 'contract.approved', 0, who);
      }
      // The owner was told only the outcome, nothing from the steps in between.
      await expect(owner.notifications.items).toHaveCount(1);
    });

    await closeAll(owner, reviewer, approver, approver2, authorApprover, viewer, otherAuthor);
  });

  test('the owner and the Reviewer who forwarded aren\'t asked to approve (BR-01, BR-02)', async ({ browser, baseURL, request }) => {
    const reviewerApprover = newUser(['Reviewer', 'Approver']);
    await createUser(browser, baseURL, reviewerApprover);
    const asOwner = await ContractsApi.signIn(request, 'author.approver', password());
    const asForwarder = await ContractsApi.signIn(request, reviewerApprover.userName, reviewerApprover.password);

    let contract = await asOwner.create(newContract());
    contract = await asOwner.submit(contract);
    contract = await asForwarder.forward(contract);

    const owner = await inboxAs(browser, baseURL, 'authorApprover');
    const forwarder = await inboxOf(browser, baseURL, reviewerApprover.userName, reviewerApprover.password);
    const approver = await inboxAs(browser, baseURL, 'approver');

    await expectNotified(owner, contract, 'contract.awaiting_approval', 0, 'the owner, an Approver');
    await expectNotified(forwarder, contract, 'contract.awaiting_approval', 0, 'the forwarding Reviewer, an Approver');
    // As a Reviewer, the forwarder was told it was submitted.
    await expectNotified(forwarder, contract, 'contract.submitted', 1, 'the forwarding Reviewer');
    await expectNotified(approver, contract, 'contract.awaiting_approval', 1, 'another Approver');

    await closeAll(owner, forwarder, approver);
  });

  test('the owner is told when it is returned, rejected, approved to start later, or terminated (LC-03, LC-05, LC-06, LC-08)', async ({ browser, baseURL, request }) => {
    test.setTimeout(120_000);
    const { api: asOwner, inbox: owner } = await newOwner(browser, baseURL, request);
    const asReviewer = await ContractsApi.signIn(request, users.reviewer, password());
    const asApprover = await ContractsApi.signIn(request, users.approver, password());

    // Starts in 10 days, so approval leaves it Approved rather than Active.
    let contract = await asOwner.create(newContract({ startDate: isoDate(10), endDate: isoDate(375) }));
    const ref = contract.referenceNumber;

    contract = await asOwner.submit(contract);
    contract = await asReviewer.returnForChanges(contract, 'Please attach the quote reference.');
    contract = await asOwner.submit(contract);
    contract = await asReviewer.forward(contract);
    contract = await asApprover.reject(contract, 'Over budget.');
    contract = await asOwner.submit(contract);
    contract = await asReviewer.forward(contract);
    contract = await asApprover.approve(contract);
    contract = await asApprover.terminate(contract, 'Project cancelled before the start date.');

    await owner.notifications.goto();
    // Newest first, one per outcome, each worded for the owner.
    await expect(owner.notifications.items).toHaveText([
      new RegExp(`${ref} was terminated\\.`),
      new RegExp(`${ref} was approved\\.`),
      new RegExp(`${ref} was rejected and returned to Draft\\.`),
      new RegExp(`${ref} was returned for changes\\.`),
    ]);
    expect(await owner.notifications.items.evaluateAll((items) => items.map((i) => i.getAttribute('data-type')))).toEqual([
      'contract.terminated',
      'contract.approved',
      'contract.rejected',
      'contract.returned',
    ]);

    await owner.context.close();
  });
});

test.describe('Reading notifications (§9.3)', () => {
  test('the unread count goes down as notifications are opened, and Open goes to the contract', async ({ browser, baseURL, request }) => {
    const { api: asOwner, inbox: owner } = await newOwner(browser, baseURL, request);
    const asReviewer = await ContractsApi.signIn(request, users.reviewer, password());

    let first = await asOwner.submit(await asOwner.create(newContract()));
    first = await asReviewer.returnForChanges(first, 'First fix.');
    let second = await asOwner.submit(await asOwner.create(newContract()));
    second = await asReviewer.returnForChanges(second, 'Second fix.');

    const dashboard = new DashboardPage(owner.page);
    await dashboard.goto();
    await expect(dashboard.nav.unreadCount).toHaveText('2 unread');
    await expect(dashboard.unread).toHaveText('You have 2 unread notifications.');

    await test.step('opening one marks it read and shows its contract', async () => {
      await owner.notifications.goto();
      await expect(owner.notifications.unread()).toHaveCount(2);
      await owner.notifications.open(owner.notifications.about(first.referenceNumber));
      await expect(new ContractDetailsPage(owner.page).reference).toHaveText(first.referenceNumber);
      await expect(dashboard.nav.unreadCount).toHaveText('1 unread');
    });

    await test.step('it stays in the list, marked read', async () => {
      await owner.notifications.goto();
      await expect(owner.notifications.items).toHaveCount(2);
      await expect(owner.notifications.about(first.referenceNumber)).toHaveAttribute('data-read', 'true');
      await expect(owner.notifications.about(second.referenceNumber)).toHaveAttribute('data-read', 'false');
    });

    await test.step('with none unread, the count disappears', async () => {
      await owner.notifications.open(owner.notifications.about(second.referenceNumber));
      await expect(dashboard.nav.unreadCount).toHaveCount(0);
      await dashboard.goto();
      await expect(dashboard.unread).toHaveCount(0);
    });

    await owner.context.close();
  });

  test('a new user has no notifications', async ({ browser, baseURL }) => {
    const user = newUser(['Viewer']);
    await createUser(browser, baseURL, user);
    const inbox = await inboxOf(browser, baseURL, user.userName, user.password);

    await inbox.notifications.goto();
    await expect(inbox.notifications.empty).toHaveText('You have no notifications.');
    await expect(inbox.notifications.nav.unreadCount).toHaveCount(0);
    await inbox.context.close();
  });

  test('nobody can mark someone else\'s notification read', async ({ browser, baseURL, request }) => {
    const asOwner = await ContractsApi.signIn(request, users.author, password());
    const owner = await inboxAs(browser, baseURL, 'author');
    const asReviewer = await ContractsApi.signIn(request, users.reviewer, password());
    const contract = await asReviewer.returnForChanges(await asOwner.submit(await asOwner.create(newContract())), 'Fix it.');

    await owner.notifications.goto();
    const id = await owner.notifications.idOf(owner.notifications.about(contract.referenceNumber));
    expect(id).toMatch(/^[0-9a-f-]{36}$/);

    // Another user posts the Mark read form for the owner's notification, with their own valid
    // antiforgery token (from the Sign out form), as a crafted request would.
    const other = await inboxAs(browser, baseURL, 'viewer');
    await other.notifications.goto();
    await other.page.evaluate((notificationId) => {
      const token = document.querySelector<HTMLInputElement>('input[name="__RequestVerificationToken"]')?.value ?? '';
      const form = document.createElement('form');
      form.method = 'post';
      form.action = `/Notifications/MarkRead/${notificationId}`;
      form.innerHTML = `<input type="hidden" name="__RequestVerificationToken" value="${token}">`;
      document.body.appendChild(form);
      form.submit();
    }, id);
    await expect(other.page.getByTestId('status-title')).toHaveText('Not Found');

    await owner.notifications.goto();
    await expect(owner.notifications.about(contract.referenceNumber)).toHaveAttribute('data-read', 'false');

    await closeAll(owner, other);
  });
});
