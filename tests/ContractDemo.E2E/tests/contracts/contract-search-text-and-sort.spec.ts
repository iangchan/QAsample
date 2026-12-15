import { randomBytes } from 'node:crypto';
import { type APIRequestContext } from '@playwright/test';
import { test, expect } from '@fixtures/test';
import { isoDate, newContract } from '@data/newContract';
import { authFile, users } from '@data/users';
import { type Contract, ContractsApi, type ContractInput } from '@helpers/contractsApi';
import { requireEnv } from '@helpers/env';
import { type SortColumn } from '@pages/ContractListPage';

/**
 * The contract list's search box (SR-02) and sorting (SR-03).
 *
 * Each test creates its own contracts with a tag no other contract has, and searches for the tag,
 * so the list holds only those contracts and their order can be checked exactly, whatever else
 * the environment holds or other tests create meanwhile. Viewed as their owner, who also sees
 * their drafts (RB-04).
 */
test.use({ storageState: authFile('author') });

const password = () => requireEnv('SEED_PASSWORD');

/** A tag no other contract contains: letters only, so it can't match a reference number. */
function uniqueTag(): string {
  return `zq${randomBytes(4).toString('hex').replace(/[0-9]/g, (d) => 'abcdefghij'[Number(d)])}`;
}

async function apis(request: APIRequestContext) {
  return {
    author: await ContractsApi.signIn(request, users.author, password()),
    reviewer: await ContractsApi.signIn(request, users.reviewer, password()),
    approver: await ContractsApi.signIn(request, users.approver, password()),
  };
}

/** Creates contracts one after another, so their reference numbers and update times are in this order. */
async function createInOrder(author: ContractsApi, inputs: ContractInput[]): Promise<Contract[]> {
  const contracts: Contract[] = [];
  for (const input of inputs) {
    contracts.push(await author.create(input));
  }
  return contracts;
}

test.describe('Search box (SR-02)', () => {
  test('matches text anywhere in the title or the counterparty', async ({ request, contractListPage }) => {
    const { author } = await apis(request);
    const tag = uniqueTag();
    const [inTitle, inCounterparty] = await createInOrder(author, [
      newContract({ title: `Harbour ${tag}title works`, counterpartyName: 'Plain Counterparty Ltd' }),
      newContract({ title: 'Plain title', counterpartyName: `North ${tag}cp Freight` }),
    ]);
    await contractListPage.goto();

    await contractListPage.searchFor(`${tag}title`);
    expect(await contractListPage.references(), 'text in the middle of a title').toEqual([inTitle.referenceNumber]);

    await contractListPage.searchFor(`${tag}cp`);
    expect(await contractListPage.references(), 'text in the middle of a counterparty').toEqual([inCounterparty.referenceNumber]);

    await contractListPage.searchFor(tag);
    expect((await contractListPage.references()).sort(), 'text in either').toEqual([inTitle.referenceNumber, inCounterparty.referenceNumber].sort());
    await expect(contractListPage.resultCount).toHaveText('2 contracts');
    await expect(contractListPage.search, 'the search stays in the box').toHaveValue(tag);
  });

  test('matches a reference number exactly or by its start, not by text in the middle', async ({ request, contractListPage }) => {
    const { author } = await apis(request);
    const contract = await author.create(newContract());
    const reference = contract.referenceNumber;
    expect(reference, 'CT-01 format').toMatch(/^CTR-\d{4}-\d{4,}$/);
    await contractListPage.goto();

    await contractListPage.searchFor(reference);
    expect(await contractListPage.references(), 'the whole reference').toEqual([reference]);

    // Dropping the last digit leaves a prefix shared by at most ten references.
    const prefix = reference.slice(0, -1);
    await contractListPage.searchFor(prefix);
    const byPrefix = await contractListPage.references();
    expect(byPrefix, 'the start of the reference').toContain(reference);
    for (const listed of byPrefix) {
      expect.soft(listed.startsWith(prefix), `${listed} starts with ${prefix}`).toBe(true);
    }

    // "CTR-2026-0123" without "CTR-": in the reference, but not at its start.
    const middle = reference.slice('CTR-'.length);
    await contractListPage.searchFor(middle);
    await expect(contractListPage.row(reference), `"${middle}" is not the start of ${reference}`).toHaveCount(0);
  });

  test('a search nothing matches says so', async ({ contractListPage }) => {
    await contractListPage.goto();

    await contractListPage.searchFor(uniqueTag());

    await expect(contractListPage.emptyMessage).toHaveText('No contracts match these filters.');
    await expect(contractListPage.resultCount).toHaveText('0 contracts');
  });
});

test.describe('Sorting (SR-03)', () => {
  test('every column sorts ascending, then descending, and the header says which', async ({ request, contractListPage }) => {
    const api = await apis(request);
    const tag = uniqueTag();
    // Each column puts these four in a different order. All under $50,000: one approval (BR-03).
    const [a, b, c, d] = await createInOrder(api.author, [
      newContract({ title: `Charlie ${tag}`, counterpartyName: `Bravo ${tag} Ltd`, value: 4_000, startDate: isoDate(3), endDate: isoDate(200) }),
      newContract({ title: `Alpha ${tag}`, counterpartyName: `Delta ${tag} Ltd`, value: 75, startDate: isoDate(1), endDate: isoDate(400) }),
      newContract({ title: `Delta ${tag}`, counterpartyName: `Alpha ${tag} Ltd`, value: 1_000, startDate: isoDate(4), endDate: isoDate(100) }),
      newContract({ title: `Bravo ${tag}`, counterpartyName: `Charlie ${tag} Ltd`, value: 250, startDate: isoDate(2), endDate: isoDate(300) }),
    ]);
    // a stays a Draft; b is in review; c awaits approval; d is approved and starts later.
    await api.author.submit(b);
    await api.reviewer.forward(await api.author.submit(c));
    await api.approver.approve(await api.reviewer.forward(await api.author.submit(d)));

    const ascending: Record<SortColumn, Contract[]> = {
      referencenumber: [a, b, c, d],
      title: [b, d, a, c],
      counterpartyname: [c, a, d, b],
      value: [b, d, c, a],
      startdate: [b, d, a, c],
      enddate: [c, a, d, b],
      // Approved, Draft, In review, Pending approval
      status: [d, a, b, c],
    };
    const refs = (contracts: Contract[]) => contracts.map((x) => x.referenceNumber);

    await contractListPage.goto();
    await contractListPage.searchFor(tag);
    await expect(contractListPage.rows).toHaveCount(4);

    for (const [column, order] of Object.entries(ascending) as [SortColumn, Contract[]][]) {
      await test.step(column, async () => {
        await contractListPage.sortLink(column).click();
        await expect(contractListPage.sortHeader(column)).toHaveAttribute('aria-sort', 'ascending');
        expect.soft(await contractListPage.references(), `${column} ascending`).toEqual(refs(order));

        await contractListPage.sortLink(column).click();
        await expect(contractListPage.sortHeader(column)).toHaveAttribute('aria-sort', 'descending');
        expect.soft(await contractListPage.references(), `${column} descending`).toEqual(refs(order).reverse());
        await expect.soft(contractListPage.search, 'sorting keeps the search').toHaveValue(tag);
      });
    }
  });

  test('by default the most recently updated contract comes first', async ({ page, request, contractListPage }) => {
    const { author } = await apis(request);
    const tag = uniqueTag();
    const inputs = ['first', 'second', 'third'].map((n) => newContract({ title: `${n} ${tag}` }));
    const [first, second, third] = await createInOrder(author, inputs);

    await contractListPage.goto();
    await contractListPage.searchFor(tag);
    expect(await contractListPage.references(), 'newest first').toEqual([third, second, first].map((x) => x.referenceNumber));
    for (const header of await page.getByRole('columnheader').all()) {
      await expect.soft(header, 'no column is marked as the sort').not.toHaveAttribute('aria-sort', /ascending|descending/);
    }

    await author.update(first, { ...inputs[0], description: 'Edited, so now the most recently updated.' });
    await contractListPage.searchFor(tag);
    expect(await contractListPage.references(), 'after editing the oldest').toEqual([first, third, second].map((x) => x.referenceNumber));
  });

  test('paging through a sort on a column with ties shows every contract exactly once (SR-04)', async ({ page, request, contractListPage }) => {
    const { author } = await apis(request);
    const tag = uniqueTag();
    // Six drafts: the same status, so sorting by status alone leaves their order undecided.
    const created = await createInOrder(author, Array.from({ length: 6 }, (_, i) => newContract({ title: `Tie ${i} ${tag}` })));

    await page.goto(`/Contracts?Q=${tag}&PageSize=2`);
    await contractListPage.sortLink('status').click();
    await expect(contractListPage.currentPage).toHaveText('Page 1 of 3');

    const seen = [...(await contractListPage.references())];
    for (const pageNumber of [2, 3]) {
      await contractListPage.nextPage.click();
      await expect(contractListPage.currentPage).toHaveText(`Page ${pageNumber} of 3`);
      seen.push(...(await contractListPage.references()));
    }

    expect(seen.sort()).toEqual(created.map((x) => x.referenceNumber).sort());
  });
});
