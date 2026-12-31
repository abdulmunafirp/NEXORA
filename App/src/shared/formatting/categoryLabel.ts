interface CategoryName {
  readonly name: string;
  readonly mainCategoryName?: string | null;
}

/** An item category under its main category: "Gold › Chains", or only "Chains" when it is not grouped. */
export const categoryPath = ({ name, mainCategoryName }: CategoryName): string => (mainCategoryName ? `${mainCategoryName} › ${name}` : name);
