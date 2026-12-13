import { test, expect } from '@playwright/test';

/**
 * AUTH-06: sign-in requests are limited per client IP; the excess gets 429.
 *
 * Isolated (npm run test:isolated): it uses up this machine's sign-in allowance for up to a
 * minute, which would fail any other test signing in from here at the same time. The limit
 * is a per-environment setting, so the test doesn't assume a number: it keeps asking until
 * it's refused, within a generous ceiling.
 */
const CEILING = 200;

test('refuses sign-in requests over the per-IP limit with 429', async ({ request }) => {
  const statuses: number[] = [];
  let rejection: unknown;

  for (let i = 0; i < CEILING; i++) {
    // An account that doesn't exist, so no real account gets locked (AUTH-05).
    const response = await request.post('/api/v1/auth/token', {
      data: { userName: 'no.such.user', password: 'wrong-password' },
    });
    statuses.push(response.status());
    if (response.status() === 429) {
      rejection = await response.json();
      break;
    }
  }

  expect(statuses[0], 'the first request is within the limit').toBe(401);
  expect(statuses.at(-1), `refused within ${CEILING} requests`).toBe(429);
  expect(rejection).toMatchObject({ status: 429, code: 'rate_limited' });
  test.info().annotations.push({ type: 'limit', description: `refused after ${statuses.length - 1} requests` });
});
