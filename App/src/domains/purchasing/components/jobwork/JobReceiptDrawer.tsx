import { DeleteOutlined, PlusOutlined } from '@ant-design/icons';
import { Alert, Button, DatePicker, Descriptions, Drawer, Form, Input, InputNumber, Select, Skeleton, Spin, Table } from 'antd';
import type { FormInstance } from 'antd';
import dayjs, { type Dayjs } from 'dayjs';
import { useEffect } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { useDocumentAct, useJobWorkActions } from '../../hooks/useJobWorkActions';
import { formatMoney, formatWeight } from '../../models/purchasingModels';
import {
  JobWorkPermissions, formatFine, type JobOrderLineOption, type JobReceipt, type JobReceiptInput, type ReceiptPiece, type ReceiptPreview,
} from '../../models/jobWorkModels';
import { jobOrderService, jobReceiptService, jobWorkFormService } from '../../services/jobWorkService';
import { BillStatusTag } from '../BillStatusTag';
import { isoDate, text, useServerPreview, type PreviewState } from './jobWorkForm';
import { DraftFooter, StockAndAccounts } from './JobWorkParts';

interface PieceForm {
  readonly jobOrderLineId?: string | null;
  readonly description?: string | null;
  readonly grossWeight?: number | null;
  readonly stoneWeight?: number | null;
  readonly stoneDetails?: string | null;
  readonly stoneValue?: number | null;
  readonly hallmarkCharge?: number | null;
  readonly huid?: string | null;
}

interface ReceiptForm {
  readonly jobOrderId?: string | null;
  readonly receiptDate?: Dayjs | null;
  readonly locationId?: string | null;
  readonly karigarRef?: string | null;
  readonly note?: string | null;
  readonly pieces?: readonly PieceForm[];
}

const HEADER = ['jobOrderId', 'receiptDate', 'locationId', 'karigarRef', 'note'] as const;

const toInput = (f: ReceiptForm): JobReceiptInput => ({
  jobOrderId: f.jobOrderId ?? null, receiptDate: isoDate(f.receiptDate), locationId: f.locationId ?? null, karigarRef: text(f.karigarRef), note: text(f.note),
  pieces: (f.pieces ?? []).map((p) => ({
    jobOrderLineId: p.jobOrderLineId ?? null, description: text(p.description), grossWeight: p.grossWeight ?? null, stoneWeight: p.stoneWeight ?? 0,
    stoneDetails: text(p.stoneDetails), stoneValue: p.stoneValue ?? 0, hallmarkCharge: p.hallmarkCharge ?? 0, huid: text(p.huid)?.toUpperCase() ?? null,
  })),
});

const fromReceipt = (r: JobReceipt): ReceiptForm => ({
  jobOrderId: r.jobOrderId, receiptDate: dayjs(r.receiptDate), locationId: r.locationId, karigarRef: r.karigarRef, note: r.note,
  pieces: r.pieces.map((p) => ({
    jobOrderLineId: p.jobOrderLineId, description: p.description, grossWeight: p.grossWeight, stoneWeight: p.stoneWeight, stoneDetails: p.stoneDetails,
    stoneValue: p.stoneValue, hallmarkCharge: p.hallmarkCharge, huid: p.huid,
  })),
});

type PieceProps = { readonly form: FormInstance<ReceiptForm>; readonly index: number; readonly lines: readonly JobOrderLineOption[] };

/** The order line of a piece (its open count and terms shown; its description and stones fill in) and the HUID it requires. */
function LineAndHuid({ form, index, lines }: PieceProps) {
  const lineId = Form.useWatch(['pieces', index, 'jobOrderLineId'], form) as string | null | undefined;
  const line = lines.find((l) => l.id === lineId);
  const choose = (id: string) => {
    const l = lines.find((x) => x.id === id);
    if (!l) return;
    form.setFieldValue(['pieces', index, 'description'], l.description);
    if (l.stoneDetails) form.setFieldValue(['pieces', index, 'stoneDetails'], l.stoneDetails);
  };
  return (
    <>
      <Form.Item name={[index, 'jobOrderLineId']} label="Order line" rules={[{ required: true, message: 'Choose the order line.' }]} className="md:col-span-2"
        extra={line && `${line.piecesOpen} of ${line.piecesOrdered} open · wastage ${line.wastagePercent}% · making ${formatMoney(line.makingPerGram)}/g`}>
        <Select onChange={choose} options={lines.map((l) => ({ value: l.id, label: `${l.lineNo}. ${l.description} (${l.categoryCode})`, disabled: l.piecesOpen <= 0 }))} />
      </Form.Item>
      <Form.Item name={[index, 'huid']} label="HUID" normalize={(v: string | undefined) => v?.toUpperCase()}
        rules={[{ required: line?.huidRequired === true, message: 'The category needs a HUID.' }, { pattern: /^[A-Za-z0-9]{6}$/, message: 'Six letters or digits.' }]}>
        <Input maxLength={6} />
      </Form.Item>
    </>
  );
}

/** One piece: order line, HUID, description, weights, stones and hallmarking. */
function PieceRow(props: PieceProps & { readonly onRemove: () => void }) {
  const { index } = props;
  return (
    <div className="grid grid-cols-2 gap-x-3 border-b border-line pb-2 md:grid-cols-6">
      <LineAndHuid {...props} />
      <Form.Item name={[index, 'description']} label="Description" rules={[{ required: true, message: 'Describe the piece.' }]} className="md:col-span-2">
        <Input maxLength={200} />
      </Form.Item>
      <Form.Item name={[index, 'grossWeight']} label="Gross" rules={[{ required: true, message: 'Enter the gross weight.' }]}>
        <InputNumber min={0.001} step={0.001} precision={3} addonAfter="g" className="w-full" />
      </Form.Item>
      <Form.Item name={[index, 'stoneWeight']} label="Stone weight"><InputNumber min={0} step={0.001} precision={3} addonAfter="g" className="w-full" /></Form.Item>
      <Form.Item name={[index, 'stoneDetails']} label="Stones" className="md:col-span-2"><Input maxLength={300} /></Form.Item>
      <Form.Item name={[index, 'stoneValue']} label="Stone value"><InputNumber min={0} step={1} precision={2} addonBefore="₹" className="w-full" /></Form.Item>
      <Form.Item name={[index, 'hallmarkCharge']} label="Hallmarking"><InputNumber min={0} step={1} precision={2} addonBefore="₹" className="w-full" /></Form.Item>
      <Form.Item label=" "><Button danger icon={<DeleteOutlined />} onClick={props.onRemove} aria-label="Remove piece" /></Form.Item>
    </div>
  );
}

function Totals({ preview }: { readonly preview: PreviewState<ReceiptPreview> }) {
  const p = preview.preview;
  if (!p) return <span className="flex items-center gap-2 font-semibold">Consumption —{preview.loading && <Spin size="small" />}</span>;
  return (
    <div className="flex flex-col gap-1 tabular-nums">
      <span className="flex items-center gap-2 font-semibold">
        Consumed {formatWeight(p.consumedWeight)} (fine {formatWeight(p.netFineWeight)} + allowance {formatWeight(p.allowanceWeight)}){preview.loading && <Spin size="small" />}
      </span>
      <span>Karigar balance {formatFine(p.balanceBefore)} → {formatFine(p.balanceAfter)}</span>
      {p.owedWeight > 0 && <span>Owed to karigar {formatWeight(p.owedWeight)} at {formatMoney(p.boardRate)}/g ({p.basisPurityPercent}%) = <b>{formatMoney(p.owedValue)}</b></span>}
      <span>Making {formatMoney(p.makingAmount)} · stones {formatMoney(p.stoneAmount)} · hallmarking {formatMoney(p.hallmarkAmount)}</span>
    </div>
  );
}

/** Open orders, the chosen order's lines, its branch's receiving locations and the server preview once every piece has a line and weight. */
function useReceiptForm(form: FormInstance<ReceiptForm>, current: JobReceipt | null) {
  const values = Form.useWatch((v: ReceiptForm) => v, { form, preserve: true });
  const jobOrderId = values?.jobOrderId ?? null;
  const orders = useAsyncData((signal) => jobOrderService.open('', signal), []);
  const unitId = (orders.state.data?.items ?? []).find((o) => o.id === jobOrderId)?.unitId ?? current?.unitId ?? null;
  const lines = useAsyncData((signal) => (jobOrderId ? jobWorkFormService.orderLines(jobOrderId, signal) : Promise.resolve([])), [jobOrderId]);
  const locations = useAsyncData((signal) => (unitId ? jobWorkFormService.locations(unitId, signal) : Promise.resolve([])), [unitId]);
  const input = values ? toInput(values) : null;
  const ready = input && input.jobOrderId && input.pieces.length > 0 && input.pieces.every((p) => p.jobOrderLineId && (p.grossWeight ?? 0) > 0) ? input : null;
  const preview = useServerPreview(ready, jobReceiptService.preview, 'Job receipt');
  const orderOptions = (orders.state.data?.items ?? []).map((o) => ({ value: o.id, label: `${o.number ?? o.draftRef} · ${o.partyName} (${o.piecesReceived}/${o.piecesOrdered})` }));
  if (current && !orderOptions.some((o) => o.value === current.jobOrderId)) orderOptions.unshift({ value: current.jobOrderId, label: current.jobOrderNumber });
  return { jobOrderId, orders, orderOptions, lines: lines.state.data ?? [], locations, preview };
}

type FormData = ReturnType<typeof useReceiptForm>;

function ReceiptHeader({ data, current }: { readonly data: FormData; readonly current: JobReceipt | null }) {
  return (
    <div className="grid grid-cols-1 gap-x-4 md:grid-cols-3">
      <Form.Item name="jobOrderId" label="Job order" rules={[{ required: true, message: 'Choose the job order.' }]}>
        <Select showSearch optionFilterProp="label" options={data.orderOptions} loading={data.orders.state.phase === 'loading'} disabled={current !== null} />
      </Form.Item>
      <Form.Item name="receiptDate" label="Receipt date" rules={[{ required: true, message: 'Enter the date.' }]}><DatePicker className="w-full" /></Form.Item>
      <Form.Item name="locationId" label="Into location" rules={[{ required: true, message: 'Choose the location.' }]}>
        <Select loading={data.locations.state.phase === 'loading'} options={(data.locations.state.data ?? []).map((l) => ({ value: l.id, label: `${l.code} · ${l.name}` }))} />
      </Form.Item>
      <Form.Item name="karigarRef" label="Karigar's reference"><Input maxLength={40} /></Form.Item>
      <Form.Item name="note" label="Note" className="md:col-span-2"><Input maxLength={500} /></Form.Item>
    </div>
  );
}

interface EditorProps {
  readonly form: FormInstance<ReceiptForm>;
  readonly current: JobReceipt | null;
  readonly onSaved: (r: JobReceipt) => void;
  readonly onClose: () => void;
}

function ReceiptEditor({ form, current, onSaved, onClose }: EditorProps) {
  const data = useReceiptForm(form, current);
  const persist = () => {
    const input = toInput(form.getFieldsValue(true) as ReceiptForm);
    return current ? jobReceiptService.update(current, input) : jobReceiptService.create(input);
  };
  const actions = useJobWorkActions(form, current,
    { persist, act: jobReceiptService.act, finish: 'post', finished: 'Receipt posted; Inventory tags the pieces.', header: HEADER }, onSaved);
  return (
    <Form form={form} layout="vertical" className="flex flex-col gap-2">
      <ReceiptHeader data={data} current={current} />
      <Form.List name="pieces">
        {(fields, { add, remove }) => (
          <div className="flex flex-col gap-2">
            {fields.map((f) => <PieceRow key={f.key} form={form} index={f.name} lines={data.lines} onRemove={() => remove(f.name)} />)}
            <Button icon={<PlusOutlined />} onClick={() => add({ stoneWeight: 0 })} className="self-start" disabled={!data.jobOrderId}>Add piece</Button>
          </div>
        )}
      </Form.List>
      {data.preview.error && <Alert type="warning" showIcon message={data.preview.error} />}
      {data.preview.preview && !data.preview.preview.periodOpen && <Alert type="warning" showIcon message="The accounting period of this date is not open." />}
      <DraftFooter summary={<Totals preview={data.preview} />} draftRef={current?.draftRef ?? null} busy={actions.busy} finishLabel="Post receipt"
        finishQuestion="Post the receipt? A posted receipt cannot be cancelled." onClose={onClose} onCancel={() => void actions.cancel()}
        onSave={() => void actions.save()} onFinish={() => void actions.finish()} />
    </Form>
  );
}

function ReceiptFacts({ value: r }: { readonly value: JobReceipt }) {
  const owed = r.owedWeight > 0 ? `${formatWeight(r.owedWeight)} at ${formatMoney(r.boardRate)}/g (${r.basisPurityPercent}%) = ${formatMoney(r.owedValue)}` : '—';
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 2 }}>
      <Descriptions.Item label="Status"><BillStatusTag status={r.status} /></Descriptions.Item>
      <Descriptions.Item label="Karigar">{r.partyName} ({r.partyCode})</Descriptions.Item>
      <Descriptions.Item label="Job order">{r.jobOrderNumber}</Descriptions.Item>
      <Descriptions.Item label="Receipt date">{formatAccountingDate(r.receiptDate)}</Descriptions.Item>
      <Descriptions.Item label="Consumed">{formatWeight(r.consumedWeight)} (fine {formatWeight(r.netFineWeight)} + allowance {formatWeight(r.allowanceWeight)})</Descriptions.Item>
      <Descriptions.Item label="From karigar's metal">{formatWeight(r.fromBalanceWeight)}</Descriptions.Item>
      <Descriptions.Item label="Owed to karigar">{owed}</Descriptions.Item>
      <Descriptions.Item label="Charges">Making {formatMoney(r.makingAmount)} · stones {formatMoney(r.stoneAmount)} · hallmarking {formatMoney(r.hallmarkAmount)}</Descriptions.Item>
      {r.karigarRef && <Descriptions.Item label="Karigar's reference">{r.karigarRef}</Descriptions.Item>}
      <Descriptions.Item label="Branch">{r.unitName ?? '—'}</Descriptions.Item>
    </Descriptions>
  );
}

const pieceColumns = (costVisible: boolean) => [
  { key: 'lineNo', title: '#', width: 50, render: (_: unknown, p: ReceiptPiece) => p.lineNo },
  { key: 'item', title: 'Piece', render: (_: unknown, p: ReceiptPiece) => <span>{p.description} <span className="text-ink-muted">{p.categoryCode} · {p.purityPercent}%</span></span> },
  { key: 'tag', title: 'Tag / HUID', width: 160, render: (_: unknown, p: ReceiptPiece) => [p.tagNo, p.huid].filter(Boolean).join(' · ') || '—' },
  { key: 'weights', title: 'Gross / net', width: 170, render: (_: unknown, p: ReceiptPiece) => `${formatWeight(p.grossWeight)} / ${formatWeight(p.netWeight)}` },
  { key: 'consumed', title: 'Fine + allowance', width: 180, render: (_: unknown, p: ReceiptPiece) => `${formatWeight(p.fineWeight)} + ${formatWeight(p.allowanceWeight)}` },
  { key: 'making', title: 'Making', width: 120, render: (_: unknown, p: ReceiptPiece) => formatMoney(p.makingAmount) },
  { key: 'owed', title: 'Owed value', width: 120, render: (_: unknown, p: ReceiptPiece) => (p.owedValue > 0 ? formatMoney(p.owedValue) : '—') },
  ...(costVisible ? [{ key: 'cost', title: 'Cost', width: 130, render: (_: unknown, p: ReceiptPiece) => formatMoney(p.costValue) }] : []),
];

function ReceiptView({ value: r, costVisible, onSaved }: { readonly value: JobReceipt; readonly costVisible: boolean; readonly onSaved: (r: JobReceipt) => void }) {
  const { go, busy } = useDocumentAct(jobReceiptService.act, onSaved);
  const canReceive = usePermissions().has(JobWorkPermissions.receive);
  const valueText = costVisible && r.consumedValue !== null ? `metal consumed ${formatMoney(r.consumedValue)}` : null;
  return (
    <div className="flex flex-col gap-4">
      {r.stockStatus === 'Failed' && <Alert type="error" showIcon message={`Inventory refused the receipt – ${r.stockMessage ?? ''}`} />}
      <ReceiptFacts value={r} />
      <StockAndAccounts value={r} valueText={valueText} canRetry={canReceive} busy={busy} onRetry={() => void go(r, 'retry-stock', 'Sent to Inventory again.')} />
      <Table rowKey="id" size="small" pagination={false} dataSource={[...r.pieces]} columns={pieceColumns(costVisible)} scroll={{ x: 1100 }} />
    </div>
  );
}

interface JobReceiptDrawerProps {
  readonly receiptId: string | null;
  /** Pre-filled job order of a new receipt started from the order. */
  readonly jobOrderId: string | null;
  readonly onClose: () => void;
  readonly onChanged: () => void;
  readonly onOpen: (id: string) => void;
}

/** The receipt (none when new) and the drawer options; the form follows whichever loads. */
function useReceiptDrawerData(receiptId: string | null, jobOrderId: string | null, form: FormInstance<ReceiptForm>) {
  const current = useAsyncData((signal) => (receiptId ? jobReceiptService.get(receiptId, signal) : Promise.resolve(null)), [receiptId]);
  const options = useAsyncData((signal) => jobWorkFormService.options(signal), []);
  const value = current.state.data ?? null;
  const loaded = options.state.data ?? null;
  useEffect(() => {
    if (loaded) form.setFieldsValue(value ? fromReceipt(value) : { jobOrderId, receiptDate: dayjs(loaded.today), pieces: [{ stoneWeight: 0 }] });
  }, [form, value, loaded, jobOrderId]);
  return { current, options, value, loaded };
}

/** A job-work receipt (KarigarJobWork.md §2.3). */
export function JobReceiptDrawer({ receiptId, jobOrderId, onClose, onChanged, onOpen }: JobReceiptDrawerProps) {
  const [form] = Form.useForm<ReceiptForm>();
  const { current, options, value, loaded } = useReceiptDrawerData(receiptId, jobOrderId, form);
  const canReceive = usePermissions().has(JobWorkPermissions.receive);
  const saved = (r: JobReceipt) => { onChanged(); if (r.id !== receiptId) onOpen(r.id); else void current.reload(); };
  const body = () => {
    if (current.state.phase === 'failed') return <LoadError error={current.state.error} onRetry={() => void current.reload()} />;
    if (value && (value.status !== 'Draft' || !canReceive)) return <ReceiptView value={value} costVisible={loaded?.costVisible ?? false} onSaved={saved} />;
    if (options.state.phase === 'failed') return <LoadError error={options.state.error} onRetry={() => void options.reload()} />;
    if ((receiptId && !value) || !loaded) return <Skeleton active />;
    return <ReceiptEditor form={form} current={value} onSaved={saved} onClose={onClose} />;
  };
  const title = value ? `Job receipt ${value.number ?? value.draftRef}` : 'Receive pieces';
  return <Drawer open title={title} onClose={onClose} size={useDrawerSize(1300)} destroyOnHidden>{body()}</Drawer>;
}
