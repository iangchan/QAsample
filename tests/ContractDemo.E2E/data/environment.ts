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
  /**
   * The Container Apps revision visitors were switched to (blue/green, spec DEP-12): what a
   * switch back (DEP-06) looks for. Absent from records made before blue/green.
   */
  revision?: string;
  /**
   * How the build got here (spec DEP-08): deploy (dev), promotion, rollback, staged promotion or
   * switch back. Absent from records made before 2026-12-22.
   */
  kind?: 'deploy' | 'promotion' | 'rollback' | 'staged promotion' | 'switch back';
  /** Why, as the gate or caller gave it, e.g. QA's test result. */
  reason?: string;
  /** Only when the prod test gate was overridden (DEP-03): who, and their written reason. */
  testGateOverride?: { by: string; reason: string };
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

export const testEnvName = process.env.TEST_ENV ?? 'local';

// Load secrets from the gitignored .env.<TEST_ENV>: .env.local for the local stack, .env.dev,
// .env.qa or .env.prod for a server (each has its own seed password and hooks key, filled by
// scripts/e2e-secrets.sh). Only that one file is read, so a local BASE_URL can't leak into a run
// against a server. Here rather than in playwright.config.ts, because imports run first and this
// module reads them as it loads. Values already set in the environment win. Built into Node
// 20.12+, so no dotenv package.
const envFile = path.resolve(__dirname, '..', `.env.${testEnvName}`);
try {
  process.loadEnvFile(envFile);
} catch {
  // No file: rely on the real environment (CI). requireEnv names anything missing.
}

/** The secrets file this run reads, for error messages. */
export const envFileName = path.basename(envFile);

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
if (!baseURL) {
  // qa.json and prod.json start without a URL; the first deploy records it.
  throw new Error(`environments/${environment.name}.json has no baseURL yet: nothing has been deployed to ${environment.name}.`);
}

/**
 * The footer the app should show for a deployment (WebContext.FooterText, spec UI-04):
 * "dev · 0.1.17 · 1798fe8". Production shows the version only.
 */
export function expectedFooter(env: TestEnvironment, deployment: Deployment): string {
  if (env.name === 'prod') return deployment.version;
  return `${env.appEnvironment} · ${deployment.version} · ${deployment.commitSha.slice(0, 7)}`;
}
