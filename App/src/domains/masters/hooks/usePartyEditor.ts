import { Form } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import { MastersPermissions, typePermissions, type PartyAction } from '../models/mastersPermissions';
import { hasStoredTaxIds, tabOfField, taxValues, toPartyInput, type PartyFormValues } from '../models/partyFormValues';
import { PARTY_TYPES, type PartyMaster, type PartyType } from '../models/partyMasterModels';
import { partyMasterService } from '../services/partyMasterService';

/** Permissions of the party form: the types the user may choose and whether the form can be saved at all. */
function useFormPermissions(party: PartyMaster | null, canWrite: boolean) {
  const { has } = usePermissions();
  const allowed = (type: PartyType, action: PartyAction) => typePermissions(type, action).every(has);
  const action: PartyAction = party ? 'edit' : 'create';
  const typeOptions = PARTY_TYPES.filter((t) => allowed(t, action) || t === party?.partyType);
  const editable = canWrite && (party ? allowed(party.partyType, 'edit') : typeOptions.length > 0);
  return { typeOptions, editable, canReveal: has(MastersPermissions.taxIdReveal) };
}

/**
 * The full tax details of a saved party, loaded into the form only when the user asks (audited). The server replaces the
 * stored tax ids with what an edit sends, so a party holding tax ids can be saved only after this reveal.
 */
function useTaxReveal(party: PartyMaster | null, form: ReturnType<typeof Form.useForm<PartyFormValues>>[0]) {
  const [revealed, setRevealed] = useState(false);
  const { run, busy } = useAction();
  const reveal = () => party && void run(() => partyMasterService.taxDetails(party.id)).then((details) => {
    if (!details) return;
    form.setFieldsValue(taxValues(details));
    setRevealed(true);
  });
  return { locked: hasStoredTaxIds(party) && !revealed, reveal, revealing: busy };
}

/** State of the party form of the drawer: permissions, tax reveal, the open tab and saving (create or edit). */
export function usePartyEditor(party: PartyMaster | null, canWrite: boolean, onSaved: (saved: PartyMaster) => void) {
  const [form] = Form.useForm<PartyFormValues>();
  const [tab, setTab] = useState<string>('details');
  const permissions = useFormPermissions(party, canWrite);
  const tax = useTaxReveal(party, form);
  const { run, busy } = useAction();
  const save = (values: PartyFormValues) => {
    if (tax.locked) return;
    const input = toPartyInput(values);
    void run(() => (party ? partyMasterService.update(party.id, input, party.rowVersion) : partyMasterService.create(input)),
      { success: party ? 'Party saved.' : 'Party created.', onError: (e) => applyFieldErrors(form, e) }).then((saved) => saved && onSaved(saved));
  };
  const showFirstError = ({ errorFields }: { readonly errorFields: readonly { readonly name: readonly (string | number)[] }[] }) =>
    setTab(tabOfField(errorFields[0]?.name[0]));
  return { form, tab, setTab, save, busy, showFirstError, tax, ...permissions };
}
