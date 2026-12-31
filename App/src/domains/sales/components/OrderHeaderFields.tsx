import { DatePicker, Form, Segmented, Select } from 'antd';
import type { FormInstance } from 'antd';
import type { Dayjs } from 'dayjs';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { ORDER_TYPES, TYPE_LABELS, formatMoney, type RateOption, type SalesFormOptions, type SalesOrder } from '../models/salesModels';
import { salesFormService } from '../services/salesService';
import { isoDate, type ItemForm, type OrderForm } from './orderForm';
import { PartySelect } from './OrderParts';

interface HeaderProps {
  readonly form: FormInstance<OrderForm>;
  readonly options: SalesFormOptions;
  readonly current: SalesOrder | null;
}

/** "22K rate on 07 Dec 2026: ₹13,260/g — will be locked for this order" for each karat of the item cards. */
function RateText({ form, options }: Omit<HeaderProps, 'current'>) {
  const booking = Form.useWatch('bookingDate', form) as Dayjs | null | undefined;
  const option = Form.useWatch('rateOption', form) as RateOption | undefined;
  const lines = (Form.useWatch('lines', form) as readonly ItemForm[] | undefined) ?? [];
  const date = isoDate(booking);
  const { state } = useAsyncData((signal) => salesFormService.rates(date, signal), [date]);
  const purityIds = [...new Set(lines.map((l) => l.purityId).filter((p): p is string => !!p))];
  const rates = (state.data ?? []).filter((r) => purityIds.includes(r.purityId));
  if (rates.length === 0) return <span className="text-ink-muted">Choose the karat of an item to see the rate.</span>;
  const suffix = option === 'Unfixed' ? ' — the rate of the delivery day applies' : ` — will be locked for this order (+${options.rateLockTolerancePercent}% weight)`;
  return (
    <span>
      {rates.map((r) => (
        <span key={r.purityId} className="mr-3">{r.purityCode} rate on {formatAccountingDate(r.rateDate ?? options.today)}: <b>{r.ratePerGram === null ? 'not entered' : `${formatMoney(r.ratePerGram)}/g`}</b></span>
      ))}
      <span className="text-ink-muted">{suffix}</span>
    </span>
  );
}

/** Gold rate option of custom orders: Rate-Fixed (lock today) or Unfixed (rate on delivery). */
function RateOptionField({ form, options }: Omit<HeaderProps, 'current'>) {
  return (
    <div className="flex flex-wrap items-center gap-3">
      <Form.Item name="rateOption" label="Gold rate option" className="mb-0!">
        <Segmented options={[{ value: 'Fixed', label: 'Rate-Fixed (lock today)' }, { value: 'Unfixed', label: 'Unfixed (rate on delivery)' }]} />
      </Form.Item>
      <RateText form={form} options={options} />
    </div>
  );
}

/** Customer, order type, booking date, promised delivery, karigar (custom orders) and the gold rate option, as on the client's screen. */
export function OrderHeaderFields({ form, options, current }: HeaderProps) {
  const unitId = Form.useWatch('unitId', form) as string | null | undefined;
  const orderType = Form.useWatch('orderType', form) as string | undefined;
  const customer = current ? { id: current.customerId, name: current.customerName, code: current.customerCode } : null;
  const karigar = current?.karigarId ? { id: current.karigarId, name: current.karigarName ?? '', code: current.karigarCode ?? '' } : null;
  return (
    <div className="flex flex-col gap-2">
      <div className="grid grid-cols-1 gap-x-4 md:grid-cols-4">
        {options.branches.length > 1 && (
          <Form.Item name="unitId" label="Branch" rules={[{ required: true, message: 'Choose the branch.' }]} className="md:col-span-4">
            <Select options={options.branches.map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))} />
          </Form.Item>
        )}
        <Form.Item name="customerId" label="Customer" rules={[{ required: true, message: 'Choose the customer.' }]} className="md:col-span-2">
          <PartySelect unitId={unitId ?? null} current={customer} search={salesFormService.customers} placeholder="Select customer..." />
        </Form.Item>
        <Form.Item name="orderType" label="Order type"><Select options={ORDER_TYPES.map((t) => ({ value: t, label: TYPE_LABELS[t] }))} /></Form.Item>
        <Form.Item name="bookingDate" label="Booking date" rules={[{ required: true, message: 'Enter the booking date.' }]}><DatePicker className="w-full" /></Form.Item>
        <Form.Item name="promisedDate" label="Promised delivery" rules={[{ required: true, message: 'Enter the promised delivery date.' }]}><DatePicker className="w-full" /></Form.Item>
        {orderType === 'Custom' && (
          <Form.Item name="karigarId" label="Assigned karigar" className="md:col-span-2" tooltip="At confirmation a draft job order for the karigar is created in Purchasing.">
            <PartySelect unitId={unitId ?? null} current={karigar} search={salesFormService.karigars} placeholder="Optional" allowClear />
          </Form.Item>
        )}
      </div>
      {orderType !== 'Repair' && <RateOptionField form={form} options={options} />}
    </div>
  );
}
