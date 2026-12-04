import { DatePicker, Form, Input, Modal, Typography } from 'antd';
import dayjs, { type Dayjs } from 'dayjs';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { useAction } from '@/shared/hooks/useAction';
import { CHART_CODE_PATTERN, ChartLimits } from '../../models/chartModels';
import type { FinancialYear } from '../../models/calendarModels';
import { calendarService } from '../../services/calendarService';

interface CreateYearDialogProps {
  /** The latest year; the new year must start the day after it ends. Null for the company's first year. */
  readonly latest: FinancialYear | null;
  readonly onClose: () => void;
  readonly onCreated: (year: FinancialYear) => void;
}

interface YearForm {
  readonly code: string;
  readonly startMonth: Dayjs;
}

/** Suggested code: FY + the calendar year of the last day. */
function suggestedCode(start: Dayjs | undefined) {
  return start ? `FY${start.add(11, 'month').year()}` : '';
}

/** Creates a year of twelve monthly periods (FinancialPeriods.md §1.1): any start month first, contiguous afterwards. */
export function CreateYearDialog({ latest, onClose, onCreated }: CreateYearDialogProps) {
  const [form] = Form.useForm<YearForm>();
  const { run, busy } = useAction();
  const fixedStart = latest ? dayjs(latest.endDate).add(1, 'day') : null;
  const initialStart = fixedStart ?? dayjs().startOf('year');
  const startMonth = Form.useWatch('startMonth', form);
  const submit = (values: YearForm) => void run(() => calendarService.createYear({ code: values.code, startDate: values.startMonth.startOf('month').format('YYYY-MM-DD') }), {
    success: 'Financial year created with twelve periods.',
    onError: (error) => applyFieldErrors(form, error),
  }).then((year) => year && onCreated(year));

  return (
    <Modal open title="Create financial year" okText="Create" onOk={() => form.submit()} onCancel={onClose} confirmLoading={busy} destroyOnHidden>
      <Form form={form} layout="vertical" onFinish={submit} disabled={busy} preserve={false} initialValues={{ startMonth: initialStart, code: suggestedCode(initialStart) }}>
        <Form.Item name="startMonth" label="First month" rules={[{ required: true, message: 'Choose the first month.' }]}
          extra={fixedStart ? `Years are contiguous: the next year starts on ${formatAccountingDate(fixedStart.format('YYYY-MM-DD'))}.` : 'The first year may start in any month.'}>
          <DatePicker picker="month" className="w-full" disabled={!!fixedStart} onChange={(value) => value && form.setFieldValue('code', suggestedCode(value))} />
        </Form.Item>
        <Form.Item name="code" label="Year code" rules={[{ required: true, message: 'Enter a code.' }, { pattern: CHART_CODE_PATTERN, message: "1-30 letters, digits, '.', '-' or '_'." }]} extra="Used by number formats ({FY}); unique in the company ignoring case.">
          <Input maxLength={ChartLimits.code} />
        </Form.Item>
        {startMonth && <Typography.Text type="secondary">Twelve periods from {startMonth.format('MMM YYYY')} to {startMonth.add(11, 'month').format('MMM YYYY')}; the first is opened.</Typography.Text>}
      </Form>
    </Modal>
  );
}
