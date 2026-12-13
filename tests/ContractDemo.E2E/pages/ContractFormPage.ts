import { type Locator, type Page } from '@playwright/test';
import { type ContractInput } from '@helpers/contractsApi';
import { Layout } from './Layout';

/** The form's fields that show their own error (the suffix of each `error-*` test id). */
export type ContractField = 'title' | 'description' | 'counterparty' | 'value' | 'start-date' | 'end-date' | 'renewal-notice';

/** New contract and Edit contract (Views/Contracts/Create.cshtml, Edit.cshtml, _Form.cshtml). */
export class ContractFormPage extends Layout {
  protected readonly path = '/Contracts/Create';

  readonly title: Locator;
  readonly description: Locator;
  readonly counterparty: Locator;
  readonly type: Locator;
  readonly value: Locator;
  readonly startDate: Locator;
  readonly endDate: Locator;
  readonly renewalType: Locator;
  readonly renewalNotice: Locator;
  readonly save: Locator;
  readonly formErrors: Locator;

  constructor(page: Page) {
    super(page);
    this.title = page.getByTestId('field-title');
    this.description = page.getByTestId('field-description');
    this.counterparty = page.getByTestId('field-counterparty');
    this.type = page.getByTestId('field-type');
    this.value = page.getByTestId('field-value');
    this.startDate = page.getByTestId('field-start-date');
    this.endDate = page.getByTestId('field-end-date');
    this.renewalType = page.getByTestId('field-renewal-type');
    this.renewalNotice = page.getByTestId('field-renewal-notice');
    this.save = page.getByTestId('save-contract');
    this.formErrors = page.getByTestId('form-errors');
  }

  /** The error shown under one field. */
  error(field: ContractField): Locator {
    return this.page.getByTestId(`error-${field}`);
  }

  /** Every field error that has text, as `field: message`, for comparing all errors at once. */
  async shownErrors(): Promise<string[]> {
    return this.page.locator('[data-testid^="error-"]').evaluateAll((spans) =>
      spans
        .filter((s) => (s.textContent ?? '').trim() !== '')
        .map((s) => `${(s as HTMLElement).dataset.testid!.replace(/^error-/, '')}: ${(s.textContent ?? '').trim()}`)
        .sort());
  }

  /**
   * Fills the form and posts it without the browser's own checks (HTML constraints and the
   * jQuery validation script), as a script, an old browser or a hand-crafted request would.
   * This is how to test that the server enforces each rule itself.
   */
  async submitSkippingBrowserChecks(input: Partial<ContractInput>): Promise<void> {
    // Fields with maxlength cut off what's typed; lift the limits so overlong text reaches the server.
    await this.page.getByTestId('contract-form').evaluate((form) => form.querySelectorAll('[maxlength]').forEach((f) => f.removeAttribute('maxlength')));
    await this.fill(input);
    await Promise.all([
      this.page.waitForEvent('framenavigated'),
      this.page.getByTestId('contract-form').evaluate((form) => HTMLFormElement.prototype.submit.call(form)),
    ]);
    await this.page.waitForLoadState();
  }

  async gotoEdit(contractId: string): Promise<void> {
    await this.page.goto(`/Contracts/Edit/${contractId}`);
  }

  /** Fills every field given; leaves the others as they are. */
  async fill(input: Partial<ContractInput>): Promise<void> {
    if (input.title !== undefined) await this.title.fill(input.title);
    if (input.description !== undefined) await this.description.fill(input.description);
    if (input.counterpartyName !== undefined) await this.counterparty.fill(input.counterpartyName);
    if (input.contractType !== undefined) await this.type.selectOption(input.contractType);
    if (input.value !== undefined) await this.value.fill(String(input.value));
    if (input.startDate !== undefined) await this.startDate.fill(input.startDate);
    if (input.endDate !== undefined) await this.endDate.fill(input.endDate);
    if (input.renewalType !== undefined) await this.renewalType.selectOption(input.renewalType);
    if (input.renewalNoticeDays !== undefined) await this.renewalNotice.fill(String(input.renewalNoticeDays));
  }

  async submit(input: Partial<ContractInput>): Promise<void> {
    await this.fill(input);
    await this.save.click();
  }
}
