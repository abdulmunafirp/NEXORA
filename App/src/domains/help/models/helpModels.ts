/**
 * Contextual help of a menu screen (Phase1_ScreenHelp_Plan.md). Every screen's content has the same structure, so the
 * help drawer presents all screens the same way and new screens only add data.
 */

/** A named point: a feature, a permission, a workflow or an insight. */
export interface HelpItem {
  readonly title: string;
  readonly description: string;
}

/** A how-to task as numbered steps. */
export interface HelpTask {
  readonly title: string;
  readonly steps: readonly string[];
}

/** Another menu screen worth opening from here. */
export interface HelpLink {
  readonly path: string;
  readonly label: string;
}

export interface ScreenHelp {
  /** Screen name as in the menu. */
  readonly screen: string;
  /** One sentence shown under the title of the drawer. */
  readonly summary: string;
  /** What the screen is for (short paragraphs). */
  readonly purpose: readonly string[];
  /** Permissions that unlock parts of the screen. */
  readonly permissions: readonly HelpItem[];
  /** What the user sees and can do. */
  readonly features: readonly HelpItem[];
  /** Step-by-step instructions for the common tasks. */
  readonly tasks: readonly HelpTask[];
  /** The business processes this screen takes part in. */
  readonly workflows: readonly HelpItem[];
  /** Reports, insights and analysis the screen provides. */
  readonly insights: readonly HelpItem[];
  readonly tips: readonly string[];
  readonly related: readonly HelpLink[];
}
