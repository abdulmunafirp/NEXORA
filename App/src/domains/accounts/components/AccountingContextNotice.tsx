import { Alert } from 'antd';
import type { AccountingContext } from '../models/chartModels';

/**
 * Why the accounting screens are read-only or unavailable for the active organisation: not a company (financial
 * entity) or an inactive company. Nothing is shown for an active company.
 */
export function AccountingContextNotice({ context }: { readonly context: AccountingContext }) {
  if (!context.isFinancialEntity) {
    return <Alert type="warning" showIcon message={`${context.name} is not a company`} description="Accounting data belongs to companies (financial entities). Switch to a company in the header to continue." />;
  }
  if (!context.active) {
    return <Alert type="info" showIcon message={`${context.name} is inactive`} description="Its accounting configuration can be viewed but not changed." />;
  }
  return null;
}
