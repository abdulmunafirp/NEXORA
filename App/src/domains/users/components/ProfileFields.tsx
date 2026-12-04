import { Form, Input } from 'antd';
import { UserLimits } from '../models/userModels';

/** Email, names and phone (the username is entered only at creation and never changes, Q8). */
export function ProfileFields() {
  return (
    <>
      <Form.Item name="email" label="Email" rules={[{ required: true, message: 'Enter the email address.' }, { type: 'email', message: 'Enter a valid email address.' }, { max: UserLimits.email }]}>
        <Input maxLength={UserLimits.email} autoComplete="off" />
      </Form.Item>
      <div className="grid grid-cols-1 gap-x-4 sm:grid-cols-2">
        <Form.Item name="firstName" label="First name" rules={[{ required: true, whitespace: true, message: 'Enter the first name.' }, { max: UserLimits.name }]}>
          <Input maxLength={UserLimits.name} />
        </Form.Item>
        <Form.Item name="lastName" label="Last name" rules={[{ required: true, whitespace: true, message: 'Enter the last name.' }, { max: UserLimits.name }]}>
          <Input maxLength={UserLimits.name} />
        </Form.Item>
      </div>
      <Form.Item name="phone" label="Phone" rules={[{ max: UserLimits.phone }]}>
        <Input maxLength={UserLimits.phone} />
      </Form.Item>
    </>
  );
}
