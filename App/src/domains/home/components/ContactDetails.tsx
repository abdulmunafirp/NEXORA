import { EnvironmentOutlined, MailOutlined, PhoneOutlined } from '@ant-design/icons';
import type { ReactNode } from 'react';
import { appConfig } from '@/config/env';
import { CONTACTS } from '../models/homeContent';

interface ContactItemProps {
  readonly icon: ReactNode;
  readonly label: string;
  readonly value: string;
  readonly href?: string;
}

function ContactItem({ icon, label, value, href }: ContactItemProps) {
  return (
    <li>
      <span aria-hidden="true" className="home-contact-icon">{icon}</span>
      <span className="home-contact-label">{label}</span>
      {href ? <a href={href}>{value}</a> : <span>{value}</span>}
    </li>
  );
}

/** Address, phone and email from the configuration (VITE_CONTACT_*); a short note while none is set. */
export function ContactDetails() {
  const { phone, email, address } = appConfig.contact;
  if (!phone && !email && !address) return <p>{CONTACTS.pending}</p>;
  return (
    <ul className="home-contact-details">
      {address && <ContactItem icon={<EnvironmentOutlined />} label="Address" value={address} />}
      {phone && <ContactItem icon={<PhoneOutlined />} label="Phone" value={phone} href={`tel:${phone.replace(/[^\d+]/g, '')}`} />}
      {email && <ContactItem icon={<MailOutlined />} label="Email" value={email} href={`mailto:${email}`} />}
    </ul>
  );
}
