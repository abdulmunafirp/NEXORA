import type { NavModule } from '../navigation/navigationModel';

/** A page of the user's menu as a search result. */
export interface PageResult {
  readonly route: string;
  readonly title: string;
  readonly module: NavModule;
}

/** Every page the user may open once, in menu order; dashboard shortcuts to report pages are left out. */
export function searchPages(modules: readonly NavModule[], term: string): readonly PageResult[] {
  const words = term.trim().toLowerCase().split(/\s+/).filter(Boolean);
  return modules
    .flatMap((module) => module.groups.flatMap((group) => group.pages).filter((page) => !page.shortcut)
      .map((page) => ({ route: page.route, title: page.title, module })))
    .filter((result) => words.every((word) => `${result.title} ${result.module.title}`.toLowerCase().includes(word)));
}
