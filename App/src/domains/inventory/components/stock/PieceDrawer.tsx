import { PrinterOutlined } from '@ant-design/icons';
import { Alert, Button, DatePicker, Descriptions, Drawer, Form, Input, Skeleton, Table } from 'antd';
import type { Dayjs } from 'dayjs';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { formatAccountingDate, formatDateTime } from '@/shared/formatting/dateFormat';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { StockPermissions, formatMoney, formatWeight, type StockMovement, type StockPiece, type StockPieceDetail } from '../../models/stockModels';
import { stockService } from '../../services/stockService';
import { StatusTag } from './StatusTag';
import { MOVEMENT_COLUMNS } from './stockColumns';
import { printTagLabels } from './tagLabels';

interface PieceDrawerProps {
  readonly pieceId: string;
  readonly onClose: () => void;
  readonly onChanged: () => void;
}

function Facts({ piece, canSeeCost }: { readonly piece: StockPiece; readonly canSeeCost: boolean }) {
  return (
    <Descriptions size="small" column={2} bordered>
      <Descriptions.Item label="Description" span={2}>{piece.description}</Descriptions.Item>
      <Descriptions.Item label="Category">{piece.categoryCode}{piece.designCode ? ` · ${piece.designCode}` : ''}</Descriptions.Item>
      <Descriptions.Item label="Karat">{piece.purityCode} ({piece.purityPercent}%)</Descriptions.Item>
      <Descriptions.Item label="Gross / stone">{formatWeight(piece.grossWeight)} / {formatWeight(piece.stoneWeight)}</Descriptions.Item>
      <Descriptions.Item label="Net / fine">{formatWeight(piece.netWeight)} / {formatWeight(piece.fineWeight)}</Descriptions.Item>
      <Descriptions.Item label="Location">{piece.locationName}</Descriptions.Item>
      <Descriptions.Item label="Status"><StatusTag status={piece.status} /></Descriptions.Item>
      {piece.stoneDetails && <Descriptions.Item label="Stones" span={2}>{piece.stoneDetails}</Descriptions.Item>}
      {canSeeCost && <Descriptions.Item label="Cost" span={2}>{formatMoney(piece.costTotal)} (metal {formatMoney(piece.costMetal)}, making {formatMoney(piece.costMaking)}, stones {formatMoney(piece.costStone)}, hallmark {formatMoney(piece.costHallmark)})</Descriptions.Item>}
    </Descriptions>
  );
}

interface HuidForm {
  readonly huid: string;
  readonly hallmarkedOn: Dayjs | null;
}

/** HUID set or corrected later (inventory.tag.create); locked once the piece is sold or melted (server rule). */
function HuidEditor({ piece, onSaved }: { readonly piece: StockPiece; readonly onSaved: () => void }) {
  const [form] = Form.useForm<HuidForm>();
  const { run, busy } = useAction();
  const save = (values: HuidForm) => void run(() => stockService.setHuid(piece, values.huid.trim() || null, values.hallmarkedOn?.format('YYYY-MM-DD') ?? null),
    { success: 'HUID saved.', onError: (e) => applyFieldErrors(form, e) }).then((r) => r && onSaved());
  return (
    <Form form={form} layout="inline" onFinish={save} initialValues={{ huid: piece.huid ?? '' }} disabled={busy}>
      <Form.Item name="huid" label="HUID" rules={[{ pattern: /^[A-Za-z0-9]{6}$/, message: '6 letters or digits.' }]}><Input maxLength={6} style={{ width: 110, textTransform: 'uppercase' }} /></Form.Item>
      <Form.Item name="hallmarkedOn" label="Hallmarked on"><DatePicker /></Form.Item>
      <Button htmlType="submit" loading={busy}>Save HUID</Button>
    </Form>
  );
}

function PieceBody({ detail, reload }: { readonly detail: StockPieceDetail; readonly reload: () => void }) {
  const { has } = usePermissions();
  const { piece, history, reservation } = detail;
  return (
    <div className="flex flex-col gap-4">
      <Facts piece={piece} canSeeCost={has(StockPermissions.costView)} />
      {reservation && <Alert type="warning" showIcon message={`Reserved by ${reservation.ownerType} since ${formatDateTime(reservation.reservedAt)}${reservation.expiresAt ? `, until ${formatDateTime(reservation.expiresAt)}` : ''}.`} />}
      {piece.huidRequired && !piece.huid && <Alert type="info" showIcon message="This category needs a HUID before the piece is sold." />}
      {piece.hallmarkedOn && <span>Hallmarked on {formatAccountingDate(piece.hallmarkedOn)}</span>}
      {has(StockPermissions.tagCreate) && <HuidEditor piece={piece} onSaved={reload} />}
      <Table rowKey="id" size="small" pagination={false} dataSource={[...history]} scroll={{ x: 600 }}
        columns={MOVEMENT_COLUMNS.map((c) => ({ key: c.key, title: c.title, ...(c.width ? { width: c.width } : {}), render: (_: unknown, m: StockMovement) => c.render?.(m) ?? String(c.value(m) ?? '') }))} />
    </div>
  );
}

/** A piece: facts, HUID, reservation and its movements (StockManagement.md §1.2); also opened from a scanned tag. */
export function PieceDrawer({ pieceId, onClose, onChanged }: PieceDrawerProps) {
  const { state, reload } = useAsyncData((signal) => stockService.piece(pieceId, signal), [pieceId]);
  const { run, busy } = useAction();
  const canPrint = usePermissions().has(StockPermissions.tagPrint);
  const changed = () => { void reload(); onChanged(); };
  const print = () => void run(async () => printTagLabels(await stockService.labels([pieceId])));
  const extra = canPrint && <Button icon={<PrinterOutlined />} loading={busy} onClick={print}>Print label</Button>;
  const body = () => {
    if (state.phase === 'failed' && !state.data) return <LoadError error={state.error} onRetry={() => void reload()} />;
    return state.data ? <PieceBody detail={state.data} reload={changed} /> : <Skeleton active />;
  };
  return (
    <Drawer open title={state.data ? `Piece ${state.data.piece.tagNo}` : 'Piece'} onClose={onClose} size={useDrawerSize(760)} destroyOnHidden extra={extra}>
      {body()}
    </Drawer>
  );
}
