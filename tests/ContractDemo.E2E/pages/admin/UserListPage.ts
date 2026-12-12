import { type Locator, type Page } from '@playwright/test';
import { Layout } from '../Layout';

/** Admin › Users (Views/AdminUsers/Index.cshtml). */
export class UserListPage extends Layout {
  protected readonly path = '/admin/users';

  readonly heading: Locator;
  readonly newUser: Locator;
  readonly rows: Locator;

  constructor(page: Page) {
    super(page);
    this.heading = page.getByRole('heading', { name: 'Users', exact: true });
    this.newUser = page.getByTestId('new-user');
    this.rows = page.getByTestId('user-row');
  }

  /** The row for one user name (rows carry data-username). */
  row(userName: string): Locator {
    return this.page.locator(`[data-testid="user-row"][data-username="${userName}"]`);
  }

  roles(userName: string): Locator {
    return this.row(userName).getByTestId('user-roles');
  }

  status(userName: string): Locator {
    return this.row(userName).getByTestId('user-status');
  }

  async open(userName: string): Promise<void> {
    await this.row(userName).getByTestId('user-link').click();
  }
}
