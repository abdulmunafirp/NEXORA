import { Select, Spin, Tag } from 'antd';
import { useState } from 'react';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { useDebouncedValue } from '../hooks/useDebouncedValue';
import { formatWeight, type SupplierOption } from '../models/purchasingModels';
import { billFormService } from '../services/purchasingService';

interface SupplierSelectProps {
  readonly value?: string | null;
  readonly onChange?: (value: string | null) => void;
  readonly unitId: string | null;
  /** The saved bill's supplier, shown before any search. */
  readonly current: { readonly id: string; readonly name: string; readonly code: string } | null;
  readonly disabled?: boolean;
  /** The supplier search to use (default: the bill drawer's; payments search under their own permission). */
  readonly search?: typeof billFormService.suppliers;
}

/** Name, code, type (karigars marked), state, whether the supplier charges GST and (payment modal) the metal a karigar is owed. */
function SupplierLabel({ supplier: s }: { readonly supplier: SupplierOption }) {
  return (
    <span className="flex flex-wrap items-center gap-1">
      <span>{s.name}</span><span className="text-ink-muted">{s.code}</span>
      {s.isKarigar ? <Tag color="purple">Karigar</Tag> : s.supplierType && <Tag>{s.supplierType}</Tag>}
      {s.stateCode && <Tag>State {s.stateCode}</Tag>}
      {!s.chargesGst && <Tag color="orange">No GST</Tag>}
      {s.metalBalances?.filter((b) => b.owedFine > 0).map((b) => <Tag key={b.metalId} color="gold">Owed {formatWeight(b.owedFine)} {b.metalCode ?? ''}</Tag>)}
    </span>
  );
}

/** Supplier / karigar search (Party lookup through Purchasing; every supplier type of the branch). */
export function SupplierSelect({ value, onChange, unitId, current, disabled, search: find = billFormService.suppliers }: SupplierSelectProps) {
  const [text, setText] = useState('');
  const search = useDebouncedValue(text, 300);
  const { state } = useAsyncData((signal) => find(search, unitId, signal), [find, search, unitId]);
  const found = state.data ?? [];
  const options = found.map((s) => ({ value: s.id, label: <SupplierLabel supplier={s} />, title: s.name }));
  if (current && !found.some((s) => s.id === current.id)) options.unshift({ value: current.id, label: <span>{current.name} <span className="text-ink-muted">{current.code}</span></span>, title: current.name });
  return (
    <Select showSearch value={value ?? undefined} onChange={(v) => onChange?.(v ?? null)} onSearch={setText} filterOption={false} options={options} disabled={disabled === true}
      placeholder="Search supplier or karigar" notFoundContent={state.phase === 'loading' ? <Spin size="small" /> : 'No suppliers found.'} style={{ width: 320 }} />
  );
}
