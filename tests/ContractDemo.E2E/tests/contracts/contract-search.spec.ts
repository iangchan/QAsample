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

/*
 * Filter values the app can't use. Each is refused with a message naming the filter, the rest of
 * the search still runs, and what was typed stays in the form to be corrected. Values the browser
 * stops (a date not in YYYY-MM-DD) are also sent straight in the URL, as a bookmark or a link
 * someone edited would, to check the server.
 */
test.describe('Filter values that can\'t be used (SR-01, SR-04, UI-06)', () => {
  test('a value range whose minimum is above its maximum is rejected', async ({ contractListPage }) => {
    await contractListPage.goto();
    await contractListPage.valueMin.fill('5000');
    await contractListPage.valueMax.fill('100');
    await contractListPage.applyFilters.click();

    await expect(contractListPage.filterErrors).toHaveText('The minimum value can\'t be greater than the maximum.');
    await expect(contractListPage.valueMin).toHaveValue('5000');
    await expect(contractListPage.valueMax).toHaveValue('100');
    await expect(contractListPage.rows.first()).toBeVisible();
  });

  test('the browser won\'t send a date filter that isn\'t YYYY-MM-DD', async ({ page, contractListPage }) => {
    await contractListPage.goto();
    await contractListPage.endTo.fill('12/31/2030');
    await contractListPage.applyFilters.click();

    expect(await contractListPage.endTo.evaluate((input: HTMLInputElement) => input.validity.patternMismatch)).toBe(true);
    expect(new URL(page.url()).search).toBe('');
  });

  for (const [filter, label, testId] of [
    ['StartFrom', 'Starts on or after', 'filter-start-from'],
    ['StartTo', 'Starts on or before', 'filter-start-to'],
    ['EndFrom', 'Ends on or after', 'filter-end-from'],
    ['EndTo', 'Ends on or before', 'filter-end-to'],
  ] as const) {
    test(`a ${label.toLowerCase()} date not in YYYY-MM-DD is named, and kept as typed`, async ({ page, contractListPage }) => {
      await page.goto(`/Contracts?${filter}=${encodeURIComponent('12/31/2030')}`);

      await expect(contractListPage.filterErrors).toHaveText(`${label}: Enter the date as YYYY-MM-DD, for example 2026-12-13.`);
      await expect(page.getByTestId(testId)).toHaveValue('12/31/2030');
      await expect(contractListPage.rows.first()).toBeVisible();
    });
  }

  test('a value filter that isn\'t a number is named', async ({ page, contractListPage }) => {
    await page.goto('/Contracts?ValueMin=lots&ValueMax=100');

    await expect(contractListPage.filterErrors).toHaveText('Minimum value: Enter a number.');
    await expect(contractListPage.valueMax).toHaveValue('100');
    await expect(contractListPage.rows.first()).toBeVisible();
  });

  for (const [query, message] of [
    ['Page=0', 'Page must be 1 or more.'],
    ['Page=first', 'Page: Enter a number.'],
    ['PageSize=0', 'Page size must be 1–100.'],
    ['PageSize=101', 'Page size must be 1–100.'],
  ] as const) {
    test(`an out-of-range page in the URL (${query}) shows the first page instead`, async ({ page, contractListPage }) => {
      await page.goto(`/Contracts?${query}`);

      await expect(contractListPage.filterErrors).toHaveText(message);
      await expect(contractListPage.rows.first()).toBeVisible();
    });
  }
});
