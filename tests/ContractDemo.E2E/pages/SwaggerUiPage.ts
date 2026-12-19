import { type Locator, type Page } from '@playwright/test';

/**
 * Swagger UI at /swagger (dev and QA only, spec §10.1; Program.cs). It's Swashbuckle's page, not
 * one of ours, so it doesn't extend Layout (no nav bar or footer) and has no data-testids:
 * the locators use Swagger UI's own class names, which are stable across its releases.
 */
export class SwaggerUiPage {
  /** The API's title, from the OpenAPI description ("ContractDemo.Web"). */
  readonly title: Locator;
  /** The definition picker, which names the description the page loaded. */
  readonly definitionSelect: Locator;
  /** One block per documented operation. */
  readonly operations: Locator;

  constructor(private readonly page: Page) {
    this.title = page.getByRole('heading', { level: 1 });
    this.definitionSelect = page.getByRole('combobox', { name: 'Select a definition' });
    this.operations = page.locator('.opblock');
  }

  async goto(): Promise<void> {
    await this.page.goto('/swagger/index.html');
  }

  /** Every documented operation as "METHOD /path", in page order. */
  async operationNames(): Promise<string[]> {
    return this.operations.evaluateAll((blocks) =>
      blocks.map((block) => {
        const method = block.querySelector('.opblock-summary-method')?.textContent?.trim() ?? '';
        const path = block.querySelector('.opblock-summary-path')?.getAttribute('data-path') ?? '';
        return `${method} ${path}`;
      }),
    );
  }

  /** The block for one operation, e.g. operation('GET', '/version'). */
  operation(method: string, path: string): Locator {
    return this.page.locator(`.opblock-${method.toLowerCase()}`).filter({
      has: this.page.locator(`.opblock-summary-path[data-path="${path}"]`),
    });
  }

  /** Opens an operation, then sends it from the page with "Try it out" → "Execute". */
  async tryItOut(method: string, path: string): Promise<Locator> {
    const block = this.operation(method, path);
    await block.locator('.opblock-summary').click();
    await block.getByRole('button', { name: 'Try it out' }).click();
    await block.getByRole('button', { name: 'Execute' }).click();
    return block;
  }

  /** The status code of the response "Execute" got, as Swagger UI shows it. */
  liveResponseStatus(block: Locator): Locator {
    return block.locator('.live-responses-table .response .response-col_status');
  }
}
