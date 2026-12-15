import AxeBuilder from '@axe-core/playwright';
import { type Browser, type Page } from '@playwright/test';
import { test, expect } from '@fixtures/test';
import { isoDate, newContract } from '@data/newContract';
import { authFile, users, type SavedSession } from '@data/users';
import { ContractsApi } from '@helpers/contractsApi';
import { requireEnv } from '@helpers/env';
import { closeAll, sessionAs } from '@helpers/sessions';
import { ContractFormPage } from '@pages/ContractFormPage';
import { LoginPage } from '@pages/LoginPage';
import { NewUserPage } from '@pages/admin/NewUserPage';

/**
 * WCAG 2.2 AA (spec UI-02): labelled form controls, keyboard operable, visible focus, sufficient
 * contrast, and errors announced to screen readers.
 *
 * An automated scan (axe-core, WCAG 2.0–2.2 A and AA rules) runs on every page, in the states
 * that matter: empty, full, and showing errors. A scan finds about half of what a person would,
 * so the rest of UI-02 is checked directly: using the app by keyboard alone, seeing where focus
 * is, and how errors are tied to their fields.
 */

const WCAG = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];
const password = () => requireEnv('SEED_PASSWORD');

/** Scans the page as it is now; each violation is reported with the elements it affects. */
async function expectNoViolations(page: Page, where: string): Promise<void> {
  const { violations } = await new AxeBuilder({ page }).withTags(WCAG).analyze();
  const found = violations.map((v) => `${v.id} (${v.impact}): ${v.help}. ${v.nodes.map((n) => n.target.join(' ')).join(' | ')}`);
  expect.soft(found, `accessibility violations on ${where}`).toEqual([]);
}

async function scanAs(browser: Browser, baseURL: string | undefined, saved: SavedSession, pages: [string, string][]): Promise<void> {
  const session = await sessionAs(browser, baseURL, saved);
  for (const [where, path] of pages) {
    await test.step(where, async () => {
      await session.page.goto(path);
      await expectNoViolations(session.page, where);
    });
  }
  await closeAll(session);
}

async function apis(request: Parameters<typeof ContractsApi.signIn>[0]) {
  return {
    author: await ContractsApi.signIn(request, users.author, password()),
    reviewer: await ContractsApi.signIn(request, users.reviewer, password()),
    approver: await ContractsApi.signIn(request, users.approver, password()),
  };
}

test.describe('Automated scan of every page (axe-core)', () => {
  test('signed out: sign-in, and sign-in with errors', async ({ page, loginPage }) => {
    await loginPage.goto();
    await expectNoViolations(page, 'sign-in');

    await loginPage.submit.click();
    await expect(loginPage.userNameError).not.toBeEmpty();
    await expectNoViolations(page, 'sign-in, both fields missing');

    await loginPage.signIn('no.such.user', 'wrong-password-123');
    await expect(loginPage.error).toBeVisible();
    await expectNoViolations(page, 'sign-in, wrong password');
  });

  test('contracts: list, filters with errors, every kind of contract page, and the forms', async ({ browser, baseURL, request }) => {
    const api = await apis(request);
    const draft = await api.author.create(newContract());
    const inReview = await api.author.submit(await api.author.create(newContract()));
    const pending = await api.reviewer.forward(await api.author.submit(await api.author.create(newContract())));
    // Expiring soon, so an Approver sees Renew and Terminate.
    const active = await api.author.createActive(newContract({ endDate: isoDate(10), renewalNoticeDays: 30 }), api.reviewer, api.approver);

    await scanAs(browser, baseURL, 'author', [
      ['dashboard (Author)', '/'],
      ['contract list', '/Contracts'],
      ['contract list, filters with errors', '/Contracts?ValueMin=lots&EndFrom=2030-01-01&EndTo=2020-01-01'],
      ['contract list, sorted, two pages', '/Contracts?Sort=Value&Desc=true&PageSize=5'],
      ['contract list, nothing found', '/Contracts?Q=zzzz-nothing-matches'],
      ['a draft (owner)', `/Contracts/Details/${draft.id}`],
      ['new contract', '/Contracts/Create'],
      ['edit contract', `/Contracts/Edit/${draft.id}`],
      ['notifications', '/Notifications'],
    ]);
    await scanAs(browser, baseURL, 'reviewer', [
      ['dashboard (Reviewer)', '/'],
      ['in review (Reviewer)', `/Contracts/Details/${inReview.id}`],
    ]);
    await scanAs(browser, baseURL, 'approver', [
      ['dashboard (Approver)', '/'],
      ['pending approval (Approver)', `/Contracts/Details/${pending.id}`],
      ['active and expiring (Approver)', `/Contracts/Details/${active.id}`],
    ]);
  });

  test('the contract form showing every kind of error', async ({ browser, baseURL }) => {
    const session = await sessionAs(browser, baseURL, 'author');
    const form = new ContractFormPage(session.page);
    await form.goto();
    await form.submitSkippingBrowserChecks({ title: '', counterpartyName: 'x', value: -1, startDate: 'soon', endDate: '' });
    await expect(form.error('title')).not.toBeEmpty();
    await expectNoViolations(session.page, 'new contract, with errors');
    await closeAll(session);
  });

  test('admin: users, new user with errors, edit user, audit log', async ({ browser, baseURL }) => {
    await scanAs(browser, baseURL, 'admin', [
      ['dashboard (Admin)', '/'],
      ['users', '/admin/users'],
      ['new user', '/admin/users/new'],
      ['audit log', '/admin/audit'],
      ['audit log, filtered to nothing', '/admin/audit?entityType=User&auditAction=nothing.matches'],
    ]);

    const session = await sessionAs(browser, baseURL, 'admin');
    const newUserPage = new NewUserPage(session.page);
    await newUserPage.goto();
    await newUserPage.submit.click();
    await expectNoViolations(session.page, 'new user, with errors');
    await session.page.goto('/admin/users');
    await session.page.getByTestId('user-link').first().click();
    await expectNoViolations(session.page, 'edit user');
    await closeAll(session);
  });

  test('error pages: not found, and not allowed', async ({ browser, baseURL }) => {
    await scanAs(browser, baseURL, 'viewer', [
      ['dashboard (Viewer)', '/'],
      ['a contract that doesn\'t exist', '/Contracts/Details/00000000-0000-0000-0000-000000000000'],
      ['a page that doesn\'t exist', '/no/such/page'],
      ['an admin page, as a Viewer', '/admin/users'],
    ]);
  });
});

test.describe('Keyboard', () => {
  test('signing in needs only the keyboard, and the first Tab offers a skip link', async ({ page, loginPage }) => {
    await loginPage.goto();

    await page.keyboard.press('Tab');
    await expect(page.getByRole('link', { name: 'Skip to main content' })).toBeFocused();
    await page.keyboard.press('Enter');
    await page.keyboard.press('Tab');
    // The skip link lands in main: the next stop is past the nav bar.
    await expect(loginPage.userName).toBeFocused();

    await page.keyboard.type(users.viewer);
    await page.keyboard.press('Tab');
    await expect(loginPage.password).toBeFocused();
    await page.keyboard.type(password());
    await page.keyboard.press('Enter');

    await expect(loginPage.nav.currentUser).toHaveText('Vera Viewer');
  });

  test.describe('signed in', () => {
    test.use({ storageState: authFile('author') });

    test('a contract can be found, sorted and opened by keyboard alone', async ({ page, contractListPage }) => {
      await contractListPage.goto();
      await contractListPage.search.focus();
      await page.keyboard.type('CTR-');
      await page.keyboard.press('Enter');
      await expect(contractListPage.search).toHaveValue('CTR-');

      await contractListPage.sortLink('value').focus();
      await page.keyboard.press('Enter');
      await expect(contractListPage.sortHeader('value')).toHaveAttribute('aria-sort', 'ascending');

      const first = contractListPage.rows.first().getByTestId('contract-link');
      const reference = (await first.textContent())!.trim();
      await first.focus();
      await page.keyboard.press('Enter');
      await expect(page.getByTestId('contract-reference')).toHaveText(reference);
    });

    test('a new contract can be filled in and saved by keyboard alone', async ({ page, contractFormPage }) => {
      const input = newContract();
      await contractFormPage.goto();
      await contractFormPage.title.focus();
      await page.keyboard.type(input.title);
      await page.keyboard.press('Tab'); // description
      await page.keyboard.press('Tab');
      await page.keyboard.type(input.counterpartyName);
      await page.keyboard.press('Tab'); // type: Services is first
      await page.keyboard.press('Tab');
      await page.keyboard.type(String(input.value));
      await page.keyboard.press('Tab');
      await page.keyboard.type(input.startDate);
      await page.keyboard.press('Tab');
      await page.keyboard.type(input.endDate);
      await expect(contractFormPage.endDate).toBeFocused();
      await page.keyboard.press('Enter');

      await expect(contractFormPage.flashSuccess).toBeVisible();
      await expect(page.getByTestId('contract-title')).toHaveText(input.title);
    });

    test('every control shows where focus is', async ({ page }) => {
      for (const path of ['/Contracts', '/Contracts/Create']) {
        await page.goto(path);
        // Tab through the page from the top, checking each stop.
        for (let stop = 0; stop < 40; stop++) {
          await page.keyboard.press('Tab');
          const focused = await page.evaluate(() => {
            const el = document.activeElement as HTMLElement | null;
            if (!el || el === document.body) return null;
            const style = getComputedStyle(el);
            const outline = style.outlineStyle !== 'none' && parseFloat(style.outlineWidth) > 0;
            const ring = style.boxShadow !== 'none';
            return { name: `${el.tagName.toLowerCase()}${el.id ? '#' + el.id : ''} "${(el.getAttribute('aria-label') ?? el.textContent ?? '').trim().slice(0, 30)}"`, visible: outline || ring };
          });
          if (!focused) break;
          expect.soft(focused.visible, `${path}: focus is visible on ${focused.name}`).toBe(true);
        }
      }
    });
  });
});

test.describe('Errors are announced (screen readers)', () => {
  test.use({ storageState: authFile('author') });

  test('each field with an error is marked invalid and described by its message', async ({ page, contractFormPage }) => {
    await contractFormPage.goto();
    await contractFormPage.submitSkippingBrowserChecks({ title: '', counterpartyName: 'x', startDate: 'soon' });

    for (const [field, input] of [['title', contractFormPage.title], ['counterparty', contractFormPage.counterparty], ['start-date', contractFormPage.startDate]] as const) {
      const message = (await contractFormPage.error(field).textContent())!.trim();
      expect(message, `${field} has an error`).not.toBe('');
      await expect.soft(input, `${field} is marked invalid`).toHaveAttribute('aria-invalid', 'true');
      // What a screen reader reads with the field: its label, then the error.
      await expect.soft(input, `${field} is described by its error`).toHaveAccessibleDescription(message);
    }
    // Fields without an error aren't marked.
    await expect.soft(contractFormPage.description).not.toHaveAttribute('aria-invalid', 'true');
    // And the page's title says so, the first thing read when the page loads.
    await expect.soft(page).toHaveTitle(/^Error/);
  });

  test('sign-in errors are announced as they appear', async ({ browser, baseURL }) => {
    const context = await browser.newContext({ baseURL, storageState: { cookies: [], origins: [] } });
    const login = new LoginPage(await context.newPage());
    await login.goto();
    await login.signIn('no.such.user', 'wrong-password-123');

    await expect(login.error).toHaveAttribute('role', 'alert');
    await expect(login.userName, 'the form isn\'t marked invalid field by field: AUTH-07 gives no hint which was wrong').not.toHaveAttribute('aria-invalid', 'true');
    await context.close();
  });
});
