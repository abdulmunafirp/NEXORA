import type { Option } from '../../models/registerOptions';
import type { ReportForm } from '../../models/reportModels';

/** Filter lists of the stock, karigar and board-rate screens, from the Inventory reference copies of the report form (C12b). */

export const locationOptions = (form: ReportForm): Option[] =>
  (form.inventory?.locations ?? []).map((l) => ({ value: l.id, label: `${l.code} ${l.name}` }));

export const purityOptions = (form: ReportForm, metalId?: string): Option[] =>
  (form.inventory?.purities ?? []).filter((p) => !metalId || p.metalId === metalId).map((p) => ({ value: p.id, label: p.code }));

export const metalOptions = (form: ReportForm): Option[] => (form.inventory?.metals ?? []).map((m) => ({ value: m.id, label: `${m.code} ${m.name}` }));

export const karigarOptions = (form: ReportForm): Option[] => (form.karigars ?? []).map((k) => ({ value: k.id, label: k.code ? `${k.code} ${k.name}` : k.name }));

/** The first metal with a rate-basis purity (the board-rate history's default metal), else the first metal. */
export function defaultMetalId(form: ReportForm): string | undefined {
  const purities = form.inventory?.purities ?? [];
  const metals = form.inventory?.metals ?? [];
  return (metals.find((m) => purities.some((p) => p.metalId === m.id && p.isBasis)) ?? metals[0])?.id;
}

/** Names of the chosen ids of a list ("Locations: SHOW-1, SAFE") for the export criteria. */
export function chosenText(options: readonly Option[], ids: readonly string[], label: string): string {
  if (ids.length === 0) return '';
  return `${label}: ${ids.map((id) => options.find((o) => o.value === id)?.label ?? id).join(', ')}`;
}
