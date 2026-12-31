import { Form, Modal, Segmented, Skeleton } from 'antd';
import type { FormInstance } from 'antd';
import { useEffect, useState, type ReactNode } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { usePaymentModalData } from '../hooks/usePaymentModalData';
import { JobWorkPermissions } from '../models/jobWorkModels';
import { PaymentPermissions, type SupplierPayment } from '../models/paymentModels';
import { FineGoldSettlementPanel } from './FineGoldSettlementPanel';
import { PaymentEditor } from './PaymentEditor';
import { fromPayment, newPayment, type PaymentForm } from './paymentInput';
import { SupplierPaymentView } from './SupplierPaymentView';

interface SupplierPaymentModalProps {
  readonly paymentId: string | null;
  readonly onClose: () => void;
  readonly onChanged: () => void;
  readonly onOpen: (paymentId: string) => void;
}

type PayIn = 'money' | 'fine';

/** *Money | Fine gold weight* on a new payment, for users who may settle karigar metal (KarigarJobWork.md §2.1). */
function PayInSwitch({ value, onChange }: { readonly value: PayIn; readonly onChange: (v: PayIn) => void }) {
  const options = [{ value: 'money', label: 'Money' }, { value: 'fine', label: 'Fine gold weight' }];
  return <Segmented className="mb-4" value={value} onChange={(v) => onChange(v as PayIn)} options={options} />;
}

/** A new payment in money or – for a karigar owed metal – in fine gold weight; an existing payment as before. */
export function SupplierPaymentModal(props: SupplierPaymentModalProps) {
  const [form] = Form.useForm<PaymentForm>();
  const [payIn, setPayIn] = useState<PayIn>('money');
  const canSettle = usePermissions().has(JobWorkPermissions.metalSettle) && props.paymentId === null;
  const title = canSettle && payIn === 'fine' ? 'Fine-gold settlement' : undefined;
  const fine = canSettle && payIn === 'fine'
    ? <FineGoldSettlementPanel unitId={form.getFieldValue('unitId') as string | null ?? null} partyId={form.getFieldValue('partyId') as string | null ?? null}
        onChanged={props.onChanged} onClose={props.onClose} />
    : null;
  return (
    <PaymentModalBody {...props} form={form} title={title} switcher={canSettle ? <PayInSwitch value={payIn} onChange={setPayIn} /> : null} replacement={fine} />
  );
}

interface BodyProps extends SupplierPaymentModalProps {
  readonly form: FormInstance<PaymentForm>;
  readonly title: string | undefined;
  readonly switcher: ReactNode;
  readonly replacement: ReactNode;
}

/** A supplier payment: the editor while it is a draft the user may change, the read-only view otherwise. */
function PaymentModalBody({ paymentId, onClose, onChanged, onOpen, form, title: forced, switcher, replacement }: BodyProps) {
  const { payment, options } = usePaymentModalData(paymentId);
  const current = payment.state.data ?? null;
  const loadedOptions = options.state.data ?? null;
  const canCreate = usePermissions().has(PaymentPermissions.create);
  useEffect(() => {
    // The form is mounted only once the options are there (the editor renders then).
    if (!loadedOptions) return;
    if (current) form.setFieldsValue(fromPayment(current));
    else if (!paymentId) form.setFieldsValue(newPayment(loadedOptions));
  }, [form, current, paymentId, loadedOptions]);
  const saved = (p: SupplierPayment) => { onChanged(); if (p.id !== paymentId) onOpen(p.id); else void payment.reload(); };
  const body = () => {
    if (payment.state.phase === 'failed') return <LoadError error={payment.state.error} onRetry={() => void payment.reload()} />;
    if (options.state.phase === 'failed') return <LoadError error={options.state.error} onRetry={() => void options.reload()} />;
    if ((paymentId && !current) || !loadedOptions) return <Skeleton active />;
    if (current && (current.status !== 'Draft' || !canCreate)) return <SupplierPaymentView payment={current} />;
    return <PaymentEditor form={form} payment={current} options={loadedOptions} onSaved={saved} onClose={onClose} />;
  };
  const title = forced ?? (current ? `Supplier payment ${current.number ?? current.draftRef}` : 'Supplier payment');
  return <Modal open title={title} onCancel={onClose} footer={null} width={1100} destroyOnHidden>{switcher}{replacement ?? body()}</Modal>;
}
