import { envFileName } from '../data/environment';

/**
 * Reads a required environment variable, failing with a clear message when it is missing.
 * Locally the values come from .env.<TEST_ENV>: .env.local for the local stack, or a server's
 * file filled by scripts/e2e-secrets.sh. In CI they come from GitHub secrets.
 */
export function requireEnv(name: string): string {
  const value = process.env[name];
  if (!value) {
    throw new Error(`Environment variable ${name} is not set. Add it to ${envFileName} (see .env.example).`);
  }
  return value;
}
