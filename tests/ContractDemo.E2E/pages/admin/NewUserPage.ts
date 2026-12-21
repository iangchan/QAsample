import { type Locator, type Page } from '@playwright/test';
import { type AppRole, type NewUserData } from '@data/newUser';
import { Layout } from '../Layout';

/** The form's fields that show their own error (the suffix of each `error-*` test id). */
export type UserField = 'username' | 'display-name' | 'email' | 'password' | 'roles';

/** Admin › Users › New User (Views/AdminUsers/Create.cshtml). */
export class NewUserPage extends Layout {
  protected readonly path = '/admin/users/new';

  readonly heading: Locator;
  readonly userName: Locator;
  readonly displayName: Locator;
  readonly email: Locator;
  readonly password: Locator;
  readonly submit: Locator;

  readonly userNameError: Locator;
  readonly displayNameError: Locator;
  readonly emailError: Locator;
  readonly passwordError: Locator;
  readonly rolesError: Locator;

  constructor(page: Page) {
    super(page);
    this.heading = page.getByRole('heading', { name: 'New User', exact: true });
    this.userName = page.getByTestId('field-username');
    this.displayName = page.getByTestId('field-display-name');
    this.email = page.getByTestId('field-email');
    this.password = page.getByTestId('field-password');
    this.submit = page.getByTestId('save-user');

    this.userNameError = page.getByTestId('error-username');
    this.displayNameError = page.getByTestId('error-display-name');
    this.emailError = page.getByTestId('error-email');
    this.passwordError = page.getByTestId('error-password');
    this.rolesError = page.getByTestId('error-roles');
  }

  role(role: AppRole): Locator {
    return this.page.getByTestId(`role-${role.toLowerCase()}`);
  }

  /** The error shown under one field. */
  error(field: UserField): Locator {
    return this.page.getByTestId(`error-${field}`);
  }

  /** Every field error that has text, as `field: message`, for comparing all errors at once. */
  async shownErrors(): Promise<string[]> {
    return this.page.locator('[data-testid^="error-"]').evaluateAll((spans) =>
      spans
        .filter((s) => (s.textContent ?? '').trim() !== '')
        .map((s) => `${(s as HTMLElement).dataset.testid!.replace(/^error-/, '')}: ${(s.textContent ?? '').trim()}`)
        .sort());
  }

  /**
   * Fills the form and posts it without the browser's own checks (the jQuery validation script),
   * as a script or a hand-crafted request would. Extra role values can be added, to post roles
   * the form doesn't offer.
   */
  async createSkippingBrowserChecks(user: NewUserData, extraRoles: string[] = []): Promise<void> {
    const form = this.page.getByTestId('user-form');
    // Fields with maxlength cut off what's typed; lift the limits so overlong text reaches the server.
    await form.evaluate((f) => f.querySelectorAll('[maxlength]').forEach((e) => e.removeAttribute('maxlength')));
    await this.fill(user);
    await form.evaluate((f, roles) => {
      for (const role of roles) {
        const input = document.createElement('input');
        input.type = 'hidden';
        input.name = 'Roles';
        input.value = role;
        f.appendChild(input);
      }
    }, extraRoles);
    await Promise.all([
      this.page.waitForEvent('framenavigated'),
      form.evaluate((f) => HTMLFormElement.prototype.submit.call(f)),
    ]);
    await this.page.waitForLoadState();
  }

  async fill(user: NewUserData): Promise<void> {
    // Roles first: an error appearing under a text field as it loses focus moves the checkboxes.
    for (const role of user.roles) {
      await this.role(role).check();
    }
    await this.userName.fill(user.userName);
    await this.displayName.fill(user.displayName);
    await this.email.fill(user.email);
    await this.password.fill(user.password);
  }

  async create(user: NewUserData): Promise<void> {
    await this.fill(user);
    await this.submit.click();
  }
}
