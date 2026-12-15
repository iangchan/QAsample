import { type Browser, type Page } from '@playwright/test';
import { test, expect } from '@fixtures/test';
import { isoDate, newContract } from '@data/newContract';
import { newUser } from '@data/newUser';
import { users, type SavedSession } from '@data/users';
import { type Contract, ContractsApi } from '@helpers/contractsApi';
import { requireEnv } from '@helpers/env';
import { closeAll, createUser, sessionAs, type Session } from '@helpers/sessions';
import { UserListPage } from '@pages/admin/UserListPage';

/**
 * Every web form carries an anti-forgery token, and the app refuses a form posted without one
 * (spec AUTH-02). That is what stops another site from making a signed-in user's browser post
 * a form here: the other site can send the cookie, but it can't read the token.
 *
 * The tests open each page a user can reach, take every form that posts, and post it again
 * without its token, as another site would, from the same signed-in session. The app should
 * answer 400 and do nothing.
 */

const TOKEN = '__RequestVerificationToken';
const password = () => requireEnv('SEED_PASSWORD');

type PostForm = { action: string; name: string; token: string; fields: [string, string][] };

/** The page's forms that post, with their fields. `name` is the action's controller method, e.g. "submit". */
async function postForms(page: Page): Promise<PostForm[]> {
  return page.locator('form').evaluateAll((forms, tokenName) =>
    (forms as HTMLFormElement[])
      .filter((f) => f.method.toLowerCase() === 'post')
      .map((f) => {
        const entries = [...new FormData(f).entries()].map(([k, v]) => [k, String(v)] as [string, string]);
        const path = new URL(f.action).pathname;
        // /Contracts/Submit/{id} -> submit; /admin/users/{id}/roles -> roles
        const segments = path.split('/').filter((s) => s && !/^[0-9a-f-]{36}$/i.test(s) && !/^\d+$/.test(s));
        return {
          action: f.action,
          name: (segments[segments.length - 1] ?? path).toLowerCase(),
          token: entries.find(([k]) => k === tokenName)?.[1] ?? '',
          fields: entries.filter(([k]) => k !== tokenName),
        };
      }), TOKEN);
}

/**
 * Checks every posting form on the page: it has a token, and posting it without the token is
 * refused. Returns the forms' names, for the caller to check the page offered the ones expected.
 */
async function checkForms(page: Page, where: string): Promise<string[]> {
  const forms = await postForms(page);
  for (const form of forms) {
    expect.soft(form.token, `${where}: the ${form.name} form carries a token`).not.toBe('');
    const response = await page.request.post(form.action, { form: Object.fromEntries(form.fields), maxRedirects: 0 });
    expect.soft(response.status(), `${where}: the ${form.name} form posted without its token`).toBe(400);
  }
  return forms.map((f) => f.name);
}

async function apis(request: Parameters<typeof ContractsApi.signIn>[0]) {
  return {
    author: await ContractsApi.signIn(request, users.author, password()),
    reviewer: await ContractsApi.signIn(request, users.reviewer, password()),
    approver: await ContractsApi.signIn(request, users.approver, password()),
  };
}

async function open(browser: Browser, baseURL: string | undefined, saved: SavedSession, path: string): Promise<Session> {
  const session = await sessionAs(browser, baseURL, saved);
  await session.page.goto(path);
  return session;
}

async function statusOf(api: ContractsApi, contract: Contract): Promise<string> {
  const response = await api.send('GET', `/api/v1/contracts/${contract.id}`);
  return response.ok() ? ((await response.json()) as Contract).status : `HTTP ${response.status()}`;
}

test('signed out: the sign-in form', async ({ browser, baseURL }) => {
  const context = await browser.newContext({ baseURL, storageState: { cookies: [], origins: [] } });
  const page = await context.newPage();
  await page.goto('/Account/Login');

  expect(await checkForms(page, 'sign-in page')).toEqual(['login']);
  await context.close();
});

test('an Author\'s forms: new and edit contract, submit, delete, notifications, sign out', async ({ browser, baseURL, request }) => {
  const api = await apis(request);
  const draft = await api.author.create(newContract());
  // Returned to its owner, so the owner has a notification to mark read.
  const returned = await api.reviewer.returnForChanges(await api.author.submit(await api.author.create(newContract())), 'Please check the dates.');

  const pages: [string, string, string[]][] = [
    ['new contract', '/Contracts/Create', ['create', 'logout']],
    ['edit contract', `/Contracts/Edit/${draft.id}`, ['edit', 'logout']],
    ['a draft', `/Contracts/Details/${draft.id}`, ['delete', 'logout', 'submit']],
    ['notifications', '/Notifications', ['logout', 'markread']],
  ];
  const sessions: Session[] = [];
  for (const [where, path, expected] of pages) {
    const session = await open(browser, baseURL, 'author', path);
    sessions.push(session);
    expect(new Set(await checkForms(session.page, where)), `${where} offers these forms`).toEqual(new Set(expected));
  }

  // Nothing was submitted or deleted, and the author is still signed in.
  expect(await statusOf(api.author, draft)).toBe('Draft');
  expect(await statusOf(api.author, returned)).toBe('Draft');
  await sessions[0].page.goto('/');
  await expect(sessions[0].page.getByTestId('current-user')).toHaveText('Ada Author');
  await closeAll(...sessions);
});

test('a Reviewer\'s and an Approver\'s forms: forward, return, approve, reject, renew, terminate', async ({ browser, baseURL, request }) => {
  const api = await apis(request);
  const inReview = await api.author.submit(await api.author.create(newContract()));
  const pending = await api.reviewer.forward(await api.author.submit(await api.author.create(newContract())));
  // Manual renewal, expiring soon from the start: an Approver may renew or terminate it (BR-07).
  const active = await api.author.createActive(newContract({ endDate: isoDate(10), renewalNoticeDays: 30 }), api.reviewer, api.approver);

  const reviewer = await open(browser, baseURL, 'reviewer', `/Contracts/Details/${inReview.id}`);
  expect(new Set(await checkForms(reviewer.page, 'in review, as a Reviewer'))).toEqual(new Set(['forward', 'logout', 'return']));

  const approver = await open(browser, baseURL, 'approver', `/Contracts/Details/${pending.id}`);
  expect(new Set(await checkForms(approver.page, 'pending approval, as an Approver'))).toEqual(new Set(['approve', 'logout', 'reject']));

  await approver.page.goto(`/Contracts/Details/${active.id}`);
  expect(new Set(await checkForms(approver.page, 'active, as an Approver'))).toEqual(new Set(['logout', 'renew', 'terminate']));

  expect.soft(await statusOf(api.author, inReview)).toBe('InReview');
  expect.soft(await statusOf(api.author, pending)).toBe('PendingApproval');
  expect.soft(await statusOf(api.author, active)).toBe('Active');
  await closeAll(reviewer, approver);
});

test('an Admin\'s forms: new user, roles, deactivate', async ({ browser, baseURL }) => {
  const user = newUser(['Viewer']);
  await createUser(browser, baseURL, user);

  const admin = await open(browser, baseURL, 'admin', '/admin/users/new');
  expect(new Set(await checkForms(admin.page, 'new user'))).toEqual(new Set(['logout', 'new']));

  const list = new UserListPage(admin.page);
  await list.goto();
  await list.open(user.userName);
  expect(new Set(await checkForms(admin.page, 'edit user'))).toEqual(new Set(['logout', 'roles', 'active']));

  await list.goto();
  await expect(list.roles(user.userName), 'roles unchanged').toHaveText('Viewer');
  await expect(list.status(user.userName), 'still active').toHaveText('Active');
  await closeAll(admin);
});

test('a token from another user\'s page is refused; the user\'s own is accepted', async ({ browser, baseURL, request }) => {
  const author = await open(browser, baseURL, 'author', '/Contracts/Create');
  const other = await open(browser, baseURL, 'authorApprover', '/Contracts/Create');
  const createForm = async (page: Page) => (await postForms(page)).find((f) => f.name === 'create')!;
  const otherForm = await createForm(other.page);
  const ownForm = await createForm(author.page);
  const input = newContract();
  const fields: Record<string, string> = {
    ...Object.fromEntries(ownForm.fields),
    Title: input.title,
    CounterpartyName: input.counterpartyName,
    Value: String(input.value),
    StartDate: input.startDate,
    EndDate: input.endDate,
  };

  const withOthers = await author.page.request.post(ownForm.action, { form: { ...fields, [TOKEN]: otherForm.token }, maxRedirects: 0 });
  expect(withOthers.status(), 'another user\'s token').toBe(400);

  // The same post with the author's own token goes through, so the 400 was the token.
  const withOwn = await author.page.request.post(ownForm.action, { form: { ...fields, [TOKEN]: ownForm.token }, maxRedirects: 0 });
  expect(withOwn.status(), 'the author\'s own token').toBe(302);
  expect(withOwn.headers()['location'], 'on to the new contract').toMatch(/\/Contracts\/Details\//i);

  const api = await ContractsApi.signIn(request, users.author, password());
  const found = await api.send('GET', `/api/v1/contracts?q=${encodeURIComponent(input.title)}`);
  expect(((await found.json()) as { totalCount: number }).totalCount, 'created once, by the accepted post').toBe(1);
  await closeAll(author, other);
});
