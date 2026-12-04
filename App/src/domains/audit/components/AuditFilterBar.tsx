import { SearchOutlined } from '@ant-design/icons';
import { Button, DatePicker, Form, Input, type FormInstance } from 'antd';
import type { RuleObject } from 'antd/es/form';
import type { Dayjs } from 'dayjs';
import { datePattern } from '@/shared/formatting/dateFormat';
import { rangeDays, type AuditFilterValues } from '../models/auditFilters';
import { MAX_SEARCH_DAYS } from '../models/auditModels';
import { UserFilterSelect } from './UserFilterSelect';

interface AuditFilterBarProps {
  readonly form: FormInstance<AuditFilterValues>;
  readonly initialValues: AuditFilterValues;
  readonly onSearch: (values: AuditFilterValues) => void;
}

const rangeRule = {
  validator: (_: RuleObject, value: [Dayjs, Dayjs] | null | undefined) => {
    if (!value) return Promise.reject(new Error('Choose a date range.'));
    return rangeDays(value) <= MAX_SEARCH_DAYS ? Promise.resolve() : Promise.reject(new Error(`At most ${MAX_SEARCH_DAYS} days per search.`));
  },
};

/** Free-text filters (exact match on the server). */
function TextFilters() {
  return (
    <>
      <Form.Item name="action" label="Action"><Input placeholder="e.g. auth.login.failed" allowClear maxLength={150} /></Form.Item>
      <Form.Item name="entityType" label="Entity type"><Input allowClear maxLength={100} /></Form.Item>
      <Form.Item name="entityId" label="Entity id"><Input allowClear maxLength={100} /></Form.Item>
      <Form.Item name="correlationId" label="Correlation id"><Input allowClear maxLength={100} /></Form.Item>
    </>
  );
}

/**
 * Filter bar of the audit log (AuditTrail.md §1.5): date range and exact-match filters. Category and outcome are
 * column filters of the table. The organisation is the active one (switch it in the header).
 */
export function AuditFilterBar({ form, initialValues, onSearch }: AuditFilterBarProps) {
  return (
    <Form<AuditFilterValues> form={form} layout="vertical" initialValues={initialValues} onFinish={onSearch}
      className="grid grid-cols-1 gap-x-4 sm:grid-cols-2 xl:grid-cols-4">
      <Form.Item name="range" label="Date range" rules={[rangeRule]}>
        <DatePicker.RangePicker className="w-full" allowClear={false} format={datePattern()} />
      </Form.Item>
      <Form.Item name="userId" label="User"><UserFilterSelect /></Form.Item>
      <TextFilters />
      <Form.Item className="sm:col-span-2 xl:col-span-4">
        <Button type="primary" htmlType="submit" icon={<SearchOutlined />}>Search</Button>
      </Form.Item>
    </Form>
  );
}
