import { Button, Drawer, Form } from 'antd';
import { useEffect } from 'react';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import { useDrawerSize } from '@/shared/layout/useViewport';
import type { AccountGroup, AccountRequest, AccountType, LedgerAccount, StatementClassification } from '../../models/chartModels';
import { chartService } from '../../services/chartService';
import { AccountClassificationFields, AccountIdentityFields } from './AccountFields';
import type { ChartEditor } from './chartEditor';

type AccountEditor = Extract<ChartEditor, { kind: 'account' }>;

interface AccountDrawerProps {
  readonly editor: AccountEditor;
  readonly types: readonly AccountType[];
  readonly groups: readonly AccountGroup[];
  readonly classifications: readonly StatementClassification[];
  readonly onClose: () => void;
  readonly onSaved: (account: LedgerAccount) => void;
}

function initialValues(editor: AccountEditor): Partial<AccountRequest> {
  if (editor.account) return { ...editor.account };
  return { groupId: editor.groupId, isContra: false, isPostingAllowed: true, sortOrder: 0, cashFlowCategory: null, controlKind: null, isOpeningDifference: false, isRetainedEarnings: false };
}

function saveAccount(editor: AccountEditor, values: AccountRequest) {
  const request: AccountRequest = { ...values, description: values.description ?? null, cashFlowCategory: values.cashFlowCategory ?? null, controlKind: values.controlKind ?? null, isOpeningDifference: values.isOpeningDifference ?? false, isRetainedEarnings: values.isRetainedEarnings ?? false };
  return editor.account ? chartService.updateAccount(editor.account.id, request, editor.account.rowVersion) : chartService.createAccount(request);
}

/** Create or edit a ledger account (ChartOfAccounts.md §1.4); the type comes from the group and never changes. */
export function AccountDrawer({ editor, types, groups, classifications, onClose, onSaved }: AccountDrawerProps) {
  const drawerSize = useDrawerSize(480);
  const [form] = Form.useForm<AccountRequest>();
  const { run, busy } = useAction();
  const type = types.find((t) => t.code === editor.typeCode);
  useEffect(() => form.setFieldsValue(initialValues(editor)), [form, editor]);
  const submit = (values: AccountRequest) => void run(() => saveAccount(editor, values), {
    success: 'Ledger account saved.',
    onError: (error) => applyFieldErrors(form, error),
  }).then((saved) => saved && onSaved(saved));
  if (!type) return null;

  return (
    <Drawer open title={editor.account ? `Ledger account ${editor.account.code}` : `New ${type.name.toLowerCase()} account`} onClose={onClose} size={drawerSize} destroyOnHidden
      extra={<Button type="primary" onClick={() => form.submit()} loading={busy}>Save</Button>}>
      <Form form={form} layout="vertical" onFinish={submit} disabled={busy}>
        <AccountIdentityFields type={type} groups={groups} />
        <AccountClassificationFields type={type} classifications={classifications} />
      </Form>
    </Drawer>
  );
}
