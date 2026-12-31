import { Form, Select } from 'antd';
import { useState } from 'react';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { formatMoney } from '../../models/purchasingModels';
import { billService } from '../../services/purchasingService';

const PAGE = 20;

/** Search of the posted bills of the user's branches (number, supplier's number or supplier). */
export function BillPicker({ onChoose }: { readonly onChoose: (billId: string) => void }) {
  const [text, setText] = useState('');
  const bills = useAsyncData((signal) => billService.list({ pageNumber: 1, pageSize: PAGE, search: text, filters: { status: 'Posted' }, columnSearch: {}, sort: null }, signal), [text]);
  const options = (bills.state.data?.items ?? []).map((b) => ({
    value: b.id, label: `${b.number ?? b.draftRef} · ${b.partyName} · their no. ${b.supplierBillNo} · ${formatMoney(b.totalAmount)}`,
  }));
  return (
    <Form layout="vertical">
      <Form.Item label="Return against the posted bill" required>
        <Select showSearch filterOption={false} onSearch={setText} options={options} loading={bills.state.phase === 'loading'} onChange={onChoose}
          placeholder="Search bill number or supplier" notFoundContent="No posted bill found." />
      </Form.Item>
    </Form>
  );
}
