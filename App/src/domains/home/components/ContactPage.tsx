import { appConfig } from '@/config/env';
import { CONTACTS } from '../models/homeContent';
import { ContactDetails } from './ContactDetails';
import { ContactForm } from './ContactForm';

/** Contacts: a white page with a wide photo, as on page 5 of the brand guide; below it the studio and the message form. */
export function ContactPage() {
  return (
    <section aria-label={CONTACTS.title} className="home-contact">
      <img src={CONTACTS.image} alt="Necklace designs being drawn by hand" width={2048} height={1362} fetchPriority="low" className="home-contact-photo" />
      <div className="home-contact-panel">
        <div className="home-contact-studio">
          <h2>{CONTACTS.title}</h2>
          <p>{CONTACTS.intro}</p>
          <ContactDetails />
          <p className="home-contact-promise">{CONTACTS.promise}</p>
        </div>
        {appConfig.contact.email && (
          <div className="home-contact-message">
            <h2>{CONTACTS.formTitle}</h2>
            <ContactForm />
          </div>
        )}
      </div>
    </section>
  );
}
