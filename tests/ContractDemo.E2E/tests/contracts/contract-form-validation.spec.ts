import { test, expect } from '@fixtures/test';
import { addDays, isoDate, newContract } from '@data/newContract';
import { authFile, users } from '@data/users';
import { ContractsApi } from '@helpers/contractsApi';
import { requireEnv } from '@helpers/env';
import { type ContractField } from '@pages/ContractFormPage';
import { type ContractInput } from '@helpers/contractsApi';

/*
 * The New Contract and Edit Contract forms enforce the field rules in spec §4.1 (CT-02, CT-03, UI-06).
 *
 * Every rule is checked twice:
 * - In the browser, as a user meets it: the field shows an error and no contract is created.
 *   The wording here comes from the browser's validation script, so these tests check where
 *   the error appears, not its exact text.
 * - On the server, with the browser's checks skipped: the server is what actually protects the
 *   data, so these tests check its exact message.
 * The boundaries themselves (3 and 200 characters, 0 and 10,000,000.00, exactly 10 years, ...)
 * are accepted.
 */

test.use({ storageState: authFile('author') });

const start = isoDate(30);

type Rule = { name: string; input: Partial<ContractInput>; field: ContractField; message: string };

const rules: Rule[] = [
  { name: 'Title is required', input: { title: '' }, field: 'title', message: 'The Title field is required.' },
  { name: 'Title of only spaces counts as empty', input: { title: '     ' }, field: 'title', message: 'The Title field is required.' },
  { name: 'Title shorter than 3 characters', input: { title: 'ab' }, field: 'title', message: 'Title must be 3–200 characters.' },
  { name: 'Title longer than 200 characters', input: { title: 'x'.repeat(201) }, field: 'title', message: 'Title must be 3–200 characters.' },
  { name: 'Description longer than 5,000 characters', input: { description: 'x'.repeat(5001) }, field: 'description', message: 'Description must be at most 5000 characters.' },
  { name: 'Counterparty is required', input: { counterpartyName: '' }, field: 'counterparty', message: 'The Counterparty field is required.' },
  { name: 'Counterparty shorter than 2 characters', input: { counterpartyName: 'A' }, field: 'counterparty', message: 'Counterparty name must be 2–200 characters.' },
  { name: 'Value 0 for a contract that is not an NDA (CT-02)', input: { contractType: 'Services', value: 0 }, field: 'value', message: 'Value must be greater than 0 unless the contract is an NDA.' },
  { name: 'Value over 10,000,000.00 (CT-02)', input: { value: 10_000_000.01 }, field: 'value', message: 'Value must be between 0.00 and 10,000,000.00.' },
  { name: 'Value below 0 (CT-02)', input: { value: -1 }, field: 'value', message: 'Value must be between 0.00 and 10,000,000.00.' },
  { name: 'Value with more than 2 decimal places (CT-02)', input: { value: 1.005 }, field: 'value', message: 'Value can have at most 2 decimal places.' },
  { name: 'Start date is required', input: { startDate: '' }, field: 'start-date', message: 'The Start Date field is required.' },
  { name: 'Start date not in YYYY-MM-DD (UI-06)', input: { startDate: '01/02/2027' }, field: 'start-date', message: 'Enter the date as YYYY-MM-DD, for example 2026-12-13.' },
  { name: 'End date not in YYYY-MM-DD (UI-06)', input: { endDate: '2027-1-5' }, field: 'end-date', message: 'Enter the date as YYYY-MM-DD, for example 2026-12-13.' },
  { name: 'End date the same as the start date (CT-03)', input: { startDate: start, endDate: start }, field: 'end-date', message: 'End date must be after the start date.' },
  { name: 'Term over 10 years (CT-03)', input: { startDate: start, endDate: addDays(addYears(start, 10), 1) }, field: 'end-date', message: 'The contract term can be at most 10 years.' },
  { name: 'Renewal notice over 180 days', input: { renewalNoticeDays: 181 }, field: 'renewal-notice', message: 'Renewal notice must be 0–180 days.' },
  { name: 'Renewal notice below 0', input: { renewalNoticeDays: -1 }, field: 'renewal-notice', message: 'Renewal notice must be 0–180 days.' },
];

/**
 * Not checked in the browser test below: the browser can't check the first group (they depend on
 * another field or on the server's rules), and the overlong ones can't be typed at all (the field
 * stops at its limit, which has its own test).
 */
const serverOnly = new Set([
  'Title longer than 200 characters',
  'Description longer than 5,000 characters',
  'Title of only spaces counts as empty',
  'Value 0 for a contract that is not an NDA (CT-02)',
  'Value with more than 2 decimal places (CT-02)',
  'End date the same as the start date (CT-03)',
  'Term over 10 years (CT-03)',
  'Start date not in YYYY-MM-DD (UI-06)',
  'End date not in YYYY-MM-DD (UI-06)',
]);

function addYears(date: string, years: number): string {
  const d = new Date(`${date}T00:00:00Z`);
  d.setUTCFullYear(d.getUTCFullYear() + years);
  return d.toISOString().slice(0, 10);
}

/** A valid contract with one rule broken. */
function breaking(rule: Rule): ContractInput {
  return { ...newContract({ startDate: start, endDate: addDays(start, 365) }), ...rule.input };
}

test.describe('New contract form: each rule, in the browser', () => {
  for (const rule of rules.filter((r) => !serverOnly.has(r.name))) {
    test(rule.name, async ({ page, contractFormPage, contractDetailsPage }) => {
      await contractFormPage.goto();
      await contractFormPage.submit(breaking(rule));

      // The error appears on the right field, and only there; nothing is created.
      await expect(contractFormPage.error(rule.field)).not.toBeEmpty();
      expect((await contractFormPage.shownErrors()).map((e) => e.split(':')[0]), 'fields with an error').toEqual([rule.field]);
      await expect(page).toHaveURL(/\/Contracts\/Create$/i);
      await expect(contractDetailsPage.reference).toHaveCount(0);
    });
  }
});

test('text fields stop at their maximum length', async ({ contractFormPage }) => {
  await contractFormPage.goto();
  await contractFormPage.fill({ title: 't'.repeat(250), description: 'd'.repeat(5100), counterpartyName: 'c'.repeat(250) });

  await expect(contractFormPage.title).toHaveValue('t'.repeat(200));
  await expect(contractFormPage.description).toHaveValue('d'.repeat(5000));
  await expect(contractFormPage.counterparty).toHaveValue('c'.repeat(200));
});

test.describe('New contract form: each rule, on the server', () => {
  for (const rule of rules) {
    test(rule.name, async ({ contractFormPage, contractDetailsPage }) => {
      await contractFormPage.goto();
      await contractFormPage.submitSkippingBrowserChecks(breaking(rule));

      await expect(contractFormPage.error(rule.field)).toHaveText(rule.message);
      expect(await contractFormPage.shownErrors(), 'only the broken field has an error').toEqual([`${rule.field}: ${rule.message}`]);
      await expect(contractDetailsPage.reference).toHaveCount(0);
    });
  }

  test('every broken field is reported at once, and what was typed is kept (CT-06)', async ({ contractFormPage, contractDetailsPage }) => {
    const input = { ...newContract({ startDate: start }), title: '', counterpartyName: 'Kept Counterparty Ltd', value: 0, contractType: 'Services', endDate: addDays(addYears(start, 10), 1) } satisfies ContractInput;

    await contractFormPage.goto();
    await contractFormPage.submitSkippingBrowserChecks(input);

    expect(await contractFormPage.shownErrors()).toEqual([
      'end-date: The contract term can be at most 10 years.',
      'title: The Title field is required.',
      'value: Value must be greater than 0 unless the contract is an NDA.',
    ]);
    await expect(contractFormPage.counterparty).toHaveValue('Kept Counterparty Ltd');
    await expect(contractFormPage.endDate).toHaveValue(input.endDate);
    await expect(contractDetailsPage.reference).toHaveCount(0);
  });
});

test.describe('New contract form: the limits themselves are accepted', () => {
  test('the shortest title and counterparty, an NDA worth 0, and no renewal notice', async ({ contractFormPage, contractDetailsPage }) => {
    await contractFormPage.goto();
    await contractFormPage.submit({ ...newContract({ startDate: start, endDate: addDays(start, 1) }), title: 'abc', counterpartyName: 'AB', contractType: 'NDA', value: 0, renewalNoticeDays: 0 });

    await expect(contractDetailsPage.status).toHaveText('Draft');
    await expect(contractDetailsPage.title).toHaveText('abc');
    await expect(contractDetailsPage.value).toHaveText('$0.00');
  });

  test('the longest title, description and counterparty, the top value, a 10-year term and 180 days\' notice', async ({ contractFormPage, contractDetailsPage }) => {
    const title = `${'T'.repeat(190)}${Date.now().toString().slice(-10)}`;
    await contractFormPage.goto();
    await contractFormPage.submit({ ...newContract(), title, description: 'd'.repeat(5000), counterpartyName: 'C'.repeat(200), value: 10_000_000, startDate: start, endDate: addYears(start, 10), renewalNoticeDays: 180 });

    await expect(contractDetailsPage.status).toHaveText('Draft');
    await expect(contractDetailsPage.title).toHaveText(title);
    await expect(contractDetailsPage.value).toHaveText('$10,000,000.00');
    await expect(contractDetailsPage.endDate).toHaveText(addYears(start, 10));
  });

  test('spaces around the title and counterparty are trimmed', async ({ contractFormPage, contractDetailsPage }) => {
    const input = newContract({ startDate: start, endDate: addDays(start, 365) });
    await contractFormPage.goto();
    await contractFormPage.submit({ ...input, title: `   ${input.title}   ` });

    // The page collapses spaces anyway; the edit form shows the stored value exactly.
    await contractFormPage.gotoEdit(await contractDetailsPage.contractId());
    await expect(contractFormPage.title).toHaveValue(input.title);
  });
});

test.describe('Edit contract form', () => {
  test('the same rules apply when editing, and nothing is saved', async ({ request, contractFormPage, contractDetailsPage }) => {
    const api = await ContractsApi.signIn(request, users.author, requireEnv('SEED_PASSWORD'));
    const input = newContract({ startDate: start, endDate: addDays(start, 365) });
    const contract = await api.create(input);

    await contractFormPage.gotoEdit(contract.id);
    await contractFormPage.submitSkippingBrowserChecks({ title: 'ab', endDate: start });

    expect(await contractFormPage.shownErrors()).toEqual([
      'end-date: End date must be after the start date.',
      'title: Title must be 3–200 characters.',
    ]);
    await contractDetailsPage.gotoContract(contract.id);
    await expect(contractDetailsPage.title).toHaveText(input.title);
    await expect(contractDetailsPage.history('contract.updated')).toHaveCount(0);
  });
});
