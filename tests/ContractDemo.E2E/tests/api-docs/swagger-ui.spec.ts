import { test, expect } from '@fixtures/test';

/**
 * Swagger UI at /swagger, on dev and QA (spec §9.2, §10.1). No other test opens it, and it's
 * the one page whose scripts come from a package (Swashbuckle) and need their own content
 * security policy (OPS-07, WebContext.cs). So a package upgrade or a policy change can break it
 * without failing anything else: these tests check it renders, has no blocked scripts, documents
 * the whole API, and can still send a request. The suite never runs against prod, where Swagger
 * is off (the Production profile doesn't register it).
 */

/** Every operation in the spec's API table (§9.2), plus /version (OPS-03). Keep in step with the spec. */
const documentedOperations = [
  'GET /version',
  'POST /api/v1/auth/token',
  'GET /api/v1/contracts',
  'POST /api/v1/contracts',
  'GET /api/v1/contracts/{id}',
  'PUT /api/v1/contracts/{id}',
  'DELETE /api/v1/contracts/{id}',
  'POST /api/v1/contracts/{id}/submit',
  'POST /api/v1/contracts/{id}/return',
  'POST /api/v1/contracts/{id}/forward',
  'POST /api/v1/contracts/{id}/approve',
  'POST /api/v1/contracts/{id}/reject',
  'POST /api/v1/contracts/{id}/terminate',
  'POST /api/v1/contracts/{id}/renew',
  'GET /api/v1/contracts/{id}/audit',
  'GET /api/v1/notifications',
  'POST /api/v1/notifications/{id}/read',
];

test.describe('Swagger UI', () => {
  test('renders the API description with no blocked or failing scripts (OPS-07)', async ({ page, swaggerUiPage }) => {
    // The browser fires securitypolicyviolation for anything the content security policy blocks,
    // in every engine; the console only sometimes shows it. Record them from before the page loads.
    await page.addInitScript(() => {
      const violations: string[] = [];
      (window as unknown as { cspViolations: string[] }).cspViolations = violations;
      document.addEventListener('securitypolicyviolation', (e) => violations.push(`${e.violatedDirective}: ${e.blockedURI}`));
    });
    const scriptErrors: string[] = [];
    page.on('pageerror', (error) => scriptErrors.push(error.message));

    await swaggerUiPage.goto();

    // Rendering the title and the operations takes Swagger UI's scripts and the description
    // they fetch from /openapi/v1.json, so a blank page fails here.
    await expect(swaggerUiPage.title).toContainText('ContractDemo.Web');
    await expect(swaggerUiPage.definitionSelect).toHaveValue('/openapi/v1.json');
    await expect(swaggerUiPage.operations).toHaveCount(documentedOperations.length);

    const violations = await page.evaluate(() => (window as unknown as { cspViolations: string[] }).cspViolations);
    expect(violations, 'content security policy violations').toEqual([]);
    expect(scriptErrors, 'uncaught script errors').toEqual([]);
  });

  test('documents every endpoint in the API table, and none of the test hooks (§9.2, TH-02)', async ({ swaggerUiPage }) => {
    await swaggerUiPage.goto();
    await expect(swaggerUiPage.operations).toHaveCount(documentedOperations.length);

    const operations = await swaggerUiPage.operationNames();

    expect(operations.toSorted()).toEqual(documentedOperations.toSorted());
    // The test hooks (/api/test/...) exist on dev and QA, but are for the test suites only.
    expect(operations.filter((name) => name.includes('/api/test'))).toEqual([]);
  });

  test('"Try it out" sends a request from the page and shows the response', async ({ swaggerUiPage }) => {
    await swaggerUiPage.goto();

    // GET /version needs no sign-in and changes nothing. Sending it from the page checks the
    // policy still lets Swagger UI's scripts call the API.
    const block = await swaggerUiPage.tryItOut('GET', '/version');

    await expect(swaggerUiPage.liveResponseStatus(block)).toHaveText('200');
  });
});
