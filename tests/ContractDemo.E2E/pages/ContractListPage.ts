import { type Locator, type Page } from '@playwright/test';
import { Layout } from './Layout';

export type ContractStatusName = 'Draft' | 'InReview' | 'PendingApproval' | 'Approved' | 'Active' | 'Expired' | 'Terminated';

/** The columns the list can be sorted by (SR-03), as their header links name them (data-testid="sort-…"). */
export type SortColumn = 'referencenumber' | 'title' | 'counterpartyname' | 'value' | 'startdate' | 'enddate' | 'status';

export class ContractListPage extends Layout {
  protected readonly path = '/Contracts';

  readonly heading: Locator;
  readonly newContractButton: Locator;
  readonly search: Locator;
  /** "Add a status…" dropdown, its + button, and the selected statuses listed beside it. */
  readonly statusPicker: Locator;
  readonly addStatusButton: Locator;
  readonly selectedStatuses: Locator;
  readonly anyStatus: Locator;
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
  readonly currentPage: Locator;
  readonly nextPage: Locator;

  constructor(page: Page) {
    super(page);
    this.heading = page.getByRole('heading', { name: 'Contracts' });
    this.newContractButton = page.getByTestId('new-contract');
    this.search = page.getByTestId('filter-q');
    this.statusPicker = page.getByTestId('filter-status-add');
    this.addStatusButton = page.getByTestId('filter-status-add-button');
    this.selectedStatuses = page.getByTestId('filter-status-chip');
    this.anyStatus = page.getByTestId('filter-status-any');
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
    this.currentPage = page.getByTestId('page-current');
    this.nextPage = page.getByTestId('page-next');
  }

  /** A column's header link: the first click sorts ascending, the next descending. */
  sortLink(column: SortColumn): Locator {
    return this.page.getByTestId(`sort-${column}`);
  }

  /** The header cell around a sort link, whose aria-sort says how the list is sorted. */
  sortHeader(column: SortColumn): Locator {
    return this.page.getByRole('columnheader').filter({ has: this.sortLink(column) });
  }

  /** The reference numbers of the listed rows, in the order shown. */
  async references(): Promise<string[]> {
    return this.rows.evaluateAll((rows) => rows.map((r) => r.getAttribute('data-reference') ?? ''));
  }

  /** The table row for one contract, found by its reference number. */
  row(reference: string): Locator {
    return this.page.locator(`[data-testid="contract-row"][data-reference="${reference}"]`);
  }

  /** One column's text in every listed row, e.g. 'contract-status' or 'contract-end'. */
  async column(testId: string): Promise<string[]> {
    return this.rows.getByTestId(testId).allTextContents().then((texts) => texts.map((t) => t.trim()));
  }

  /** Picks a status (by its label, e.g. 'Pending Approval') and presses +. */
  async addStatus(label: string): Promise<void> {
    await this.statusPicker.selectOption({ label });
    await this.submitWith(this.addStatusButton);
  }

  /** Presses Apply, and waits for the filtered page. */
  async apply(): Promise<void> {
    await this.submitWith(this.applyFilters);
  }

  /** A selected status's entry beside the picker. */
  selectedStatus(label: string): Locator {
    return this.selectedStatuses.filter({ hasText: label });
  }

  /** Presses × on a selected status. */
  async removeStatus(label: string): Promise<void> {
    await this.submitWith(this.selectedStatus(label).getByRole('button', { name: `Remove ${label}` }));
  }

  /** Every date input on the page. */
  get dateInputs(): Locator[] {
    return [this.startFrom, this.startTo, this.endFrom, this.endTo];
  }

  /** Types in the search box, presses Apply, and waits for the results. */
  async searchFor(text: string): Promise<void> {
    await this.search.fill(text);
    await this.apply();
  }

  /**
   * Presses one of the filter form's submit buttons (Apply, + or ×) and waits until the page it
   * asks for has loaded. Each submits a GET form, so without the wait a read straight after it
   * can still see the previous page's rows, or act on a page that is being replaced (seen in
   * WebKit on CI, case study 0011). The server doesn't redirect, so the new page's query is
   * exactly the form's data, including the button pressed.
   */
  private async submitWith(button: Locator): Promise<void> {
    const query = await button.evaluate((b: HTMLButtonElement) =>
      new URLSearchParams(new FormData(b.form!, b) as unknown as Record<string, string>).toString(),
    );
    await Promise.all([
      this.page.waitForURL((url) => url.search.replace(/^\?/, '') === query),
      button.click(),
    ]);
  }
}
