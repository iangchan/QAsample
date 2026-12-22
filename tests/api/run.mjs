// Runs the Bruno collection against one environment: node run.mjs <local|dev|qa|prod> [bru options]
//
// Secrets reach Bruno as --env-var overrides of the environment's secret variables, which is what
// makes Bruno mask their values in its reports. They come from the process environment (CI sets
// them from the GitHub Environment's secrets) or, locally, from the same gitignored
// tests/ContractDemo.E2E/.env.<env> file the Playwright suite reads (filled by
// scripts/e2e-secrets.sh, or copied from .env.example for the local stack). Values are never printed.
//
// Prod has no test hooks and no test accounts' password in CI, so it runs only the requests tagged
// smoke. Every other environment runs everything except the prod-only checks.
import { spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const [env, ...extraArgs] = process.argv.slice(2);
const environments = ['local', 'dev', 'qa', 'prod'];
if (!environments.includes(env)) {
  console.error(`Usage: node run.mjs <${environments.join('|')}> [bru options]`);
  process.exit(2);
}

/** Reads KEY=value lines (values optionally in single or double quotes), as the .env files are written. */
function readEnvFile(file) {
  const values = {};
  if (!existsSync(file)) {
    return values;
  }
  for (const line of readFileSync(file, 'utf8').split(/\r?\n/)) {
    const match = line.match(/^\s*([A-Z_][A-Z0-9_]*)\s*=\s*(.*?)\s*$/);
    if (!match) {
      continue;
    }
    let value = match[2];
    if ((value.startsWith("'") && value.endsWith("'")) || (value.startsWith('"') && value.endsWith('"'))) {
      value = value.slice(1, -1);
    }
    values[match[1]] = value;
  }
  return values;
}

const envFile = path.resolve(here, '..', 'ContractDemo.E2E', `.env.${env}`);
const fileValues = readEnvFile(envFile);
const secret = (name) => process.env[name] || fileValues[name] || '';

const secrets = { seedPassword: secret('SEED_PASSWORD'), testHooksKey: secret('TEST_HOOKS_KEY') };
const needsSecrets = env !== 'prod';
if (needsSecrets && !secrets.seedPassword) {
  console.error(`SEED_PASSWORD is not set. Set it in the environment or in ${path.relative(process.cwd(), envFile)}.`);
  process.exit(2);
}

// Deployed environments: the address comes from the deployment record the deploy commits
// (DEP-08), the same file the Playwright suite reads, so a rebuilt environment with a new address
// needs no edit here. The baseUrl in environments/<env>.yml is only for opening the collection in
// the Bruno app. The local stack has no record and keeps its fixed address.
//
// BASE_URL overrides it: a blue/green deploy (DEP-12) smoke-tests the new revision at its own
// address, before any visitor is switched to it. Only https addresses are accepted there.
let baseUrl = '';
if (env !== 'local') {
  const override = process.env.BASE_URL ?? '';
  if (override) {
    if (!/^https:\/\/[A-Za-z0-9.-]+$/.test(override)) {
      console.error(`BASE_URL must be an https address with no path, got '${override}'.`);
      process.exit(2);
    }
    baseUrl = override;
    console.log(`Testing ${env} at ${baseUrl} (BASE_URL).`);
  } else {
    const recordFile = path.resolve(here, '..', 'ContractDemo.E2E', 'environments', `${env}.json`);
    baseUrl = existsSync(recordFile) ? JSON.parse(readFileSync(recordFile, 'utf8')).baseURL ?? '' : '';
    if (!baseUrl) {
      console.error(`No baseURL in ${path.relative(process.cwd(), recordFile)}. Has ${env} been deployed?`);
      process.exit(2);
    }
    console.log(`Testing ${env} at ${baseUrl} (from its deployment record).`);
  }
}

// Start from the baseline seed data (users included), the same reset the Playwright setup does,
// so a brand-new database works and the results don't depend on what ran before. Prod has no test hooks.
if (env !== 'prod') {
  if (!secrets.testHooksKey) {
    console.error(`TEST_HOOKS_KEY is not set. Set it in the environment or in ${path.relative(process.cwd(), envFile)}.`);
    process.exit(2);
  }
  const resetUrl = new URL('/api/test/reset', baseUrl || 'http://localhost:8080');
  let response;
  try {
    response = await fetch(resetUrl, {
      method: 'POST',
      headers: { 'X-Test-Key': secrets.testHooksKey },
      signal: AbortSignal.timeout(90_000), // recreating the accounts is slow on the free tier
    });
  } catch (error) {
    console.error(`Could not reach ${resetUrl.origin} to reset ${env}'s data (${error.cause?.code ?? error.message}).`);
    process.exit(2);
  }
  if (!response.ok) {
    console.error(`Resetting ${env}'s data failed (${response.status} ${response.statusText}).`);
    process.exit(2);
  }
  console.log(`Reset ${env}'s data to the baseline.`);
}

const resultsDir = path.join(here, 'results');
mkdirSync(resultsDir, { recursive: true });

const args = [
  'run',
  '-r',
  '--env', env,
  '--reporter-junit', path.join(resultsDir, `bruno-${env}.xml`),
  '--reporter-html', path.join(resultsDir, `bruno-${env}.html`),
  // Tokens and the test-hooks key never go into a report.
  '--reporter-skip-headers', 'Authorization',
  '--reporter-skip-headers', 'X-Test-Key',
];
if (baseUrl) {
  args.push('--env-var', `baseUrl=${baseUrl}`);
}
if (needsSecrets) {
  args.push('--env-var', `seedPassword=${secrets.seedPassword}`);
  if (secrets.testHooksKey) {
    args.push('--env-var', `testHooksKey=${secrets.testHooksKey}`);
  }
}
args.push(...(env === 'prod' ? ['--tags=smoke'] : ['--exclude-tags=prod-only']));
args.push(...extraArgs);

const bru = path.join(here, 'node_modules', '.bin', process.platform === 'win32' ? 'bru.cmd' : 'bru');
const result = spawnSync(bru, args, { cwd: here, stdio: 'inherit' });
if (result.error) {
  console.error(`Could not start Bruno (${result.error.message}). Run npm ci in tests/api first.`);
  process.exit(2);
}
process.exit(result.status ?? 1);
