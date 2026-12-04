import { ArrowDownOutlined, ArrowUpOutlined } from '@ant-design/icons';
import { Button, Form, Input, Popconfirm, Space, Typography } from 'antd';
import { useEffect } from 'react';
import type { MenuEditor } from '../hooks/useMenuEditor';
import { childrenOf, detailsOf, MENU_CODE_PATTERN, MenuLimits, subtreeIds, type CreateMenuItemValues, type MenuItemNode, type PermissionOption } from '../models/menuModels';
import { MenuItemFields } from './MenuItemFields';

type FormValues = Omit<CreateMenuItemValues, 'parentId' | 'icon' | 'route' | 'permissionKey'> & {
  readonly parentId?: string | null;
  readonly icon?: string | null;
  readonly route?: string | null;
  readonly permissionKey?: string | null;
};

/** Cleared selects give undefined; the API wants null for "none". */
function normalise(values: FormValues) {
  return {
    parentId: values.parentId ?? null,
    title: values.title.trim(),
    icon: values.icon ?? null,
    route: values.route ?? null,
    permissionKey: values.permissionKey ?? null,
    sortOrder: values.sortOrder,
  };
}

interface PanelProps {
  readonly editor: MenuEditor;
  readonly permissions: readonly PermissionOption[] | null;
}

/** Move up/down (keyboard-friendly alternative to drag-and-drop) and deactivate/reactivate. */
function ItemActions({ editor, node }: { readonly editor: MenuEditor; readonly node: MenuItemNode }) {
  const siblings = childrenOf(editor.tree, node.parentId);
  const index = siblings.findIndex((item) => item.id === node.id);
  return (
    <Space wrap>
      <Button icon={<ArrowUpOutlined />} disabled={index <= 0 || editor.busy} onClick={() => void editor.step(node, -1)}>Move up</Button>
      <Button icon={<ArrowDownOutlined />} disabled={index >= siblings.length - 1 || editor.busy} onClick={() => void editor.step(node, 1)}>Move down</Button>
      {node.active
        ? <Popconfirm title="Deactivate this item? It disappears from every user's menu." onConfirm={() => void editor.setActive(node, false)}><Button danger>Deactivate</Button></Popconfirm>
        : <Button onClick={() => void editor.setActive(node, true)}>Reactivate</Button>}
    </Space>
  );
}

/** Edits the selected item: details, parent, order and status (RolePermissionManagement.md §1.2). */
export function MenuItemPanel({ editor, permissions, node }: PanelProps & { readonly node: MenuItemNode }) {
  const [form] = Form.useForm<FormValues>();
  useEffect(() => form.setFieldsValue({ ...detailsOf(node), code: node.code }), [form, node]);
  const submit = (values: FormValues) => void editor.save(node, normalise(values));
  return (
    <div className="flex flex-col gap-4">
      <Typography.Text type="secondary">Code: <Typography.Text code>{node.code}</Typography.Text>{node.active ? '' : ' · inactive'}</Typography.Text>
      <ItemActions editor={editor} node={node} />
      <Form<FormValues> form={form} layout="vertical" onFinish={submit} disabled={editor.busy}>
        <MenuItemFields tree={editor.tree} excluded={subtreeIds(node)} permissions={permissions} currentPermission={node.permissionKey} />
        <Button type="primary" htmlType="submit" loading={editor.busy}>Save item</Button>
      </Form>
    </div>
  );
}

/** Adds an item; the code is fixed after creation. */
export function NewMenuItemPanel({ editor, permissions, parentId, onCreated }: PanelProps & { readonly parentId: string | null; readonly onCreated: () => void }) {
  const [form] = Form.useForm<FormValues>();
  const lastOrder = childrenOf(editor.tree, parentId).at(-1)?.sortOrder ?? 0;
  const submit = (values: FormValues) => void editor.create({ code: values.code.trim(), ...normalise(values) }).then((created) => created && onCreated());
  return (
    <Form<FormValues> form={form} layout="vertical" onFinish={submit} disabled={editor.busy} initialValues={{ parentId, sortOrder: lastOrder + 10 }}>
      <Form.Item name="code" label="Code" extra="Stable identifier, e.g. administration.reports" rules={[{ required: true, message: 'Enter a code.' }, { pattern: MENU_CODE_PATTERN, message: '2–100 letters, digits, "." or "-", starting with a letter.' }]}>
        <Input maxLength={MenuLimits.code} />
      </Form.Item>
      <MenuItemFields tree={editor.tree} excluded={new Set()} permissions={permissions} currentPermission={null} />
      <Button type="primary" htmlType="submit" loading={editor.busy}>Add item</Button>
    </Form>
  );
}
