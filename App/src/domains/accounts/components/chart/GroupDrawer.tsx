import { Alert, Button, Drawer, Form, Input, InputNumber, Select } from 'antd';
import { useEffect } from 'react';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { CHART_CODE_PATTERN, ChartLimits, type AccountGroup, type AccountType, type GroupRequest } from '../../models/chartModels';
import { chartService } from '../../services/chartService';
import type { ChartEditor } from './chartEditor';

type GroupEditor = Extract<ChartEditor, { kind: 'group' }>;

interface GroupDrawerProps {
  readonly editor: GroupEditor;
  readonly types: readonly AccountType[];
  readonly onClose: () => void;
  readonly onSaved: (group: AccountGroup) => void;
}

function saveGroup(editor: GroupEditor, values: GroupRequest) {
  if (editor.group) return chartService.updateGroup(editor.group.id, values, editor.group.rowVersion);
  return chartService.createGroup({ ...values, parentId: editor.parent?.id ?? null, accountTypeCode: editor.parent ? null : values.accountTypeCode ?? null });
}

function title(editor: GroupEditor) {
  if (editor.group) return `Account group ${editor.group.code}`;
  return editor.parent ? `New group under ${editor.parent.code}` : 'New root group';
}

/** Type (root groups only; children inherit it), code, name and display order (ChartOfAccounts.md §1.3). */
function GroupFields({ editor, types }: Pick<GroupDrawerProps, 'editor' | 'types'>) {
  const isNewRoot = !editor.group && !editor.parent;
  return (
    <>
      {editor.parent && <Alert type="info" showIcon className="mb-4" message={`Inherits the type of ${editor.parent.code} ${editor.parent.name}.`} />}
      {isNewRoot && (
        <Form.Item name="accountTypeCode" label="Account type" rules={[{ required: true, message: 'Choose the account type.' }]} extra="Every group and account below this root has this type.">
          <Select options={types.map((t) => ({ value: t.code, label: `${t.name} (normal balance ${t.normalBalance})` }))} />
        </Form.Item>
      )}
      <Form.Item name="code" label="Code" rules={[{ required: true, message: 'Enter a code.' }, { pattern: CHART_CODE_PATTERN, message: "1-30 letters, digits, '.', '-' or '_'." }]}
        extra="Stored as typed; unique in the company among groups and accounts, ignoring letter case.">
        <Input maxLength={ChartLimits.code} />
      </Form.Item>
      <Form.Item name="name" label="Name" rules={[{ required: true, whitespace: true, message: 'Enter a name.' }]}>
        <Input maxLength={ChartLimits.name} />
      </Form.Item>
      <Form.Item name="sortOrder" label="Display order" rules={[{ required: true }]}>
        <InputNumber min={0} max={100000} className="w-full" />
      </Form.Item>
    </>
  );
}

/** Create or edit an account group. */
export function GroupDrawer({ editor, types, onClose, onSaved }: GroupDrawerProps) {
  const drawerSize = useDrawerSize(440);
  const [form] = Form.useForm<GroupRequest>();
  const { run, busy } = useAction();
  useEffect(() => form.setFieldsValue(editor.group ?? { accountTypeCode: editor.typeCode, sortOrder: 0 }), [form, editor]);
  const submit = (values: GroupRequest) => void run(() => saveGroup(editor, values), {
    success: 'Account group saved.',
    onError: (error) => applyFieldErrors(form, error),
  }).then((saved) => saved && onSaved(saved));

  return (
    <Drawer open title={title(editor)} onClose={onClose} size={drawerSize} destroyOnHidden
      extra={<Button type="primary" onClick={() => form.submit()} loading={busy}>Save</Button>}>
      <Form form={form} layout="vertical" onFinish={submit} disabled={busy}>
        <GroupFields editor={editor} types={types} />
      </Form>
    </Drawer>
  );
}
