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
  JobWorkPermissions, type JobWorkFormOptions, type MetalSettlement, type MetalSettlementInput, type SettlementLine, type SettlementPreview,
} from '../../models/jobWorkModels';
import { jobWorkFormService, karigarMetalService, metalSettlementService } from '../../services/jobWorkService';
import { BillStatusTag } from '../BillStatusTag';
import { SupplierSelect } from '../SupplierSelect';
import { isoDate, text, useServerPreview, type PreviewState } from './jobWorkForm';
import { DraftFooter, StockAndAccounts } from './JobWorkParts';

interface SettlementForm {
  readonly unitId?: string | null;
  readonly partyId?: string | null;
  readonly metalId?: string | null;
  readonly settlementDate?: Dayjs | null;
  readonly note?: string | null;
  readonly lines?: readonly { readonly lotId?: string | null; readonly grossWeight?: number | null }[];
}

/** Branch and karigar a settlement starts from (the payment modal passes what it has). */
export interface SettlementDefaults {
  readonly unitId: string | null;
  readonly partyId: string | null;
}

const HEADER = ['unitId', 'partyId', 'metalId', 'settlementDate', 'note'] as const;

const toInput = (f: SettlementForm): MetalSettlementInput => ({
  unitId: f.unitId ?? null, partyId: f.partyId ?? null, metalId: f.metalId ?? null, settlementDate: isoDate(f.settlementDate), note: text(f.note),
  lines: (f.lines ?? []).map((l) => ({ lotId: l.lotId ?? null, grossWeight: l.grossWeight ?? null })),
});

const fromSettlement = (s: MetalSettlement): SettlementForm => ({
  unitId: s.unitId, partyId: s.partyId, metalId: s.metalId, settlementDate: dayjs(s.settlementDate), note: s.note,
  lines: s.lines.map((l) => ({ lotId: l.lotId, grossWeight: l.grossWeight })),
});

const newSettlement = (options: JobWorkFormOptions, defaults: SettlementDefaults): SettlementForm => ({
  unitId: defaults.unitId ?? (options.branches.length === 1 ? options.branches[0]?.id ?? null : null), partyId: defaults.partyId,
  settlementDate: dayjs(options.today), lines: [{}],
});

/** The metals the karigar is owed in the branch (owed fine shown), from the balances. */
function OwedMetalSelect({ unitId, partyId, value, onChange }: { readonly unitId: string | null; readonly partyId: string | null; readonly value?: string | null; readonly onChange?: (v: string | null) => void }) {
  const balances = useAsyncData((signal) => (unitId ? karigarMetalService.balances(unitId, false, signal) : Promise.resolve([])), [unitId]);
  const owed = (balances.state.data ?? []).filter((b) => b.partyId === partyId && b.owedFine > 0);
  const options = owed.map((b) => ({ value: b.metalId, label: `${b.metalCode ?? ''} · owed ${formatWeight(b.owedFine)}` }));
  const empty = unitId && partyId ? 'The karigar is owed no metal in this branch.' : 'Choose the branch and karigar first.';
  return <Select value={value ?? undefined} onChange={(v) => onChange?.(v ?? null)} options={options} loading={balances.state.phase === 'loading'} notFoundContent={empty} />;
}

function SettlementHeader({ options, current, unitId, partyId }: { readonly options: JobWorkFormOptions; readonly current: MetalSettlement | null; readonly unitId: string | null; readonly partyId: string | null }) {
  return (
    <div className="grid grid-cols-1 gap-x-4 md:grid-cols-3">
      <Form.Item name="unitId" label="Branch" rules={[{ required: true, message: 'Choose the branch.' }]}>
        <Select options={options.branches.map((b) => ({ value: b.id, label: `${b.code} · ${b.name}` }))} />
      </Form.Item>
      <Form.Item name="partyId" label="Karigar" rules={[{ required: true, message: 'Choose the karigar.' }]}>
        <SupplierSelect unitId={unitId} current={current ? { id: current.partyId, name: current.partyName, code: current.partyCode } : null} search={jobWorkFormService.karigars} />
      </Form.Item>
      <Form.Item name="settlementDate" label="Date" rules={[{ required: true, message: 'Enter the date.' }]}>
        <DatePicker className="w-full" disabledDate={(d) => d.isAfter(dayjs(options.today), 'day')} allowClear={false} />
      </Form.Item>
      <Form.Item name="metalId" label="Owed metal" rules={[{ required: true, message: 'Choose the metal.' }]}><OwedMetalSelect unitId={unitId} partyId={partyId} /></Form.Item>
      <Form.Item name="note" label="Note" className="md:col-span-2"><Input maxLength={500} /></Form.Item>
    </div>
  );
}

/** A metal lot of the branch (not at a karigar, melting or in-transit location) and the gross weight given from it. */
function SettlementLines({ unitId, metalId }: { readonly unitId: string | null; readonly metalId: string | null }) {
  const lots = useAsyncData((signal) => (unitId && metalId ? metalSettlementService.lots(unitId, metalId, signal) : Promise.resolve([])), [unitId, metalId]);
  const options = (lots.state.data ?? []).map((l) => ({
    value: l.id, label: `${l.lotNo} · ${l.categoryCode} · ${l.purityPercent}% · open ${formatWeight(l.openGrossWeight)} (fine ${formatWeight(l.openFineWeight)})`,
  }));
  return (
    <Form.List name="lines">
      {(fields, { add, remove }) => (
        <div className="flex flex-col gap-2">
          {fields.map((f) => (
            <div key={f.key} className="grid grid-cols-2 gap-x-3 border-b border-line pb-2 md:grid-cols-6">
              <Form.Item name={[f.name, 'lotId']} label="Lot" rules={[{ required: true, message: 'Choose the lot.' }]} className="md:col-span-4">
                <Select showSearch optionFilterProp="label" options={options} loading={lots.state.phase === 'loading'} placeholder={unitId && metalId ? 'Choose a lot' : 'Choose the branch and metal first'} />
              </Form.Item>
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

/** Fine given, owed fine before → after and (with cost visibility) the payable relieved; cost and gain / loss come after posting. */
function Totals({ preview }: { readonly preview: PreviewState<SettlementPreview> }) {
  const p = preview.preview;
  const relieved = p && p.payableRelieved !== null ? ` · payable relieved ${formatMoney(p.payableRelieved)}` : '';
  return (
    <span className="flex items-center gap-2 text-base font-semibold tabular-nums">
      {p ? `Fine ${formatWeight(p.totalFineWeight)} · owed ${formatWeight(p.owedFineBefore)} → ${formatWeight(p.owedFineAfter)}${relieved}` : 'Fine —'}
      {preview.loading && <Spin size="small" />}
    </span>
  );
}

function useSettlementForm(form: FormInstance<SettlementForm>) {
  const values = Form.useWatch((v: SettlementForm) => v, { form, preserve: true });
  const input = values ? toInput(values) : null;
  const ready = input && input.unitId && input.partyId && input.metalId && input.lines.length > 0 && input.lines.every((l) => l.lotId && (l.grossWeight ?? 0) > 0) ? input : null;
  const preview = useServerPreview(ready, metalSettlementService.preview, 'Settlement');
  return { unitId: values?.unitId ?? null, partyId: values?.partyId ?? null, metalId: values?.metalId ?? null, preview };
}

interface EditorProps {
  readonly options: JobWorkFormOptions;
  readonly current: MetalSettlement | null;
  readonly defaults: SettlementDefaults;
  readonly onSaved: (s: MetalSettlement) => void;
  readonly onClose: () => void;
}

/** The settlement editor (also the payment modal's *Fine gold weight* side): save a draft or submit it for approval. */
export function SettlementEditor({ options, current, defaults, onSaved, onClose }: EditorProps) {
  const [form] = Form.useForm<SettlementForm>();
  useEffect(() => { form.setFieldsValue(current ? fromSettlement(current) : newSettlement(options, defaults)); }, [form, current, options, defaults]);
  const { unitId, partyId, metalId, preview } = useSettlementForm(form);
  const persist = () => {
    const input = toInput(form.getFieldsValue(true) as SettlementForm);
    return current ? metalSettlementService.update(current, input) : metalSettlementService.create(input);
  };
  const actions = useJobWorkActions(form, current,
    { persist, act: metalSettlementService.act, finish: 'post', finished: 'Settlement submitted for approval; it posts once approved.', header: HEADER }, onSaved);
  return (
    <Form form={form} layout="vertical" className="flex flex-col gap-2">
      {current?.rejectionReason && <Alert type="error" showIcon message={`Rejected: ${current.rejectionReason}`} />}
      <SettlementHeader options={options} current={current} unitId={unitId} partyId={partyId} />
      <SettlementLines unitId={unitId} metalId={metalId} />
      {preview.error && <Alert type="warning" showIcon message={preview.error} />}
      {preview.preview && !preview.preview.periodOpen && <Alert type="warning" showIcon message="The accounting period of this date is not open." />}
      <DraftFooter summary={<Totals preview={preview} />} draftRef={current?.draftRef ?? null} busy={actions.busy} finishLabel="Submit for approval"
        finishQuestion="Submit it for approval? Once approved, the metal leaves stock and the owed metal is settled."
        onClose={onClose} onCancel={() => void actions.cancel()} onSave={() => void actions.save()} onFinish={() => void actions.finish()} />
    </Form>
  );
}

const money = (value: number | null) => (value === null ? '—' : formatMoney(value));

function SettlementFacts({ value: s }: { readonly value: MetalSettlement }) {
  const gain = s.gainLoss === null ? '—' : `${formatMoney(Math.abs(s.gainLoss))} ${s.gainLoss >= 0 ? 'gain' : 'loss'}`;
  return (
    <Descriptions size="small" bordered column={{ xs: 1, md: 2 }}>
      <Descriptions.Item label="Status"><BillStatusTag status={s.status} /></Descriptions.Item>
      <Descriptions.Item label="Karigar">{s.partyName} ({s.partyCode})</Descriptions.Item>
      <Descriptions.Item label="Date">{formatAccountingDate(s.settlementDate)}</Descriptions.Item>
      <Descriptions.Item label="Fine settled">{formatWeight(s.totalFineWeight)}</Descriptions.Item>
      <Descriptions.Item label="Payable relieved">{money(s.payableRelieved)}</Descriptions.Item>
      <Descriptions.Item label="Inventory cost">{money(s.inventoryCost)}</Descriptions.Item>
      <Descriptions.Item label="Gain / loss">{gain}</Descriptions.Item>
      <Descriptions.Item label="Approved by">{s.approvedBy ?? '—'}</Descriptions.Item>
      <Descriptions.Item label="Branch">{s.unitName ?? '—'}</Descriptions.Item>
      {s.note && <Descriptions.Item label="Note" span={2}>{s.note}</Descriptions.Item>}
    </Descriptions>
  );
}

const lineColumns = (costVisible: boolean) => [
  { key: 'lineNo', title: '#', width: 50, render: (_: unknown, l: SettlementLine) => l.lineNo },
  { key: 'lot', title: 'Lot', width: 160, render: (_: unknown, l: SettlementLine) => l.lotNumber },
  { key: 'item', title: 'Category', render: (_: unknown, l: SettlementLine) => `${l.categoryCode} · ${l.purityPercent}%` },
  { key: 'gross', title: 'Gross', width: 120, render: (_: unknown, l: SettlementLine) => formatWeight(l.grossWeight) },
  { key: 'fine', title: 'Fine', width: 120, render: (_: unknown, l: SettlementLine) => formatWeight(l.fineWeight) },
  ...(costVisible ? [{ key: 'value', title: 'Stock value', width: 140, render: (_: unknown, l: SettlementLine) => formatMoney(l.stockValue) }] : []),
];

function SettlementView({ value: s, costVisible, onSaved }: { readonly value: MetalSettlement; readonly costVisible: boolean; readonly onSaved: (s: MetalSettlement) => void }) {
  const { go, busy } = useDocumentAct(metalSettlementService.act, onSaved);
  const canSettle = usePermissions().has(JobWorkPermissions.metalSettle);
  return (
    <div className="flex flex-col gap-4">
      {s.status === 'Submitted' && <Alert type="info" showIcon message="Waiting for approval; the settlement posts once it is approved." />}
      {s.rejectionReason && <Alert type="error" showIcon message={`Rejected: ${s.rejectionReason}`} />}
      {s.stockStatus === 'Failed' && <Alert type="error" showIcon message={`Inventory refused the settlement – ${s.stockMessage ?? ''}`} />}
      <SettlementFacts value={s} />
      {s.status === 'Posted' && <StockAndAccounts value={s} valueText={null} canRetry={canSettle} busy={busy} onRetry={() => void go(s, 'retry-stock', 'Sent to Inventory again.')} />}
      <Table rowKey="id" size="small" pagination={false} dataSource={[...s.lines]} columns={lineColumns(costVisible)} scroll={{ x: 800 }} />
    </div>
  );
}

interface DrawerProps {
  readonly settlementId: string | null;
  readonly onClose: () => void;
  readonly onChanged: () => void;
  readonly onOpen: (id: string) => void;
}

const NO_DEFAULTS: SettlementDefaults = { unitId: null, partyId: null };

/** A fine-gold settlement (KarigarJobWork.md §2.1): the editor while it is a draft the user may change, the read-only view otherwise. */
export function MetalSettlementDrawer({ settlementId, onClose, onChanged, onOpen }: DrawerProps) {
  const current = useAsyncData((signal) => (settlementId ? metalSettlementService.get(settlementId, signal) : Promise.resolve(null)), [settlementId]);
  const options = useAsyncData((signal) => jobWorkFormService.options(signal), []);
  const canSettle = usePermissions().has(JobWorkPermissions.metalSettle);
  const value = current.state.data ?? null;
  const loaded = options.state.data ?? null;
  const saved = (s: MetalSettlement) => { onChanged(); if (s.id !== settlementId) onOpen(s.id); else void current.reload(); };
  const body = () => {
    if (current.state.phase === 'failed') return <LoadError error={current.state.error} onRetry={() => void current.reload()} />;
    if (value && (value.status !== 'Draft' || !canSettle)) return <SettlementView value={value} costVisible={loaded?.costVisible ?? false} onSaved={saved} />;
    if (options.state.phase === 'failed') return <LoadError error={options.state.error} onRetry={() => void options.reload()} />;
    if ((settlementId && !value) || !loaded) return <Skeleton active />;
    return <SettlementEditor options={loaded} current={value} defaults={NO_DEFAULTS} onSaved={saved} onClose={onClose} />;
  };
  const title = value ? `Fine-gold settlement ${value.number ?? value.draftRef}` : 'New fine-gold settlement';
  return <Drawer open title={title} onClose={onClose} size={useDrawerSize(1100)} destroyOnHidden>{body()}</Drawer>;
}
