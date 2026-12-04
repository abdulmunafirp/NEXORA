import { Tag } from 'antd';
import { activeColumn, type DataColumn } from '@/shared/components/data-table';
import { formatAmount } from '../../models/amountFormat';
import { transactionTypeLabel, type ApprovalRule } from '../../models/approvalModels';

function amountRange(rule: ApprovalRule): string {
  const from = formatAmount(rule.amountFrom);
  return rule.amountTo === null ? `from ${from}` : `${from} – below ${formatAmount(rule.amountTo)}`;
}

function levelText(rule: ApprovalRule): string {
  return rule.levels.map((l) => `${l.level}. ${l.approverRoleName}`).join(' → ');
}

/** Columns of the approval rules list (screen and export). */
export const RULE_COLUMNS: readonly DataColumn<ApprovalRule>[] = [
  { key: 'name', title: 'Rule', value: (r) => r.name, sortable: true, searchable: true },
  { key: 'transactionType', title: 'Applies to', value: (r) => transactionTypeLabel(r.transactionType), sortable: true, width: 150 },
  { key: 'branch', title: 'Organization Name', value: (r) => r.unitCode ?? 'Whole company', sortable: true, width: 160 },
  { key: 'amount', title: 'Amount range', value: (r) => r.amountFrom, exportValue: amountRange, render: amountRange, sortable: true, width: 220 },
  {
    key: 'levels', title: 'Levels', value: levelText, ellipsis: true,
    render: (r) => (
      <span>
        {levelText(r)}
        {r.warnings.length > 0 && <Tag color="warning" className="ml-2">role without holder</Tag>}
      </span>
    ),
  },
  { key: 'independent', title: 'Independent', value: (r) => r.requireIndependentApprover, exportValue: (r) => (r.requireIndependentApprover ? 'Yes' : 'No'), width: 120, responsive: ['md'] },
  { key: 'priority', title: 'Priority', value: (r) => r.priority, sortable: true, width: 100, responsive: ['md'] },
  activeColumn<ApprovalRule>(),
];
