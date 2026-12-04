import { PlusOutlined } from '@ant-design/icons';
import { Button, Card, Empty, Skeleton } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { PageHeader } from '@/shared/components/PageHeader';
import { insetCardHeaderStyles } from '@/shared/theme/theme';
import { MenuConfigTree } from '../components/MenuConfigTree';
import { MenuItemPanel, NewMenuItemPanel } from '../components/MenuItemPanel';
import { useMenuEditor, usePermissionOptions, type MenuEditor } from '../hooks/useMenuEditor';
import { findNode, MenuPermissions } from '../models/menuModels';
import { ScreenHelpButton } from '@/domains/help/components/ScreenHelpButton';

type Selection = { readonly kind: 'item'; readonly id: string } | { readonly kind: 'new'; readonly parentId: string | null } | null;

function SidePanel({ editor, selection, onSelection }: { readonly editor: MenuEditor; readonly selection: Selection; readonly onSelection: (s: Selection) => void }) {
  const canListPermissions = usePermissions().has(MenuPermissions.viewPermissions);
  const permissions = usePermissionOptions(canListPermissions);
  const list = canListPermissions ? permissions.state.data ?? [] : null;
  if (selection?.kind === 'new') {
    return <NewMenuItemPanel key={`new:${selection.parentId ?? ''}`} editor={editor} permissions={list} parentId={selection.parentId} onCreated={() => onSelection(null)} />;
  }
  const node = selection ? findNode(editor.tree, selection.id) : null;
  return node
    ? <MenuItemPanel key={`${node.id}:${node.rowVersion}`} editor={editor} permissions={list} node={node} />
    : <Empty description="Select a menu item, drag items to move them, or add a new one." />;
}

/**
 * Administration → Menu configuration (RolePermissionManagement.md §1.2, S5-Q5): the navigation tree with drag-and-drop
 * plus explicit controls; routes from the route registry only. Changes apply to every user's next menu load.
 */
export default function MenuConfigurationPage() {
  const editor = useMenuEditor();
  const [selection, setSelection] = useState<Selection>(null);
  const addButton = <Button type="primary" icon={<PlusOutlined />} onClick={() => setSelection({ kind: 'new', parentId: selection?.kind === 'item' ? selection.id : null })}>Add item</Button>;
  if (editor.state.phase === 'failed' && !editor.state.data) {
    return <LoadError error={editor.state.error} onRetry={() => void editor.reload()} />;
  }
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Menu configuration" titleExtra={<ScreenHelpButton />} subtitle="Drag an item onto another to move it below it, or between items to reorder." actions={addButton} />
      <div className="grid grid-cols-1 gap-6 lg:grid-cols-2">
        <Card title="Menu" styles={insetCardHeaderStyles}>
          {editor.state.data
            ? <MenuConfigTree tree={editor.tree} selectedId={selection?.kind === 'item' ? selection.id : null} disabled={editor.busy}
                onSelect={(id) => setSelection({ kind: 'item', id })} onDrop={(node, placement) => void editor.move(node, placement)} />
            : <Skeleton active paragraph={{ rows: 8 }} />}
        </Card>
        <Card title={selection?.kind === 'new' ? 'New menu item' : 'Menu item'} styles={insetCardHeaderStyles}>
          <SidePanel editor={editor} selection={selection} onSelection={setSelection} />
        </Card>
      </div>
    </div>
  );
}
