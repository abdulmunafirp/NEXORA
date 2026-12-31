import { Button, ConfigProvider, Form, Input, type ThemeConfig } from 'antd';
import { CONTACTS } from '../models/homeContent';
import { openContactMail, type ContactMessage } from '../services/contactMail';

const THEME: ThemeConfig = {
  token: { colorPrimary: '#000916', colorText: '#000916', colorBorder: '#c9cbd0', colorTextPlaceholder: '#6b7079', fontFamily: 'inherit', borderRadius: 6, controlHeight: 40 },
};

const required = (message: string) => ({ required: true, whitespace: true, message });

/** Name, email, subject and message, as on the contact page of yoajewel.com. */
export function ContactForm() {
  return (
    <ConfigProvider theme={THEME}>
      <Form<ContactMessage> name="contact" layout="vertical" requiredMark={false} className="home-contact-form" onFinish={openContactMail}>
        <Form.Item name="name" label="Name" rules={[required('Enter your name.')]}>
          <Input autoComplete="name" maxLength={100} />
        </Form.Item>
        <Form.Item name="email" label="Email" rules={[required('Enter your email address.'), { type: 'email', message: 'Enter a valid email address.' }]}>
          <Input type="email" autoComplete="email" maxLength={200} />
        </Form.Item>
        <Form.Item name="subject" label="Subject" rules={[required('Enter a subject.')]}>
          <Input maxLength={150} />
        </Form.Item>
        <Form.Item name="message" label="Message" rules={[required('Enter your message.')]}>
          <Input.TextArea rows={3} maxLength={1000} />
        </Form.Item>
        <div className="home-contact-send">
          <Button type="primary" htmlType="submit">Send Message</Button>
          <span>{CONTACTS.sendNote}</span>
        </div>
      </Form>
    </ConfigProvider>
  );
}
