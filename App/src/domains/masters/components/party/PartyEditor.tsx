import { Alert, Button, Form, Tabs, Typography } from 'antd';
import type { ReactNode } from 'react';
import { PartyAllocationsTab, PartyLedgerTab, PartyOpenItemsTab } from '@/domains/accounts/components/parties/PartyTabs';
import { AccountsPermissions } from '@/domains/accounts/models/accountsPermissions';
import type { JournalBranch } from '@/domains/accounts/models/journalModels';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { usePartyEditor } from '../../hooks/usePartyEditor';
import { usePartyUsage } from '../../hooks/usePartyMasterData';
import { MastersPermissions } from '../../models/mastersPermissions';
import { newPartyValues, partyValues } from '../../models/partyFormValues';
import type { PartyFormOptions, PartyMaster, PartySide } from '../../models/partyMasterModels';
import { DisabledArea } from './DisabledArea';
import { PartyAddressContactFields } from './PartyContactList';
import { PartyDetailsFields } from './PartyDetailsFields';
import { PartyKycTab } from './PartyKycTab';
import { PartyTaxFields } from './PartyTaxFields';
import { PartyTermsFields } from './PartyTermsFields';

interface PartyEditorProps {
  /** The saved party, or null for a new one of the screen's side. */
  readonly party: PartyMaster | null;
  readonly side: PartySide;
  /** False while the company is still maintained in Phase 2B (writes answer 409). */
  readonly canWrite: boolean;
  readonly options: PartyFormOptions;
  readonly branches: readonly JournalBranch[] | null;
  readonly onSaved: (saved: PartyMaster) => void;
  /** Open items or allocations changed (the list does not show balances, but the caller may refresh). */
  readonly onLedgerChanged: () => void;
}

const FORM_TABS = ['details', 'tax', 'addresses', 'terms'];

type Editor = ReturnType<typeof usePartyEditor>;

/** The reveal button of the Tax tab (enabled even in a read-only form), or why the user cannot change the tax ids. */
function RevealAction({ editor }: { readonly editor: Editor }) {
  if (!editor.canReveal) return <Typography.Text>Changing the tax details, or saving this party, needs the permission to show full tax ids.</Typography.Text>;
  return (
    <DisabledArea disabled={false}>
      <Button size="small" loading={editor.tax.revealing} onClick={editor.tax.reveal}>Show full tax details to edit</Button>
    </DisabledArea>
  );
}

/** Tabs of the party form (all rendered, so every field is validated and saved whichever tab is open). */
function formTabs(props: PartyEditorProps, editor: Editor, codeLocked: boolean) {
  const walkIn = props.party?.isWalkIn ?? false;
  return [
    { key: 'details', label: 'Details', forceRender: true, children: <PartyDetailsFields isNew={!props.party} codeMode={props.options.codeMode} codeLocked={codeLocked}
      typeOptions={editor.typeOptions} walkIn={walkIn} branches={props.branches} /> },
    { key: 'tax', label: 'Tax', forceRender: true, children: <PartyTaxFields taxRegions={props.options.taxRegions} locked={editor.tax.locked} walkIn={walkIn} revealAction={<RevealAction editor={editor} />} /> },
    { key: 'addresses', label: 'Addresses & contacts', forceRender: true, children: <PartyAddressContactFields addressTypes={props.options.addressTypes} walkIn={walkIn} /> },
    { key: 'terms', label: 'Terms & accounts', forceRender: true, children: <PartyTermsFields accounts={props.options.controlAccounts} walkIn={walkIn} /> },
  ];
}

/** KYC (not for walk-ins) and the Engine's ledger, open items and allocations of a saved party, as the permissions allow. */
function useOtherTabs(props: PartyEditorProps): { key: string; label: string; children: ReactNode }[] {
  const { has } = usePermissions();
  const party = props.party;
  if (!party) return [];
  const enabled = (children: ReactNode) => <DisabledArea disabled={false}>{children}</DisabledArea>;
  const kyc = !party.isWalkIn && has(MastersPermissions.kycView)
    ? [{ key: 'kyc', label: 'KYC', children: enabled(<PartyKycTab partyId={party.id} kycTypes={props.options.kycTypes} canEdit={props.canWrite && has(MastersPermissions.kycEdit)} />) }]
    : [];
  if (!has(AccountsPermissions.partyView)) return kyc;
  return [...kyc,
    { key: 'ledger', label: 'Ledger', children: enabled(<PartyLedgerTab partyId={party.id} />) },
    { key: 'open', label: 'Open items', children: enabled(<PartyOpenItemsTab partyId={party.id} canChange onChanged={props.onLedgerChanged} />) },
    { key: 'allocations', label: 'Allocations', children: enabled(<PartyAllocationsTab partyId={party.id} canChange onChanged={props.onLedgerChanged} />) },
  ];
}

function SaveBar({ editor, isNew }: { readonly editor: Editor; readonly isNew: boolean }) {
  return (
    <div className="mt-2 flex flex-wrap items-center gap-3">
      <Button type="primary" loading={editor.busy} disabled={editor.tax.locked} onClick={() => editor.form.submit()}>{isNew ? 'Create' : 'Save'}</Button>
      {editor.tax.locked && <Typography.Text type="secondary">Show the full tax details on the Tax tab first: saving replaces the stored tax ids.</Typography.Text>}
    </div>
  );
}

/** The party form (Details · Tax · Addresses & contacts · Terms & accounts) and the other tabs of a saved party. */
export function PartyEditor(props: PartyEditorProps) {
  const { party, side, canWrite, onSaved } = props;
  const editor = usePartyEditor(party, canWrite, onSaved);
  const usage = usePartyUsage(party?.id ?? null);
  const items = [...formTabs(props, editor, usage.state.data?.used ?? false), ...useOtherTabs(props)];
  return (
    <Form form={editor.form} layout="vertical" initialValues={party ? partyValues(party) : newPartyValues(side)} disabled={!editor.editable || editor.busy}
      onFinish={editor.save} onFinishFailed={editor.showFirstError}>
      {party && party.warnings.length > 0 && <Alert className="mb-4" type="warning" showIcon message={party.warnings.join(' ')} />}
      <Tabs activeKey={editor.tab} onChange={editor.setTab} items={items} />
      {editor.editable && FORM_TABS.includes(editor.tab) && <SaveBar editor={editor} isNew={!party} />}
    </Form>
  );
}
