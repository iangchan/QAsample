import { type Browser, type BrowserContext, type Page, expect } from '@playwright/test';
import { type NewUserData } from '@data/newUser';
import { authFile, type SavedSession, userNameOf } from '@data/users';
import { requireEnv } from '@helpers/env';
import { NewUserPage } from '@pages/admin/NewUserPage';
import { LoginPage } from '@pages/LoginPage';

/**
 * Browser sessions for tests that need more than one user at once (an owner, a Reviewer and
 * an Approver working the same contract). Each session is its own browser context, so cookies
 * don't mix. Close them with `session.context.close()` when done.
 */
export type Session = { context: BrowserContext; page: Page };

/** A context signed in as a seeded account, from the session saved by auth.setup.ts. */
export async function sessionAs(browser: Browser, baseURL: string | undefined, saved: SavedSession): Promise<Session> {
  const context = await browser.newContext({ baseURL, storageState: authFile(saved) });
  return { context, page: await context.newPage() };
}

/** A signed-out context that signs in through the UI (for users a test created, or seeded users without a saved session). */
export async function signInAs(browser: Browser, baseURL: string | undefined, userName: string, password: string): Promise<Session> {
  const context = await browser.newContext({ baseURL, storageState: { cookies: [], origins: [] } });
  const page = await context.newPage();
  const login = new LoginPage(page);
  await login.goto();
  await login.signIn(userName, password);
  await expect(login.nav.currentUser, `signed in as ${userName}`).toBeVisible();
  return { context, page };
}

/**
 * Signs a seeded account in through the UI and saves the session for the other tests to reuse
 * (sessionAs). Used by the setup step, and again by anything that resets the data afterwards:
 * a reset re-creates every user with a new security stamp, which signs out every saved session.
 */
export async function saveSession(browser: Browser, baseURL: string | undefined, saved: SavedSession): Promise<void> {
  const { context } = await signInAs(browser, baseURL, userNameOf(saved), requireEnv('SEED_PASSWORD'));
  await context.storageState({ path: authFile(saved) });
  await context.close();
}

/** Creates a user through the admin UI, in a throwaway admin context. */
export async function createUser(browser: Browser, baseURL: string | undefined, user: NewUserData): Promise<void> {
  const context = await browser.newContext({ baseURL, storageState: authFile('admin') });
  const newUserPage = new NewUserPage(await context.newPage());
  await newUserPage.goto();
  await newUserPage.create(user);
  await expect(newUserPage.flashSuccess).toHaveText(`User ${user.userName} created.`);
  await context.close();
}

/** Closes every session given. */
export async function closeAll(...sessions: Session[]): Promise<void> {
  for (const { context } of sessions) {
    await context.close();
  }
}
