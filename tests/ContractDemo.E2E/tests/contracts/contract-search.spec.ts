import { test, expect } from '@fixtures/test';
import { isoDate } from '@data/newContract';
import { authFile } from '@data/users';

/**
 * Contract list search and filters (spec SR-01, UI-06), read-only over the seeded contracts.
 * Assertions are properties of the results (every row matches the filters), so they don't
 * depend on which contracts the seed happens to hold, only that some match.
 */
test.use({ storageState: authFile('viewer') });

const statusLabels = ['Draft', 'In review', 'Pending approval', 'Approved', 'Active', 'Expired', 'Terminated'];

test.describe('Status filter', () => {
  test('starts with any status, and offers every status', async ({ contractListPage }) => {
    await contractListPage.goto();

    await expect(contractListPage.anyStatus).toHaveText('Any status');
    await expect(contractListPage.selectedStatuses).toHaveCount(0);
    await expect(contractListPage.statusPicker.locator('option')).toHaveText(['Add a status…', ...statusLabels]);
  });

  test('+ adds a status: it is listed beside the picker, leaves the picker, and filters the list', async ({ contractListPage }) => {
    await contractListPage.goto();

    await contractListPage.addStatus('Expired');
    await expect(contractListPage.selectedStatuses).toHaveText(['Expired ×']);
    await expect(contractListPage.anyStatus).toHaveCount(0);
    await expect(contractListPage.statusPicker.locator('option', { hasText: 'Expired' })).toHaveCount(0);

    await contractListPage.addStatus('Terminated');
    await expect(contractListPage.selectedStatuses).toHaveText(['Expired ×', 'Terminated ×']);

    await expect(contractListPage.rows.first()).toBeVisible();
    for (const status of await contractListPage.column('contract-status')) {
      expect.soft(['Expired', 'Terminated']).toContain(status);
    }
  });

  test('× removes a status and puts it back in the picker', async ({ contractListPage }) => {
    await contractListPage.goto();
    await contractListPage.addStatus('Expired');
    await contractListPage.addStatus('Terminated');

    await contractListPage.removeStatus('Expired');

    await expect(contractListPage.selectedStatuses).toHaveText(['Terminated ×']);
    await expect(contractListPage.statusPicker.locator('option', { hasText: 'Expired' })).toHaveCount(1);
    for (const status of await contractListPage.column('contract-status')) {
      expect.soft(status).toBe('Terminated');
    }

    await contractListPage.removeStatus('Terminated');
    await expect(contractListPage.anyStatus).toBeVisible();
  });

  test('adding and removing statuses keeps the other filters', async ({ contractListPage }) => {
    await contractListPage.goto();
    await contractListPage.search.fill('lease');
    await contractListPage.endFrom.fill('2020-01-01');

    await contractListPage.addStatus('Active');
    await expect(contractListPage.search).toHaveValue('lease');
    await expect(contractListPage.endFrom).toHaveValue('2020-01-01');

    await contractListPage.removeStatus('Active');
    await expect(contractListPage.search).toHaveValue('lease');
    await expect(contractListPage.endFrom).toHaveValue('2020-01-01');
  });

  test('every status can be selected at once', async ({ contractListPage }) => {
    await contractListPage.goto();
    for (const label of statusLabels) {
      await contractListPage.addStatus(label);
    }

    await expect(contractListPage.selectedStatuses).toHaveText(statusLabels.map((l) => `${l} ×`));
    await expect(contractListPage.statusPicker.locator('option')).toHaveText(['Add a status…']);
  });
});

test.describe('Dates (UI-06)', () => {
  test('every date filter takes YYYY-MM-DD, as dates are displayed', async ({ contractListPage }) => {
    await contractListPage.goto();

    for (const input of contractListPage.dateInputs) {
      await expect.soft(input).toHaveAttribute('type', 'text');
      await expect.soft(input).toHaveAttribute('placeholder', 'YYYY-MM-DD');
    }
    for (const date of [...(await contractListPage.column('contract-start')), ...(await contractListPage.column('contract-end'))]) {
      expect.soft(date).toMatch(/^\d{4}-\d{2}-\d{2}$/);
    }
  });

  test('a typed date range filters the list and stays in the form', async ({ contractListPage }) => {
    await contractListPage.goto();
    await contractListPage.endFrom.fill('2027-01-01');
    await contractListPage.endTo.fill('2027-12-31');
    await contractListPage.applyFilters.click();

    await expect(contractListPage.endFrom).toHaveValue('2027-01-01');
    await expect(contractListPage.endTo).toHaveValue('2027-12-31');
    await expect(contractListPage.rows.first()).toBeVisible();
    for (const end of await contractListPage.column('contract-end')) {
      expect.soft(end >= '2027-01-01' && end <= '2027-12-31', `ends ${end}`).toBe(true);
    }
  });
});

test.describe('Search for an audit (SR-01)', () => {
  test('filters combine to find an old contract', async ({ contractListPage }) => {
    await contractListPage.goto();
    await contractListPage.addStatus('Expired');
    await contractListPage.addStatus('Terminated');
    await contractListPage.ownerFilter.selectOption({ label: 'Arlo Author' });
    await contractListPage.endFrom.fill('2020-01-01');
    await contractListPage.endTo.fill(isoDate(0));
    await contractListPage.applyFilters.click();

    await expect(contractListPage.rows.first()).toBeVisible();
    for (const owner of await contractListPage.column('contract-owner')) {
      expect.soft(owner).toBe('Arlo Author');
    }
    for (const status of await contractListPage.column('contract-status')) {
      expect.soft(['Expired', 'Terminated']).toContain(status);
    }
    for (const end of await contractListPage.column('contract-end')) {
      expect.soft(end >= '2020-01-01' && end <= isoDate(0), `ends ${end}`).toBe(true);
    }
    // The filters stay applied, so the search can be refined.
    await expect(contractListPage.ownerFilter.locator('option:checked')).toHaveText('Arlo Author');
    await expect(contractListPage.selectedStatuses).toHaveText(['Expired ×', 'Terminated ×']);
  });

  test('deactivated owners can still be chosen, so their contracts stay findable', async ({ contractListPage }) => {
    await contractListPage.goto();

    await expect(contractListPage.ownerFilter.locator('option', { hasText: 'Abby Author (deactivated)' })).toHaveCount(1);
  });

  test('a date range that ends before it begins is rejected, keeping what was typed', async ({ contractListPage }) => {
    await contractListPage.goto();
    await expect(contractListPage.filterErrors).toHaveCount(0);

    await contractListPage.endFrom.fill(isoDate(0));
    await contractListPage.endTo.fill(isoDate(-1));
    await contractListPage.applyFilters.click();

    await expect(contractListPage.filterErrors).toContainText('The end date range ends before it begins.');
    await expect(contractListPage.endFrom).toHaveValue(isoDate(0));
    await expect(contractListPage.endTo).toHaveValue(isoDate(-1));
    await expect(contractListPage.rows.first()).toBeVisible();
  });
});
