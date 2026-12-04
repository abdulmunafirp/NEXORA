import { Tag } from 'antd';
import type { ReactNode } from 'react';
import type { DataColumn } from '@/shared/components/data-table';
import { formatAccountingDate, formatDateTimeOrEmpty } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { PERIOD_STATUS_VIEW, type FinancialPeriod } from '../../models/calendarModels';

/** Date and user name of the last status change. */
function lastChange(p: FinancialPeriod): string {
  const at = formatDateTimeOrEmpty(p.statusChangedAt);
  return p.statusChangedByName ? `${at} · ${userLabel(p.statusChangedByName)}` : at;
}

/** Columns of the period table (screen and export); the action column is left out of exports. */
export function periodColumns(actions: (period: FinancialPeriod) => ReactNode): readonly DataColumn<FinancialPeriod>[] {
  return [
    { key: 'number', title: 'No.', value: (p) => p.number, sortable: true, width: 70 },
    { key: 'name', title: 'Period', value: (p) => p.name, searchable: true, width: 130 },
    { key: 'startDate', title: 'From', value: (p) => p.startDate, exportValue: (p) => formatAccountingDate(p.startDate), width: 130, responsive: ['md'] },
    { key: 'endDate', title: 'To', value: (p) => p.endDate, exportValue: (p) => formatAccountingDate(p.endDate), width: 130, responsive: ['md'] },
    {
      key: 'status', title: 'Status', value: (p) => p.status, exportValue: (p) => PERIOD_STATUS_VIEW[p.status].label, width: 130,
      render: (p) => <Tag color={PERIOD_STATUS_VIEW[p.status].color}>{PERIOD_STATUS_VIEW[p.status].label}</Tag>,
      filterOptions: Object.entries(PERIOD_STATUS_VIEW).map(([value, view]) => ({ value, label: view.label })),
    },
    { key: 'statusChangedAt', title: 'Last change', value: (p) => p.statusChangedAt, exportValue: lastChange, render: lastChange, responsive: ['lg'] },
    { key: 'actions', title: 'Actions', value: () => '', render: actions, width: 150, exportable: false },
  ];
}
