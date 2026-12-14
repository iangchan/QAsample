import path from 'node:path';
import { baseURL } from './environment';

/** The application roles that tests sign in as. */
export type Role = 'viewer' | 'author' | 'reviewer' | 'approver' | 'admin';

/**
 * The active seeded account for each role, which tests sign in as. All seeded accounts share
 * the password in SEED_PASSWORD. Every seeded account is listed in seededAccounts below.
 */
export const users: Record<Role, string> = {
  viewer: 'viewer1',
  author: 'author1',
  reviewer: 'reviewer1',
  approver: 'approver1',
  admin: 'admin1',
};

export const roles = Object.keys(users) as Role[];

/** Display names of the accounts above, shown in the nav bar (DataSeeder.SeedUsersAsync). */
export const displayNames: Record<Role, string> = {
  viewer: 'Vera Viewer',
  author: 'Ada Author',
  reviewer: 'Rosa Reviewer',
  approver: 'Amara Approver',
  admin: 'Iris Admin',
};

/**
 * Every account the seed creates (DataSeeder.SeedUsersAsync, spec SD-01): an active and a
 * deactivated account for each role and for Author + Approver. Roles are as the user list
 * shows them, sorted and comma-separated.
 */
export const seededAccounts: { userName: string; roles: string; status: 'Active' | 'Deactivated' }[] = [
  { userName: 'viewer1', roles: 'Viewer', status: 'Active' },
  { userName: 'viewer2', roles: 'Viewer', status: 'Active' },
  { userName: 'viewer3', roles: 'Viewer', status: 'Deactivated' },
  { userName: 'author1', roles: 'Author', status: 'Active' },
  { userName: 'author2', roles: 'Author', status: 'Active' },
  { userName: 'author3', roles: 'Author', status: 'Deactivated' },
  { userName: 'reviewer1', roles: 'Reviewer', status: 'Active' },
  { userName: 'reviewer2', roles: 'Reviewer', status: 'Deactivated' },
  { userName: 'approver1', roles: 'Approver', status: 'Active' },
  { userName: 'approver2', roles: 'Approver', status: 'Active' },
  { userName: 'approver3', roles: 'Approver', status: 'Deactivated' },
  { userName: 'admin1', roles: 'Admin', status: 'Active' },
  { userName: 'admin2', roles: 'Admin', status: 'Deactivated' },
  { userName: 'author.approver', roles: 'Approver, Author', status: 'Active' },
  { userName: 'author.approver2', roles: 'Approver, Author', status: 'Deactivated' },
];

/**
 * Seeded accounts besides the one per role that the setup step also saves a session for, so tests
 * that need a second Approver or an Author + Approver don't sign in through the UI each time
 * (sign-in is rate limited, AUTH-06).
 */
export const extraSessions = {
  approver2: 'approver2',
  authorApprover: 'author.approver',
} as const;

export type SavedSession = Role | keyof typeof extraSessions;

/** Every session the setup step saves: one per role, plus the extras above. */
export const savedSessions: SavedSession[] = [...roles, ...(Object.keys(extraSessions) as SavedSession[])];

/** The user name behind a saved session. */
export function userNameOf(session: SavedSession): string {
  return session in extraSessions ? extraSessions[session as keyof typeof extraSessions] : users[session as Role];
}

/**
 * Where the setup step saves each signed-in session (gitignored), one folder per host under test,
 * e.g. playwright/.auth/localhost_8080/author.json. Sign-in cookies only work on the host that
 * issued them, so a local run and a dev run must not overwrite each other's sessions.
 */
export function authFile(session: SavedSession): string {
  const host = new URL(baseURL).host.replace(/[^A-Za-z0-9.-]/g, '_');
  return path.resolve(__dirname, '..', 'playwright', '.auth', host, `${session}.json`);
}
