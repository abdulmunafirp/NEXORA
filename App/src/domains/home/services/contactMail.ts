import { appConfig } from '@/config/env';

export interface ContactMessage {
  readonly name: string;
  readonly email: string;
  readonly subject: string;
  readonly message: string;
}

/** Opens the visitor's email program with the message, addressed to the studio. The visitor sends it from there. */
export function openContactMail({ name, email, subject, message }: ContactMessage): void {
  const body = `${message.trim()}\n\n${name.trim()}\n${email.trim()}`.replace(/\r?\n/g, '\r\n');
  window.location.href = `mailto:${appConfig.contact.email}?subject=${encodeURIComponent(subject.trim())}&body=${encodeURIComponent(body)}`;
}
