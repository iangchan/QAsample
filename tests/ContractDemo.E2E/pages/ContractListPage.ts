import { type Locator, type Page } from '@playwright/test';
import { Layout } from './Layout';

export type ContractStatusName = 'Draft' | 'InReview' | 'PendingApproval' | 'Approved' | 'Active' | 'Expired' | 'Terminated';

export class ContractListPage extends Layout {
  protected readonly path = '/Contracts';

  readonly heading: Locator;
  readonly newContractButton: Locator;
  readonly search: Locator;
  readonly statusFilter: Locator;
  readonly counterpartyFilter: Locator;
  readonly ownerFilter: Locator;
  readonly queueFilter: Locator;
  readonly valueMin: Locator;
  readonly valueMax: Locator;
  readonly startFrom: Locator;
  readonly startTo: Locator;
  readonly endFrom: Locator;
  readonly endTo: Locator;
  readonly applyFilters: Locator;
  readonly clearFilters: Locator;
  readonly filterErrors: Locator;
  readonly resultCount: Locator;
  readonly rows: Locator;
  readonly emptyMessage: Locator;

  constructor(page: Page) {
    super(page);
    this.heading = page.getByRole('heading', { name: 'Contracts' });
    this.newContractButton = page.getByTestId('new-contract');
    this.search = page.getByTestId('filter-q');
    this.statusFilter = page.getByTestId('filter-status');
    this.counterpartyFilter = page.getByTestId('filter-counterparty');
    this.ownerFilter = page.getByTestId('filter-owner');
    this.queueFilter = page.getByTestId('filter-queue');
    this.valueMin = page.getByTestId('filter-value-min');
    this.valueMax = page.getByTestId('filter-value-max');
    this.startFrom = page.getByTestId('filter-start-from');
    this.startTo = page.getByTestId('filter-start-to');
    this.endFrom = page.getByTestId('filter-end-from');
    this.endTo = page.getByTestId('filter-end-to');
    this.applyFilters = page.getByTestId('filter-apply');
    this.clearFilters = page.getByTestId('filter-clear');
    this.filterErrors = page.getByTestId('filter-errors');
    this.resultCount = page.getByTestId('result-count');
    this.rows = page.getByTestId('contract-row');
    this.emptyMessage = page.getByTestId('contract-list-empty');
  }

  /** The table row for one contract, found by its reference number. */
  row(reference: string): Locator {
    return this.page.locator(`[data-testid="contract-row"][data-reference="${reference}"]`);
  }

  /** One column's text in every listed row, e.g. 'contract-status' or 'contract-end'. */
  async column(testId: string): Promise<string[]> {
    return this.rows.getByTestId(testId).allTextContents().then((texts) => texts.map((t) => t.trim()));
  }

  async searchFor(text: string): Promise<void> {
    await this.search.fill(text);
    await this.applyFilters.click();
  }
}
