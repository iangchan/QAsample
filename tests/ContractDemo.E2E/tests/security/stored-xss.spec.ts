import { randomBytes } from 'node:crypto';
import { type Page } from '@playwright/test';
import { test, expect } from '@fixtures/test';
import { newContract } from '@data/newContract';
import { closeAll, sessionAs } from '@helpers/sessions';
import { AuditLogPage } from '@pages/admin/AuditLogPage';
import { ContractDetailsPage } from '@pages/ContractDetailsPage';
import { ContractFormPage } from '@pages/ContractFormPage';
import { ContractListPage } from '@pages/ContractListPage';
import { DashboardPage } from '@pages/DashboardPage';

/**
 * Stored XSS (SEC-02): text a user saves is shown back as text on every page that displays it,
 * never as HTML. The contract is created through the web form, as an attacker would.
 *
 * The page's content security policy would stop an injected script from running, so checking
 * that "nothing ran" would pass even if the encoding broke. Instead, every payload marks its
 * HTML with a data-xss attribute: if a page ever rendered one as HTML, an element with that
 * attribute would exist. The check runs on each page, with the script check as a second line.
 */

const injected = '[data-xss]';

function payloads() {
  const id = randomBytes(4).toString('hex');
  return {
    id,
    title: `XSS ${id} <script data-xss>window.__xss = 1</script>`,
    counterpartyName: `"><img src=x data-xss onerror="window.__xss = 1"> Ltd ${id}`,
    description: `<b data-xss>bold</b> <a data-xss href="javascript:window.__xss = 1">link</a> <svg data-xss onload="window.__xss = 1"></svg> & "quotes" 'apostrophes'`,
  };
}

/** No payload became an element, and no script set the flag. */
async function expectNothingInjected(page: Page, where: string): Promise<void> {
  await expect(page.locator(injected), `${where}: no element from the payloads`).toHaveCount(0);
  expect(await page.evaluate(() => (window as unknown as { __xss?: number }).__xss), `${where}: no payload script ran`).toBeUndefined();
}

test.describe('Stored XSS (SEC-02)', () => {
  test('text saved through the contract form is shown as text everywhere it appears', async ({ browser, baseURL }) => {
    const p = payloads();
    const author = await sessionAs(browser, baseURL, 'author');
    const admin = await sessionAs(browser, baseURL, 'admin');
    const dialogs: string[] = [];
    for (const page of [author.page, admin.page]) page.on('dialog', (d) => { dialogs.push(d.message()); void d.dismiss(); });

    try {
      const form = new ContractFormPage(author.page);
      await form.goto();
      await form.submit(newContract({ title: p.title, counterpartyName: p.counterpartyName, description: p.description }));
      const details = new ContractDetailsPage(author.page);
      const contractId = await details.contractId();

      await test.step('contract details', async () => {
        await expect(details.title).toHaveText(p.title);
        await expect(author.page.getByTestId('field-counterparty')).toHaveText(p.counterpartyName);
        await expect(author.page.getByTestId('field-description')).toHaveText(p.description);
        await expectNothingInjected(author.page, 'details');
      });

      await test.step('contract list, searched by its id', async () => {
        const list = new ContractListPage(author.page);
        await list.goto();
        await list.searchFor(p.id);
        await expect(list.rows).toHaveCount(1);
        await expect(list.rows.first().getByTestId('contract-title')).toHaveText(p.title);
        await expectNothingInjected(author.page, 'list');
      });

      await test.step('dashboard drafts', async () => {
        const dashboard = new DashboardPage(author.page);
        await dashboard.goto();
        await expect(dashboard.drafts.getByText(p.title, { exact: true })).toBeVisible();
        await expectNothingInjected(author.page, 'dashboard');
      });

      await test.step('edit form keeps the text in its fields', async () => {
        await form.gotoEdit(contractId);
        await expect(form.title).toHaveValue(p.title);
        await expect(form.counterparty).toHaveValue(p.counterpartyName);
        await expect(form.description).toHaveValue(p.description);
        await expectNothingInjected(author.page, 'edit form');
      });

      await test.step('admin audit log, where the created values are listed', async () => {
        const audit = new AuditLogPage(admin.page);
        await audit.gotoAction('contract.created');
        await expect(audit.rows.first()).toBeVisible();
        await expectNothingInjected(admin.page, 'audit log');
      });

      expect(dialogs, 'no alert, confirm or prompt opened').toEqual([]);
    } finally {
      await closeAll(author, admin);
    }
  });
});
