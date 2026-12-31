import { Form, Input, Segmented, Select, Typography } from 'antd';
import type { FormInstance } from 'antd';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import type { SalesInvoice } from '../../models/invoiceModels';
import { TYPE_LABELS, formatMoney, type SalesFormOptions, type SalesOrder } from '../../models/salesModels';
import { salesInvoiceService } from '../../services/invoiceService';
import { salesFormService } from '../../services/salesService';
import { PartySelect } from '../OrderParts';
import { CreditStatusLine } from './CreditStatusLine';
import type { CustomerMode, InvoiceForm } from './invoiceForm';

interface CustomerProps {
  readonly form: FormInstance<InvoiceForm>;
  readonly options: SalesFormOptions;
  readonly current: SalesInvoice | null;
  /** C9b: the order invoiced (its branch and customer are fixed). */
  readonly order: SalesOrder | null;
}

/** The branch's walk-in customer the invoice is booked to (Parties: code WALKIN…). */
function WalkInHint({ unitId }: { readonly unitId: string | null | undefined }) {
  const { state } = useAsyncData((signal) => (unitId ? salesInvoiceService.walkIn(unitId, signal) : Promise.resolve(null)), [unitId]);
  if (!unitId) return null;
  if (state.phase === 'failed') return <span className="text-red-600">The branch has no walk-in customer; create it in Parties or choose a customer.</span>;
  return state.data ? <span className="text-ink-muted">Booked to {state.data.name} ({state.data.code})</span> : null;
}

/** Walk-in name and mobile (mobile optional, 10 digits). */
function WalkInFields({ unitId }: { readonly unitId: string | null | undefined }) {
  return (
    <div className="grid grid-cols-1 gap-x-4 md:grid-cols-3">
      <Form.Item name="walkInName" label="Customer name" rules={[{ required: true, whitespace: true, message: "Enter the customer's name." }]}>
        <Input maxLength={200} autoComplete="off" />
      </Form.Item>
      <Form.Item name="walkInMobile" label="Mobile" rules={[{ pattern: /^[0-9]{10}$/, message: 'The mobile number has 10 digits.' }]}>
        <Input maxLength={10} inputMode="numeric" autoComplete="off" />
      </Form.Item>
      <div className="flex items-center"><WalkInHint unitId={unitId} /></div>
    </div>
  );
}

/** C9b: the order of the invoice with its branch and customer (they come from the order). */
function OrderCustomer({ order: o }: { readonly order: SalesOrder }) {
  return (
    <div className="rounded-lg border border-line p-3">
      <Typography.Text strong>{TYPE_LABELS[o.orderType]} {o.number}</Typography.Text>
      <div className="text-ink-muted">{o.customerName} ({o.customerCode}) · {o.unitName ?? ''} · advance held {formatMoney(o.advanceHeld)}</div>
      <CreditStatusLine customerId={o.customerId} />
    </div>
  );
}

/** Branch, then walk-in (name, mobile) or a named customer (GST place of supply from the customer's state); an order's invoice shows the order. */
export function InvoiceCustomerFields({ form, options, current, order }: CustomerProps) {
  if (order) return <OrderCustomer order={order} />;
  return <CustomerChoice form={form} options={options} current={current} />;
}

function CustomerChoice({ form, options, current }: Omit<CustomerProps, 'order'>) {
  const unitId = Form.useWatch('unitId', form) as string | null | undefined;
  const mode = (Form.useWatch('customerMode', form) as CustomerMode | undefined) ?? 'walkIn';
  const customerId = Form.useWatch('customerId', form) as string | null | undefined;
  const customer = current && !current.isWalkIn ? { id: current.customerId, name: current.customerName, code: current.customerCode } : null;
  return (
    <div className="flex flex-col gap-1">
      {options.branches.length > 1 && (
        <Form.Item name="unitId" label="Branch" rules={[{ required: true, message: 'Choose the branch.' }]}>
          <Select options={options.branches.map((b) => ({ value: b.id, label: `${b.name} (${b.code})` }))} onChange={() => form.setFieldValue('lines', [])} />
        </Form.Item>
      )}
      <Form.Item name="customerMode" label="Customer">
        <Segmented options={[{ value: 'walkIn', label: 'Walk-in' }, { value: 'customer', label: 'Registered customer' }]} />
      </Form.Item>
      {mode === 'walkIn' ? <WalkInFields unitId={unitId} /> : (
        <Form.Item name="customerId" label="Customer" rules={[{ required: true, message: 'Choose the customer.' }]}>
          <PartySelect unitId={unitId ?? null} current={customer} search={salesFormService.customers} placeholder="Search name, code or mobile" />
        </Form.Item>
      )}
      {mode === 'customer' && <CreditStatusLine customerId={customerId} />}
    </div>
  );
}
