import { randomBytes } from 'node:crypto';

/** Role names as the app spells them (Domain/Enums.cs Roles). */
export type AppRole = 'Viewer' | 'Author' | 'Reviewer' | 'Approver' | 'Admin';

export type NewUserData = {
  userName: string;
  displayName: string;
  email: string;
  password: string;
  roles: AppRole[];
};

/**
 * A user that doesn't exist yet. Names are unique per call, so tests can run in parallel
 * and repeat against the same environment without colliding. The password is a throwaway
 * test value: 12+ characters and never containing the user name (AUTH-04).
 */
export function newUser(roles: AppRole[] = ['Viewer'], overrides: Partial<NewUserData> = {}): NewUserData {
  const id = randomBytes(4).toString('hex');
  const userName = `e2e.${id}`;
  return {
    userName,
    displayName: `E2E User ${id}`,
    email: `${userName}@example.test`,
    password: `Pw-${randomBytes(9).toString('base64url')}`,
    roles,
    ...overrides,
  };
}
