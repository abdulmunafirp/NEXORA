import { Alert, Button, DatePicker, Descriptions, Form, Modal } from 'antd';
import { datePattern } from '@/shared/formatting/dateFormat';
import type { RuleObject } from 'antd/es/form';
import type { Dayjs } from 'dayjs';
import { useState } from 'react';
import { useAction } from '@/shared/hooks/useAction';
import { rangeDays, rangeToInstants } from '../models/auditFilters';
import { MAX_INTEGRITY_DAYS, type IntegrityCheckResult } from '../models/auditModels';
import { auditService } from '../services/auditService';

interface IntegrityCheckDialogProps {
  readonly initialRange: [Dayjs, Dayjs];
  readonly onClose: () => void;
}

const rangeRule = {
  validator: (_: RuleObject, value: [Dayjs, Dayjs] | null | undefined) => {
    if (!value) return Promise.reject(new Error('Choose a date range.'));
    return rangeDays(value) <= MAX_INTEGRITY_DAYS ? Promise.resolve() : Promise.reject(new Error(`At most ${MAX_INTEGRITY_DAYS} days per check.`));
  },
};

const MESSAGES: Readonly<Record<string, string>> = {
  Valid: 'The hash chain is intact for this range.',
  Broken: 'The hash chain is broken: a record was changed or removed outside NEXORA.',
  Empty: 'There are no records in this range.',
};

function ResultView({ result }: { readonly result: IntegrityCheckResult }) {
  const TYPES: Readonly<Record<string, 'error' | 'success'>> = { Broken: 'error', Valid: 'success' };
  const type = TYPES[result.status] ?? 'info';
  return (
    <div className="mt-4 flex flex-col gap-3">
      <Alert type={type} showIcon message={MESSAGES[result.status] ?? result.status} description={result.reason ?? undefined} />
      <Descriptions size="small" bordered column={1}>
        <Descriptions.Item label="Records checked">{result.checked}</Descriptions.Item>
        <Descriptions.Item label="Sequence range">{result.firstSequence ?? '—'} – {result.lastSequence ?? '—'}</Descriptions.Item>
        {result.firstBrokenSequence !== null && <Descriptions.Item label="First broken record">{result.firstBrokenSequence}</Descriptions.Item>}
      </Descriptions>
    </div>
  );
}

/** *Verify integrity* (AuditTrail.md §1.3): recomputes the hash chain over a date range (`audit.integrity.verify`). */
export function IntegrityCheckDialog({ initialRange, onClose }: IntegrityCheckDialogProps) {
  const [result, setResult] = useState<IntegrityCheckResult | null>(null);
  const { run, busy } = useAction();
  const verify = ({ range }: { range: [Dayjs, Dayjs] }) => {
    const { from, to } = rangeToInstants(range);
    void run(() => auditService.verifyIntegrity(from, to)).then((checked) => checked && setResult(checked));
  };
  return (
    <Modal open title="Verify integrity" onCancel={onClose} footer={null} destroyOnHidden>
      <Form layout="vertical" initialValues={{ range: initialRange }} onFinish={verify} disabled={busy}>
        <Form.Item name="range" label="Records that occurred in" rules={[rangeRule]}>
          <DatePicker.RangePicker className="w-full" allowClear={false} format={datePattern()} />
        </Form.Item>
        <Button type="primary" htmlType="submit" loading={busy}>Verify</Button>
      </Form>
      {result && <ResultView result={result} />}
    </Modal>
  );
}
