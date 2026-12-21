import { type Locator, type Page } from '@playwright/test';
import { Layout } from '../Layout';

/** Admin › Audit Log (Views/AdminAudit/Index.cshtml, spec §8). Newest entries first, 50 a page. */
export class AuditLogPage extends Layout {
  protected readonly path = '/admin/audit';

  readonly heading: Locator;
  readonly entityFilter: Locator;
  readonly actionFilter: Locator;
  readonly apply: Locator;
  readonly resultCount: Locator;
  readonly list: Locator;
  readonly rows: Locator;
  readonly pagination: Locator;
  /** The Previous item (its <li>, which carries `disabled` on the first page). */
  readonly previousPage: Locator;
  readonly nextPage: Locator;

  constructor(page: Page) {
    super(page);
    this.heading = page.getByRole('heading', { name: 'Audit Log', exact: true });
    this.entityFilter = page.getByTestId('filter-entity');
    this.actionFilter = page.getByTestId('filter-action');
    this.apply = page.getByTestId('filter-apply');
    this.resultCount = page.getByTestId('result-count');
    this.list = page.getByTestId('audit-list');
    this.rows = page.getByTestId('audit-row');
    this.pagination = page.getByTestId('pagination');
    this.previousPage = this.pagination.locator('li', { has: page.getByTestId('page-previous') });
    this.nextPage = page.getByTestId('page-next');
  }

  /** Rows for any action except this one: none, when the log is filtered to it. */
  rowsNotFor(action: string): Locator {
    return this.page.locator(`[data-testid="audit-row"]:not([data-action="${action}"])`);
  }

  /** Opens the log filtered to one action, e.g. 'auth.sign_in_failed' (Application AuditActions). */
  async gotoAction(action: string): Promise<void> {
    await this.page.goto(`${this.path}?auditAction=${encodeURIComponent(action)}`);
  }

  /** Rows for one action (rows carry data-action). */
  rowsFor(action: string): Locator {
    return this.page.locator(`[data-testid="audit-row"][data-action="${action}"]`);
  }

  /** The cells of one row, by column. */
  cells(row: Locator): { when: Locator; who: Locator; action: Locator; entity: Locator; changes: Locator } {
    const cell = (n: number) => row.locator('td').nth(n);
    return { when: cell(0), who: cell(1), action: cell(2), entity: cell(3), changes: cell(4) };
  }
}
