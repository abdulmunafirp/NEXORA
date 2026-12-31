import { DeleteOutlined, PlusOutlined } from '@ant-design/icons';
import { Alert, Button, DatePicker, Descriptions, Drawer, Form, Input, InputNumber, Popconfirm, Select, Skeleton, Space, Table } from 'antd';
import type { FormInstance } from 'antd';
import dayjs, { type Dayjs } from 'dayjs';
import { useEffect } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { categoryPath } from '@/shared/formatting/categoryLabel';
import { useDocumentAct, useJobWorkActions } from '../../hooks/useJobWorkActions';
import { formatMoney, formatWeight } from '../../models/purchasingModels';
import { JobWorkPermissions, type JobOrder, type JobOrderDocument, type JobOrderInput, type JobOrderLine, type JobWorkFormOptions } from '../../models/jobWorkModels';
import { jobOrderService, jobWorkFormService } from '../../services/jobWorkService';
import { BillStatusTag } from '../BillStatusTag';
import { SupplierSelect } from '../SupplierSelect';
import { isoDate, text } from './jobWorkForm';
import { DraftFooter } from './JobWorkParts';

interface LineForm {
  readonly categoryId?: string | null;
  readonly purityId?: string | null;
  readonly description?: string | null;
  readonly piecesOrdered?: number | null;
  readonly estGrossWeight?: number | null;
  readonly estNetWeight?: number | null;
  readonly wastagePercent?: number | null;
  readonly makingPerGram?: number | null;
  readonly stoneDetails?: string | null;
}

interface OrderForm {
  readonly unitId?: string | null;
  readonly partyId?: string | null;
  readonly orderDate?: Dayjs | null;
  readonly promisedDate?: Dayjs | null;
  readonly note?: string | null;
  readonly lines?: readonly LineForm[];
}

const HEADER = ['unitId', 'partyId', 'orderDate', 'promisedDate', 'note'] as const;

const toInput = (f: OrderForm): JobOrderInput => ({
  unitId: f.unitId ?? null, partyId: f.partyId ?? null, orderDate: isoDate(f.orderDate), promisedDate: isoDate(f.promisedDate), note: text(f.note),
  lines: (f.lines ?? []).map((l) => ({
    categoryId: l.categoryId ?? null, purityId: l.purityId ?? null, description: text(l.description), piecesOrdered: l.piecesOrdered ?? null,
    estGrossWeight: l.estGrossWeight ?? null, estNetWeight: l.estNetWeight ?? null, wastagePercent: l.wastagePercent ?? null,
    makingPerGram: l.makingPerGram ?? null, stoneDetails: text(l.stoneDetails),
  })),
});

const fromOrder = (o: JobOrder): OrderForm => ({
  unitId: o.unitId, partyId: o.partyId, orderDate: dayjs(o.orderDate), promisedDate: o.promisedDate ? dayjs(o.promisedDate) : null, note: o.note,
  lines: o.lines.map((l) => ({ ...l })),
});

const newOrder = (options: JobWorkFormOptions): OrderForm => ({
  unitId: options.branches.length === 1 ? options.branches[0]?.id ?? null : null, orderDate: dayjs(options.today), lines: [{ piecesOrdered: 1 }],
});

type LineProps = { readonly form: FormInstance<OrderForm>; readonly options: JobWorkFormOptions; readonly index: number };

/** Jewellery category (its purity, wastage and making rate fill in) and the purities of its metal. */
function CategoryFields({ form, options, index }: LineProps) {
  const categoryId = Form.useWatch(['lines', index, 'categoryId'], form) as string | null | undefined;
  const category = options.categories.find((c) => c.id === categoryId);
  const purities = options.purities.filter((p) => !category?.metalId || p.metalId === category.metalId);
  const choose = (id: string) => {
    const c = options.categories.find((x) => x.id === id);
    if (!c) return;
    form.setFieldValue(['lines', index, 'purityId'], c.purityId);
    form.setFieldValue(['lines', index, 'wastagePercent'], c.wastagePercent);
    form.setFieldValue(['lines', index, 'makingPerGram'], c.makingPerGram);
  };
  return (
    <>
      <Form.Item name={[index, 'categoryId']} label="Category" rules={[{ required: true, message: 'Choose the category.' }]} className="md:col-span-2">
        <Select showSearch optionFilterProp="label" onChange={choose}
          options={options.categories.filter((c) => c.kind === 'Jewellery').map((c) => ({ value: c.id, label: `${c.code} · ${categoryPath(c)}` }))} />
      </Form.Item>
      <Form.Item name={[index, 'purityId']} label="Purity" rules={[{ required: true, message: 'Choose the purity.' }]}>
        <Select options={purities.map((p) => ({ value: p.id, label: `${p.code} (${p.purityPercent}%)` }))} />
      </Form.Item>
    </>
  );
}

/** One order line: category and purity, pieces, terms, description, estimates and stones. */
function LineRow(props: LineProps & { readonly onRemove: () => void }) {
  const { index } = props;
  return (
    <div className="grid grid-cols-2 gap-x-3 border-b border-line pb-2 md:grid-cols-6">
      <CategoryFields {...props} />
      <Form.Item name={[index, 'piecesOrdered']} label="Pieces" rules={[{ required: true, message: 'Enter the pieces.' }]}>
        <InputNumber min={1} precision={0} className="w-full" />
      </Form.Item>
      <Form.Item name={[index, 'wastagePercent']} label="Wastage %"><InputNumber min={0} max={30} step={0.1} precision={4} className="w-full" /></Form.Item>
      <Form.Item name={[index, 'makingPerGram']} label="Making ₹/g"><InputNumber min={0} step={1} precision={2} className="w-full" /></Form.Item>
      <Form.Item name={[index, 'description']} label="Description" rules={[{ required: true, message: 'Describe the piece.' }]} className="md:col-span-2">
        <Input maxLength={200} placeholder="e.g. Necklace, 22K, temple design" />
      </Form.Item>
      <Form.Item name={[index, 'estGrossWeight']} label="Est. gross"><InputNumber min={0} step={0.001} precision={3} addonAfter="g" className="w-full" /></Form.Item>
      <Form.Item name={[index, 'estNetWeight']} label="Est. net"><InputNumber min={0} step={0.001} precision={3} addonAfter="g" className="w-full" /></Form.Item>
      <Form.Item name={[index, 'stoneDetails']} label="Stones"><Input maxLength={300} /></Form.Item>
      <Form.Item label=" "><Button danger icon={<DeleteOutlined />} onClick={props.onRemove} aria-label="Remove line" /></Form.Item>
    </div>
  );
}

function OrderHeader({ form, options, current }: { readonly form: FormInstance<OrderForm>; readonly options: JobWorkFormOptions; readonly current: JobOrder | null }) {
  const unitId = Form.useWatch('unitId', form) as string | null | undefined;
  return (
    <div className="grid grid-cols-1 gap-x-4 md:grid-cols-3">
      <Form.Item name="unitId" label="Branch" rules={[{ required: true, message: 'Choose the branch.' }]}>
        <Select options={options.branches.map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))} />
      </Form.Item>
      <Form.Item name="partyId" label="Karigar" rules={[{ required: true, message: 'Choose the karigar.' }]}>
        <SupplierSelect unitId={unitId ?? null} current={current ? { id: current.partyId, name: current.partyName, code: current.partyCode } : null}
          search={jobWorkFormService.karigars} />
      </Form.Item>
      <Form.Item name="orderDate" label="Order date" rules={[{ required: true, message: 'Enter the order date.' }]}><DatePicker className="w-full" /></Form.Item>
      <Form.Item name="promisedDate" label="Promised by"><DatePicker className="w-full" /></Form.Item>
      <Form.Item name="note" label="Note" className="md:col-span-2"><Input maxLength={500} /></Form.Item>
    </div>
  );
}

interface EditorProps {
  readonly form: FormInstance<OrderForm>;
  readonly options: JobWorkFormOptions;
  readonly current: JobOrder | null;
  readonly onSaved: (o: JobOrder) => void;
  readonly onClose: () => void;
}

function OrderEditor({ form, options, current, onSaved, onClose }: EditorProps) {
  const persist = () => {
    const input = toInput(form.getFieldsValue(true) as OrderForm);
    return current ? jobOrderService.update(current, input) : jobOrderService.create(input);
  };
  const actions = useJobWorkActions(form, current, { persist, act: jobOrderService.act, finish: 'confirm', finished: 'Job order confirmed.', header: HEADER }, onSaved);
  return (
    <Form form={form} layout="vertical" className="flex flex-col gap-2">
      <OrderHeader form={form} options={options} current={current} />
      <Form.List name="lines">
        {(fields, { add, remove }) => (
          <div className="flex flex-col gap-2">
            {fields.map((f) => <LineRow key={f.key} form={form} options={options} index={f.name} onRemove={() => remove(f.name)} />)}
            <Button icon={<PlusOutlined />} onClick={() => add({ piecesOrdered: 1 })} className="self-start">Add line</Button>
          </div>
        )}
      </Form.List>
      <DraftFooter draftRef={current?.draftRef ?? null} busy={actions.busy} finishLabel="Confirm order" onClose={onClose} onCancel={() => void actions.cancel()}
        onSave={() => void actions.save()} onFinish={() => void actions.finish()} />
    </Form>
  );
}

const LINE_COLUMNS = [
  { key: 'lineNo', title: '#', width: 50, render: (_: unknown, l: JobOrderLine) => l.lineNo },
  { key: 'item', title: 'Item', render: (_: unknown, l: JobOrderLine) => <span>{l.description} <span className="text-ink-muted">{l.categoryCode} · {l.purityPercent}%</span></span> },
  { key: 'pieces', title: 'Received / ordered', width: 150, render: (_: unknown, l: JobOrderLine) => `${l.piecesReceived} / ${l.piecesOrdered}` },
  { key: 'est', title: 'Est. gross / net', width: 180, render: (_: unknown, l: JobOrderLine) => `${formatWeight(l.estGrossWeight)} / ${formatWeight(l.estNetWeight)}` },
  { key: 'wastage', title: 'Wastage', width: 100, render: (_: unknown, l: JobOrderLine) => `${l.wastagePercent}%` },
  { key: 'making', title: 'Making', width: 120, render: (_: unknown, l: JobOrderLine) => `${formatMoney(l.makingPerGram)}/g` },
  { key: 'stones', title: 'Stones', width: 160, render: (_: unknown, l: JobOrderLine) => l.stoneDetails ?? '—' },
];

const DOCUMENT_COLUMNS = [
  { key: 'type', title: 'Document', render: (_: unknown, d: JobOrderDocument) => `${d.documentType} ${d.number ?? d.draftRef}` },
  { key: 'date', title: 'Date', width: 120, render: (_: unknown, d: JobOrderDocument) => formatAccountingDate(d.date) },
  { key: 'fine', title: 'Fine', width: 120, render: (_: unknown, d: JobOrderDocument) => formatWeight(d.fineWeight) },
  { key: 'status', title: 'Status', width: 120, render: (_: unknown, d: JobOrderDocument) => <BillStatusTag status={d.status} /> },
  { key: 'stock', title: 'Stock', width: 120, render: (_: unknown, d: JobOrderDocument) => <BillStatusTag status={d.stockStatus} /> },
];

function OrderFacts({ value: o }: { readonly value: JobOrder }) {
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 2 }}>
      <Descriptions.Item label="Status"><BillStatusTag status={o.status} /></Descriptions.Item>
      <Descriptions.Item label="Karigar">{o.partyName} ({o.partyCode})</Descriptions.Item>
      <Descriptions.Item label="Order date">{formatAccountingDate(o.orderDate)}</Descriptions.Item>
      <Descriptions.Item label="Promised by">{o.promisedDate ? formatAccountingDate(o.promisedDate) : '—'}</Descriptions.Item>
      <Descriptions.Item label="Branch">{o.unitName ?? '—'}</Descriptions.Item>
      {o.confirmedAt && <Descriptions.Item label="Confirmed">{formatDateTime(o.confirmedAt)} · {userLabel(o.confirmedBy)}</Descriptions.Item>}
      {o.completedAt && <Descriptions.Item label="Completed">{formatDateTime(o.completedAt)} · {userLabel(o.completedBy)}</Descriptions.Item>}
      {o.note && <Descriptions.Item label="Note" span={2}>{o.note}</Descriptions.Item>}
    </Descriptions>
  );
}

interface ViewProps {
  readonly value: JobOrder;
  readonly onSaved: (o: JobOrder) => void;
  readonly onIssue: (id: string) => void;
  readonly onReceive: (id: string) => void;
}

/** Issue metal, Receive pieces, Complete order and Cancel order of an open order, as the user's permissions allow. */
function OrderActions({ value: o, onSaved, onIssue, onReceive }: ViewProps) {
  const { has } = usePermissions();
  const { go, busy } = useDocumentAct(jobOrderService.act, onSaved);
  if (o.status !== 'Open') return null;
  const canCreate = has(JobWorkPermissions.create);
  return (
    <Space wrap>
      {has(JobWorkPermissions.issue) && <Button onClick={() => onIssue(o.id)}>Issue metal</Button>}
      {has(JobWorkPermissions.receive) && <Button type="primary" onClick={() => onReceive(o.id)}>Receive pieces</Button>}
      {canCreate && (
        <Popconfirm title="Close the order with the pieces received so far?" onConfirm={() => void go(o, 'complete', 'Job order completed.')}>
          <Button loading={busy}>Complete order</Button>
        </Popconfirm>
      )}
      {canCreate && (
        <Popconfirm title="Cancel the order? Only an order without receipts can be cancelled." onConfirm={() => void go(o, 'cancel', 'Job order cancelled.')}>
          <Button danger loading={busy}>Cancel order</Button>
        </Popconfirm>
      )}
    </Space>
  );
}

function OrderView(props: ViewProps) {
  const o = props.value;
  return (
    <div className="flex flex-col gap-4">
      <OrderFacts value={o} />
      <OrderActions {...props} />
      <Table rowKey="id" size="small" pagination={false} dataSource={[...o.lines]} columns={LINE_COLUMNS} scroll={{ x: 900 }} />
      {o.documents.length > 0 && <Table rowKey="id" size="small" pagination={false} dataSource={[...o.documents]} columns={DOCUMENT_COLUMNS} scroll={{ x: 700 }} />}
    </div>
  );
}

interface JobOrderDrawerProps {
  readonly orderId: string | null;
  readonly onClose: () => void;
  readonly onChanged: () => void;
  readonly onOpen: (id: string) => void;
  readonly onIssue: (jobOrderId: string) => void;
  readonly onReceive: (jobOrderId: string) => void;
}

/** The order (none when new) and the drawer options; the form follows whichever loads. */
function useOrderDrawerData(orderId: string | null, form: FormInstance<OrderForm>) {
  const current = useAsyncData((signal) => (orderId ? jobOrderService.get(orderId, signal) : Promise.resolve(null)), [orderId]);
  const options = useAsyncData((signal) => jobWorkFormService.options(signal), []);
  const value = current.state.data ?? null;
  const loaded = options.state.data ?? null;
  useEffect(() => {
    if (loaded) form.setFieldsValue(value ? fromOrder(value) : newOrder(loaded));
  }, [form, value, loaded]);
  return { current, options, value, loaded };
}

/** A job order (KarigarJobWork.md §2.1): the editor while a draft the user may change, the read-only view with its documents otherwise. */
export function JobOrderDrawer({ orderId, onClose, onChanged, onOpen, onIssue, onReceive }: JobOrderDrawerProps) {
  const [form] = Form.useForm<OrderForm>();
  const { current, options, value, loaded } = useOrderDrawerData(orderId, form);
  const canCreate = usePermissions().has(JobWorkPermissions.create);
  const saved = (o: JobOrder) => { onChanged(); if (o.id !== orderId) onOpen(o.id); else void current.reload(); };
  const body = () => {
    if (current.state.phase === 'failed') return <LoadError error={current.state.error} onRetry={() => void current.reload()} />;
    if (value && (value.status !== 'Draft' || !canCreate)) return <OrderView value={value} onSaved={saved} onIssue={onIssue} onReceive={onReceive} />;
    if (options.state.phase === 'failed') return <LoadError error={options.state.error} onRetry={() => void options.reload()} />;
    if ((orderId && !value) || !loaded) return <Skeleton active />;
    return (
      <>
        {loaded.categories.every((c) => c.kind !== 'Jewellery') && <Alert type="warning" showIcon message="No jewellery category is set up in Inventory." />}
        <OrderEditor form={form} options={loaded} current={value} onSaved={saved} onClose={onClose} />
      </>
    );
  };
  const title = value ? `Job order ${value.number ?? value.draftRef}` : 'New job order';
  return <Drawer open title={title} onClose={onClose} size={useDrawerSize(1200)} destroyOnHidden>{body()}</Drawer>;
}
