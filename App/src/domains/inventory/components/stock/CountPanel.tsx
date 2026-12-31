import { Alert, Button, Form, Input, InputNumber, Popconfirm, Select, Tag } from 'antd';
import { useState } from 'react';
import { useAction } from '@/shared/hooks/useAction';
import type { CountCloseResult, CountScanResult, StockDocument, StockLot } from '../../models/stockModels';
import { stockDocumentService } from '../../services/stockService';

interface CountPanelProps {
  readonly count: StockDocument;
  readonly lots: readonly StockLot[];
  readonly onChanged: () => void;
}

const RESULT_COLORS = { Found: 'green', Misplaced: 'orange', Unknown: 'red' } as const;

/** Scanner field: each tag is answered Found, Misplaced or Unknown; scanning twice changes nothing. */
function ScanField({ count, onScanned }: { readonly count: StockDocument; readonly onScanned: () => void }) {
  const [tag, setTag] = useState('');
  const [results, setResults] = useState<CountScanResult[]>([]);
  const { run, busy } = useAction();
  const scan = (value: string) => {
    if (!value.trim()) return;
    void run(() => stockDocumentService.scan(count, value)).then((r) => { if (r) { setResults((p) => [r, ...p].slice(0, 20)); setTag(''); onScanned(); } });
  };
  return (
    <div className="flex flex-col gap-2">
      <Input.Search autoFocus placeholder="Scan a tag" value={tag} onChange={(e) => setTag(e.target.value)} onSearch={scan} loading={busy} enterButton="Scan" style={{ maxWidth: 360 }} />
      <div className="flex flex-wrap gap-1">{results.map((r, i) => <Tag key={`${r.tagNo}-${i}`} color={RESULT_COLORS[r.result]}>{r.tagNo}: {r.result}</Tag>)}</div>
    </div>
  );
}

/** Weighed lot of the counted location (counted gross weight). */
function LotCountField({ count, lots, onCounted }: { readonly count: StockDocument; readonly lots: readonly StockLot[]; readonly onCounted: () => void }) {
  const [form] = Form.useForm<{ lotId: string; weight: number }>();
  const { run, busy } = useAction();
  const here = lots.filter((l) => l.locationId === count.sourceLocationId).map((l) => ({ value: l.id, label: `${l.lotNo} · ${l.categoryCode} ${l.purityCode}` }));
  const save = (v: { lotId: string; weight: number }) => void run(() => stockDocumentService.countLot(count, v.lotId, v.weight), { success: 'Lot counted.' }).then((r) => r && onCounted());
  return (
    <Form form={form} layout="inline" onFinish={save} disabled={busy}>
      <Form.Item name="lotId" rules={[{ required: true, message: 'Choose the lot.' }]}><Select placeholder="Lot" options={here} style={{ width: 260 }} /></Form.Item>
      <Form.Item name="weight" rules={[{ required: true, message: 'Weigh it.' }]}><InputNumber min={0} step={0.001} precision={3} addonAfter="g" /></Form.Item>
      <Button htmlType="submit" loading={busy}>Record weight</Button>
    </Form>
  );
}

function CloseOutcome({ result }: { readonly result: CountCloseResult }) {
  const lines = [`Missing: ${result.missing.length ? result.missing.join(', ') : 'none'}`, `Misplaced: ${result.misplaced.length ? result.misplaced.join(', ') : 'none'}`, `Lot variances: ${result.lotVariances}`];
  return <Alert type={result.adjustmentId ? 'warning' : 'success'} showIcon message={result.adjustmentId ? 'Variances found: a draft adjustment was created (Adjustments).' : 'The count matches the stock.'} description={lines.join(' · ')} />;
}

/** An open count: scan pieces, weigh lots, close (StockManagement.md §1.11). */
export function CountPanel({ count, lots, onChanged }: CountPanelProps) {
  const { run, busy } = useAction();
  const [closed, setClosed] = useState<CountCloseResult | null>(null);
  const close = () => void run(() => stockDocumentService.closeCount(count), { success: 'Count closed.' }).then((r) => { if (r) { setClosed(r); onChanged(); } });
  if (closed) return <CloseOutcome result={closed} />;
  return (
    <div className="flex flex-col gap-4">
      <ScanField count={count} onScanned={onChanged} />
      <LotCountField count={count} lots={lots} onCounted={onChanged} />
      <Popconfirm title="Close the count? Pieces not scanned are reported missing." onConfirm={close}><Button type="primary" loading={busy} className="self-start">Close count</Button></Popconfirm>
    </div>
  );
}
