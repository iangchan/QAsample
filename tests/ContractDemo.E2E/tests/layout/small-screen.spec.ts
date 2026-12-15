import { type Page } from '@playwright/test';
import { test, expect } from '@fixtures/test';
import { isoDate, newContract } from '@data/newContract';
import { authFile, users, type SavedSession } from '@data/users';
import { ContractsApi } from '@helpers/contractsApi';
import { requireEnv } from '@helpers/env';
import { closeAll, sessionAs } from '@helpers/sessions';

/**
 * Responsive down to 375 px wide (spec UI-03), a small phone held upright. Every page fits the
 * width: nothing makes the page scroll sideways or sits off screen. A wide table may scroll inside
 * its own box, which is how tables stay readable on a phone. The nav bar folds into a menu button.
 */
test.use({ viewport: { width: 375, height: 667 } });

const WIDTH = 375;
const password = () => requireEnv('SEED_PASSWORD');

/** Whether the page scrolls sideways, and which elements reach past the right edge (outside a scrolling box). */
async function overflow(page: Page) {
  return page.evaluate((width) => {
    const scrollsSideways = document.documentElement.scrollWidth > document.documentElement.clientWidth;
    const insideScrollBox = (el: Element) => {
      for (let p = el.parentElement; p && p !== document.body; p = p.parentElement) {
        const x = getComputedStyle(p).overflowX;
        if (x === 'auto' || x === 'scroll') return true;
      }
      return false;
    };
    const offScreen = [...document.querySelectorAll('body *')]
      .filter((el) => {
        const box = el.getBoundingClientRect();
        return box.width > 0 && box.height > 0 && box.right > width + 1 && getComputedStyle(el).visibility !== 'hidden' && !insideScrollBox(el);
      })
      .map((el) => `${el.tagName.toLowerCase()}${el.getAttribute('data-testid') ? `[data-testid=${el.getAttribute('data-testid')}]` : ''}${el.id ? `#${el.id}` : ''}`)
      .slice(0, 10);
    return { scrollsSideways, offScreen };
  }, WIDTH);
}

async function expectFits(page: Page, where: string): Promise<void> {
  const { scrollsSideways, offScreen } = await overflow(page);
  expect.soft(offScreen, `${where}: nothing reaches past the right edge`).toEqual([]);
  expect.soft(scrollsSideways, `${where}: the page doesn't scroll sideways`).toBe(false);
}

async function checkPages(browser: Parameters<typeof sessionAs>[0], baseURL: string | undefined, saved: SavedSession, pages: [string, string][]) {
  const session = await sessionAs(browser, baseURL, saved);
  for (const [where, path] of pages) {
    await session.page.goto(path);
    await expectFits(session.page, where);
  }
  await closeAll(session);
}

test('signed out: the sign-in page fits', async ({ page, loginPage }) => {
  await loginPage.goto();
  await expectFits(page, 'sign-in');
  await loginPage.submit.click();
  await expectFits(page, 'sign-in, with errors');
});

test('every signed-in page fits the width', async ({ browser, baseURL, request }) => {
  const api = {
    author: await ContractsApi.signIn(request, users.author, password()),
    reviewer: await ContractsApi.signIn(request, users.reviewer, password()),
    approver: await ContractsApi.signIn(request, users.approver, password()),
  };
  // A long title and counterparty, and a contract with history and every Approver action.
  const draft = await api.author.create(newContract({ title: 'Facilities management and maintenance services for the northern regional offices', counterpartyName: 'Northern Regional Facilities Management Consolidated Ltd' }));
  const active = await api.author.createActive(newContract({ endDate: isoDate(10), renewalNoticeDays: 30 }), api.reviewer, api.approver);

  await checkPages(browser, baseURL, 'author', [
    ['dashboard', '/'],
    ['contract list', '/Contracts'],
    ['contract list, filters with errors', '/Contracts?ValueMin=lots&EndFrom=2030-01-01&EndTo=2020-01-01'],
    ['a draft with long names', `/Contracts/Details/${draft.id}`],
    ['new contract', '/Contracts/Create'],
    ['edit contract', `/Contracts/Edit/${draft.id}`],
    ['notifications', '/Notifications'],
  ]);
  await checkPages(browser, baseURL, 'approver', [
    ['an active contract, with history and actions', `/Contracts/Details/${active.id}`],
  ]);
  await checkPages(browser, baseURL, 'admin', [
    ['users', '/admin/users'],
    ['new user', '/admin/users/new'],
    ['audit log', '/admin/audit'],
  ]);
});

test.describe('the nav bar on a phone', () => {
  test.use({ storageState: authFile('admin') });

  test('folds into a menu button that opens and works', async ({ page, dashboardPage }) => {
    await dashboardPage.goto();
    const menu = page.getByRole('button', { name: 'Toggle navigation' });

    await expect(menu).toBeVisible();
    await expect(menu).toHaveAttribute('aria-expanded', 'false');
    await expect(dashboardPage.nav.contracts, 'links hidden until the menu opens').toBeHidden();

    await menu.click();
    await expect(menu).toHaveAttribute('aria-expanded', 'true');
    for (const link of [dashboardPage.nav.dashboard, dashboardPage.nav.contracts, dashboardPage.nav.adminUsers, dashboardPage.nav.adminAudit, dashboardPage.nav.notifications, dashboardPage.nav.signOutButton]) {
      await expect.soft(link).toBeVisible();
    }
    await expectFits(page, 'the open menu');

    await dashboardPage.nav.contracts.click();
    await expect(page).toHaveURL(/\/Contracts$/);
  });
});
