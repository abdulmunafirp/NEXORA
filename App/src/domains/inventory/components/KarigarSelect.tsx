import { Select } from 'antd';
import { useState } from 'react';
import { KARIGAR_SUPPLIER_TYPE } from '@/domains/masters/models/partyMasterModels';
import { partyMasterService } from '@/domains/masters/services/partyMasterService';
import { initialTableQuery } from '@/shared/components/data-table';
import { useAsyncData } from '@/shared/hooks/useAsyncData';

interface KarigarSelectProps {
  readonly value?: string | null;
  readonly onChange?: (value: string | null) => void;
  /** Name of the saved party, shown until the search list loads. */
  readonly currentName?: string | null | undefined;
}

/** Active job-worker suppliers (karigars) of the Party service, searched by name or code (InventoryMasters.md §1.5). */
export function KarigarSelect({ value, onChange, currentName }: KarigarSelectProps) {
  const [search, setSearch] = useState('');
  const { state } = useAsyncData((signal) => partyMasterService.search('Supplier',
    initialTableQuery({ pageSize: 20, search, filters: { supplierType: KARIGAR_SUPPLIER_TYPE, active: 'true' } }), signal), [search]);
  const options = (state.data?.items ?? []).map((p) => ({ value: p.id, label: `${p.code} — ${p.name}` }));
  const withCurrent = value && currentName && !options.some((o) => o.value === value) ? [{ value, label: currentName }, ...options] : options;
  const notFound = state.phase === 'failed' ? 'Suppliers cannot be listed (permission parties.supplier.view).' : 'No active karigar found';
  return (
    <Select showSearch allowClear filterOption={false} value={value ?? undefined} onChange={(v: string | undefined) => onChange?.(v ?? null)} onSearch={setSearch}
      options={withCurrent} loading={state.phase === 'loading'} notFoundContent={notFound} placeholder="Search karigars" />
  );
}
