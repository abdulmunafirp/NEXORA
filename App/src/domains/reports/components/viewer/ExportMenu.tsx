import { DownloadOutlined, FilePdfOutlined, FileTextOutlined, PrinterOutlined } from '@ant-design/icons';
import { Button, Dropdown } from 'antd';
import type { ReportExportControl } from '../../hooks/useReportExport';
import type { ReportExportFormat } from '../../models/reportModels';

/** CSV (export permission), PDF and Print (print permission) of the shown report; hidden without either permission. */
export function ExportMenu({ control }: { readonly control: ReportExportControl }) {
  if (!control.canExport && !control.canPrint) return null;
  const items = [
    ...(control.canExport ? [{ key: 'csv', icon: <FileTextOutlined />, label: 'Export as CSV' }] : []),
    ...(control.canPrint ? [{ key: 'pdf', icon: <FilePdfOutlined />, label: 'Export as PDF' }, { key: 'print', icon: <PrinterOutlined />, label: 'Print' }] : []),
  ];
  return (
    <Dropdown trigger={['click']} disabled={control.busy} menu={{ items, onClick: ({ key }) => control.run(key as ReportExportFormat) }}>
      <Button icon={<DownloadOutlined />} loading={control.busy}>Export</Button>
    </Dropdown>
  );
}
