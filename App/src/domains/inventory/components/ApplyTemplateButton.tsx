import { ImportOutlined } from '@ant-design/icons';
import { App, Button, Popconfirm } from 'antd';
import { useAction } from '@/shared/hooks/useAction';
import type { TemplateResult } from '../models/inventoryModels';
import { inventoryService } from '../services/inventoryService';

function summary(result: TemplateResult): string {
  const hsn = result.needsHsn.length > 0 ? ` Set the HSN / SAC code of ${result.needsHsn.join(', ')} once the tax codes exist.` : '';
  return `${result.created.length} records added; ${result.skipped.length} existing records kept unchanged.${hsn}`;
}

/** Copies the inventory template (metals, purities, categories) into the company; existing codes are skipped, never changed. */
export function ApplyTemplateButton({ onApplied, primary = false }: { readonly onApplied: () => void; readonly primary?: boolean }) {
  const { run, busy } = useAction();
  const { modal } = App.useApp();
  const apply = () => void run(() => inventoryService.applyTemplate()).then((r) => {
    if (!r) return;
    void modal.success({ title: 'Inventory template applied', content: summary(r) });
    onApplied();
  });
  return (
    <Popconfirm title="Apply the inventory template?" description="Adds gold and silver with their purities and the standard categories. Existing codes are never changed." onConfirm={apply}>
      <Button type={primary ? 'primary' : 'default'} icon={<ImportOutlined />} loading={busy}>Apply inventory template</Button>
    </Popconfirm>
  );
}
