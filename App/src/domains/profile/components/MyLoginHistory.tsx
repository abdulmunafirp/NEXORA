import { Tag } from 'antd';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { DataTable, describeCriteria, useTableExport, useTableQuery, type DataColumn } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { useMyLoginHistory } from '../hooks/useProfileData';
import { LOGIN_RESULTS, type LoginAttempt } from '../models/profileModels';
import { profileService } from '../services/profileService';

/** Results of login_attempts (IdentityAndAuthentication.md §1.4); other results are failures. */
const RESULT_COLORS: Readonly<Record<string, string>> = {
  Succeeded: 'green',
  LoggedOut: 'default',
  PasswordChangeRequired: 'orange',
};

function ResultTag({ result }: { readonly result: string }) {
  return <Tag color={RESULT_COLORS[result] ?? 'red'}>{result}</Tag>;
}

const COLUMNS: readonly DataColumn<LoginAttempt>[] = [
  { key: 'occurredAt', title: 'When', value: (a) => a.occurredAt, exportValue: (a) => formatDateTime(a.occurredAt), sortable: true, width: 200 },
  {
    key: 'result', title: 'Result', value: (a) => a.result, sortable: true, width: 190,
    filterOptions: LOGIN_RESULTS.map((r) => ({ label: r, value: r })), render: (a) => <ResultTag result={a.result} />,
  },
  { key: 'clientIp', title: 'IP address', value: (a) => a.clientIp, sortable: true, width: 160 },
  { key: 'userAgent', title: 'Browser', value: (a) => a.userAgent, ellipsis: true, responsive: ['md'] },
];

/** Own login history of the last 90 days (IdentityAndAuthentication.md §1.10), newest first, sorted and filtered by the server. */
export function MyLoginHistory() {
  const { query, setQuery, reset } = useTableQuery({ sort: { field: 'occurredAt', direction: 'desc' } });
  const { state, reload } = useMyLoginHistory(query);
  const generatedBy = useAuth().session?.claims.displayName ?? '';
  const exporter = useTableExport({
    title: 'My login history', fileName: 'my-login-history', columns: COLUMNS, enabled: true, generatedBy,
    fetchRows: () => profileService.exportLoginHistory(query), criteria: describeCriteria(query, COLUMNS),
  });
  if (state.phase === 'failed' && !state.data) {
    return <LoadError error={state.error} onRetry={() => void reload()} />;
  }
  return (
    <DataTable<LoginAttempt> rowKey={(a) => a.id} columns={COLUMNS} page={state.data} loading={state.phase === 'loading'} query={query}
      onQueryChange={setQuery} onReset={reset} exporter={exporter} searchPlaceholder="Search IP address or browser" scrollX={720} />
  );
}
