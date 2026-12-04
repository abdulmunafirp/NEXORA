import { FolderAddOutlined, ThunderboltOutlined } from '@ant-design/icons';
import { Button, Empty, Modal, Radio, Space, Switch, Typography } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { useAction } from '@/shared/hooks/useAction';
import { AccountsPermissions } from '../../models/accountsPermissions';
import { ACCOUNTING_STANDARD_LABEL, type AccountingStandardCode, type ChartProfile, type ChartTemplate } from '../../models/chartModels';
import { chartService } from '../../services/chartService';

interface EmptyChartProps {
  readonly templates: readonly ChartTemplate[];
  readonly profile: ChartProfile;
  readonly canChange: boolean;
  readonly onAddRoot: () => void;
  readonly onApplied: () => void;
}

interface ApplyTemplateDialogProps {
  readonly templates: readonly ChartTemplate[];
  readonly standard: AccountingStandardCode;
  readonly onClose: () => void;
  readonly onApplied: () => void;
}

/** Template picker with counts, filtered to the chosen standard ("Show all templates" lifts the filter). */
function ApplyTemplateDialog({ templates, standard, onClose, onApplied }: ApplyTemplateDialogProps) {
  const [showAll, setShowAll] = useState(false);
  const offered = showAll ? templates : templates.filter((t) => t.accountingStandard === standard);
  const [picked, setPicked] = useState(offered[0]?.code ?? '');
  const code = offered.some((t) => t.code === picked) ? picked : (offered[0]?.code ?? '');
  const { run, busy } = useAction();
  const apply = () => void run(() => chartService.applyTemplate(code), { success: 'Template applied.' }).then((result) => result && onApplied());
  return (
    <Modal open title="Apply a standard chart" okText="Apply" onOk={apply} onCancel={onClose} confirmLoading={busy} okButtonProps={{ disabled: !code }} destroyOnHidden>
      <Typography.Paragraph type="secondary">All groups and accounts of the template are created for this company, and the template's accounting standard is recorded for it. You can edit, add or deactivate groups and accounts afterwards. This is possible only while the chart is empty.</Typography.Paragraph>
      <label className="mb-3 inline-flex items-center gap-2"><Switch size="small" checked={showAll} onChange={setShowAll} />Show all templates</label>
      {offered.length === 0 && <Typography.Paragraph type="warning">No template follows {ACCOUNTING_STANDARD_LABEL[standard]}; show all templates or start from scratch.</Typography.Paragraph>}
      <Radio.Group value={code} onChange={(e) => setPicked(String(e.target.value))}>
        <Space direction="vertical">
          {offered.map((t) => (
            <Radio key={t.code} value={t.code}>
              <b>{t.name}</b> <Typography.Text type="secondary">– {ACCOUNTING_STANDARD_LABEL[t.accountingStandard]}, {t.groupCount} groups, {t.accountCount} accounts</Typography.Text>
              {t.description && <div className="text-xs text-ink-muted">{t.description}</div>}
            </Radio>
          ))}
        </Space>
      </Radio.Group>
    </Modal>
  );
}

/** The accounting standard of the new chart, pre-selected from the company's record or the global default. */
function StandardPicker({ profile, value, onChange }: { readonly profile: ChartProfile; readonly value: AccountingStandardCode; readonly onChange: (code: AccountingStandardCode) => void }) {
  return (
    <div className="mb-4 flex flex-col items-center gap-2">
      <Typography.Text strong>Accounting standard</Typography.Text>
      <Radio.Group optionType="button" buttonStyle="solid" value={value} onChange={(e) => onChange(e.target.value as AccountingStandardCode)}
        options={profile.standards.map((s) => ({ value: s.code, label: ACCOUNTING_STANDARD_LABEL[s.code], title: s.name }))} />
      <Typography.Text type="secondary" className="text-xs">
        {profile.accountingStandard ? 'Recorded for this company; you can still change it while the chart is empty.' : `Default for new companies: ${ACCOUNTING_STANDARD_LABEL[profile.defaultStandard]} (Settings).`}
      </Typography.Text>
    </div>
  );
}

/** The company has no chart yet: choose the accounting standard, then apply a template or start from scratch. */
export function EmptyChart({ templates, profile, canChange, onAddRoot, onApplied }: EmptyChartProps) {
  const [standard, setStandard] = useState<AccountingStandardCode>(profile.accountingStandard ?? profile.defaultStandard);
  const [applying, setApplying] = useState(false);
  const { has } = usePermissions();
  const { run, busy } = useAction();
  const canApply = canChange && has(AccountsPermissions.coaApplyTemplate) && templates.length > 0;
  const startFromScratch = () => void run(() => chartService.startManual(standard), { success: `Accounting standard ${ACCOUNTING_STANDARD_LABEL[standard]} recorded.` })
    .then((result) => { if (result) { onApplied(); onAddRoot(); } });
  return (
    <Empty description="This company has no Chart of Accounts yet.">
      <StandardPicker profile={profile} value={standard} onChange={setStandard} />
      <Space wrap className="justify-center">
        {canApply && <Button type="primary" icon={<ThunderboltOutlined />} onClick={() => setApplying(true)}>Apply standard template</Button>}
        {canChange && has(AccountsPermissions.coaCreate) && <Button icon={<FolderAddOutlined />} onClick={startFromScratch} loading={busy}>Start from scratch</Button>}
      </Space>
      {applying && <ApplyTemplateDialog templates={templates} standard={standard} onClose={() => setApplying(false)} onApplied={() => { setApplying(false); onApplied(); }} />}
    </Empty>
  );
}
