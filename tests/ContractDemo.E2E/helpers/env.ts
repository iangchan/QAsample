/**
 * Reads a required environment variable, failing with a clear message when it is missing.
 * Locally the values come from `.env` (see `.env.example`); in CI they come from GitHub secrets.
 */
export function requireEnv(name: string): string {
  const value = process.env[name];
  if (!value) {
    throw new Error(`Environment variable ${name} is not set. Copy .env.example to .env and fill it in.`);
  }
  return value;
}
