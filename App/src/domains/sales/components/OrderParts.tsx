import { Select, Spin, Tag } from 'antd';
import { useEffect, useState } from 'react';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { STATUS_COLORS, STATUS_LABELS, type SalesOrderStatus, type SalesPartyOption } from '../models/salesModels';

/** An order status as a coloured tag. */
export function OrderStatusTag({ status }: { readonly status: SalesOrderStatus }) {
  return <Tag color={STATUS_COLORS[status]}>{STATUS_LABELS[status]}</Tag>;
}

/** The value once it has not changed for `delayMs` (search as you type without a request per keystroke). */
function useDebounced<T>(value: T, delayMs: number): T {
  const [settled, setSettled] = useState(value);
  useEffect(() => {
    const timer = window.setTimeout(() => setSettled(value), delayMs);
    return () => window.clearTimeout(timer);
  }, [value, delayMs]);
  return settled;
}

interface PartySelectProps {
  readonly value?: string | null;
  readonly onChange?: (value: string | null) => void;
  readonly unitId: string | null;
  /** The saved order's party, shown before any search. */
  readonly current: { readonly id: string; readonly name: string; readonly code: string } | null;
  readonly search: (text: string, unitId: string | null, signal?: AbortSignal) => Promise<SalesPartyOption[]>;
  readonly placeholder: string;
  readonly allowClear?: boolean;
}

/** Customer or karigar search (Party lookup through Sales; only parties the branch may use). */
export function PartySelect({ value, onChange, unitId, current, search: find, placeholder, allowClear }: PartySelectProps) {
  const [text, setText] = useState('');
  const search = useDebounced(text, 300);
  const { state } = useAsyncData((signal) => find(search, unitId, signal), [find, search, unitId]);
  const found = state.data ?? [];
  const options = found.map((p) => ({ value: p.id, label: <span>{p.name} <span className="text-ink-muted">{p.code}</span></span>, title: p.name }));
  if (current && !found.some((p) => p.id === current.id)) {
    options.unshift({ value: current.id, label: <span>{current.name} <span className="text-ink-muted">{current.code}</span></span>, title: current.name });
  }
  return (
    <Select showSearch value={value ?? undefined} onChange={(v) => onChange?.(v ?? null)} onSearch={setText} filterOption={false} options={options}
      placeholder={placeholder} allowClear={allowClear === true} notFoundContent={state.phase === 'loading' ? <Spin size="small" /> : 'Nothing found.'} />
  );
}
