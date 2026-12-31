import { SearchOutlined } from '@ant-design/icons';
import { Alert, Button, Form, Input, Space } from 'antd';
import type { FormInstance } from 'antd';
import { useState } from 'react';
import { useAction } from '@/shared/hooks/useAction';
import { formatWeight, type SalesFormOptions, type SalesPiece } from '../models/salesModels';
import { salesFormService } from '../services/salesService';
import type { ItemForm, OrderForm } from './orderForm';

interface ReservationProps {
  readonly form: FormInstance<OrderForm>;
  readonly options: SalesFormOptions;
  readonly index: number;
}

/** The piece fills the item: its category's making and wastage, its karat and weights (the server takes them from the piece again). */
function fillFromPiece(form: FormInstance<OrderForm>, options: SalesFormOptions, index: number, piece: SalesPiece) {
  const category = options.categories.find((c) => c.id === piece.categoryId);
  const current = (form.getFieldValue(['lines', index]) as ItemForm | undefined) ?? {};
  form.setFieldValue(['lines', index], {
    ...current, tagNo: piece.tagNo, description: piece.description ?? category?.name ?? piece.tagNo, categoryId: piece.categoryId,
    purityId: piece.purityId ?? category?.purityId ?? null, estGrossWeight: piece.grossWeight, estNetWeight: piece.netWeight, pieces: 1,
    makingValue: category?.makingValue ?? null, wastagePercent: category?.wastagePercent ?? null,
  });
}

/** What was found for the tag: the piece, or why it cannot be reserved. */
function PieceFacts({ piece }: { readonly piece: SalesPiece }) {
  const facts = `${piece.description ?? piece.categoryCode ?? ''} · ${piece.purityCode ?? '—'} · gross ${formatWeight(piece.grossWeight)} / net ${formatWeight(piece.netWeight)}`;
  if (piece.available) return <Alert type="success" showIcon message={`${piece.tagNo}: ${facts}`} />;
  return <Alert type="warning" showIcon message={`${piece.tagNo} cannot be reserved (${piece.status}).`} description={facts} />;
}

/** Stock reservation item (SalesOrders.md §2.2): the tag of a piece of the branch, reserved for the customer at confirmation. */
export function ReservationItem({ form, options, index }: ReservationProps) {
  const unitId = Form.useWatch('unitId', form) as string | null | undefined;
  const tag = Form.useWatch(['lines', index, 'tagNo'], form) as string | null | undefined;
  const [piece, setPiece] = useState<SalesPiece | null>(null);
  const { run, busy } = useAction();
  const find = async () => {
    if (!unitId || !tag?.trim()) return;
    const found = await run(() => salesFormService.piece(unitId, tag.trim()));
    setPiece(found ?? null);
    if (found?.available) fillFromPiece(form, options, index, found);
  };
  return (
    <div className="flex flex-col gap-2 md:col-span-4">
      <Form.Item label="Tag no." required extra={unitId ? 'A piece in stock at the branch.' : 'Choose the branch first.'} className="mb-0">
        <Space.Compact className="w-full md:w-96">
          <Form.Item name={[index, 'tagNo']} noStyle rules={[{ required: true, message: 'Enter the tag of the piece.' }]}>
            <Input maxLength={40} placeholder="Scan or type the tag" onPressEnter={(e) => { e.preventDefault(); void find(); }} />
          </Form.Item>
          <Button icon={<SearchOutlined />} loading={busy} disabled={!unitId} onClick={() => void find()}>Find</Button>
        </Space.Compact>
      </Form.Item>
      {piece && <PieceFacts piece={piece} />}
    </div>
  );
}
