import { Button, Popconfirm } from 'antd';
import { useMemo, type ReactNode } from 'react';
import { ThumbnailImage } from '@/domains/documents/components/ThumbnailImage';
import { useThumbnails } from '@/domains/documents/hooks/useThumbnails';
import { DataTable, type DataColumn, type ExportResult } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { useAction } from '@/shared/hooks/useAction';
import type { AsyncData } from '@/shared/hooks/useAsyncData';
import { useInventoryList } from '../hooks/useInventoryList';

interface InventoryListTableProps<T> {
  readonly rows: readonly T[] | undefined;
  readonly state: AsyncData<unknown>;
  readonly onRetry: () => void;
  readonly columns: readonly DataColumn<T>[];
  readonly title: string;
  readonly fileName: string;
  readonly exportRows?: (() => Promise<ExportResult<T>>) | undefined;
  readonly onRowClick?: ((row: T) => void) | undefined;
  readonly toolbarExtra?: ReactNode;
  readonly emptyText: string;
  /** Rows that carry images: their owner type and a key that loads the thumbnails again when it changes. */
  readonly images?: { readonly ownerType: string; readonly refreshKey: string };
}

const THUMBNAIL_SIZE = 40;

/** The columns with a leading thumbnail (screen only, not exported) when the rows carry images. */
function useImageColumn<T extends { readonly id: string }>(columns: readonly DataColumn<T>[], rows: readonly T[], images: InventoryListTableProps<T>['images']) {
  const thumbnails = useThumbnails({ ownerType: images?.ownerType, ownerIds: rows.map((r) => r.id), latestOnly: true, refreshKey: images?.refreshKey ?? '' });
  const shown = images !== undefined;
  return useMemo(() => {
    if (!shown) return columns;
    const byOwner = new Map(thumbnails.map((t) => [t.ownerId, t]));
    const image: DataColumn<T> = { key: 'image', title: 'Image', value: () => '', exportable: false, width: 80, render: (r) => <ThumbnailImage thumbnail={byOwner.get(r.id)} alt="" size={THUMBNAIL_SIZE} /> };
    return [image, ...columns];
  }, [columns, shown, thumbnails]);
}

/** A master list loaded whole: search, column filters, sort and CSV / PDF export. */
export function InventoryListTable<T extends { readonly id: string }>(props: InventoryListTableProps<T>) {
  const { rows, state, onRetry, columns, title, fileName, exportRows, onRowClick, toolbarExtra, emptyText } = props;
  const table = useInventoryList({ rows, columns, title, fileName, exportRows });
  const shownColumns = useImageColumn(columns, table.page?.items ?? [], props.images);
  if (state.phase === 'failed' && !rows) return <LoadError error={state.error} onRetry={onRetry} />;
  return (
    <DataTable<T> rowKey={(r) => r.id} columns={shownColumns} page={table.page} loading={state.phase === 'loading'} query={table.query} onQueryChange={table.setQuery}
      onReset={table.reset} exporter={table.exporter} {...(onRowClick ? { onRowClick } : {})} toolbarExtra={toolbarExtra} scrollX={900} emptyText={emptyText} />
  );
}

interface StatusButtonProps<T> {
  readonly item: T & { readonly active: boolean };
  /** What deactivation stops, e.g. "Documents can no longer choose this category." */
  readonly consequence: string;
  readonly change: (item: T, active: boolean) => Promise<T>;
  readonly onChanged: (updated: T) => void;
}

/** Deactivate / reactivate with a confirmation; the server refuses a record still in use (409 with the reason). */
export function StatusButton<T>({ item, consequence, change, onChanged }: StatusButtonProps<T>) {
  const { run, busy } = useAction();
  const toggle = () => void run(() => change(item, !item.active), { success: 'Status changed.' }).then((r) => r && onChanged(r));
  return (
    <Popconfirm title={item.active ? `Deactivate? ${consequence}` : 'Reactivate?'} onConfirm={toggle}>
      <Button danger={item.active} loading={busy}>{item.active ? 'Deactivate' : 'Reactivate'}</Button>
    </Popconfirm>
  );
}
