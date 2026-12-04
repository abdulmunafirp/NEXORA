import { SafetyCertificateOutlined } from '@ant-design/icons';
import { Button, Card, Form } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { AuditFilterCard } from '../components/AuditFilterCard';
import { AuditRecordDrawer } from '../components/AuditRecordDrawer';
import { AuditTable } from '../components/AuditTable';
import { IntegrityCheckDialog } from '../components/IntegrityCheckDialog';
import { useAuditTable } from '../hooks/useAuditTable';
import type { AuditFilterValues } from '../models/auditFilters';
import { AuditPermissions } from '../models/auditModels';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';

/**
 * Administration → Audit log (AuditTrail.md §1.5): filters, results, record drawer with field-level diff and *Verify
 * integrity*. Records of the active organisation only (S5-Q1); switch the organisation in the header to see another.
 */
export default function AuditLogPage() {
  const [form] = Form.useForm<AuditFilterValues>();
  const { initialFilters, filters, submit, query, setQuery, reset, search, exporter } = useAuditTable();
  const [openId, setOpenId] = useState<string | null>(null);
  const [verifying, setVerifying] = useState(false);
  const canVerify = usePermissions().has(AuditPermissions.verifyIntegrity);
  const verifyButton = canVerify ? <Button icon={<SafetyCertificateOutlined />} onClick={() => setVerifying(true)}>Verify integrity</Button> : undefined;

  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Audit log" titleExtra={<ScreenHelpButton />} subtitle="Who changed what, and when – in the active organisation." actions={verifyButton} />
      <AuditFilterCard form={form} initialValues={initialFilters} applied={filters} onSearch={submit} />
      <Card>
        {search.state.phase === 'failed' && <LoadError error={search.state.error} onRetry={() => void search.reload()} />}
        <AuditTable page={search.state.data} loading={search.state.phase === 'loading'} query={query} onQueryChange={setQuery}
          onReset={reset} onOpen={setOpenId} exporter={exporter} />
      </Card>
      {openId && <AuditRecordDrawer id={openId} onClose={() => setOpenId(null)} />}
      {verifying && <IntegrityCheckDialog initialRange={filters.range} onClose={() => setVerifying(false)} />}
    </div>
  );
}
