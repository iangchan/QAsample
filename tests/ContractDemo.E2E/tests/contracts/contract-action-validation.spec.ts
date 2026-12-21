import { type APIRequestContext, type Browser } from '@playwright/test';
import { test, expect } from '@fixtures/test';
import { addDays, isoDate, newContract } from '@data/newContract';
import { users, type SavedSession } from '@data/users';
import { type Contract, ContractsApi } from '@helpers/contractsApi';
import { requireEnv } from '@helpers/env';
import { closeAll, sessionAs } from '@helpers/sessions';
import { ContractDetailsPage } from '@pages/ContractDetailsPage';

/*
 * What a Reviewer or Approver types when acting on a contract: comments (spec §4.2 ReviewComment,
 * 1–2,000 characters; required to return or reject, LC-03 and LC-05; optional to forward or
 * approve), the termination reason (10–1,000 characters, LC-09), and the renewal's new end date
 * (BR-07, CT-03, UI-06).
 *
 * Each refused input leaves the contract as it was. The boxes cap what can be typed, so overlong
 * text is sent with the cap lifted, to check the server refuses it too. The limits themselves are
 * accepted. Who may take each action is tested in contract-lifecycle.spec.ts.
 */

const commentRequired = 'A comment of 1–2000 characters is required.';
const reasonRequired = 'A termination reason of 10–1000 characters is required.';
const dateFormat = 'Enter the new end date as YYYY-MM-DD, for example 2027-12-31.';

async function api(request: APIRequestContext, role: keyof typeof users): Promise<ContractsApi> {
  return ContractsApi.signIn(request, users[role], requireEnv('SEED_PASSWORD'));
}

async function openAs(browser: Browser, baseURL: string | undefined, saved: SavedSession, contract: Contract) {
  const session = await sessionAs(browser, baseURL, saved);
  const details = new ContractDetailsPage(session.page);
  await details.gotoContract(contract.id);
  return { ...session, details };
}

async function inReview(request: APIRequestContext): Promise<Contract> {
  const author = await api(request, 'author');
  return author.submit(await author.create(newContract()));
}

async function pendingApproval(request: APIRequestContext): Promise<Contract> {
  return (await api(request, 'reviewer')).forward(await inReview(request));
}

async function active(request: APIRequestContext, overrides: Parameters<typeof newContract>[0] = {}): Promise<Contract> {
  return (await api(request, 'author')).createActive(newContract(overrides), await api(request, 'reviewer'), await api(request, 'approver'));
}

test.describe('Review comments', () => {
  for (const [name, comment] of [['empty', ''], ['only spaces', '    ']] as const) {
    test(`returning needs a comment: ${name} is refused (LC-03)`, async ({ browser, baseURL, request }) => {
      const reviewer = await openAs(browser, baseURL, 'reviewer', await inReview(request));

      await reviewer.details.returnForChanges(comment);

      await expect(reviewer.details.flashError).toHaveText(commentRequired);
      await expect(reviewer.details.status).toHaveText('In Review');
      await reviewer.context.close();
    });

    test(`rejecting needs a comment: ${name} is refused (LC-05)`, async ({ browser, baseURL, request }) => {
      const approver = await openAs(browser, baseURL, 'approver', await pendingApproval(request));

      await approver.details.reject(comment);

      await expect(approver.details.flashError).toHaveText(commentRequired);
      await expect(approver.details.status).toHaveText('Pending Approval');
      await expect(approver.details.approvalDecisions).toHaveCount(0);
      await approver.context.close();
    });
  }

  test('comment boxes stop at 2,000 characters', async ({ browser, baseURL, request }) => {
    const reviewer = await openAs(browser, baseURL, 'reviewer', await inReview(request));

    for (const box of [reviewer.details.returnComment, reviewer.details.forwardComment]) {
      await box.fill('c'.repeat(2100));
      await expect(box).toHaveValue('c'.repeat(2000));
    }
    await reviewer.context.close();
  });

  test('a comment over 2,000 characters is refused by the server, on every action', async ({ browser, baseURL, request }) => {
    const tooLong = 'c'.repeat(2001);
    const reviewer = await openAs(browser, baseURL, 'reviewer', await inReview(request));
    const approver = await openAs(browser, baseURL, 'approver', await pendingApproval(request));

    await test.step('return and forward', async () => {
      for (const act of [() => reviewer.details.returnForChanges(tooLong), () => reviewer.details.forward(tooLong)]) {
        await reviewer.details.liftBrowserChecks();
        await act();
        await expect(reviewer.details.flashError).toHaveText(commentRequired);
        await expect(reviewer.details.status).toHaveText('In Review');
      }
    });

    await test.step('reject and approve', async () => {
      for (const act of [() => approver.details.reject(tooLong), () => approver.details.approve(tooLong)]) {
        await approver.details.liftBrowserChecks();
        await act();
        await expect(approver.details.flashError).toHaveText(commentRequired);
        await expect(approver.details.status).toHaveText('Pending Approval');
      }
      await expect(approver.details.approvalDecisions).toHaveCount(0);
    });

    await closeAll(reviewer, approver);
  });

  test('a comment of exactly 2,000 characters is accepted, and kept in full', async ({ browser, baseURL, request }) => {
    const comment = `${'c'.repeat(1990)}${Date.now().toString().slice(-10)}`;
    const contract = await inReview(request);
    const reviewer = await openAs(browser, baseURL, 'reviewer', contract);

    await reviewer.details.forward(comment);

    await expect(reviewer.details.status).toHaveText('Pending Approval');
    await expect(reviewer.details.reviewComments).toHaveCount(1);
    await expect(reviewer.details.reviewComments).toContainText(comment);
    await reviewer.context.close();
  });
});

test.describe('Termination reason (LC-09)', () => {
  for (const [name, reason] of [
    ['empty', ''],
    ['9 characters', 'x'.repeat(9)],
    ['10 characters only after trimming spaces', `   ${'x'.repeat(9)}   `],
  ] as const) {
    test(`${name} is refused`, async ({ browser, baseURL, request }) => {
      const approver = await openAs(browser, baseURL, 'approver', await active(request));

      await approver.details.terminate(reason);

      await expect(approver.details.flashError).toHaveText(reasonRequired);
      await expect(approver.details.status).toHaveText('Active');
      await approver.context.close();
    });
  }

  test('the box stops at 1,000 characters, and the server refuses 1,001', async ({ browser, baseURL, request }) => {
    const approver = await openAs(browser, baseURL, 'approver', await active(request));

    await approver.details.terminateReason.fill('r'.repeat(1100));
    await expect(approver.details.terminateReason).toHaveValue('r'.repeat(1000));

    await approver.details.liftBrowserChecks();
    await approver.details.terminate('r'.repeat(1001));
    await expect(approver.details.flashError).toHaveText(reasonRequired);
    await expect(approver.details.status).toHaveText('Active');
    await approver.context.close();
  });

  for (const length of [10, 1000]) {
    test(`exactly ${length.toLocaleString('en-US')} characters is accepted`, async ({ browser, baseURL, request }) => {
      const reason = 'r'.repeat(length);
      const approver = await openAs(browser, baseURL, 'approver', await active(request));

      await approver.details.terminate(reason);

      await expect(approver.details.status).toHaveText('Terminated');
      await expect(approver.details.terminationReason).toHaveText(reason);
      await approver.context.close();
    });
  }
});

test.describe('Renewal date (BR-07, CT-03, UI-06)', () => {
  // Starts today and ends in 10 days with 30 days' notice: expiring soon, so renewable.
  const start = isoDate(0);
  const renewable = { startDate: start, endDate: isoDate(10), renewalType: 'Manual', renewalNoticeDays: 30 } as const;

  function addYears(date: string, years: number): string {
    const d = new Date(`${date}T00:00:00Z`);
    d.setUTCFullYear(d.getUTCFullYear() + years);
    return d.toISOString().slice(0, 10);
  }

  for (const [name, date, message] of [
    ['empty', '', dateFormat],
    ['not in YYYY-MM-DD', '12/31/2030', dateFormat],
    ['a date that does not exist', '2030-02-30', dateFormat],
    ['the current end date', isoDate(10), 'The new end date must be after the current end date.'],
    ['more than 10 years after the start date', addDays(addYears(start, 10), 1), 'The total term can be at most 10 years from the start date.'],
  ] as const) {
    test(`${name} is refused`, async ({ browser, baseURL, request }) => {
      const approver = await openAs(browser, baseURL, 'approver', await active(request, renewable));

      await approver.details.liftBrowserChecks();
      await approver.details.renew(date);

      await expect(approver.details.flashError).toHaveText(message);
      await expect(approver.details.endDate).toHaveText(isoDate(10));
      await expect(approver.details.history('contract.renewed')).toHaveCount(0);
      await approver.context.close();
    });
  }

  test('the browser won\'t send a date that isn\'t YYYY-MM-DD', async ({ browser, baseURL, request }) => {
    const approver = await openAs(browser, baseURL, 'approver', await active(request, renewable));

    await approver.details.renew('12/31/2030');

    expect(await approver.details.renewDate.evaluate((input: HTMLInputElement) => input.validity.patternMismatch)).toBe(true);
    await expect(approver.details.flashError).toHaveCount(0);
    await expect(approver.details.endDate).toHaveText(isoDate(10));
    await approver.context.close();
  });

  test('exactly 10 years after the start date is accepted', async ({ browser, baseURL, request }) => {
    const approver = await openAs(browser, baseURL, 'approver', await active(request, renewable));

    await approver.details.renew(addYears(start, 10));

    await expect(approver.details.flashSuccess).toHaveText('Contract renewed.');
    await expect(approver.details.endDate).toHaveText(addYears(start, 10));
    await approver.context.close();
  });
});
