import { DeleteOutlined, PlusOutlined } from '@ant-design/icons';
import { Alert, Button, Card, DatePicker, Descriptions, Form, InputNumber, Select, Space, Table, Tag } from 'antd';
import dayjs, { type Dayjs } from 'dayjs';
import { useState } from 'react';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { datePattern } from '@/shared/formatting/dateFormat';
import { useAction } from '@/shared/hooks/useAction';
import { formatAmount } from '../../models/amountFormat';
import { COUNTERPARTY_TYPES, formatRate, type HsnCode, type ResolvedTaxLine, type TaxCode, type TaxComponent, type TaxDirection, type TaxRegion, type TaxResolution, type TaxUnit } from '../../models/taxModels';
import { taxService } from '../../services/taxService';

interface TestLine {
  /** `code:{id}` or `hsn:{code}`. */
  readonly item?: string;
  readonly amount?: number;
}

interface TestValues {
  readonly sellerUnitId: string;
  readonly documentDate: Dayjs;
  readonly direction: TaxDirection;
  readonly counterpartyStateCode?: string;
  readonly counterpartyRegistrationType?: string;
  readonly lines: readonly TestLine[];
}

export interface TaxTestPanelProps {
  readonly units: readonly TaxUnit[];
  readonly regions: readonly TaxRegion[];
  readonly codes: readonly TaxCode[];
  readonly hsn: readonly HsnCode[];
}

function toRequest(values: TestValues) {
  const lines = values.lines.map((l, i) => {
    const [kind, value] = (l.item ?? '').split(':', 2);
    return { lineRef: String(i + 1), taxCodeId: kind === 'code' ? value ?? null : null, hsnCode: kind === 'hsn' ? value ?? null : null, taxableAmount: l.amount ?? 0 };
  });
  return {
    sellerUnitId: values.sellerUnitId, documentDate: values.documentDate.format('YYYY-MM-DD'), direction: values.direction,
    counterpartyStateCode: values.counterpartyStateCode ?? null, counterpartyRegistrationType: values.counterpartyRegistrationType ?? null, lines,
  };
}

function itemOptions(codes: readonly TaxCode[], hsn: readonly HsnCode[]) {
  return [
    { label: 'HSN / SAC codes', options: hsn.filter((h) => h.active).map((h) => ({ value: `hsn:${h.code}`, label: `${h.kind} ${h.code} — ${h.description}` })) },
    { label: 'Tax codes', options: codes.filter((c) => c.active).map((c) => ({ value: `code:${c.id}`, label: `${c.code} — ${c.name}` })) },
  ];
}

const componentText = (components: readonly TaxComponent[]) => components.map((c) => `${c.component} ${formatRate(c.ratePercent)} = ${formatAmount(c.amount)}`).join(' + ') || '—';

const LINE_COLUMNS = [
  { key: 'line', title: 'Line', width: 60, render: (_: unknown, l: ResolvedTaxLine) => l.lineRef },
  { key: 'code', title: 'Tax code', width: 140, render: (_: unknown, l: ResolvedTaxLine) => `${l.taxCode}${l.hsnCode ? ` (${l.hsnCode})` : ''}` },
  { key: 'taxable', title: 'Taxable', width: 130, align: 'right' as const, render: (_: unknown, l: ResolvedTaxLine) => formatAmount(l.taxableAmount) },
  { key: 'components', title: 'Tax', render: (_: unknown, l: ResolvedTaxLine) => componentText(l.components) },
  { key: 'tax', title: 'Tax amount', width: 130, align: 'right' as const, render: (_: unknown, l: ResolvedTaxLine) => formatAmount(l.taxAmount) },
];

function ResolutionResult({ result }: { readonly result: TaxResolution }) {
  const supply = result.interState ? <Tag color="blue">Inter-state — IGST</Tag> : <Tag color="green">Intra-state — CGST + SGST / UTGST</Tag>;
  return (
    <Card size="small" title="Result">
      {result.compositionSeller && <Alert className="mb-3" type="info" showIcon message="The seller is a composition dealer: no GST is charged on its sales." />}
      {result.exportTreatmentReview && <Alert className="mb-3" type="warning" showIcon message="Overseas buyer: check the export treatment (LUT or IGST paid) with the accountant." />}
      <Descriptions size="small" column={{ xs: 1, md: 2 }} items={[
        { key: 'reg', label: 'Seller registration', children: `${result.registration.gstin} · ${result.registration.stateCode} ${result.registration.stateName} · ${result.registration.registrationType}` },
        { key: 'supply', label: 'Supply', children: supply },
        { key: 'rounding', label: 'Rounding', children: result.roundingLevel === 'Line' ? 'Per line' : 'Per document' },
        { key: 'total', label: 'Taxable + tax = total', children: <b className="tabular-nums">{formatAmount(result.taxableAmount)} + {formatAmount(result.taxAmount)} = {formatAmount(result.totalAmount)}</b> },
      ]} />
      <Table<ResolvedTaxLine> className="mt-3" rowKey={(l) => l.lineRef} size="small" pagination={false} dataSource={[...result.lines]} columns={LINE_COLUMNS} scroll={{ x: 720 }} />
    </Card>
  );
}

function LineFields({ options }: { readonly options: ReturnType<typeof itemOptions> }) {
  return (
    <Form.List name="lines">
      {(fields, { add, remove }) => (
        <div className="flex flex-col gap-2">
          {fields.map((field) => (
            <Space key={field.key} align="start" wrap>
              <Form.Item name={[field.name, 'item']} rules={[{ required: true, message: 'Choose a code.' }]} className="mb-0!"><Select showSearch optionFilterProp="label" options={options} placeholder="HSN / SAC or tax code" className="w-80!" /></Form.Item>
              <Form.Item name={[field.name, 'amount']} rules={[{ required: true, message: 'Enter the amount.' }]} className="mb-0!"><InputNumber min={0} precision={2} placeholder="Taxable amount" className="w-44!" /></Form.Item>
              {fields.length > 1 && <Button icon={<DeleteOutlined />} aria-label="Remove line" onClick={() => remove(field.name)} />}
            </Space>
          ))}
          <div><Button icon={<PlusOutlined />} onClick={() => add({})}>Add line</Button></div>
        </div>
      )}
    </Form.List>
  );
}

function HeaderFields({ units, regions }: Pick<TaxTestPanelProps, 'units' | 'regions'>) {
  return (
    <div className="grid gap-x-4 md:grid-cols-2 xl:grid-cols-3">
      <Form.Item name="sellerUnitId" label="Seller (company / branch)" rules={[{ required: true }]}><Select showSearch optionFilterProp="label" options={units.map((u) => ({ value: u.id, label: `${u.code} ${u.name}` }))} /></Form.Item>
      <Form.Item name="documentDate" label="Document date" rules={[{ required: true }]}><DatePicker className="w-full" format={datePattern()} allowClear={false} /></Form.Item>
      <Form.Item name="direction" label="Direction" rules={[{ required: true }]}><Select options={[{ value: 'Outward', label: 'Sale (outward)' }, { value: 'Inward', label: 'Purchase (inward)' }]} /></Form.Item>
      <Form.Item name="counterpartyStateCode" label="Buyer / supplier state" extra="Leave empty for a walk-in customer (taxed in the seller's state).">
        <Select allowClear showSearch optionFilterProp="label" options={regions.filter((r) => r.active).map((r) => ({ value: r.code, label: `${r.code} ${r.name}` }))} />
      </Form.Item>
      <Form.Item name="counterpartyRegistrationType" label="Buyer / supplier registration"><Select allowClear options={[...COUNTERPARTY_TYPES]} /></Form.Item>
    </div>
  );
}

/** Runs the calculation documents use (resolve-preview) without saving anything (TaxConfiguration.md §1.5). */
export function TaxTestPanel({ units, regions, codes, hsn }: TaxTestPanelProps) {
  const [form] = Form.useForm<TestValues>();
  const [result, setResult] = useState<TaxResolution | null>(null);
  const { run, busy } = useAction();
  const initial = { sellerUnitId: units[0]?.id, documentDate: dayjs(), direction: 'Outward' as const, lines: [{}] };
  const calculate = (values: TestValues) => void run(() => taxService.preview(toRequest(values)), { onError: (e) => { setResult(null); return applyFieldErrors(form, e); } }).then((r) => r && setResult(r));
  return (
    <div className="flex flex-col gap-4">
      <Form form={form} layout="vertical" initialValues={initial} onFinish={calculate}>
        <HeaderFields units={units} regions={regions} />
        <LineFields options={itemOptions(codes, hsn)} />
        <Button className="mt-4" type="primary" htmlType="submit" loading={busy}>Calculate</Button>
      </Form>
      {result && <ResolutionResult result={result} />}
    </div>
  );
}
