import { type Locator, type Page } from '@playwright/test';
import { Layout } from './Layout';

export class DashboardPage extends Layout {
  protected readonly path = '/';

  readonly displayName: Locator;
  readonly drafts: Locator;
  readonly awaitingReview: Locator;
  readonly awaitingApproval: Locator;
  readonly expiring: Locator;

  constructor(page: Page) {
    super(page);
    this.displayName = page.getByTestId('dashboard-name');
    this.drafts = page.getByTestId('dashboard-drafts');
    this.awaitingReview = page.getByTestId('dashboard-review');
    this.awaitingApproval = page.getByTestId('dashboard-approval');
    this.expiring = page.getByTestId('dashboard-expiring');
  }
}
