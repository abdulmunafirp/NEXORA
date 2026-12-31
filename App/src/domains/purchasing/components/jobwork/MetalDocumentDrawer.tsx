import { DeleteOutlined, PlusOutlined } from '@ant-design/icons';
import { Alert, Button, DatePicker, Descriptions, Drawer, Form, Input, InputNumber, Select, Skeleton, Spin, Table } from 'antd';
import type { FormInstance } from 'antd';
import dayjs, { type Dayjs } from 'dayjs';
import { useEffect, useMemo } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { categoryPath } from '@/shared/formatting/categoryLabel';
import { useDocumentAct, useJobWorkActions } from '../../hooks/useJobWorkActions';
import { formatMoney, formatWeight } from '../../models/purchasingModels';
import {
  JobWorkPermissions, KIND_LABELS, formatFine, type JobOrder, type JobWorkFormOptions, type MetalDocument, type MetalDocumentInput, type MetalDocumentKind,
  type MetalLine, type MetalPreview,
} from '../../models/jobWorkModels';
import { jobOrderService, jobWorkFormService, metalDocumentService } from '../../services/jobWorkService';
import { BillStatusTag } from '../BillStatusTag';
import { SupplierSelect } from '../SupplierSelect';
import { isoDate, text, useServerPreview, type PreviewState } from './jobWorkForm';
import { DraftFooter, StockAndAccounts } from './JobWorkParts';

interface LineForm {
  readonly lotId?: string | null;
  readonly categoryId?: string | null;
  readonly purityId?: string | null;
  readonly purityPercent?: number | null;
  readonly grossWeight?: number | null;
  readonly locationId?: string | null;
}

interface MetalForm {
  readonly metalId?: string | null;
  readonly unitId?: string | null;
  readonly partyId?: string | null;
  readonly documentDate?: Dayjs | null;
  readonly jobOrderId?: string | null;
  readonly note?: string | null;
  readonly lines?: readonly LineForm[];
}

const HEADER = ['unitId', 'partyId', 'documentDate', 'jobOrderId', 'note'] as const;

/** The form as the API input: an issue sends lots, a return sends category, purity, assay and location. */
const toInput = (kind: MetalDocumentKind, f: MetalForm): MetalDocumentInput => {
  const issue = kind === 'Issue';
  return {
    kind, unitId: f.unitId ?? null, partyId: f.partyId ?? null, documentDate: isoDate(f.documentDate), jobOrderId: f.jobOrderId ?? null, note: text(f.note),
    lines: (f.lines ?? []).map((l) => ({
      lotId: issue ? l.lotId ?? null : null, categoryId: issue ? null : l.categoryId ?? null, purityId: issue ? null : l.purityId ?? null,
      purityPercent: issue ? null : l.purityPercent ?? null, grossWeight: l.grossWeight ?? null, locationId: issue ? null : l.locationId ?? null,
    })),
  };
};

const fromDocument = (d: MetalDocument): MetalForm => ({
  metalId: d.metalId, unitId: d.unitId, partyId: d.partyId, documentDate: dayjs(d.documentDate), jobOrderId: d.jobOrderId, note: d.note,
  lines: d.lines.map((l) => ({ lotId: l.lotId, categoryId: l.categoryId, purityId: l.purityId, purityPercent: l.purityPercent, grossWeight: l.grossWeight, locationId: l.locationId })),
});

/** A new document: from the job order it was started from, else the only branch and today. */
const newDocument = (options: JobWorkFormOptions, order: JobOrder | null): MetalForm => ({
  unitId: order?.unitId ?? (options.branches.length === 1 ? options.branches[0]?.id ?? null : null), partyId: order?.partyId ?? null,
  metalId: order?.lines[0]?.metalId ?? null, jobOrderId: order?.id ?? null, documentDate: dayjs(options.today), lines: [{}],
});

/** Metals that have purities, from the purity list (code once each). */
function metalsOf(options: JobWorkFormOptions) {
  const seen = new Map<string, string>();
  options.purities.forEach((p) => { if (!seen.has(p.metalId)) seen.set(p.metalId, p.metalCode); });
  return [...seen.entries()].map(([value, label]) => ({ value, label }));
}

type Scope = { readonly unitId: string | null; readonly metalId: string | null };

/** Issue: a metal lot of the branch (not at a karigar, melting or in-transit location). */
function IssueLine({ index, unitId, metalId }: Scope & { readonly index: number }) {
  const lots = useAsyncData((signal) => (unitId && metalId ? jobWorkFormService.lots(unitId, metalId, signal) : Promise.resolve([])), [unitId, metalId]);
  const options = (lots.state.data ?? []).map((l) => ({
    value: l.id, label: `${l.lotNo} · ${l.categoryCode} · ${l.purityPercent}% · open ${formatWeight(l.openGrossWeight)} (fine ${formatWeight(l.openFineWeight)})`,
  }));
  return (
    <Form.Item name={[index, 'lotId']} label="Lot" rules={[{ required: true, message: 'Choose the lot.' }]} className="md:col-span-4">
      <Select showSearch optionFilterProp="label" options={options} loading={lots.state.phase === 'loading'}
        placeholder={unitId && metalId ? 'Choose a lot' : 'Choose the branch and metal first'} />
    </Form.Item>
  );
}

/** Return: what came back (category and purity of the metal, assayed purity if different) and where it goes. */
function ReturnLine({ index, options, unitId, metalId }: Scope & { readonly index: number; readonly options: JobWorkFormOptions }) {
  const locations = useAsyncData((signal) => (unitId ? jobWorkFormService.locations(unitId, signal) : Promise.resolve([])), [unitId]);
  const categories = options.categories.filter((c) => c.kind === 'Metal' && (!metalId || c.metalId === metalId));
  const purities = options.purities.filter((p) => !metalId || p.metalId === metalId);
  return (
    <>
      <Form.Item name={[index, 'categoryId']} label="Category" rules={[{ required: true, message: 'Choose the category.' }]}>
        <Select options={categories.map((c) => ({ value: c.id, label: `${c.code} · ${categoryPath(c)}` }))} />
      </Form.Item>
      <Form.Item name={[index, 'purityId']} label="Purity" rules={[{ required: true, message: 'Choose the purity.' }]}>
        <Select options={purities.map((p) => ({ value: p.id, label: `${p.code} (${p.purityPercent}%)` }))} />
      </Form.Item>
      <Form.Item name={[index, 'purityPercent']} label="Assayed %"><InputNumber min={0.01} max={100} step={0.01} precision={4} placeholder="as purity" className="w-full" /></Form.Item>
      <Form.Item name={[index, 'locationId']} label="Into location" rules={[{ required: true, message: 'Choose the location.' }]}>
        <Select loading={locations.state.phase === 'loading'} options={(locations.state.data ?? []).map((l) => ({ value: l.id, label: `${l.code} · ${l.name}` }))} />
      </Form.Item>
    </>
  );
}

function MetalLines({ kind, options, unitId, metalId }: Scope & { readonly kind: MetalDocumentKind; readonly options: JobWorkFormOptions }) {
  return (
    <Form.List name="lines">
      {(fields, { add, remove }) => (
        <div className="flex flex-col gap-2">
          {fields.map((f) => (
            <div key={f.key} className="grid grid-cols-2 gap-x-3 border-b border-line pb-2 md:grid-cols-6">
              {kind === 'Issue' ? <IssueLine index={f.name} unitId={unitId} metalId={metalId} /> : <ReturnLine index={f.name} options={options} unitId={unitId} metalId={metalId} />}
              <Form.Item name={[f.name, 'grossWeight']} label="Gross" rules={[{ required: true, message: 'Enter the weight.' }]}>
                <InputNumber min={0.001} step={0.001} precision={3} addonAfter="g" className="w-full" />
              </Form.Item>
              <Form.Item label=" "><Button danger icon={<DeleteOutlined />} onClick={() => remove(f.name)} aria-label="Remove line" /></Form.Item>
            </div>
          ))}
          <Button icon={<PlusOutlined />} onClick={() => add({})} className="self-start">Add line</Button>
        </div>
      )}
    </Form.List>
  );
}

function OpenOrderSelect({ value, onChange, current }: { readonly value?: string | null; readonly onChange?: (v: string | null) => void; readonly current: string | null }) {
  const orders = useAsyncData((signal) => jobOrderService.open('', signal), []);
  const options = (orders.state.data?.items ?? []).map((o) => ({ value: o.id, label: `${o.number ?? o.draftRef} · ${o.partyName}` }));
  if (value && current && !options.some((o) => o.value === value)) options.unshift({ value, label: current });
  return <Select allowClear showSearch optionFilterProp="label" value={value ?? undefined} onChange={(v) => onChange?.(v ?? null)} options={options} placeholder="optional" />;
}

function MetalHeader({ options, current, unitId }: { readonly options: JobWorkFormOptions; readonly current: MetalDocument | null; readonly unitId: string | null }) {
  const metals = useMemo(() => metalsOf(options), [options]);
  return (
    <div className="grid grid-cols-1 gap-x-4 md:grid-cols-3">
      <Form.Item name="unitId" label="Branch" rules={[{ required: true, message: 'Choose the branch.' }]}>
        <Select options={options.branches.map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))} />
      </Form.Item>
      <Form.Item name="partyId" label="Karigar" rules={[{ required: true, message: 'Choose the karigar.' }]}>
        <SupplierSelect unitId={unitId} current={current ? { id: current.partyId, name: current.partyName, code: current.partyCode } : null} search={jobWorkFormService.karigars} />
      </Form.Item>
      <Form.Item name="documentDate" label="Date" rules={[{ required: true, message: 'Enter the date.' }]}><DatePicker className="w-full" /></Form.Item>
      <Form.Item name="metalId" label="Metal" rules={[{ required: true, message: 'Choose the metal.' }]}><Select options={metals} /></Form.Item>
      <Form.Item name="jobOrderId" label="Job order"><OpenOrderSelect current={current?.jobOrderNumber ?? null} /></Form.Item>
      <Form.Item name="note" label="Note"><Input maxLength={500} /></Form.Item>
    </div>
  );
}

function Totals({ preview }: { readonly preview: PreviewState<MetalPreview> }) {
  const p = preview.preview;
  return (
    <span className="flex items-center gap-2 text-base font-semibold tabular-nums">
      {p ? `Fine ${formatWeight(p.totalFineWeight)} · karigar balance ${formatFine(p.balanceBefore)} → ${formatFine(p.balanceAfter)}` : 'Fine —'}
      {preview.loading && <Spin size="small" />}
    </span>
  );
}

/** The form values and the server preview once branch, karigar and every line weight are entered. */
function useMetalForm(form: FormInstance<MetalForm>, kind: MetalDocumentKind) {
  const values = Form.useWatch((v: MetalForm) => v, { form, preserve: true });
  const input = values ? toInput(kind, values) : null;
  const ready = input && input.unitId && input.partyId && input.lines.length > 0 && input.lines.every((l) => (l.grossWeight ?? 0) > 0) ? input : null;
  const preview = useServerPreview(ready, metalDocumentService.preview, 'Metal document');
  return { unitId: values?.unitId ?? null, metalId: values?.metalId ?? null, preview };
}

interface EditorProps {
  readonly form: FormInstance<MetalForm>;
  readonly kind: MetalDocumentKind;
  readonly options: JobWorkFormOptions;
  readonly current: MetalDocument | null;
  readonly onSaved: (d: MetalDocument) => void;
  readonly onClose: () => void;
}

function MetalEditor({ form, kind, options, current, onSaved, onClose }: EditorProps) {
  const { unitId, metalId, preview } = useMetalForm(form, kind);
  const persist = () => {
    const input = toInput(kind, form.getFieldsValue(true) as MetalForm);
    return current ? metalDocumentService.update(current, input) : metalDocumentService.create(input);
  };
  const actions = useJobWorkActions(form, current,
    { persist, act: metalDocumentService.act, finish: 'post', finished: `${KIND_LABELS[kind]} posted; Inventory moves the metal.`, header: HEADER }, onSaved);
  return (
    <Form form={form} layout="vertical" className="flex flex-col gap-2">
      <MetalHeader options={options} current={current} unitId={unitId} />
      <MetalLines kind={kind} options={options} unitId={unitId} metalId={metalId} />
      {preview.error && <Alert type="warning" showIcon message={preview.error} />}
      {preview.preview && !preview.preview.periodOpen && <Alert type="warning" showIcon message="The accounting period of this date is not open." />}
      <DraftFooter summary={<Totals preview={preview} />} draftRef={current?.draftRef ?? null} busy={actions.busy}
        finishLabel={kind === 'Issue' ? 'Post issue' : 'Post return'} finishQuestion="Post it? A posted document cannot be cancelled."
        onClose={onClose} onCancel={() => void actions.cancel()} onSave={() => void actions.save()} onFinish={() => void actions.finish()} />
    </Form>
  );
}

function MetalFacts({ value: d }: { readonly value: MetalDocument }) {
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 2 }}>
      <Descriptions.Item label="Status"><BillStatusTag status={d.status} /></Descriptions.Item>
      <Descriptions.Item label="Karigar">{d.partyName} ({d.partyCode})</Descriptions.Item>
      <Descriptions.Item label="Date">{formatAccountingDate(d.documentDate)}</Descriptions.Item>
      <Descriptions.Item label="Job order">{d.jobOrderNumber ?? '—'}</Descriptions.Item>
      <Descriptions.Item label="Fine">{formatWeight(d.totalFineWeight)}</Descriptions.Item>
      <Descriptions.Item label="Branch">{d.unitName ?? '—'}</Descriptions.Item>
      {d.note && <Descriptions.Item label="Note" span={2}>{d.note}</Descriptions.Item>}
    </Descriptions>
  );
}

const lineColumns = (costVisible: boolean) => [
  { key: 'lineNo', title: '#', width: 50, render: (_: unknown, l: MetalLine) => l.lineNo },
  { key: 'lot', title: 'Lot', width: 160, render: (_: unknown, l: MetalLine) => l.lotNumber ?? '—' },
  { key: 'item', title: 'Category', render: (_: unknown, l: MetalLine) => `${l.categoryCode} · ${l.purityPercent}%` },
  { key: 'gross', title: 'Gross', width: 120, render: (_: unknown, l: MetalLine) => formatWeight(l.grossWeight) },
  { key: 'fine', title: 'Fine', width: 120, render: (_: unknown, l: MetalLine) => formatWeight(l.fineWeight) },
  ...(costVisible ? [{ key: 'value', title: 'Stock value', width: 140, render: (_: unknown, l: MetalLine) => formatMoney(l.stockValue) }] : []),
];

function MetalView({ value: d, costVisible, onSaved }: { readonly value: MetalDocument; readonly costVisible: boolean; readonly onSaved: (d: MetalDocument) => void }) {
  const { go, busy } = useDocumentAct(metalDocumentService.act, onSaved);
  const canIssue = usePermissions().has(JobWorkPermissions.issue);
  const valueText = costVisible && d.stockValue !== null ? `value ${formatMoney(d.stockValue)}` : null;
  return (
    <div className="flex flex-col gap-4">
      {d.stockStatus === 'Failed' && <Alert type="error" showIcon message={`Inventory refused the ${d.kind === 'Issue' ? 'issue' : 'return'} – ${d.stockMessage ?? ''}`} />}
      <MetalFacts value={d} />
      <StockAndAccounts value={d} valueText={valueText} canRetry={canIssue} busy={busy} onRetry={() => void go(d, 'retry-stock', 'Sent to Inventory again.')} />
      <Table rowKey="id" size="small" pagination={false} dataSource={[...d.lines]} columns={lineColumns(costVisible)} scroll={{ x: 800 }} />
    </div>
  );
}

interface MetalDocumentDrawerProps {
  readonly documentId: string | null;
  readonly kind: MetalDocumentKind;
  /** Pre-filled job order of a new issue started from the order. */
  readonly jobOrderId: string | null;
  readonly onClose: () => void;
  readonly onChanged: () => void;
  readonly onOpen: (id: string, kind: MetalDocumentKind) => void;
}

/** The document (none when new), the job order it was started from and the drawer options; the form follows whichever loads. */
function useMetalDrawerData(documentId: string | null, jobOrderId: string | null, form: FormInstance<MetalForm>) {
  const current = useAsyncData((signal) => (documentId ? metalDocumentService.get(documentId, signal) : Promise.resolve(null)), [documentId]);
  const order = useAsyncData((signal) => (jobOrderId ? jobOrderService.get(jobOrderId, signal) : Promise.resolve(null)), [jobOrderId]);
  const options = useAsyncData((signal) => jobWorkFormService.options(signal), []);
  const value = current.state.data ?? null;
  const loaded = options.state.data ?? null;
  const fromOrder = order.state.data ?? null;
  useEffect(() => {
    if (loaded) form.setFieldsValue(value ? fromDocument(value) : newDocument(loaded, fromOrder));
  }, [form, value, loaded, fromOrder]);
  return { current, options, value, loaded, orderLoading: jobOrderId !== null && order.state.phase === 'loading' };
}

/** A karigar metal issue or return (KarigarJobWork.md §2.2). */
export function MetalDocumentDrawer({ documentId, kind, jobOrderId, onClose, onChanged, onOpen }: MetalDocumentDrawerProps) {
  const [form] = Form.useForm<MetalForm>();
  const { current, options, value, loaded, orderLoading } = useMetalDrawerData(documentId, jobOrderId, form);
  const canIssue = usePermissions().has(JobWorkPermissions.issue);
  const saved = (d: MetalDocument) => { onChanged(); if (d.id !== documentId) onOpen(d.id, d.kind); else void current.reload(); };
  const body = () => {
    if (current.state.phase === 'failed') return <LoadError error={current.state.error} onRetry={() => void current.reload()} />;
    if (value && (value.status !== 'Draft' || !canIssue)) return <MetalView value={value} costVisible={loaded?.costVisible ?? false} onSaved={saved} />;
    if (options.state.phase === 'failed') return <LoadError error={options.state.error} onRetry={() => void options.reload()} />;
    if ((documentId && !value) || !loaded || orderLoading) return <Skeleton active />;
    return <MetalEditor form={form} kind={value?.kind ?? kind} options={loaded} current={value} onSaved={saved} onClose={onClose} />;
  };
  const title = value ? `${KIND_LABELS[value.kind]} ${value.number ?? value.draftRef}` : `New ${KIND_LABELS[kind].toLowerCase()}`;
  return <Drawer open title={title} onClose={onClose} size={useDrawerSize(1200)} destroyOnHidden>{body()}</Drawer>;
}
