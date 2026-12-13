import { randomBytes } from 'node:crypto';
import { type ContractInput } from '@helpers/contractsApi';

/** A date `days` from today (UTC, as the app's clock), in the API's yyyy-MM-dd form. */
export function isoDate(days = 0): string {
  const date = new Date();
  date.setUTCDate(date.getUTCDate() + days);
  return date.toISOString().slice(0, 10);
}

/** The yyyy-MM-dd date `days` after another yyyy-MM-dd date. */
export function addDays(date: string, days: number): string {
  const d = new Date(`${date}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() + days);
  return d.toISOString().slice(0, 10);
}

/**
 * A valid contract that doesn't exist yet: a one-year, $1,000 services contract starting
 * today (one approval, BR-03). The title is unique per call, so tests can find their own.
 */
export function newContract(overrides: Partial<ContractInput> = {}): ContractInput {
  const id = randomBytes(4).toString('hex');
  return {
    title: `E2E contract ${id}`,
    counterpartyName: 'E2E Counterparty Ltd',
    contractType: 'Services',
    value: 1_000,
    startDate: isoDate(0),
    endDate: isoDate(365),
    renewalType: 'Manual',
    renewalNoticeDays: 30,
    ...overrides,
  };
}
