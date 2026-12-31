import { DatePicker, Modal, Space, Typography } from 'antd';
import type { Dayjs } from 'dayjs';
import { useState } from 'react';
import { datePattern } from '@/shared/formatting/dateFormat';
import { useAction } from '@/shared/hooks/useAction';
import { operationalReconciliationService } from '../../services/operationalReconciliationService';

type Range = [Dayjs | null, Dayjs | null] | null;

/** Run now with an optional document-date window (default: start of the financial year → today, OR-R2). */
export function RunNowModal({ onClose, onStarted }: { readonly onClose: () => void; readonly onStarted: () => void }) {
  const { run, busy } = useAction();
  const [range, setRange] = useState<Range>(null);
  const from = range?.[0]?.format('YYYY-MM-DD') ?? null;
  const to = range?.[1]?.format('YYYY-MM-DD') ?? null;
  const start = () => void run(() => operationalReconciliationService.start(from, to), { success: 'Operational reconciliation started.' }).then((r) => { if (r) onStarted(); });
  return (
    <Modal title="Run operational reconciliation" open okText="Run now" okButtonProps={{ loading: busy }} onOk={start} onCancel={onClose} destroyOnHidden>
      <Space direction="vertical" className="w-full">
        <Typography.Paragraph>
          Documents of Sales, Purchasing and Inventory dated in the window are compared with the Accounting Engine&apos;s journals. Stock, karigar metal payable, customer old-gold payable,
          open items, stock legs and job-work accrual are always compared as of now. Nothing is changed; the run is audited.
        </Typography.Paragraph>
        <DatePicker.RangePicker allowEmpty={[true, true]} format={datePattern()} value={range} onChange={(v) => setRange(v)} className="w-full"
          placeholder={['Start of the financial year', 'Today']} aria-label="Document date window" />
      </Space>
    </Modal>
  );
}
