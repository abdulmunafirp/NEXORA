import { Form, Select } from 'antd';
import { useState } from 'react';
import { formatAccountingDate } from '@/shared/formatting/dateFormat';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { formatMoney } from '../../models/salesModels';
import { salesReturnService } from '../../services/returnService';

/** A new return starts from a posted invoice: search by invoice number, customer or tag (returns are also started from the invoice's detail). */
export function ReturnInvoicePicker({ onPick }: { readonly onPick: (invoiceId: string) => void }) {
  const [search, setSearch] = useState('');
  const term = search.trim();
  const found = useAsyncData((signal) => (term.length >= 2 ? salesReturnService.findInvoices(term, signal) : Promise.resolve(null)), [term]);
  const options = (found.state.data?.items ?? []).map((i) => ({
    value: i.id, label: `${i.number ?? i.draftRef} · ${formatAccountingDate(i.invoiceDate)} · ${i.isWalkIn ? i.walkInName ?? i.customerName : i.customerName} · ${formatMoney(i.total)}`,
  }));
  return (
    <Form layout="vertical">
      <Form.Item label="Posted invoice" extra="Type at least two characters of the invoice number or the customer.">
        <Select showSearch filterOption={false} onSearch={setSearch} onChange={(v: string) => onPick(v)} options={options} loading={found.state.phase === 'loading'}
          notFoundContent={term.length >= 2 ? 'No posted invoice found.' : null} placeholder="Search posted invoices" />
      </Form.Item>
    </Form>
  );
}
