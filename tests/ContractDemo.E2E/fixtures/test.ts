import { test as base, expect } from '@playwright/test';
import { requireEnv } from '@helpers/env';
import { TestHooks } from '@helpers/testHooks';
import { ContractDetailsPage } from '@pages/ContractDetailsPage';
import { ContractFormPage } from '@pages/ContractFormPage';
import { ContractListPage } from '@pages/ContractListPage';
import { DashboardPage } from '@pages/DashboardPage';
import { LoginPage } from '@pages/LoginPage';
import { NotificationsPage } from '@pages/NotificationsPage';
import { SwaggerUiPage } from '@pages/SwaggerUiPage';
import { AuditLogPage } from '@pages/admin/AuditLogPage';
import { NewUserPage } from '@pages/admin/NewUserPage';
import { UserEditPage } from '@pages/admin/UserEditPage';
import { UserListPage } from '@pages/admin/UserListPage';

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
  contractFormPage: ContractFormPage;
  contractDetailsPage: ContractDetailsPage;
  notificationsPage: NotificationsPage;
  userListPage: UserListPage;
  newUserPage: NewUserPage;
  userEditPage: UserEditPage;
  auditLogPage: AuditLogPage;
  swaggerUiPage: SwaggerUiPage;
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
  contractFormPage: async ({ page }, use) => {
    await use(new ContractFormPage(page));
  },
  contractDetailsPage: async ({ page }, use) => {
    await use(new ContractDetailsPage(page));
  },
  notificationsPage: async ({ page }, use) => {
    await use(new NotificationsPage(page));
  },
  userListPage: async ({ page }, use) => {
    await use(new UserListPage(page));
  },
  newUserPage: async ({ page }, use) => {
    await use(new NewUserPage(page));
  },
  userEditPage: async ({ page }, use) => {
    await use(new UserEditPage(page));
  },
  auditLogPage: async ({ page }, use) => {
    await use(new AuditLogPage(page));
  },
  swaggerUiPage: async ({ page }, use) => {
    await use(new SwaggerUiPage(page));
  },

  // Helpers. `request` already uses baseURL from the config.
  testHooks: async ({ request }, use) => {
    await use(new TestHooks(request, requireEnv('TEST_HOOKS_KEY')));
  },
});

export { expect };
