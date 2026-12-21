import { type Locator, type Page } from '@playwright/test';
import { Layout } from './Layout';

/** How long to keep retrying a rate-limited sign-in (the limit's window is one minute), and how often. */
export const RATE_LIMIT_WAIT = 70_000;
export const RATE_LIMIT_RETRY = 10_000;

export class LoginPage extends Layout {
  protected readonly path = '/Account/Login';

  readonly heading: Locator;
  readonly userName: Locator;
  readonly password: Locator;
  readonly submit: Locator;
  /** The sign-in failure message (AUTH-07: the same whatever the reason). */
  readonly error: Locator;
  readonly userNameError: Locator;
  readonly passwordError: Locator;

  constructor(page: Page) {
    super(page);
    this.heading = page.getByRole('heading', { name: 'Sign In', exact: true });
    this.userName = page.getByLabel('User Name', { exact: true });
    this.password = page.getByLabel('Password');
    this.submit = page.getByRole('button', { name: 'Sign in' });
    this.error = page.getByTestId('login-error');
    this.userNameError = page.getByTestId('error-username');
    this.passwordError = page.getByTestId('error-password');
  }

  /**
   * Submits the sign-in form. Sign-in is rate limited per IP (AUTH-06) and the whole suite signs
   * in from one machine, so if the app answers 429 this waits and tries again, for up to the
   * limit's one-minute window. Any other answer (signed in, wrong password, locked out) is left
   * for the test to check.
   */
  async signIn(userName: string, password: string): Promise<void> {
    const deadline = Date.now() + RATE_LIMIT_WAIT;
    for (;;) {
      await this.userName.fill(userName);
      await this.password.fill(password);
      const [response] = await Promise.all([
        this.page.waitForResponse((r) => r.request().method() === 'POST' && new URL(r.url()).pathname.toLowerCase() === '/account/login'),
        this.submit.click(),
      ]);
      if (response.status() !== 429 || Date.now() > deadline) {
        return;
      }
      await this.page.waitForTimeout(RATE_LIMIT_RETRY);
      await this.goto();
    }
  }
}
