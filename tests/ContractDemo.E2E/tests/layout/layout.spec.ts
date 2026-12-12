import type { Page } from '@playwright/test';
import { test, expect } from '@fixtures/test';
import { authFile, displayNames, roles, type Role } from '@data/users';
import { environment, expectedFooter } from '@data/environment';
import type { Layout } from '@pages/Layout';
import { ContractListPage } from '@pages/ContractListPage';
import { DashboardPage } from '@pages/DashboardPage';

/**
 * The shared layout (Views/Shared/_Layout.cshtml): the nav bar and the footer on every page.
 * Covers UI-04 (footer) and what the nav bar shows for each role (§3.2) and when signed out.
 */

/** Every signed-in page, so the layout is checked on each. Add new page objects here. */
const signedInPages: Record<string, (page: Page) => Layout> = {
  Dashboard: (page) => new DashboardPage(page),
  Contracts: (page) => new ContractListPage(page),
};

/** Nav links that depend on the role (_Layout.cshtml). Everything else is shown to every role. */
const roleLinks: Record<Role, { newContract: boolean; admin: boolean }> = {
  viewer: { newContract: false, admin: false },
  author: { newContract: true, admin: false },
  reviewer: { newContract: false, admin: false },
  approver: { newContract: false, admin: false },
  admin: { newContract: false, admin: true },
};

/** The footer is present, and shows the recorded deployment where there is one (DEP-08). */
async function expectFooter(layout: Layout): Promise<void> {
  await expect(layout.footerVersion).toBeVisible();
  if (environment.deployment) {
    await expect(layout.footerVersion).toHaveText(expectedFooter(environment, environment.deployment));
  }
}

test.describe('Layout', () => {
  // Deployment check: the footer must show the build the pipeline recorded in
  // environments/<TEST_ENV>.json, never what the app reports about itself. If the deploy
  // didn't take effect (old revision still serving), this fails.
  test('footer shows the deployed environment, version and commit @smoke', async ({ loginPage }) => {
    const deployment = environment.deployment;
    if (!deployment) {
      // Local builds aren't deployed by the pipeline, so there's nothing to compare with.
      // In CI every tested environment must have a record, so a missing one is a bug.
      test.skip(!process.env.CI, `No deployment record for "${environment.name}"`);
      throw new Error(`environments/${environment.name}.json has no deployment record`);
    }

    // The footer is on every page; the sign-in page needs no session.
    await loginPage.goto();

    await expect(loginPage.footerVersion).toHaveText(expectedFooter(environment, deployment));
  });

  test.describe('signed out', () => {
    test('shows only the brand in the nav bar, and the footer', async ({ loginPage }) => {
      await loginPage.goto();

      await expect(loginPage.nav.brand).toBeVisible();
      await expect(loginPage.nav.contracts).toBeHidden();
      await expect(loginPage.nav.currentUser).toBeHidden();
      await expect(loginPage.nav.signOutButton).toBeHidden();
      await expectFooter(loginPage);
    });
  });

  test.describe('on every signed-in page', () => {
    test.use({ storageState: authFile('author') });

    for (const [name, open] of Object.entries(signedInPages)) {
      test(`${name} has the nav bar and footer`, async ({ page }) => {
        const layout = open(page);
        await layout.goto();

        await expect(layout.nav.brand).toBeVisible();
        await expect(layout.nav.currentUser).toHaveText(displayNames.author);
        await expect(layout.nav.signOutButton).toBeVisible();
        await expectFooter(layout);
      });
    }
  });

  for (const role of roles) {
    test.describe(`as ${role}`, () => {
      test.use({ storageState: authFile(role) });

      test('nav bar shows the links for the role', async ({ dashboardPage }) => {
        const { nav } = dashboardPage;
        const expected = roleLinks[role];
        await dashboardPage.goto();

        // Every role
        await expect(nav.dashboard).toBeVisible();
        await expect(nav.contracts).toBeVisible();
        await expect(nav.notifications).toBeVisible();
        await expect(nav.currentUser).toHaveText(displayNames[role]);
        await expect(nav.signOutButton).toBeVisible();

        // Depends on the role
        await expect(nav.newContract).toBeVisible({ visible: expected.newContract });
        await expect(nav.adminUsers).toBeVisible({ visible: expected.admin });
        await expect(nav.adminAudit).toBeVisible({ visible: expected.admin });
      });
    });
  }
});
