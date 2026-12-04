import { Button, Modal, Radio, Tag, Tooltip, Typography } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { formatDateTime } from '@/shared/formatting/dateFormat';
import { userLabel } from '@/shared/formatting/userLabel';
import { useAction } from '@/shared/hooks/useAction';
import { AccountsPermissions } from '../../models/accountsPermissions';
import { ACCOUNTING_STANDARD_LABEL, type AccountingStandardCode, type ChartProfile } from '../../models/chartModels';
import { chartService } from '../../services/chartService';

interface ChartStandardTagProps {
  readonly profile: ChartProfile;
  readonly canChange: boolean;
  readonly onChanged: () => void;
}

const SOURCE_TEXT = { Template: 'from template', Manual: 'chosen when starting from scratch', Declared: 'recorded later' } as const;

/** One-time choice for a chart built before standards were recorded (the server refuses a second time). */
function DeclareStandardDialog({ profile, onClose, onSaved }: { readonly profile: ChartProfile; readonly onClose: () => void; readonly onSaved: () => void }) {
  const [standard, setStandard] = useState<AccountingStandardCode>(profile.defaultStandard);
  const { run, busy } = useAction();
  const save = () => void run(() => chartService.declareStandard(standard), { success: 'Accounting standard recorded.' }).then((result) => result && onSaved());
  return (
    <Modal open title="Record the accounting standard" okText="Record" onOk={save} onCancel={onClose} confirmLoading={busy} destroyOnHidden>
      <Typography.Paragraph type="secondary">This company's chart was set up before the accounting standard was recorded. Choose the standard it follows; it can be recorded only once and does not change any group or account.</Typography.Paragraph>
      <Radio.Group value={standard} onChange={(e) => setStandard(e.target.value as AccountingStandardCode)}
        options={profile.standards.map((s) => ({ value: s.code, label: s.name }))} />
    </Modal>
  );
}

/** The company's accounting standard next to the view switch; "Not recorded" with a one-time Set action for older charts. */
export function ChartStandardTag({ profile, canChange, onChanged }: ChartStandardTagProps) {
  const [declaring, setDeclaring] = useState(false);
  const { has } = usePermissions();
  if (profile.chartIsEmpty && !profile.accountingStandard) return null;
  if (!profile.accountingStandard) {
    return (
      <span className="inline-flex items-center gap-2">
        <Tag>Accounting standard: not recorded</Tag>
        {canChange && has(AccountsPermissions.coaEdit) && <Button size="small" onClick={() => setDeclaring(true)}>Set</Button>}
        {declaring && <DeclareStandardDialog profile={profile} onClose={() => setDeclaring(false)} onSaved={() => { setDeclaring(false); onChanged(); }} />}
      </span>
    );
  }
  const detail = `${profile.accountingStandardName ?? ''} – ${SOURCE_TEXT[profile.source ?? 'Manual']}${profile.templateCode ? ` ${profile.templateCode} v${profile.templateVersion ?? ''}` : ''}, ${formatDateTime(profile.recordedAt)} by ${userLabel(profile.recordedByName)}`;
  return <Tooltip title={detail}><Tag color="blue">Accounting standard: {ACCOUNTING_STANDARD_LABEL[profile.accountingStandard]}</Tag></Tooltip>;
}
