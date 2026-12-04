import { Form, Input, InputNumber, Select, TreeSelect } from 'antd';
import { registeredRoutes } from '@/app/router/routeRegistry';
import { MENU_ICON_NAMES } from '@/shared/layout/menuIcons';
import { MenuLimits, type MenuItemNode, type PermissionOption } from '../models/menuModels';
import { MenuIconBadge } from './MenuIconBadge';

interface ParentOption {
  readonly value: string;
  readonly title: string;
  readonly disabled: boolean;
  readonly children: ParentOption[];
}

/** The tree as parent options; the item itself and everything below it cannot become its parent. */
function parentOptions(nodes: readonly MenuItemNode[], excluded: ReadonlySet<string>): ParentOption[] {
  return nodes.map((node) => ({ value: node.id, title: node.title, disabled: excluded.has(node.id), children: parentOptions(node.children, excluded) }));
}

const ICON_OPTIONS = MENU_ICON_NAMES.map((name) => ({ value: name, label: <span className="inline-flex items-center gap-2"><MenuIconBadge name={name} /> {name}</span> }));
const ROUTE_OPTIONS = registeredRoutes.map((route) => ({ value: route.path, label: `${route.title} (${route.path})` }));

/** Active permissions; a currently used inactive key stays selectable so the item can keep or drop it. */
function permissionOptions(permissions: readonly PermissionOption[], current: string | null) {
  return permissions.filter((p) => p.active || p.key === current)
    .map((p) => ({ value: p.key, label: p.active ? p.key : `${p.key} (inactive)`, title: p.description }));
}

interface MenuItemFieldsProps {
  readonly tree: readonly MenuItemNode[];
  readonly excluded: ReadonlySet<string>;
  /** Registered permissions, or null when the user may not list them (the current key is then kept). */
  readonly permissions: readonly PermissionOption[] | null;
  readonly currentPermission: string | null;
}

/** Title, parent, icon, route (registry only), controlling permission and sort order. */
export function MenuItemFields({ tree, excluded, permissions, currentPermission }: MenuItemFieldsProps) {
  return (
    <>
      <Form.Item name="title" label="Title" rules={[{ required: true, whitespace: true, message: 'Enter a title.' }, { max: MenuLimits.title }]}>
        <Input maxLength={MenuLimits.title} />
      </Form.Item>
      <Form.Item name="parentId" label="Parent" extra="Empty = top level.">
        <TreeSelect allowClear treeDefaultExpandAll treeData={parentOptions(tree, excluded)} placeholder="Top level" />
      </Form.Item>
      <Form.Item name="icon" label="Icon"><Select allowClear options={ICON_OPTIONS} placeholder="No icon" /></Form.Item>
      <Form.Item name="route" label="Screen" extra="Only routes of the application's route registry. Empty = a group without its own screen.">
        <Select allowClear showSearch optionFilterProp="label" options={ROUTE_OPTIONS} placeholder="No screen (group)" />
      </Form.Item>
      <Form.Item name="permissionKey" label="Controlling permission" extra="Users without it do not see the item (the API still checks every permission).">
        {permissions
          ? <Select allowClear showSearch optionFilterProp="label" options={permissionOptions(permissions, currentPermission)} placeholder="None (visible to every signed-in user)" />
          : <Input disabled placeholder="Listing permissions needs admin.permission.view" />}
      </Form.Item>
      <Form.Item name="sortOrder" label="Sort order" rules={[{ required: true }]}><InputNumber className="w-full" precision={0} /></Form.Item>
    </>
  );
}
