import { mainCategoryOptions, subcategoryOptions, withMainCategories } from '../../models/categoryOptions';
import type { ReportForm } from '../../models/reportModels';
import { many, type ReportParams } from '../../models/reportParams';
import { MultiSelectField } from '../registers/registerFields';

interface Props {
  readonly form: ReportForm;
  readonly params: ReportParams;
  readonly onChange: (params: ReportParams) => void;
}

/** Main category and subcategory filters: the main categories narrow the subcategories. */
export function CategoryFields({ form, params, onChange }: Props) {
  const mains = many(params, 'mainCategoryIds');
  return (
    <>
      <MultiSelectField name="mainCategoryIds" label="Main categories" options={mainCategoryOptions(form)} params={params} onChange={(p) => onChange(withMainCategories(form, p))} />
      <MultiSelectField name="categoryIds" label="Subcategories" options={subcategoryOptions(form, mains)} params={params} onChange={onChange} />
    </>
  );
}
