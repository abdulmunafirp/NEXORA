import { Alert, Collapse } from 'antd';
import { Link } from 'react-router';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { formatStatementAmount } from '../../models/reportFormat';
import { ReportViewerPermissions, type StatementAccount } from '../../models/reportModels';

/** Green "Balanced" / red "Does not balance by X" from the statement's check line – never hidden (plan §2.1). */
export function CheckBanner({ passed, difference }: { readonly passed: boolean; readonly difference: number }) {
  return passed
    ? <Alert type="success" showIcon message="Balanced: the check line is zero." />
    : <Alert type="error" showIcon message={`Does not balance by ${formatStatementAmount(difference)} – see the check line.`} />;
}

/** A list of accounts (code, name, amount) under a collapsible header. */
export function AccountList({ title, accounts }: { readonly title: string; readonly accounts: readonly StatementAccount[] }) {
  return (
    <Collapse size="small" items={[{
      key: 'list', label: title,
      children: (
        <ul className="m-0 pl-4">
          {accounts.map((a) => <li key={a.id}>{a.code} {a.name}: {formatStatementAmount(a.amount)}</li>)}
        </ul>
      ),
    }]} />
  );
}

/** "N accounts are not on any line" with a link to the layouts screen (layout permission) and the list. */
export function UnclassifiedNotice({ accounts }: { readonly accounts: readonly StatementAccount[] }) {
  const { has } = usePermissions();
  if (accounts.length === 0) return null;
  const link = has(ReportViewerPermissions.layoutView) ? <> – <Link to="/reports/layouts">review the statement layouts</Link></> : null;
  return (
    <div className="flex flex-col gap-2">
      <Alert type="warning" showIcon message={<>{accounts.length} accounts are not on any line of the layout and are shown as Unclassified{link}.</>} />
      <AccountList title="Unclassified accounts" accounts={accounts} />
    </div>
  );
}
