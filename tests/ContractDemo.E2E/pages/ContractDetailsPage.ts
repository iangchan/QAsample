import { type Locator, type Page } from '@playwright/test';
import { Layout } from './Layout';

/** Every lifecycle action a contract's page can offer (data-testid="action-…"). */
export type ContractAction = 'edit' | 'submit' | 'forward' | 'return' | 'approve' | 'reject' | 'renew' | 'terminate' | 'delete';

export const contractActions: ContractAction[] = ['edit', 'submit', 'forward', 'return', 'approve', 'reject', 'renew', 'terminate', 'delete'];

/**
 * One contract (Views/Contracts/Details.cshtml): its fields, decisions and history, and the
 * actions the signed-in user may take on it now. The page shows only the actions the user is
 * allowed (spec §3.2, BR-01/02/04), so tests read the offered actions to check permissions.
 */
export class ContractDetailsPage extends Layout {
  protected readonly path = '/Contracts';

  readonly reference: Locator;
  readonly status: Locator;
  readonly expiringBadge: Locator;
  readonly title: Locator;
  readonly value: Locator;
  readonly startDate: Locator;
  readonly endDate: Locator;
  readonly owner: Locator;
  readonly reviewer: Locator;
  readonly requiredApprovals: Locator;
  readonly approvalProgress: Locator;
  readonly terminationReason: Locator;
  readonly reviewComments: Locator;
  readonly approvalDecisions: Locator;
  readonly historyRows: Locator;
  readonly actionsPanel: Locator;
  readonly noActions: Locator;

  readonly forwardComment: Locator;
  readonly returnComment: Locator;
  readonly approveComment: Locator;
  readonly rejectComment: Locator;
  readonly renewDate: Locator;
  readonly terminateReason: Locator;

  constructor(page: Page) {
    super(page);
    this.reference = page.getByTestId('contract-reference');
    this.status = page.getByTestId('contract-status');
    this.expiringBadge = page.getByTestId('expiring-badge');
    this.title = page.getByTestId('contract-title');
    this.value = page.getByTestId('field-value');
    this.startDate = page.getByTestId('field-start-date');
    this.endDate = page.getByTestId('field-end-date');
    this.owner = page.getByTestId('field-owner');
    this.reviewer = page.getByTestId('field-reviewer');
    this.requiredApprovals = page.getByTestId('field-required-approvals');
    this.approvalProgress = page.getByTestId('field-approval-progress');
    this.terminationReason = page.getByTestId('field-termination-reason');
    this.reviewComments = page.getByTestId('review-comment');
    this.approvalDecisions = page.getByTestId('approval-decision');
    this.historyRows = page.getByTestId('history-row');
    this.actionsPanel = page.getByTestId('actions');
    this.noActions = page.getByTestId('no-actions');

    this.forwardComment = page.getByTestId('forward-comment');
    this.returnComment = page.getByTestId('return-comment');
    this.approveComment = page.getByTestId('approve-comment');
    this.rejectComment = page.getByTestId('reject-comment');
    this.renewDate = page.getByTestId('renew-date');
    this.terminateReason = page.getByTestId('terminate-reason');
  }

  async gotoContract(contractId: string): Promise<void> {
    await this.page.goto(`/Contracts/Details/${contractId}`);
  }

  /**
   * The contract's id, from the page URL (/Contracts/Details/{id}). Waits for that URL first:
   * straight after Save, the browser can still be on the form's URL (seen in WebKit on CI,
   * case study 0011).
   */
  async contractId(): Promise<string> {
    await this.page.waitForURL(/\/Contracts\/Details\/[^/?#]+(?:[?#]|$)/);
    return new URL(this.page.url()).pathname.split('/').pop() ?? '';
  }

  action(action: ContractAction): Locator {
    return this.page.getByTestId(`action-${action}`);
  }

  /** The actions the page offers, in the order it shows them. */
  async offeredActions(): Promise<ContractAction[]> {
    const ids = await this.actionsPanel.locator('[data-testid^="action-"]').evaluateAll((elements) =>
      elements.map((e) => e.getAttribute('data-testid') ?? ''),
    );
    return ids.map((id) => id.replace('action-', '') as ContractAction).sort();
  }

  /** History rows for one audit action (Application AuditActions), e.g. 'contract.submitted'. */
  history(action: string): Locator {
    return this.page.locator(`[data-testid="history-row"][data-action="${action}"]`);
  }

  /**
   * Removes the action boxes' browser checks (length limits and the date format), so input reaches
   * the server as a script or crafted request would send it. This is how to test that the server
   * enforces each rule itself.
   */
  async liftBrowserChecks(): Promise<void> {
    await this.actionsPanel.evaluate((panel) => panel.querySelectorAll('[maxlength], [pattern]').forEach((f) => {
      f.removeAttribute('maxlength');
      f.removeAttribute('pattern');
    }));
  }

  async submitForReview(): Promise<void> {
    await this.action('submit').click();
  }

  async forward(comment = ''): Promise<void> {
    await this.forwardComment.fill(comment);
    await this.action('forward').click();
  }

  async returnForChanges(comment: string): Promise<void> {
    await this.returnComment.fill(comment);
    await this.action('return').click();
  }

  async approve(comment = ''): Promise<void> {
    await this.approveComment.fill(comment);
    await this.action('approve').click();
  }

  async reject(comment: string): Promise<void> {
    await this.rejectComment.fill(comment);
    await this.action('reject').click();
  }

  async renew(newEndDate: string): Promise<void> {
    await this.renewDate.fill(newEndDate);
    await this.action('renew').click();
  }

  async terminate(reason: string): Promise<void> {
    await this.terminateReason.fill(reason);
    await this.action('terminate').click();
  }

  async deleteDraft(): Promise<void> {
    await this.action('delete').click();
  }
}
