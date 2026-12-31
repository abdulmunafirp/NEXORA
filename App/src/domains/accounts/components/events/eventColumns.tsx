import { Tag } from 'antd';
import { formatAmount } from '../../models/amountFormat';
import { ROLE_LABEL, type MappingRule, type ResolvedLine } from '../../models/eventModels';

function target(rule: { accountSource: string; accountCode: string | null; accountName: string | null; accountRole: string | null }): string {
  return rule.accountSource === 'Role' ? `Role: ${ROLE_LABEL[rule.accountRole ?? ''] ?? rule.accountRole}` : `${rule.accountCode ?? ''} ${rule.accountName ?? ''}`.trim();
}

function conditions(rule: MappingRule): string {
  const parts = [rule.itemCategory && `item category ${rule.itemCategory}`, rule.branchCode && `branch ${rule.branchCode}`, rule.partyCategory && `category ${rule.partyCategory}`,
    rule.paymentMethod && `payment ${rule.paymentMethod}`].filter(Boolean);
  return parts.length > 0 ? parts.join(', ') : 'Any (company-wide)';
}

/** Rules of one event: component, side, target, conditions, specificity, status. */
export const MAPPING_RULE_COLUMNS = [
  { key: 'component', title: 'Component', width: 150, render: (_: unknown, r: MappingRule) => r.component },
  { key: 'side', title: 'Side', width: 70, render: (_: unknown, r: MappingRule) => <Tag color={r.side === 'Dr' ? 'blue' : 'purple'}>{r.side}</Tag> },
  { key: 'target', title: 'Account', render: (_: unknown, r: MappingRule) => target(r) },
  { key: 'conditions', title: 'Conditions', responsive: ['md' as const], render: (_: unknown, r: MappingRule) => conditions(r) },
  { key: 'specificity', title: 'Specificity', width: 110, responsive: ['lg' as const], render: (_: unknown, r: MappingRule) => r.specificity },
  { key: 'status', title: 'Status', width: 100, render: (_: unknown, r: MappingRule) => (r.active ? <Tag color="success">Active</Tag> : <Tag>Inactive</Tag>) },
];

/** Lines of a simulation. */
export const RESOLVED_LINE_COLUMNS = [
  { key: 'component', title: 'Component', width: 150, render: (_: unknown, l: ResolvedLine) => (l.itemCategory ? `${l.component} · ${l.itemCategory}` : l.component) },
  { key: 'target', title: 'Account', render: (_: unknown, l: ResolvedLine) => target(l) },
  { key: 'debit', title: 'Debit', width: 130, align: 'right' as const, render: (_: unknown, l: ResolvedLine) => (l.side === 'Dr' ? formatAmount(l.amount) : '') },
  { key: 'credit', title: 'Credit', width: 130, align: 'right' as const, render: (_: unknown, l: ResolvedLine) => (l.side === 'Cr' ? formatAmount(l.amount) : '') },
];
