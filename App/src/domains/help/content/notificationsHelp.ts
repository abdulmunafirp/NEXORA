import type { ScreenHelp } from '../models/helpModels';

/** Help of Administration → Notification templates (Notifications.md §1.2, §4). */
export const notificationTemplatesHelp: ScreenHelp = {
  screen: 'Notification templates',
  summary: 'The texts of the in-app notifications and emails your company sends, with a live preview.',
  purpose: [
    'Every notification – an approval request, an approval result, a posting exception – is written from a template.',
    'NEXORA ships a standard text for every notification. A company can save its own text; it is used only for that company.',
  ],
  permissions: [
    { title: 'View (notification.template.view)', description: 'See the templates and preview them.' },
    { title: 'Configure (notification.template.configure)', description: 'Save the company\'s own text and reset it to the standard text (audited).' },
  ],
  features: [
    { title: 'Channels', description: 'In-app notifications have a title and a text; emails have a subject, a text and an optional HTML version.' },
    { title: 'Placeholders', description: 'Values such as {{reference}} or {{amount}} are filled in for each notification. Only the listed placeholders are accepted; {{link}} opens the screen in NEXORA.' },
    { title: 'Preview', description: 'Shows the text with sample values while you type. Nothing is sent.' },
    { title: 'Company text', description: 'Marks templates your company changed. Reset to standard removes the company text.' },
  ],
  tasks: [
    { title: 'Change an email text', steps: ['Click the template.', 'Edit the subject, text or HTML; check the preview.', 'Click Save for this company.'] },
    { title: 'Go back to the standard text', steps: ['Open a template marked Company text.', 'Click Reset to standard and confirm.'] },
  ],
  workflows: [
    { title: 'Approval notifications', description: 'Approvers of the waiting level receive Approval requested; the submitter receives Approval completed or Approval rejected.' },
  ],
  insights: [
    { title: 'Safe HTML', description: 'Values inserted into the HTML version are encoded, so data can never change the email\'s layout or run scripts.' },
  ],
  tips: [
    'Security notifications (password reset) are always sent; users cannot switch them off.',
    'Keep emails short – the link takes the reader to the details in NEXORA.',
  ],
  related: [
    { path: '/administration/email-log', label: 'Email delivery log' },
    { path: '/administration/settings', label: 'Settings' },
  ],
};

/** Help of Administration → Email delivery log (Notifications.md §1.6, §4). */
export const emailLogHelp: ScreenHelp = {
  screen: 'Email delivery log',
  summary: 'Every notification email of the active company and what happened to it.',
  purpose: [
    'Emails are queued when a notification is created and sent in the background. Failed sends are retried automatically.',
    'Use the log to check that an email went out, to see why one was not sent and to send failed ones again.',
  ],
  permissions: [
    { title: 'View (notification.delivery.view)', description: 'See the log; recipients are shown masked.' },
    { title: 'Retry (notification.delivery.retry)', description: 'Queue a failed email again (audited).' },
  ],
  features: [
    { title: 'Queued', description: 'Waiting to be sent, or waiting for the next attempt after a temporary failure.' },
    { title: 'Sent', description: 'Delivered to the mail server.' },
    { title: 'Failed', description: 'Every attempt failed; hover the status for the last error. Retry queues it again.' },
    { title: 'Suppressed', description: 'Not sent on purpose: email switched off for the company, switched off by the user, or no email address.' },
  ],
  tasks: [
    { title: 'Send a failed email again', steps: ['Filter by Failed.', 'Fix the cause (for example the mail server settings).', 'Click Retry on the email.'] },
  ],
  workflows: [
    { title: 'Mail server outage', description: 'Emails wait and are retried with increasing delays; after the last attempt they show as Failed until retried.' },
  ],
  insights: [
    { title: 'Privacy', description: 'Addresses are masked in the log and no passwords or tokens are shown.' },
  ],
  tips: [
    'The setting "notification.email.enabled" switches emails off for the company; notifications still appear in the application.',
  ],
  related: [
    { path: '/administration/notification-templates', label: 'Notification templates' },
    { path: '/administration/settings', label: 'Settings' },
  ],
};