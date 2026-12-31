import { DatePicker, Form, InputNumber, Modal } from 'antd';
import dayjs, { type Dayjs } from 'dayjs';
import { useEffect } from 'react';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { datePattern } from '@/shared/formatting/dateFormat';
import { useAction } from '@/shared/hooks/useAction';
import type { TaxCode, TaxRateVersion } from '../../models/taxModels';
import { taxService } from '../../services/taxService';

interface RateValues {
  readonly effectiveFrom: Dayjs;
  readonly ratePercent: number;
  readonly cessPercent: number | null;
}

interface TaxRateModalProps {
  readonly code: TaxCode;
  /** The future version to change, or null to add one. */
  readonly rate: TaxRateVersion | null;
  readonly onClose: () => void;
  readonly onSaved: (code: TaxCode) => void;
}

/** Adds or changes a future rate version (TaxConfiguration.md §1.2): it must start after today; the server checks the company's today. */
export function TaxRateModal({ code, rate, onClose, onSaved }: TaxRateModalProps) {
  const [form] = Form.useForm<RateValues>();
  const { run, busy } = useAction();
  const taxable = code.treatment === 'Taxable';
  useEffect(() => {
    if (rate) form.setFieldsValue({ ...rate, effectiveFrom: dayjs(rate.effectiveFrom) });
    else form.setFieldsValue(taxable ? { cessPercent: null } : { ratePercent: 0, cessPercent: null });
  }, [form, rate, taxable]);
  const save = (values: RateValues) => {
    const input = { effectiveFrom: values.effectiveFrom.format('YYYY-MM-DD'), ratePercent: values.ratePercent, cessPercent: values.cessPercent ?? null };
    void run(() => (rate ? taxService.changeRate(code.id, rate.id, input) : taxService.addRate(code.id, input)),
      { success: 'Rate saved.', onError: (e) => applyFieldErrors(form, e) }).then((saved) => saved && onSaved(saved));
  };
  return (
    <Modal open title={rate ? `Change rate of ${code.code}` : `Add a future rate to ${code.code}`} okText="Save" confirmLoading={busy} onOk={() => form.submit()} onCancel={onClose} destroyOnHidden>
      <Form form={form} layout="vertical" onFinish={save}>
        <Form.Item name="effectiveFrom" label="Starts on" rules={[{ required: true, message: 'Choose the start date.' }]} extra="Documents dated before this day keep the earlier rate.">
          <DatePicker className="w-full" format={datePattern()} disabledDate={(d) => !d.isAfter(dayjs(), 'day')} />
        </Form.Item>
        <Form.Item name="ratePercent" label="GST rate %" rules={[{ required: true, message: 'Enter the rate.' }]} extra={taxable ? 'The full rate; intra-state sales split it into CGST and SGST / UTGST.' : 'Always 0 for this treatment.'}>
          <InputNumber min={0} max={100} precision={4} disabled={!taxable} className="w-full" />
        </Form.Item>
        <Form.Item name="cessPercent" label="Cess %"><InputNumber min={0} max={100} precision={4} disabled={!taxable} className="w-full" /></Form.Item>
      </Form>
    </Modal>
  );
}
