import { test as base, expect } from '@playwright/test';
import { requireEnv } from '@helpers/env';
import { TestHooks } from '@helpers/testHooks';
import { ContractListPage } from '@pages/ContractListPage';
import { DashboardPage } from '@pages/DashboardPage';
import { LoginPage } from '@pages/LoginPage';

/**
 * Everything a test can ask for by name, on top of Playwright's built-ins (page, request, ...).
 * Fixtures are created only when a test lists them, so adding more costs nothing.
 *
 * Every spec imports `test` and `expect` from this file, not from '@playwright/test'.
 */
type Fixtures = {
  loginPage: LoginPage;
  dashboardPage: DashboardPage;
  contractListPage: ContractListPage;
  testHooks: TestHooks;
};

export const test = base.extend<Fixtures>({
  // Page objects
  loginPage: async ({ page }, use) => {
    await use(new LoginPage(page));
  },
  dashboardPage: async ({ page }, use) => {
    await use(new DashboardPage(page));
  },
  contractListPage: async ({ page }, use) => {
    await use(new ContractListPage(page));
  },

  // Helpers. `request` already uses baseURL from the config.
  testHooks: async ({ request }, use) => {
    await use(new TestHooks(request, requireEnv('TEST_HOOKS_KEY')));
  },
});

export { expect };
