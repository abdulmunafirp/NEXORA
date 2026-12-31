import { approvalRulesHelp } from './content/approvalRulesHelp';
import { approvalsHelp } from './content/approvalsHelp';
import { auditLogHelp } from './content/auditLogHelp';
import { bankAccountsHelp } from './content/bankAccountsHelp';
import { bankReconciliationHelp } from './content/bankReconciliationHelp';
import { openingBalancesHelp } from './content/openingBalancesHelp';
import { eventMappingsHelp } from './content/eventMappingsHelp';
import { postingExceptionsHelp } from './content/postingExceptionsHelp';
import { reportingStatusHelp } from './content/reportingStatusHelp';
import { operationalReconciliationHelp } from './content/operationalReconciliationHelp';
import { gstSummaryHelp, orderBookHelp, purchaseRegisterHelp, salesRegisterHelp } from './content/operationalReportsHelp';
import { boardRateHistoryHelp, karigarMetalReportHelp, stockLedgerHelp, stockSummaryHelp } from './content/stockReportsHelp';
import { chartOfAccountsHelp } from './content/chartOfAccountsHelp';
import { financialPeriodsHelp } from './content/financialPeriodsHelp';
import { accountLedgerHelp, reportGeneralLedgerHelp } from './content/ledgerReportsHelp';
import { boardRatesHelp, categoriesHelp, designsHelp, locationsHelp, metalsHelp } from './content/inventoryHelp';
import { journalsHelp } from './content/journalsHelp';
import { menuConfigurationHelp } from './content/menuConfigurationHelp';
import { emailLogHelp, notificationTemplatesHelp } from './content/notificationsHelp';
import { organizationsHelp } from './content/organizationsHelp';
import { customersHelp, partyMigrationHelp, suppliersHelp } from './content/partyMasterHelp';
import { jobWorkHelp, karigarMetalHelp, purchaseReturnsHelp, supplierBillsHelp, supplierPaymentsHelp } from './content/purchasingHelp';
import { journalRegisterHelp, transactionSummaryHelp, voucherRegisterHelp } from './content/registerReportsHelp';
import { rolesHelp } from './content/rolesHelp';
import { salesInvoicesHelp, salesOrdersHelp, salesOldGoldHelp, salesReceiptsHelp, salesReturnsHelp } from './content/salesHelp';
import { settingsHelp } from './content/settingsHelp';
import { adjustmentsHelp, countsHelp, meltingHelp, receiptsHelp, stockHelp, taggingsHelp, transfersHelp } from './content/stockHelp';
import { statementLayoutsHelp } from './content/statementLayoutsHelp';
import { balanceSheetHelp, cashFlowHelp, profitAndLossHelp, reportTrialBalanceHelp } from './content/statementReportsHelp';
import { customerStatementHelp, payableAgeingHelp, receivableAgeingHelp, supplierStatementHelp } from './content/subledgerReportsHelp';
import { taxCodesHelp, taxRegistrationsHelp } from './content/taxConfigurationHelp';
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
  '/administration/party-migration': partyMigrationHelp,
  '/masters/customers': customersHelp,
  '/masters/suppliers': suppliersHelp,
  '/inventory/board-rates': boardRatesHelp,
  '/inventory/metals': metalsHelp,
  '/inventory/categories': categoriesHelp,
  '/inventory/designs': designsHelp,
  '/inventory/locations': locationsHelp,
  '/inventory/stock': stockHelp,
  '/inventory/receipts': receiptsHelp,
  '/inventory/taggings': taggingsHelp,
  '/inventory/transfers': transfersHelp,
  '/inventory/adjustments': adjustmentsHelp,
  '/inventory/melting': meltingHelp,
  '/inventory/counts': countsHelp,
  '/purchasing/bills': supplierBillsHelp,
  '/purchasing/payments': supplierPaymentsHelp,
  '/purchasing/returns': purchaseReturnsHelp,
  '/purchasing/job-work': jobWorkHelp,
  '/purchasing/karigar-metal': karigarMetalHelp,
  '/sales/orders': salesOrdersHelp,
  '/sales/invoices': salesInvoicesHelp,
  '/sales/receipts': salesReceiptsHelp,
  '/sales/returns': salesReturnsHelp,
  '/sales/old-gold': salesOldGoldHelp,
  '/accounts/chart': chartOfAccountsHelp,
  '/accounts/periods': financialPeriodsHelp,
  '/accounts/journals': journalsHelp,
  '/accounts/vouchers': vouchersHelp,
  '/accounts/bank-accounts': bankAccountsHelp,
  '/accounts/bank-reconciliation': bankReconciliationHelp,
  '/accounts/tax-codes': taxCodesHelp,
  '/accounts/tax-registrations': taxRegistrationsHelp,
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
  '/reports/operational-reconciliation': operationalReconciliationHelp,
  '/reports/sales-register': salesRegisterHelp,
  '/reports/purchase-register': purchaseRegisterHelp,
  '/reports/gst-summary': gstSummaryHelp,
  '/reports/order-book': orderBookHelp,
  '/reports/stock-summary': stockSummaryHelp,
  '/reports/stock-ledger': stockLedgerHelp,
  '/reports/karigar-metal': karigarMetalReportHelp,
  '/reports/board-rate-history': boardRateHistoryHelp,
};

/** Help of the menu screen at `path`, or null for any other page. */
export function helpForRoute(path: string): ScreenHelp | null {
  return SCREEN_HELP[path] ?? null;
}
