import { Button, Drawer, Form, Popconfirm, Skeleton, Space, Tabs } from 'antd';
import { useEffect, useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { LoadError } from '@/shared/components/LoadError';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { useParty, usePartyFormData } from '../../hooks/usePartyData';
import { AccountsPermissions } from '../../models/accountsPermissions';
import type { Party, PartyRequest } from '../../models/partyModels';
import { partyService } from '../../services/partyService';
import { PartyAddressList, PartyFormFields } from './PartyFormFields';
import { PartyAllocationsTab, PartyLedgerTab, PartyOpenItemsTab } from './PartyTabs';

interface PartyDrawerProps {
  /** The party to open, or null for a new one. */
  readonly partyId: string | null;
  readonly canChange: boolean;
  readonly onClose: () => void;
  readonly onChanged: () => void;
}

/** Form values: the account lists may hold rows not chosen yet. */
type PartyFormValues = Omit<PartyRequest, 'receivableAccountIds' | 'payableAccountIds'> & {
  readonly receivableAccountIds?: readonly (string | null | undefined)[];
  readonly payableAccountIds?: readonly (string | null | undefined)[];
};

const EMPTY: Partial<PartyFormValues> = { partyType: 'Customer', creditDays: 0, addresses: [], receivableAccountIds: [undefined], payableAccountIds: [undefined] };

/** The chosen accounts of one kind and the default (the marked one, else the first); none when the type does not use the kind. */
function controlAccounts(used: boolean, ids: PartyFormValues['receivableAccountIds'], marked: string | null | undefined) {
  const list = used ? (ids ?? []).filter((id): id is string => !!id) : [];
  return { list, defaultId: marked && list.includes(marked) ? marked : list[0] ?? null };
}

function toRequest(values: PartyFormValues): PartyRequest {
  const clean = (v: string | null | undefined) => (v && v.trim() ? v.trim() : null);
  const receivable = controlAccounts(values.partyType !== 'Supplier', values.receivableAccountIds, values.receivableAccountId);
  const payable = controlAccounts(values.partyType !== 'Customer', values.payableAccountIds, values.payableAccountId);
  return { ...values, category: clean(values.category), taxId: clean(values.taxId), email: clean(values.email), phone: clean(values.phone),
    receivableAccountId: receivable.defaultId, payableAccountId: payable.defaultId, receivableAccountIds: receivable.list, payableAccountIds: payable.list,
    addresses: values.addresses ?? [] };
}

/** Form values of a saved party; an empty list gets one row to fill in. */
function valuesOf(party: Party): PartyFormValues {
  const rows = (ids: readonly string[]) => (ids.length > 0 ? ids : [undefined]);
  return { ...party, taxId: party.taxIdMasked, receivableAccountIds: rows(party.receivableAccountIds ?? []), payableAccountIds: rows(party.payableAccountIds ?? []) };
}

/** Show the full tax id to editors (audited); the form otherwise holds the masked value only for display. */
function useTaxIdReveal(party: Party | null, form: ReturnType<typeof Form.useForm<PartyFormValues>>[0]) {
  const { run, busy } = useAction();
  const reveal = () => party && void run(() => partyService.taxId(party.id)).then((r) => r && form.setFieldValue('taxId', r.taxId));
  return { reveal, busy };
}

/** Details form: create, or edit with deactivate / reactivate (ReceivablesPayables.md §1.1). */
function PartyDetails({ party, canChange, onSaved }: { readonly party: Party | null; readonly canChange: boolean; readonly onSaved: (p: Party) => void }) {
  const [form] = Form.useForm<PartyFormValues>();
  const { has } = usePermissions();
  const formData = usePartyFormData();
  const { run, busy } = useAction();
  const taxId = useTaxIdReveal(party, form);
  const editable = canChange && has(party ? AccountsPermissions.partyEdit : AccountsPermissions.partyCreate);
  useEffect(() => form.setFieldsValue(party ? valuesOf(party) : EMPTY), [form, party]);
  const save = (values: PartyFormValues) => void run(() => (party ? partyService.update(party.id, toRequest(values), party.rowVersion) : partyService.create(toRequest(values))),
    { success: 'Party saved.', onError: (e) => applyFieldErrors(form, e) }).then((p) => p && onSaved(p));
  if (formData.state.phase === 'failed') return <LoadError error={formData.state.error} onRetry={() => void formData.reload()} />;
  const revealButton = party?.hasTaxId && has(AccountsPermissions.partyEdit) ? <Button size="small" type="link" className="p-0!" loading={taxId.busy} onClick={taxId.reveal}>Show full tax id to edit it</Button> : null;
  return (
    <Form form={form} layout="vertical" onFinish={save} disabled={!editable || busy}>
      <PartyFormFields accounts={formData.state.data?.accounts ?? []} codeLocked={party?.isUsed ?? false} taxIdAction={revealButton} />
      <PartyAddressList addressTypes={formData.state.data?.addressTypes ?? []} />
      {editable && <Button type="primary" htmlType="submit" loading={busy} className="mt-4">Save</Button>}
    </Form>
  );
}

function StatusAction({ party, onChanged }: { readonly party: Party; readonly onChanged: (p: Party) => void }) {
  const { run, busy } = useAction();
  const action = party.active ? 'deactivate' : 'reactivate';
  const change = () => void run(() => partyService.setStatus(party, action), { success: party.active ? 'Party deactivated.' : 'Party reactivated.' }).then((p) => p && onChanged(p));
  return (
    <Popconfirm title={party.active ? 'Deactivate this party? It can no longer be chosen on new lines.' : 'Reactivate this party?'} onConfirm={change}>
      <Button danger={party.active} loading={busy}>{party.active ? 'Deactivate' : 'Reactivate'}</Button>
    </Popconfirm>
  );
}

/** Create a party, or view / edit one with its ledger and open items. */
export function PartyDrawer({ partyId, canChange, onClose, onChanged }: PartyDrawerProps) {
  const size = useDrawerSize(760);
  const [openedId, setOpenedId] = useState(partyId);
  const { state, reload } = useParty(openedId);
  const { has } = usePermissions();
  const saved = (p: Party) => { setOpenedId(p.id); void reload(); onChanged(); };
  const party = state.data ?? null;
  const title = party ? `${party.code} · ${party.name}` : 'New customer or supplier';
  const extra = party && canChange && has(AccountsPermissions.partyDeactivate) ? <Space><StatusAction party={party} onChanged={saved} /></Space> : null;
  const body = () => {
    if (openedId && state.phase === 'failed' && !party) return <LoadError error={state.error} onRetry={() => void reload()} />;
    if (openedId && !party) return <Skeleton active paragraph={{ rows: 8 }} />;
    if (!party) return <PartyDetails party={null} canChange={canChange} onSaved={saved} />;
    return <Tabs items={[
      { key: 'details', label: 'Details', children: <PartyDetails party={party} canChange={canChange} onSaved={saved} /> },
      { key: 'ledger', label: 'Ledger', children: <PartyLedgerTab partyId={party.id} /> },
      { key: 'open', label: `Open items (${party.openItemCount})`, children: <PartyOpenItemsTab partyId={party.id} canChange={canChange} onChanged={() => { void reload(); onChanged(); }} /> },
      { key: 'allocations', label: 'Allocations', children: <PartyAllocationsTab partyId={party.id} canChange={canChange} onChanged={() => { void reload(); onChanged(); }} /> },
    ]} />;
  };
  return <Drawer open title={title} onClose={onClose} size={size} destroyOnHidden extra={extra}>{body()}</Drawer>;
}
