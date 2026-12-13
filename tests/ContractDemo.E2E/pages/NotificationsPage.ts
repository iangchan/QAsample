import { type Locator, type Page } from '@playwright/test';
import { Layout } from './Layout';

/** Notification types as the app records them (Domain NotificationTypes), shown in data-type. */
export type NotificationType =
  | 'contract.submitted'
  | 'contract.returned'
  | 'contract.awaiting_approval'
  | 'contract.approved'
  | 'contract.rejected'
  | 'contract.terminated'
  | 'contract.expired'
  | 'contract.expiring_soon';

/** The signed-in user's notifications, newest first (Views/Notifications/Index.cshtml). */
export class NotificationsPage extends Layout {
  protected readonly path = '/Notifications';

  readonly items: Locator;
  readonly empty: Locator;

  constructor(page: Page) {
    super(page);
    this.items = page.getByTestId('notification');
    this.empty = page.getByTestId('notifications-empty');
  }

  /** Notifications about one contract, optionally of one type. */
  about(reference: string, type?: NotificationType): Locator {
    const items = type ? this.page.locator(`[data-testid="notification"][data-type="${type}"]`) : this.items;
    return items.filter({ hasText: reference });
  }

  unread(): Locator {
    return this.page.locator('[data-testid="notification"][data-read="false"]');
  }

  /** "Open" on a notification: marks it read and opens its contract. */
  async open(notification: Locator): Promise<void> {
    await notification.getByTestId('notification-open').click();
  }

  /** The notification's id, from its Mark read form (/Notifications/MarkRead/{id}). */
  async idOf(notification: Locator): Promise<string> {
    const action = (await notification.locator('form').getAttribute('action')) ?? '';
    return action.split('/').pop() ?? '';
  }
}
