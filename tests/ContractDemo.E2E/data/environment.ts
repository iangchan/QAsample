import fs from 'node:fs';
import path from 'node:path';

/**
 * Non-secret settings for the environment under test, from environments/<TEST_ENV>.json
 * (committed). Secrets stay in .env locally and in GitHub secrets in CI.
 *
 * The deploy workflow rewrites `baseURL` and `deployment` after every successful deploy and
 * commits the file (spec DEP-08, ADR 0019), so the expected build is never typed in by hand.
 */

/** What the pipeline last deployed to this environment. */
export type Deployment = {
  /** e.g. "0.1.17" (ci.yml: VERSION_PREFIX + run number). */
  version: string;
  /** Full 40-character commit SHA the image was built from. */
  commitSha: string;
  /** Image digest (sha256:...). */
  digest: string;
  /** UTC time the deploy workflow recorded it. */
  deployedAt: string;
  /** Link to the deploy run. */
  workflowRun: string;
};

export type TestEnvironment = {
  /** File name without .json, e.g. "dev". */
  name: string;
  baseURL: string;
  /** Environment name the app itself reports (footer, /version). */
  appEnvironment: string;
  /** null where the pipeline doesn't deploy (local). */
  deployment: Deployment | null;
};

// Load secrets (and any TEST_ENV / BASE_URL) from .env if it exists: local runs. Here rather than
// in playwright.config.ts, because imports run first and this module reads them as it loads.
// Values already set in the environment win. Built into Node 20.12+, so no dotenv package.
try {
  process.loadEnvFile(path.resolve(__dirname, '..', '.env'));
} catch {
  // No .env file: rely on the real environment (CI).
}

export const testEnvName = process.env.TEST_ENV ?? 'local';

export function loadEnvironment(name: string = testEnvName): TestEnvironment {
  const file = path.resolve(__dirname, '..', 'environments', `${name}.json`);
  if (!fs.existsSync(file)) {
    const known = fs.readdirSync(path.dirname(file)).filter((f) => f.endsWith('.json')).map((f) => f.replace('.json', ''));
    throw new Error(`Unknown TEST_ENV "${name}": no ${file}. Known: ${known.join(', ')}`);
  }
  return JSON.parse(fs.readFileSync(file, 'utf8')) as TestEnvironment;
}

export const environment = loadEnvironment();

/** The app under test. BASE_URL overrides the environment file, e.g. to test a revision URL directly. */
export const baseURL = process.env.BASE_URL ?? environment.baseURL;

/**
 * The footer the app should show for a deployment (WebContext.FooterText, spec UI-04):
 * "dev · 0.1.17 · 1798fe8". Production shows the version only; add that branch with prod.
 */
export function expectedFooter(env: TestEnvironment, deployment: Deployment): string {
  return `${env.appEnvironment} · ${deployment.version} · ${deployment.commitSha.slice(0, 7)}`;
}
