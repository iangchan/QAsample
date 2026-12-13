import { type Locator, type Page } from '@playwright/test';
import { Layout } from './Layout';

/** The dashboard's sections (Views/Home/Index.cshtml), by the data-testid of their table. */
export type DashboardSection = 'drafts' | 'review' | 'approval' | 'expiring';

const sectionIds: Record<DashboardSection, string> = {
  drafts: 'dashboard-drafts',
  review: 'dashboard-review',
  approval: 'dashboard-approval',
  expiring: 'dashboard-expiring',
};

export const dashboardSections = Object.keys(sectionIds) as DashboardSection[];

export class DashboardPage extends Layout {
  protected readonly path = '/';

  readonly displayName: Locator;
  readonly drafts: Locator;
  readonly awaitingReview: Locator;
  readonly awaitingApproval: Locator;
  readonly expiring: Locator;
  /** "You have N unread notification(s)." Present only when there are some. */
  readonly unread: Locator;
  /** "N contracts are waiting on you." Only for roles with work queued (UI-05). */
  readonly waiting: Locator;
  readonly waitingCount: Locator;
  readonly allContracts: Locator;
  readonly pastContracts: Locator;

  constructor(page: Page) {
    super(page);
    this.displayName = page.getByTestId('dashboard-name');
    this.drafts = this.section('drafts');
    this.awaitingReview = this.section('review');
    this.awaitingApproval = this.section('approval');
    this.expiring = this.section('expiring');
    this.unread = page.getByTestId('dashboard-unread');
    this.waiting = page.getByTestId('dashboard-waiting');
    this.waitingCount = page.getByTestId('dashboard-waiting-count');
    this.allContracts = page.getByTestId('dashboard-all-contracts');
    this.pastContracts = page.getByTestId('dashboard-past-contracts');
  }

  /** The number of contracts waiting on the user. */
  async waitingTotal(): Promise<number> {
    return Number(await this.waitingCount.textContent());
  }

  /** A section's total, shown beside its heading. */
  count(section: DashboardSection): Locator {
    return this.page.getByTestId(`dashboard-${section}-count`);
  }

  async total(section: DashboardSection): Promise<number> {
    return Number(await this.count(section).textContent());
  }

  /** "View all N": the contract list filtered to this section. */
  viewAll(section: DashboardSection): Locator {
    return this.page.getByTestId(`dashboard-${section}-all`);
  }

  /** "Showing 5 of N." when the section lists fewer than its total. */
  more(section: DashboardSection): Locator {
    return this.page.getByTestId(`dashboard-${section}-more`);
  }

  section(section: DashboardSection): Locator {
    return this.page.getByTestId(sectionIds[section]);
  }

  /** The contract rows listed in a section. */
  rows(section: DashboardSection): Locator {
    return this.section(section).getByTestId('contract-row');
  }

  /** One contract's row in a section, by reference number. */
  row(section: DashboardSection, reference: string): Locator {
    return this.section(section).locator(`[data-testid="contract-row"][data-reference="${reference}"]`);
  }

  /** The message a section shows when it has no contracts. */
  emptyMessage(section: DashboardSection): Locator {
    return this.section(section).locator('[data-testid$="-table-empty"]');
  }
}
