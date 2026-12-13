import { defineConfig, devices } from '@playwright/test';
import { environment } from './data/environment';

/**
 * Runner settings only. Page objects, fixtures and helpers are found through imports
 * (see tsconfig.json for the @pages / @fixtures / @helpers / @data aliases).
 * See https://playwright.dev/docs/test-configuration.
 *
 * Choose the environment with TEST_ENV (default: local). Its non-secret settings come from
 * environments/<TEST_ENV>.json; secrets come from .env locally or GitHub secrets in CI.
 */

// Load secrets from .env if it exists (local runs). Built into Node 20.12+, so no dotenv package.
try {
  process.loadEnvFile('.env');
} catch {
  // No .env file: rely on the real environment (CI).
}

export default defineConfig({
  testDir: './tests',
  /* Run tests in files in parallel */
  fullyParallel: true,
  /* Fail the build on CI if you accidentally left test.only in the source code. */
  forbidOnly: !!process.env.CI,
  /* Retry on CI only */
  retries: process.env.CI ? 2 : 0,
  /* Opt out of parallel tests on CI. */
  workers: process.env.CI ? 1 : undefined,
  /* Reporter to use. See https://playwright.dev/docs/test-reporters */
  reporter: 'html',
  /* Shared settings for all the projects below. See https://playwright.dev/docs/api/class-testoptions. */
  use: {
    /* page.goto('/Contracts') and the `request` fixture resolve against this.
       BASE_URL overrides the environment file, e.g. to test a revision URL directly. */
    baseURL: process.env.BASE_URL ?? environment.baseURL,

    /* Collect trace when retrying the failed test. See https://playwright.dev/docs/trace-viewer */
    trace: 'on-first-retry',
    screenshot: 'only-on-failure',
  },

  /* *.isolated.spec.ts tests disturb everything else running against the environment (for
     example by using up the sign-in rate limit), so normal runs skip them. */
  testIgnore: process.env.ISOLATED ? undefined : /.*\.isolated\.spec\.ts/,

  projects: process.env.ISOLATED
    ? [
        /* npm run test:isolated: one browser, one worker, no setup step. */
        { name: 'isolated', testMatch: /.*\.isolated\.spec\.ts/, use: { ...devices['Desktop Chrome'] } },
      ]
    : [
        /* Resets data and saves one signed-in session per role (tests/auth.setup.ts). */
        { name: 'setup', testMatch: /.*\.setup\.ts/ },

        {
          name: 'chromium',
          use: { ...devices['Desktop Chrome'] },
          dependencies: ['setup'],
        },
        {
          name: 'firefox',
          use: { ...devices['Desktop Firefox'] },
          dependencies: ['setup'],
        },
        /* WebKit has no Fedora build, so it runs only in CI (Ubuntu). */
        ...(process.env.CI
          ? [{ name: 'webkit', use: { ...devices['Desktop Safari'] }, dependencies: ['setup'] }]
          : []),
      ],
});
