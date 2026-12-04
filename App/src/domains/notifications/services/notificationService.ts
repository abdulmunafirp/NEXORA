import type { PagedResult } from '@/shared/api/apiTypes';
import { requestData } from '@/shared/api/httpClient';
import type {
  AppNotification, EmailLogFilter, EmailMessage, InboxStatus, NotificationChannel, NotificationPreference, TemplateDetail, TemplatePreview, TemplateSummary, TemplateText, UnreadCount,
} from '../models/notificationModels';

const BASE = '/api/v1/notifications';
const withSignal = (signal?: AbortSignal) => (signal ? { signal } : {});
const seg = (value: string) => encodeURIComponent(value);
const template = (typeCode: string, channel: NotificationChannel) => `${BASE}/templates/${seg(typeCode)}/${seg(channel)}`;

function emailQuery(filter: EmailLogFilter): string {
  const params = new URLSearchParams({ pageNumber: String(filter.pageNumber), pageSize: String(filter.pageSize) });
  if (filter.status) params.set('status', filter.status);
  if (filter.from) params.set('from', filter.from);
  if (filter.to) params.set('to', filter.to);
  return params.toString();
}

/** Notification service through the gateway: own inbox and preferences, templates, email delivery log. */
export const notificationService = {
  list: (status: InboxStatus, pageNumber: number, pageSize: number, signal?: AbortSignal) =>
    requestData<PagedResult<AppNotification>>(`${BASE}?status=${status}&pageNumber=${pageNumber}&pageSize=${pageSize}`, withSignal(signal)),
  unreadCount: (signal?: AbortSignal) => requestData<UnreadCount>(`${BASE}/unread-count`, withSignal(signal)),
  markRead: (id: string) => requestData<null>(`${BASE}/${seg(id)}/read`, { method: 'POST' }),
  markAllRead: () => requestData<number>(`${BASE}/read-all`, { method: 'POST' }),
  archive: (id: string) => requestData<null>(`${BASE}/${seg(id)}/archive`, { method: 'POST' }),
  preferences: (signal?: AbortSignal) => requestData<NotificationPreference[]>(`${BASE}/preferences`, withSignal(signal)),
  setPreference: (category: string, emailEnabled: boolean) =>
    requestData<NotificationPreference[]>(`${BASE}/preferences`, { method: 'PUT', body: { preferences: [{ category, emailEnabled }] } }),
  templates: (signal?: AbortSignal) => requestData<TemplateSummary[]>(`${BASE}/templates`, withSignal(signal)),
  template: (typeCode: string, channel: NotificationChannel, signal?: AbortSignal) => requestData<TemplateDetail>(template(typeCode, channel), withSignal(signal)),
  saveTemplate: (detail: TemplateDetail, text: TemplateText) =>
    requestData<TemplateDetail>(template(detail.typeCode, detail.channel), { method: 'PUT', body: { ...text, rowVersion: detail.rowVersion } }),
  resetTemplate: (detail: TemplateDetail) => requestData<TemplateDetail>(template(detail.typeCode, detail.channel), { method: 'DELETE' }),
  preview: (typeCode: string, channel: NotificationChannel, text: TemplateText, signal?: AbortSignal) =>
    requestData<TemplatePreview>(`${template(typeCode, channel)}/preview`, { method: 'POST', body: text, ...withSignal(signal) }),
  emails: (filter: EmailLogFilter, signal?: AbortSignal) => requestData<PagedResult<EmailMessage>>(`${BASE}/emails?${emailQuery(filter)}`, withSignal(signal)),
  retryEmail: (id: string) => requestData<EmailMessage>(`${BASE}/emails/${seg(id)}/retry`, { method: 'POST' }),
};