import {
  isCustomerType, isSupplierType, type PartyContact, type PartyInput, type PartyMaster, type PartySide, type PartyTaxDetails,
  type PartyTerms, type PartyType,
} from './partyMasterModels';

type AccountRow = string | null | undefined;

/** Values of the party form: the account lists may hold rows not chosen yet, numbers may be empty. */
export type PartyFormValues = Omit<PartyInput, 'code' | 'receivableAccountIds' | 'payableAccountIds' | 'terms' | 'contacts'> & {
  readonly code?: string | null;
  readonly receivableAccountIds?: readonly AccountRow[];
  readonly payableAccountIds?: readonly AccountRow[];
  readonly terms?: Partial<PartyTerms>;
  readonly contacts?: readonly Partial<PartyContact>[];
};

/** Form tabs of the party drawer; the first field with an error decides which one opens. */
export type PartyFormTab = 'details' | 'tax' | 'addresses' | 'terms';

const TAB_OF_FIELD: Readonly<Record<string, PartyFormTab>> = {
  registrationType: 'tax', gstin: 'tax', pan: 'tax', stateCode: 'tax', otherTaxId: 'tax',
  addresses: 'addresses', contacts: 'addresses',
  terms: 'terms', receivableAccountId: 'terms', payableAccountId: 'terms', receivableAccountIds: 'terms', payableAccountIds: 'terms',
};

export function tabOfField(name: string | number | undefined): PartyFormTab {
  return TAB_OF_FIELD[String(name ?? '')] ?? 'details';
}

const clean = (value: string | null | undefined) => (value && value.trim() ? value.trim() : null);
const upper = (value: string | null | undefined) => clean(value)?.toUpperCase() ?? null;
const numberOrNull = (value: number | null | undefined) => (value === undefined || value === null ? null : value);

/** The chosen accounts of one kind and the default (the marked one, else the first); none when the type does not use the kind. */
function controlAccounts(used: boolean, ids: readonly AccountRow[] | undefined, marked: string | null | undefined) {
  const list = used ? (ids ?? []).filter((value): value is string => !!value) : [];
  return { list, defaultId: marked && list.includes(marked) ? marked : list[0] ?? null };
}

function toTerms(terms: Partial<PartyTerms> | undefined): PartyTerms {
  return {
    creditDays: terms?.creditDays ?? 0,
    creditLimit: numberOrNull(terms?.creditLimit),
    defaultPaymentMode: terms?.defaultPaymentMode ?? null,
    earlyDiscountPercent: numberOrNull(terms?.earlyDiscountPercent),
    earlyDiscountDays: numberOrNull(terms?.earlyDiscountDays),
  };
}

function toContacts(contacts: PartyFormValues['contacts']): PartyContact[] {
  return (contacts ?? []).map((c) => ({ name: c.name?.trim() ?? '', role: clean(c.role), mobile: clean(c.mobile), email: clean(c.email), isPrimary: c.isPrimary ?? false }));
}

/** The request of a filled-in form (blank strings become null; the supplier type only for suppliers). */
export function toPartyInput(values: PartyFormValues): PartyInput {
  const type: PartyType = values.partyType;
  const receivable = controlAccounts(isCustomerType(type), values.receivableAccountIds, values.receivableAccountId);
  const payable = controlAccounts(isSupplierType(type), values.payableAccountIds, values.payableAccountId);
  return {
    code: clean(values.code), name: values.name.trim(), partyType: type, displayName: clean(values.displayName),
    supplierType: isSupplierType(type) ? values.supplierType : null, category: clean(values.category), email: clean(values.email),
    mobile: clean(values.mobile), notes: clean(values.notes), registrationType: values.registrationType, gstin: upper(values.gstin), pan: upper(values.pan),
    stateCode: clean(values.stateCode), otherTaxId: clean(values.otherTaxId), terms: toTerms(values.terms),
    receivableAccountId: receivable.defaultId, payableAccountId: payable.defaultId, receivableAccountIds: receivable.list, payableAccountIds: payable.list,
    addresses: values.addresses ?? [], contacts: toContacts(values.contacts), branchUnitIds: values.branchUnitIds ?? [],
  };
}

/** Form values of a new party of the screen's side. */
export function newPartyValues(side: PartySide): Partial<PartyFormValues> {
  return {
    partyType: side, supplierType: side === 'Supplier' ? 'Trade' : null, registrationType: 'Unregistered', terms: { creditDays: 0 },
    addresses: [], contacts: [], branchUnitIds: [], receivableAccountIds: [undefined], payableAccountIds: [undefined],
  };
}

/** Form values of a saved party: the tax ids hold the masked values (display only) until the user reveals them. */
export function partyValues(party: PartyMaster): PartyFormValues {
  const rows = (ids: readonly string[]) => (ids.length > 0 ? ids : [undefined]);
  return {
    ...party, gstin: party.gstinMasked, pan: party.panMasked, otherTaxId: party.otherTaxIdMasked,
    receivableAccountIds: rows(party.receivableAccountIds), payableAccountIds: rows(party.payableAccountIds),
  };
}

/** The revealed tax details as form values. */
export function taxValues(details: PartyTaxDetails): Partial<PartyFormValues> {
  return { registrationType: details.registrationType, gstin: details.gstin, pan: details.pan, stateCode: details.stateCode, otherTaxId: details.otherTaxId };
}

/**
 * True when the party holds a GSTIN, PAN or other tax id. The server replaces the tax ids with what an edit sends, so such
 * a party can only be saved after its full tax details were revealed into the form.
 */
export function hasStoredTaxIds(party: PartyMaster | null): boolean {
  return !!party && !!(party.gstinMasked || party.panMasked || party.otherTaxIdMasked);
}
