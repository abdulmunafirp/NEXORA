import { Alert, Button, Form, Input, Typography } from 'antd';
import { ORGANIZATION_CODE_PATTERN, OrganizationLimits } from '@/domains/organizations/models/organizationModels';
import { CURRENCY_CODE_PATTERN, type SetupFormValues } from '../models/setupModels';

interface SetupFormProps {
  readonly submitting: boolean;
  readonly error: string | null;
  readonly onSubmit: (values: SetupFormValues) => void;
}

const CODE_RULES = [
  { required: true, whitespace: true, message: 'Enter a code.' },
  { pattern: ORGANIZATION_CODE_PATTERN, message: "Letters, digits, '-' and '_' only." },
];
const NAME_RULES = [{ required: true, whitespace: true, message: 'Enter a name.' }];

function SectionTitle({ children }: { readonly children: string }) {
  return <Typography.Title level={5} className="mb-3! mt-2!">{children}</Typography.Title>;
}

/** The root enterprise (top of the organisation tree). */
function EnterpriseFields() {
  return (
    <>
      <SectionTitle>Enterprise</SectionTitle>
      <Form.Item name="enterpriseCode" label="Code" rules={CODE_RULES}><Input maxLength={OrganizationLimits.code} autoFocus /></Form.Item>
      <Form.Item name="enterpriseName" label="Name" rules={NAME_RULES}><Input maxLength={OrganizationLimits.name} /></Form.Item>
      <Form.Item name="enterpriseLegalName" label="Legal name (optional)"><Input maxLength={OrganizationLimits.legalName} /></Form.Item>
    </>
  );
}

/** The first company (financial entity with its own base currency and books). */
function CompanyFields() {
  return (
    <>
      <SectionTitle>First company</SectionTitle>
      <Form.Item name="companyCode" label="Code" rules={CODE_RULES} dependencies={['enterpriseCode']}><Input maxLength={OrganizationLimits.code} /></Form.Item>
      <Form.Item name="companyName" label="Name" rules={NAME_RULES}><Input maxLength={OrganizationLimits.name} /></Form.Item>
      <Form.Item name="companyLegalName" label="Legal name (optional)"><Input maxLength={OrganizationLimits.legalName} /></Form.Item>
      <Form.Item name="companyRegistrationNumber" label="Registration number (optional)"><Input maxLength={OrganizationLimits.registrationNumber} /></Form.Item>
      <Form.Item name="baseCurrencyCode" label="Base currency" extra="Three letters, e.g. AED. Cannot be changed once accounting data exists."
        rules={[{ required: true, message: 'Enter the base currency.' }, { pattern: CURRENCY_CODE_PATTERN, message: 'Three letters, e.g. AED.' }]}>
        <Input maxLength={3} className="uppercase" />
      </Form.Item>
    </>
  );
}

/** Enterprise and first-company form of the first-time setup page. */
export function SetupForm({ submitting, error, onSubmit }: SetupFormProps) {
  return (
    <Form<SetupFormValues> layout="vertical" requiredMark="optional" onFinish={onSubmit} disabled={submitting}>
      {error && <Alert className="mb-4!" type="error" showIcon message={error} role="alert" />}
      <EnterpriseFields />
      <CompanyFields />
      <Button type="primary" htmlType="submit" block loading={submitting} className="mt-2">Create organisation</Button>
    </Form>
  );
}
