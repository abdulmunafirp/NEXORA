import { ExperimentOutlined } from '@ant-design/icons';
import { Alert, Button, Form, Input, InputNumber, Select, Space, Table } from 'antd';
import { useState } from 'react';
import { useAction } from '@/shared/hooks/useAction';
import type { EventMappingForm } from '../../hooks/useEventMappingData';
import { ITEM_CATEGORY_DIMENSION, MappingLimits, type EventDefinition, type ResolutionResult, type ResolvedLine, type SimulateLine } from '../../models/eventModels';
import { eventService } from '../../services/eventService';
import { RESOLVED_LINE_COLUMNS } from './eventColumns';

interface SimulateValues {
  readonly amounts: Record<string, number | null>;
  readonly branchId: string | null;
  readonly partyCategory: string | null;
  readonly paymentMethod: string | null;
  readonly itemCategory: string | null;
}

/**
 * A sample payload (one amount per component, dimensions) and the lines it would post; nothing is written. For events with
 * the item-category dimension, a category given here is put on every amount (sent as category lines).
 */
export function SimulatePanel({ definition, form }: { readonly definition: EventDefinition; readonly form: EventMappingForm }) {
  const [antForm] = Form.useForm<SimulateValues>();
  const [result, setResult] = useState<ResolutionResult | null>(null);
  const { run, busy } = useAction();
  const hasItemCategory = definition.dimensions.includes(ITEM_CATEGORY_DIMENSION);
  const simulate = (v: SimulateValues) => {
    const components = Object.fromEntries(Object.entries(v.amounts ?? {}).filter(([, a]) => typeof a === 'number' && a !== 0)) as Record<string, number>;
    const category = hasItemCategory && v.itemCategory?.trim() ? v.itemCategory.trim() : null;
    const lines: SimulateLine[] = category ? Object.entries(components).map(([component, amount]) => ({ component, amount, itemCategory: category })) : [];
    void run(() => eventService.simulate({ eventCode: definition.code, components: category ? {} : components, lines, branchId: v.branchId ?? null,
      partyCategory: v.partyCategory || null, paymentMethod: v.paymentMethod || null }))
      .then((r) => r && setResult(r));
  };
  return (
    <div className="flex flex-col gap-3">
      <Form form={antForm} layout="vertical" onFinish={simulate}>
        <Space wrap align="end">
          {definition.components.map((c) => <Form.Item key={c.code} name={['amounts', c.code]} label={c.name}><InputNumber className="w-40" /></Form.Item>)}
          {form.branches.length > 0 && <Form.Item name="branchId" label="Branch"><Select allowClear className="w-48" options={form.branches.map((b) => ({ value: b.id, label: `${b.code} ${b.name}` }))} /></Form.Item>}
          <Form.Item name="partyCategory" label="Party category"><Input className="w-36" maxLength={MappingLimits.dimension} /></Form.Item>
          <Form.Item name="paymentMethod" label="Payment method"><Input className="w-36" maxLength={MappingLimits.dimension} /></Form.Item>
          {hasItemCategory && <Form.Item name="itemCategory" label="Item category"><Input className="w-36" maxLength={MappingLimits.dimension} /></Form.Item>}
          <Form.Item><Button icon={<ExperimentOutlined />} htmlType="submit" loading={busy}>Simulate</Button></Form.Item>
        </Space>
      </Form>
      {result && (result.problem ? <Alert type="warning" showIcon message={result.message ?? result.problem} /> : <Alert type="success" showIcon message="Balanced: these lines would be posted." />)}
      {result && <Table<ResolvedLine> rowKey={(l) => `${l.component}-${l.side}-${l.itemCategory ?? ''}`} size="small" pagination={false} columns={RESOLVED_LINE_COLUMNS} dataSource={[...result.lines]} scroll={{ x: 560 }} />}
    </div>
  );
}
