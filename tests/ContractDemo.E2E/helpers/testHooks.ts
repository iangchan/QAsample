import { type APIRequestContext, expect } from '@playwright/test';

/**
 * Client for the app's test-only endpoints (/api/test/*, spec §10.3).
 * They exist only outside production and need the X-Test-Key header.
 */
export class TestHooks {
  constructor(
    private readonly request: APIRequestContext,
    private readonly key: string,
  ) {}

  private get headers() {
    return { 'X-Test-Key': this.key };
  }

  /** Wipes the database back to the baseline seed data (users included). */
  async reset(): Promise<void> {
    // Recreating the seeded accounts (password hashing) is slow on the free tier.
    const response = await this.request.post('/api/test/reset', { headers: this.headers, timeout: 90_000 });
    await expect(response, 'POST /api/test/reset').toBeOK();
  }

  /** Adds a named data scenario on top of the baseline. */
  async seed(scenario: string): Promise<void> {
    const response = await this.request.post('/api/test/seed', { headers: this.headers, data: { scenario } });
    await expect(response, `POST /api/test/seed (${scenario})`).toBeOK();
  }

  /** Sets the app's clock to a fixed time. */
  async setClock(utcNow: Date): Promise<void> {
    const response = await this.request.put('/api/test/clock', { headers: this.headers, data: { utcNow: utcNow.toISOString() } });
    await expect(response, 'PUT /api/test/clock').toBeOK();
  }

  /** Moves the app's clock forward by a number of days. */
  async advanceDays(days: number): Promise<void> {
    const response = await this.request.put('/api/test/clock', { headers: this.headers, data: { advanceDays: days } });
    await expect(response, 'PUT /api/test/clock').toBeOK();
  }

  /** Returns the app to the real clock. */
  async resetClock(): Promise<void> {
    const response = await this.request.delete('/api/test/clock', { headers: this.headers });
    await expect(response, 'DELETE /api/test/clock').toBeOK();
  }

  /** Runs the daily background job (expiry checks, notifications) now. */
  async runDailyJob(): Promise<void> {
    const response = await this.request.post('/api/test/jobs/daily', { headers: this.headers });
    await expect(response, 'POST /api/test/jobs/daily').toBeOK();
  }
}
