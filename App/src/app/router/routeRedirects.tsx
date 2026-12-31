import { Navigate, useLocation } from 'react-router';

/*
 * Phase 3 C6 (E-C6-1, P3-Q4): the Accounting Engine General Ledger and Trial Balance screens are replaced by the
 * Reporting screens; bookmarks and old links land on the new pages with their parameters. Not menu routes.
 */

/** Old query names of the Accounting Engine screens and their Reporting names (unitId → unitIds, periodId → a one-period range). */
function translate(search: string): URLSearchParams {
  const old = new URLSearchParams(search);
  const next = new URLSearchParams();
  for (const [key, value] of old) {
    if (key === 'unitId') next.append('unitIds', value);
    else if (key === 'periodId') { next.set('periodFrom', value); next.set('periodTo', value); }
    else next.append(key, value);
  }
  return next;
}

const withQuery = (path: string, query: URLSearchParams) => (query.size > 0 ? `${path}?${query}` : path);

/** /accounts/ledger → the Account Ledger (with an account) or the General Ledger. */
export function LedgerRedirect() {
  const query = translate(useLocation().search);
  return <Navigate replace to={withQuery(query.has('accountId') ? '/reports/account-ledger' : '/reports/general-ledger', query)} />;
}

/** /accounts/trial-balance → the Reporting Trial Balance. */
export function TrialBalanceRedirect() {
  return <Navigate replace to={withQuery('/reports/trial-balance', translate(useLocation().search))} />;
}

/** /accounts/parties → Masters › Customers (Phase 4 C1, E-C1-7: the party master moved to the Party service). */
export function PartiesRedirect() {
  return <Navigate replace to="/masters/customers" />;
}
