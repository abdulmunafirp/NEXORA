import { categoryPath } from '@/shared/formatting/categoryLabel';
import { chosenText } from '../components/opreports/stockOptions';
import type { Option } from './registerOptions';
import type { ReportForm } from './reportModels';
import { many, withParam, type ReportParams } from './reportParams';

/** Main category and subcategory filters of the operational reports (OperationalReports.md §2.9). */

const categoriesOf = (form: ReportForm) => form.inventory?.categories ?? form.categories ?? [];

/** The main categories that have item categories, in their display order (the order of the form's list). */
export function mainCategoryOptions(form: ReportForm): Option[] {
  const options = new Map<string, Option>();
  for (const c of categoriesOf(form)) {
    if (c.mainCategoryId) options.set(c.mainCategoryId, { value: c.mainCategoryId, label: c.mainCategoryName ?? c.mainCategoryCode ?? '' });
  }
  return [...options.values()];
}

/** The subcategories ("Gold › Chains (CHAIN)"), only those of the chosen main categories when there are any. */
export function subcategoryOptions(form: ReportForm, mainIds: readonly string[] = []): Option[] {
  return categoriesOf(form)
    .filter((c) => mainIds.length === 0 || (c.mainCategoryId !== null && mainIds.includes(c.mainCategoryId)))
    .map((c) => ({ value: c.id, label: c.name ? `${categoryPath({ name: c.name, mainCategoryName: c.mainCategoryName })} (${c.code})` : c.code }));
}

/** Parameters with new main categories; chosen subcategories of other main categories are dropped. */
export function withMainCategories(form: ReportForm, params: ReportParams): ReportParams {
  const allowed = new Set(subcategoryOptions(form, many(params, 'mainCategoryIds')).map((o) => o.value));
  return withParam(params, 'categoryIds', many(params, 'categoryIds').filter((id) => allowed.has(id)));
}

/** The category filters in words for the export criteria ('' when not used). */
export const categoryTexts = (form: ReportForm, params: ReportParams): string[] => [
  chosenText(mainCategoryOptions(form), many(params, 'mainCategoryIds'), 'Main categories'),
  chosenText(subcategoryOptions(form), many(params, 'categoryIds'), 'Subcategories'),
];
