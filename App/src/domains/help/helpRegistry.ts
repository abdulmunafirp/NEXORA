import { approvalRulesHelp } from './content/approvalRulesHelp';
import { approvalsHelp } from './content/approvalsHelp';
import { auditLogHelp } from './content/auditLogHelp';
import { bankAccountsHelp } from './content/bankAccountsHelp';
import { bankReconciliationHelp } from './content/bankReconciliationHelp';
import { openingBalancesHelp } from './content/openingBalancesHelp';
import { eventMappingsHelp } from './content/eventMappingsHelp';
import { postingExceptionsHelp } from './content/postingExceptionsHelp';
import { reportingStatusHelp } from './content/reportingStatusHelp';
import { chartOfAccountsHelp } from './content/chartOfAccountsHelp';
import { financialPeriodsHelp } from './content/financialPeriodsHelp';
import { accountLedgerHelp, reportGeneralLedgerHelp } from './content/ledgerReportsHelp';
import { journalsHelp } from './content/journalsHelp';
import { menuConfigurationHelp } from './content/menuConfigurationHelp';
import { emailLogHelp, notificationTemplatesHelp } from './content/notificationsHelp';
import { organizationsHelp } from './content/organizationsHelp';
import { partiesHelp } from './content/partiesHelp';
import { journalRegisterHelp, transactionSummaryHelp, voucherRegisterHelp } from './content/registerReportsHelp';
import { rolesHelp } from './content/rolesHelp';
import { settingsHelp } from './content/settingsHelp';
import { statementLayoutsHelp } from './content/statementLayoutsHelp';
import { balanceSheetHelp, cashFlowHelp, profitAndLossHelp, reportTrialBalanceHelp } from './content/statementReportsHelp';
import { customerStatementHelp, payableAgeingHelp, receivableAgeingHelp, supplierStatementHelp } from './content/subledgerReportsHelp';
import { usersHelp } from './content/usersHelp';
import { vouchersHelp } from './content/vouchersHelp';
import type { ScreenHelp } from './models/helpModels';

/**
 * Help content of every menu screen, keyed by its route (app/routes.json). Only menu screens are listed – not the
 * Overview dashboard, the profile or other shell pages. tests/frontend/Check-FrontendRules.ps1 fails when a menu
 * route has no entry here (or an entry names a route that is not in the menu), so a new menu screen needs its help:
 * add `content/<screen>Help.ts` and one line below, and put `<ScreenHelpButton />` in the page header.
 */
const SCREEN_HELP: Readonly<Record<string, ScreenHelp>> = {
  '/administration/users': usersHelp,
  '/administration/organizations': organizationsHelp,
  '/administration/roles': rolesHelp,
  '/administration/audit-log': auditLogHelp,
  '/administration/settings': settingsHelp,
  '/administration/menu': menuConfigurationHelp,
  '/administration/notification-templates': notificationTemplatesHelp,
  '/administration/email-log': emailLogHelp,
  '/accounts/chart': chartOfAccountsHelp,
  '/accounts/periods': financialPeriodsHelp,
  '/accounts/journals': journalsHelp,
  '/accounts/vouchers': vouchersHelp,
  '/accounts/parties': partiesHelp,
  '/accounts/bank-accounts': bankAccountsHelp,
  '/accounts/bank-reconciliation': bankReconciliationHelp,
  '/accounts/opening-balances': openingBalancesHelp,
  '/accounts/event-mappings': eventMappingsHelp,
  '/accounts/posting-exceptions': postingExceptionsHelp,
  '/accounts/approvals': approvalsHelp,
  '/accounts/approval-rules': approvalRulesHelp,
  '/reports/trial-balance': reportTrialBalanceHelp,
  '/reports/profit-and-loss': profitAndLossHelp,
  '/reports/balance-sheet': balanceSheetHelp,
  '/reports/cash-flow': cashFlowHelp,
  '/reports/general-ledger': reportGeneralLedgerHelp,
  '/reports/account-ledger': accountLedgerHelp,
  '/reports/journal-register': journalRegisterHelp,
  '/reports/voucher-register': voucherRegisterHelp,
  '/reports/transaction-summary': transactionSummaryHelp,
  '/reports/receivable-ageing': receivableAgeingHelp,
  '/reports/payable-ageing': payableAgeingHelp,
  '/reports/customer-statement': customerStatementHelp,
  '/reports/supplier-statement': supplierStatementHelp,
  '/reports/layouts': statementLayoutsHelp,
  '/reports/projections': reportingStatusHelp,
};

/** Help of the menu screen at `path`, or null for any other page. */
export function helpForRoute(path: string): ScreenHelp | null {
  return SCREEN_HELP[path] ?? null;
}
