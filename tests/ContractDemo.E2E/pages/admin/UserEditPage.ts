import { type Locator, type Page } from '@playwright/test';
import { type AppRole } from '@data/newUser';
import { Layout } from '../Layout';

/**
 * Admin › Users › one user (Views/AdminUsers/Edit.cshtml): roles and active status.
 * Its URL holds the user's id, so reach it from UserListPage.open() rather than goto().
 */
export class UserEditPage extends Layout {
  protected readonly path = '/admin/users';

  readonly heading: Locator;
  readonly status: Locator;
  readonly selfNotice: Locator;
  readonly demoNotice: Locator;
  readonly saveRoles: Locator;
  readonly toggleActive: Locator;
  readonly backToUsers: Locator;

  constructor(page: Page) {
    super(page);
    this.heading = page.getByTestId('user-heading');
    this.status = page.getByTestId('user-status');
    this.selfNotice = page.getByTestId('self-notice');
    this.demoNotice = page.getByTestId('demo-notice');
    this.saveRoles = page.getByTestId('save-roles');
    this.toggleActive = page.getByTestId('toggle-active');
    this.backToUsers = page.getByRole('link', { name: 'Back to users' });
  }

  role(role: AppRole): Locator {
    return this.page.getByTestId(`role-${role.toLowerCase()}`);
  }

  /** Ticks exactly the given roles and saves. */
  async setRoles(roles: readonly AppRole[]): Promise<void> {
    for (const role of ['Viewer', 'Author', 'Reviewer', 'Approver', 'Admin'] as const) {
      await this.role(role).setChecked(roles.includes(role));
    }
    await this.saveRoles.click();
  }

  /** Saves the roles with an extra value the form doesn't offer, as a crafted request would. */
  async saveWithExtraRole(role: string): Promise<void> {
    await this.page.getByTestId('roles-form').evaluate((form, value) => {
      const input = document.createElement('input');
      input.type = 'hidden';
      input.name = 'roles';
      input.value = value;
      form.appendChild(input);
    }, role);
    await this.saveRoles.click();
  }
}
