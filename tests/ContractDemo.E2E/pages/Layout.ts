import { type Locator, type Page } from '@playwright/test';
import { NavBar } from './components/NavBar';

/**
 * The app's shared layout (Views/Shared/_Layout.cshtml), extended by every page object:
 * the page, its URL path, the navigation bar and the footer.
 * Keep this thin. Playwright already auto-waits on actions and `expect` retries,
 * so Selenium-style wait helpers aren't needed here.
 */
export abstract class Layout {
  /** Path relative to baseURL, e.g. '/Contracts'. */
  protected abstract readonly path: string;
  readonly nav: NavBar;
  /** Build stamp, e.g. "dev · 0.1.17 · 1798fe8" (production shows the version only). */
  readonly footerVersion: Locator;
  /** One-off messages after an action (Views/Shared/_Flash.cshtml). */
  readonly flashSuccess: Locator;
  readonly flashError: Locator;

  constructor(protected readonly page: Page) {
    this.nav = new NavBar(page);
    this.footerVersion = page.getByTestId('footer-version');
    this.flashSuccess = page.getByTestId('flash-success');
    this.flashError = page.getByTestId('flash-error');
  }

  async goto(): Promise<void> {
    await this.page.goto(this.path);
  }
}
