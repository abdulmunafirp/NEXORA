import { SearchOutlined } from '@ant-design/icons';
import { Button, Input, Space } from 'antd';
import type { FilterDropdownProps } from 'antd/es/table/interface';

const MAX_SEARCH_LENGTH = 200;

interface ColumnSearchProps extends FilterDropdownProps {
  readonly title: string;
}

/** Search box in a column header: Enter or "Search" applies it, "Reset" clears it. Keyboard accessible. */
export function ColumnSearch({ title, selectedKeys, setSelectedKeys, confirm, clearFilters }: ColumnSearchProps) {
  const value = String(selectedKeys[0] ?? '');
  return (
    <div className="flex w-64 flex-col gap-2 p-2" onKeyDown={(event) => event.stopPropagation()}>
      <Input
        autoFocus
        allowClear
        maxLength={MAX_SEARCH_LENGTH}
        aria-label={`Search ${title}`}
        placeholder={`Search ${title.toLowerCase()}`}
        value={value}
        onChange={(event) => setSelectedKeys(event.target.value ? [event.target.value] : [])}
        onPressEnter={() => confirm()}
      />
      <Space className="justify-end">
        <Button size="small" onClick={() => { clearFilters?.(); confirm(); }}>Reset</Button>
        <Button size="small" type="primary" icon={<SearchOutlined />} onClick={() => confirm()}>Search</Button>
      </Space>
    </div>
  );
}

/** Header icon of a searchable column, highlighted while a search is active. */
export function ColumnSearchIcon({ active }: { readonly active: boolean }) {
  return <SearchOutlined aria-hidden style={active ? { color: 'var(--ant-color-primary)' } : undefined} />;
}
