import { Button, Drawer, Form, Input, Select } from 'antd';
import { useEffect } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import { useDrawerSize } from '@/shared/layout/useViewport';
import {
  CREATABLE_LOCATION_TYPES, InventoryLimits, InventoryPermissions, type Location, type LocationType, type UnitOption, type Warehouse,
} from '../models/inventoryModels';
import { inventoryService } from '../services/inventoryService';
import { StatusButton } from './InventoryList';
import { KarigarSelect } from './KarigarSelect';

interface WarehouseForm {
  readonly unitId: string;
  readonly code: string;
  readonly name: string;
}

interface WarehouseDrawerProps {
  readonly warehouse: Warehouse | null;
  readonly units: readonly UnitOption[];
  readonly onClose: () => void;
  readonly onChanged: () => void;
}

const nameRules = [{ required: true, whitespace: true, message: 'Enter a name.' }];
const codeRules = [{ required: true, whitespace: true, message: 'Enter a code.' }];

/** A warehouse of the company or a branch; its TRANSIT location is created with it (InventoryMasters.md §1.5). */
export function WarehouseDrawer({ warehouse, units, onClose, onChanged }: WarehouseDrawerProps) {
  const [form] = Form.useForm<WarehouseForm>();
  const { run, busy } = useAction();
  const editable = usePermissions().has(InventoryPermissions.masterConfigure);
  useEffect(() => form.setFieldsValue(warehouse ?? {}), [form, warehouse]);
  const save = ({ unitId, code, name }: WarehouseForm) => {
    const work = () => (warehouse ? inventoryService.updateWarehouse(warehouse, code.trim(), name.trim()) : inventoryService.createWarehouse(unitId, code.trim(), name.trim()));
    void run(work, { success: 'Warehouse saved.', onError: (e) => applyFieldErrors(form, e) }).then((r) => r && onChanged());
  };
  const status = warehouse && editable ? <StatusButton<Warehouse> item={warehouse} consequence="Its locations are closed too." change={inventoryService.setWarehouseStatus} onChanged={onChanged} /> : null;
  const unitOptions = units.filter((u) => u.active || u.id === warehouse?.unitId).map((u) => ({ value: u.id, label: `${u.code} — ${u.name}` }));
  return (
    <Drawer open title={warehouse ? `${warehouse.code} ${warehouse.name}` : 'New warehouse'} onClose={onClose} size={useDrawerSize(560)} destroyOnHidden extra={status}>
      <Form form={form} layout="vertical" onFinish={save} disabled={!editable || busy}>
        <Form.Item name="unitId" label="Company / branch" rules={[{ required: true, message: 'Choose the branch.' }]}><Select options={unitOptions} disabled={warehouse !== null} /></Form.Item>
        <Form.Item name="code" label="Code" rules={codeRules}><Input maxLength={InventoryLimits.code} /></Form.Item>
        <Form.Item name="name" label="Name" rules={nameRules}><Input maxLength={InventoryLimits.name} /></Form.Item>
        {editable && <Button type="primary" htmlType="submit" loading={busy}>Save</Button>}
      </Form>
    </Drawer>
  );
}

interface LocationForm {
  readonly warehouseId: string;
  readonly type: LocationType;
  readonly code: string;
  readonly name: string;
  readonly partyId: string | null;
}

interface LocationDrawerProps {
  readonly location: Location | null;
  readonly warehouses: readonly Warehouse[];
  readonly onClose: () => void;
  readonly onChanged: () => void;
}

function saveLocation(location: Location | null, values: LocationForm) {
  const partyId = values.type === 'Karigar' ? values.partyId ?? null : null;
  if (location) return inventoryService.updateLocation(location, values.code.trim(), values.name.trim(), partyId);
  return inventoryService.createLocation({ warehouseId: values.warehouseId, code: values.code.trim(), name: values.name.trim(), type: values.type, partyId });
}

function LocationFields({ location, warehouses, type }: { readonly location: Location | null; readonly warehouses: readonly Warehouse[]; readonly type: LocationType | undefined }) {
  const warehouseOptions = warehouses.filter((w) => w.active || w.id === location?.warehouseId).map((w) => ({ value: w.id, label: `${w.code} — ${w.name}` }));
  return (
    <>
      <Form.Item name="warehouseId" label="Warehouse" rules={[{ required: true, message: 'Choose the warehouse.' }]}><Select options={warehouseOptions} disabled={location !== null} /></Form.Item>
      <Form.Item name="type" label="Type" rules={[{ required: true }]}><Select options={[...CREATABLE_LOCATION_TYPES]} disabled={location !== null} /></Form.Item>
      <Form.Item name="code" label="Code" rules={codeRules}><Input maxLength={InventoryLimits.code} disabled={location?.type === 'InTransit'} /></Form.Item>
      <Form.Item name="name" label="Name" rules={nameRules}><Input maxLength={InventoryLimits.name} /></Form.Item>
      {type === 'Karigar' && (
        <Form.Item name="partyId" label="Karigar" rules={[{ required: true, message: 'Choose the job-worker supplier.' }]} extra="Only active suppliers of type Job worker (karigar).">
          <KarigarSelect currentName={location?.partyName} />
        </Form.Item>
      )}
    </>
  );
}

/** A location in a warehouse; a Karigar location points to one job-worker party (InventoryMasters.md §1.5). */
export function LocationDrawer({ location, warehouses, onClose, onChanged }: LocationDrawerProps) {
  const [form] = Form.useForm<LocationForm>();
  const { run, busy } = useAction();
  const editable = usePermissions().has(InventoryPermissions.masterConfigure);
  const type = Form.useWatch<LocationType | undefined>('type', form);
  useEffect(() => form.setFieldsValue(location ?? { type: 'Showroom' }), [form, location]);
  const save = (values: LocationForm) => void run(() => saveLocation(location, values), { success: 'Location saved.', onError: (e) => applyFieldErrors(form, e) }).then((r) => r && onChanged());
  const status = location && editable ? <StatusButton<Location> item={location} consequence="Stock can no longer be moved to it." change={inventoryService.setLocationStatus} onChanged={onChanged} /> : null;
  return (
    <Drawer open title={location ? `${location.warehouseCode ?? ''} ${location.code}` : 'New location'} onClose={onClose} size={useDrawerSize(560)} destroyOnHidden extra={status}>
      <Form form={form} layout="vertical" onFinish={save} disabled={!editable || busy}>
        <LocationFields location={location} warehouses={warehouses} type={type} />
        {editable && <Button type="primary" htmlType="submit" loading={busy}>Save</Button>}
      </Form>
    </Drawer>
  );
}
