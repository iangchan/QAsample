import { defineConfig, devices } from '@playwright/test';
import { baseURL } from './data/environment';

/**
 * Runner settings only. Page objects, fixtures and helpers are found through imports
 * (see tsconfig.json for the @pages / @fixtures / @helpers / @data aliases).
 * See https://playwright.dev/docs/test-configuration.
 *
 * Choose the environment with TEST_ENV (default: local). Its non-secret settings come from
 * environments/<TEST_ENV>.json; secrets come from .env.<TEST_ENV> locally or the GitHub
 * Environment's secrets in CI (test-environment.yml).
 */

// Secrets come from .env.<TEST_ENV> locally, loaded by data/environment.ts as it's imported above.

/* Allure results (allure-results/): every test, retry, step and attachment, including the
   screenshot taken when a test fails. The environment block names the build under test;
   test-environment.yml sets those variables. */
const allureReporter: [string, object] = [
  'allure-playwright',
  {
    resultsDir: 'allure-results',
    detail: true,
    suiteTitle: true,
    environmentInfo: {
      Environment: process.env.TEST_ENV ?? 'local',
      Version: process.env.REPORT_VERSION ?? 'unknown',
      Commit: process.env.REPORT_COMMIT ?? 'unknown',
      Digest: process.env.REPORT_DIGEST ?? 'unknown',
    },
  },
];

export default defineConfig({
  testDir: './tests',
  /* Longer than the default 30s: a test that signs in may wait out the per-IP sign-in limit
     (AUTH-06, one-minute window) when the whole suite signs in from one machine at once. */
  timeout: 120_000,
  /* Run tests in files in parallel */
  fullyParallel: true,
  /* Fail the build on CI if you accidentally left test.only in the source code. */
  forbidOnly: !!process.env.CI,
  /* Retry on CI only */
  retries: process.env.CI ? 2 : 0,
  /* Two workers on CI: the suite is parallel-safe (it runs fully parallel locally), and the
     deployed app is small, so more workers mostly add contention. */
  workers: process.env.CI ? 2 : undefined,
  /* Reporter to use. See https://playwright.dev/docs/test-reporters
     On CI (test-environment.yml): progress in the log, failures as annotations, the HTML report
     uploaded as an artifact, and Allure results for the published report with history
     (tests/reporting, spec CI-13). ALLURE=1 writes the Allure results locally too. */
  reporter: process.env.CI
    ? [['list'], ['github'], ['html', { open: 'never' }], allureReporter]
    : process.env.ALLURE
      ? [['html'], allureReporter]
      : 'html',
  /* Shared settings for all the projects below. See https://playwright.dev/docs/api/class-testoptions. */
  use: {
    /* page.goto('/Contracts') and the `request` fixture resolve against this
       (data/environment.ts: BASE_URL, else the environment file). */
    baseURL,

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
