import { type Locator, type Page } from '@playwright/test';
import { type AppRole, type NewUserData } from '@data/newUser';
import { Layout } from '../Layout';

/** Admin › Users › New user (Views/AdminUsers/Create.cshtml). */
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
    this.heading = page.getByRole('heading', { name: 'New user' });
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

  async fill(user: NewUserData): Promise<void> {
    await this.userName.fill(user.userName);
    await this.displayName.fill(user.displayName);
    await this.email.fill(user.email);
    await this.password.fill(user.password);
    for (const role of user.roles) {
      await this.role(role).check();
    }
  }

  async create(user: NewUserData): Promise<void> {
    await this.fill(user);
    await this.submit.click();
  }
}
