import { type Locator, type Page } from '@playwright/test';

/**
 * The main navigation bar, on every page. Signed out it shows only the brand link;
 * signed in it adds the app links, notifications, the user's name and Sign out.
 */
export class NavBar {
  readonly root: Locator;
  readonly brand: Locator;
  readonly dashboard: Locator;
  readonly contracts: Locator;
  readonly newContract: Locator;
  readonly adminUsers: Locator;
  readonly adminAudit: Locator;
  readonly notifications: Locator;
  readonly unreadCount: Locator;
  readonly currentUser: Locator;
  readonly signOutButton: Locator;

  constructor(page: Page) {
    this.root = page.getByRole('navigation', { name: 'Main navigation' });
    this.brand = this.root.getByRole('link', { name: 'ContractDemo', exact: true });
    this.dashboard = this.root.getByRole('link', { name: 'Dashboard', exact: true });
    // exact: names match by substring otherwise
    this.contracts = this.root.getByRole('link', { name: 'Contracts', exact: true });
    this.newContract = this.root.getByRole('link', { name: 'New contract' });
    this.adminUsers = this.root.getByRole('link', { name: 'Users' });
    this.adminAudit = this.root.getByRole('link', { name: 'Audit log' });
    this.notifications = this.root.getByTestId('nav-notifications');
    this.unreadCount = this.root.getByTestId('notification-count');
    this.currentUser = this.root.getByTestId('current-user');
    this.signOutButton = this.root.getByRole('button', { name: 'Sign out' });
  }

  async signOut(): Promise<void> {
    await this.signOutButton.click();
  }
}
