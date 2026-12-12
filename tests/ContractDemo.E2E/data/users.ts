import path from 'node:path';

/** The application roles that tests sign in as. */
export type Role = 'viewer' | 'author' | 'reviewer' | 'approver' | 'admin';

/**
 * One seeded account per role. All seeded accounts share the password in SEED_PASSWORD.
 * Other seeded accounts: viewer2, author2, reviewer2, approver2, admin2,
 * author.approver (two roles) and inactive.user (deactivated).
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

/** Where the setup step saves each role's signed-in session (gitignored). */
export function authFile(role: Role): string {
  return path.resolve(__dirname, '..', 'playwright', '.auth', `${role}.json`);
}
