import { DownloadOutlined, FilePdfOutlined, FileTextOutlined, FilterOutlined } from '@ant-design/icons';
import { Badge, Button, Dropdown, Input, type MenuProps } from 'antd';
import { useEffect, useState, type ReactNode } from 'react';
import type { ExportFormat } from './tableModels';

const SEARCH_DELAY_MS = 350;
const MAX_SEARCH_LENGTH = 200;

/** Export menu state handed to the toolbar by `useTableExport`. */
export interface TableExportControl {
  readonly busy: boolean;
  readonly run: (format: ExportFormat) => void;
}

interface DataTableToolbarProps {
  readonly search: string;
  readonly onSearch: (value: string) => void;
  readonly searchPlaceholder: string;
  readonly activeCriteria: number;
  readonly onClear: () => void;
  readonly exporter?: TableExportControl | undefined;
  readonly extra?: ReactNode;
}

const EXPORT_ITEMS: NonNullable<MenuProps['items']> = [
  { key: 'csv', icon: <FileTextOutlined />, label: 'Export as CSV' },
  { key: 'pdf', icon: <FilePdfOutlined />, label: 'Export as PDF' },
];

/** Table search applied after a short pause (or on Enter), so typing does not send one request per key. */
function DebouncedSearch({ value, onSearch, placeholder }: { readonly value: string; readonly onSearch: (v: string) => void; readonly placeholder: string }) {
  const [text, setText] = useState(value);
  const [applied, setApplied] = useState(value);
  // The search was changed from outside (e.g. "Clear filters"): show the new value (React's "adjust state on prop change").
  if (value !== applied) {
    setApplied(value);
    setText(value);
  }
  useEffect(() => {
    if (text === value) return undefined;
    const timer = window.setTimeout(() => onSearch(text), SEARCH_DELAY_MS);
    return () => window.clearTimeout(timer);
  }, [text, value, onSearch]);
  return (
    <Input.Search allowClear maxLength={MAX_SEARCH_LENGTH} aria-label="Search the table" placeholder={placeholder}
      value={text} onChange={(event) => setText(event.target.value)} onSearch={(v) => onSearch(v)} />
  );
}

/** Button label shown from the `sm` breakpoint; narrower screens show the icon only (the aria-label keeps it named). */
const ResponsiveLabel = ({ children }: { readonly children: ReactNode }) => <span className="hidden sm:inline">{children}</span>;

/**
 * Toolbar above a data table, on one right-aligned row at every width: clear-all-filters, table search, page-specific
 * actions and the export menu. Ant Design's search input is always 100% wide, so its width is set by the wrapper: a
 * fixed width from the `sm` breakpoint, and the remaining space on narrow screens, where button labels collapse to icons.
 */
export function DataTableToolbar({ search, onSearch, searchPlaceholder, activeCriteria, onClear, exporter, extra }: DataTableToolbarProps) {
  return (
    <div className="mb-3 flex items-center justify-end gap-2">
      {activeCriteria > 0 && (
        <Badge count={activeCriteria} size="small" color="var(--ant-color-primary)" className="shrink-0">
          <Button icon={<FilterOutlined />} onClick={onClear} aria-label="Clear filters"><ResponsiveLabel>Clear filters</ResponsiveLabel></Button>
        </Badge>
      )}
      <div className="min-w-0 flex-1 sm:w-72 sm:flex-none">
        <DebouncedSearch value={search} onSearch={onSearch} placeholder={searchPlaceholder} />
      </div>
      <div className="flex shrink-0 items-center gap-2">
        {extra}
        {exporter && (
          <Dropdown trigger={['click']} disabled={exporter.busy} menu={{ items: EXPORT_ITEMS, onClick: ({ key }) => exporter.run(key as ExportFormat) }}>
            <Button icon={<DownloadOutlined />} loading={exporter.busy} aria-label="Export"><ResponsiveLabel>Export</ResponsiveLabel></Button>
          </Dropdown>
        )}
      </div>
    </div>
  );
}
