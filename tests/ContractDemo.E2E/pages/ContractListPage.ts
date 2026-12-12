import { type Locator, type Page } from '@playwright/test';
import { Layout } from './Layout';

export class ContractListPage extends Layout {
  protected readonly path = '/Contracts';

  readonly heading: Locator;
  readonly newContractButton: Locator;
  readonly search: Locator;
  readonly applyFilters: Locator;
  readonly clearFilters: Locator;
  readonly resultCount: Locator;
  readonly rows: Locator;
  readonly emptyMessage: Locator;

  constructor(page: Page) {
    super(page);
    this.heading = page.getByRole('heading', { name: 'Contracts' });
    this.newContractButton = page.getByTestId('new-contract');
    this.search = page.getByTestId('filter-q');
    this.applyFilters = page.getByTestId('filter-apply');
    this.clearFilters = page.getByTestId('filter-clear');
    this.resultCount = page.getByTestId('result-count');
    this.rows = page.getByTestId('contract-row');
    this.emptyMessage = page.getByTestId('contract-list-empty');
  }

  /** The table row for one contract, found by its reference number. */
  row(reference: string): Locator {
    return this.page.locator(`[data-testid="contract-row"][data-reference="${reference}"]`);
  }

  async searchFor(text: string): Promise<void> {
    await this.search.fill(text);
    await this.applyFilters.click();
  }
}
