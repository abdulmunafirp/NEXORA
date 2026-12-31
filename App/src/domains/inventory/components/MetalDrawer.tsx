import { PlusOutlined } from '@ant-design/icons';
import { Button, Drawer, Form, Input, Table } from 'antd';
import { useEffect, useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { InventoryLimits, InventoryPermissions, type Metal, type Purity } from '../models/inventoryModels';
import { inventoryService } from '../services/inventoryService';
import { PURITY_COLUMNS } from './inventoryColumns';
import { PurityModal } from './PurityModal';
import { StatusButton } from './InventoryList';

interface MetalDrawerProps {
  /** The metal to open, or null for a new one. */
  readonly metal: Metal | null;
  readonly onClose: () => void;
  /** Called after any change; the page reloads the list. */
  readonly onChanged: () => void;
}

interface MetalForm {
  readonly code: string;
  readonly name: string;
}

function MetalFields({ metal, editable, onSaved }: { readonly metal: Metal | null; readonly editable: boolean; readonly onSaved: () => void }) {
  const [form] = Form.useForm<MetalForm>();
  const { run, busy } = useAction();
  useEffect(() => form.setFieldsValue(metal ?? {}), [form, metal]);
  const save = ({ code, name }: MetalForm) => {
    const work = () => (metal ? inventoryService.updateMetal(metal, code.trim(), name.trim()) : inventoryService.createMetal(code.trim(), name.trim()));
    void run(work, { success: 'Metal saved.', onError: (e) => applyFieldErrors(form, e) }).then((r) => r && onSaved());
  };
  return (
    <Form form={form} layout="vertical" onFinish={save} disabled={!editable || busy}>
      <Form.Item name="code" label="Code" rules={[{ required: true, whitespace: true, message: 'Enter a code, e.g. XAU.' }]}><Input maxLength={InventoryLimits.code} /></Form.Item>
      <Form.Item name="name" label="Name" rules={[{ required: true, whitespace: true, message: 'Enter a name.' }]}><Input maxLength={InventoryLimits.name} /></Form.Item>
      {editable && <Button type="primary" htmlType="submit" loading={busy}>Save</Button>}
    </Form>
  );
}

function PurityList({ metal, editable, onChanged }: { readonly metal: Metal; readonly editable: boolean; readonly onChanged: () => void }) {
  const [open, setOpen] = useState<Purity | null | undefined>(undefined);
  const columns = PURITY_COLUMNS.map((c) => ({ key: c.key, title: c.title, render: (_: unknown, p: Purity) => c.render?.(p) ?? String(c.value(p)) }));
  const status = { key: 'action', title: '', render: (_: unknown, p: Purity) => editable && !p.isRateBasis
    ? <StatusButton<Purity> item={p} consequence="New rates and documents can no longer use it." change={inventoryService.setPurityStatus} onChanged={onChanged} /> : null };
  const saved = () => { setOpen(undefined); onChanged(); };
  return (
    <>
      <Table<Purity> rowKey="id" size="small" pagination={false} dataSource={[...metal.purities]} columns={[...columns, status]} scroll={{ x: 640 }}
        onRow={(p) => ({ onClick: () => editable && setOpen(p) })} locale={{ emptyText: 'No purities yet: add the basis purity first.' }} />
      {editable && <Button className="mt-3" icon={<PlusOutlined />} onClick={() => setOpen(null)}>New purity</Button>}
      {open !== undefined && <PurityModal metal={metal} purity={open} onClose={() => setOpen(undefined)} onSaved={saved} />}
    </>
  );
}

/** A metal with its purities (InventoryMasters.md §1.2). */
export function MetalDrawer({ metal, onClose, onChanged }: MetalDrawerProps) {
  const size = useDrawerSize(760);
  const editable = usePermissions().has(InventoryPermissions.masterConfigure);
  const status = metal && editable
    ? <StatusButton<Metal> item={metal} consequence="It needs no active purity or category." change={inventoryService.setMetalStatus} onChanged={onChanged} /> : null;
  return (
    <Drawer open title={metal ? `${metal.code} ${metal.name}` : 'New metal'} onClose={onClose} size={size} destroyOnHidden extra={status}>
      <MetalFields metal={metal} editable={editable} onSaved={onChanged} />
      {metal && <h3 className="mt-6 mb-2 font-semibold">Purities</h3>}
      {metal && <PurityList metal={metal} editable={editable} onChanged={onChanged} />}
    </Drawer>
  );
}
