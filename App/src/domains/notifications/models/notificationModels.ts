/** Notification service models (Notifications.md §2, Phase 3 C7). */

export const NotificationPermissions = {
  templateView: 'notification.template.view',
  templateConfigure: 'notification.template.configure',
  deliveryView: 'notification.delivery.view',
  deliveryRetry: 'notification.delivery.retry',
} as const;

export type InboxStatus = 'unread' | 'all' | 'archived';

export interface AppNotification {
  readonly id: string;
  readonly typeCode: string;
  readonly category: string;
  readonly title: string;
  readonly body: string;
  readonly link: string | null;
  readonly count: number;
  readonly createdAt: string;
  readonly lastOccurredAt: string;
  readonly readAt: string | null;
  readonly archivedAt: string | null;
}

export interface UnreadCount {
  readonly count: number;
  readonly pollSeconds: number;
}

export interface NotificationPreference {
  readonly category: string;
  readonly emailEnabled: boolean;
  readonly locked: boolean;
  readonly hasMandatory: boolean;
  readonly types: readonly string[];
}

export type NotificationChannel = 'InApp' | 'Email';

export interface TemplateText {
  readonly subject: string | null;
  readonly title: string | null;
  readonly bodyText: string;
  readonly bodyHtml: string | null;
}

export interface TemplateSummary {
  readonly typeCode: string;
  readonly typeTitle: string;
  readonly category: string;
  readonly channel: NotificationChannel;
  readonly mandatory: boolean;
  readonly overridden: boolean;
  readonly updatedAt: string;
}

export interface TemplateDetail {
  readonly typeCode: string;
  readonly typeTitle: string;
  readonly category: string;
  readonly channel: NotificationChannel;
  readonly mandatory: boolean;
  readonly placeholders: readonly string[];
  readonly sampleModel: Readonly<Record<string, string>>;
  readonly effective: TemplateText;
  readonly standard: TemplateText;
  readonly overridden: boolean;
  readonly rowVersion: number | null;
}

export interface TemplatePreview {
  readonly subject: string;
  readonly title: string;
  readonly bodyText: string;
  readonly bodyHtml: string | null;
}

export type EmailStatus = 'Queued' | 'Sent' | 'Failed' | 'Suppressed';

export const EMAIL_STATUSES: readonly EmailStatus[] = ['Queued', 'Sent', 'Failed', 'Suppressed'];

export interface EmailMessage {
  readonly id: string;
  readonly typeCode: string;
  readonly recipientMasked: string;
  readonly subject: string;
  readonly status: EmailStatus;
  readonly suppressReason: string | null;
  readonly attempts: number;
  readonly lastError: string | null;
  readonly createdAt: string;
  readonly sentAt: string | null;
  readonly nextAttemptAt: string | null;
}

export interface EmailLogFilter {
  readonly status: EmailStatus | null;
  readonly from: string | null;
  readonly to: string | null;
  readonly pageNumber: number;
  readonly pageSize: number;
}

/** Fallback poll interval until the first answer brings the configured one (setting notification.poll-seconds). */
export const DEFAULT_POLL_SECONDS = 60;

/** Labels of the suppress reasons in the delivery log. */
export const SUPPRESS_REASON_LABELS: Readonly<Record<string, string>> = {
  disabled: 'Email switched off for the company',
  preference: 'Switched off by the user',
  no_address: 'No email address',
};