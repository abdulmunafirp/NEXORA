import type { ConfigProviderProps, ThemeConfig } from 'antd';

/** The only typeface of the application (also in styles/index.css). */
export const FONT_FAMILY = "'Inter Variable', Inter, ui-sans-serif, system-ui, -apple-system, 'Segoe UI', sans-serif";

/**
 * NEXORA design tokens (see .claude/skills/frontend/Baseline.md):
 * navy primary of the client brand (docs/UI/reference/YOA.pdf), neutral greys, 8px spacing grid, 8px radius, soft shadows, Inter typeface.
 */
export const brandColors = {
  primary: '#000916',
  primaryDark: '#000916',
  primaryDeep: '#00050d',
  surface: '#ffffff',
  canvas: '#f4f6f9',
  /** Phone header. */
  panel: '#ffffff',
  /** Sidebar, its hovered entries and its text (also in styles/index.css). */
  rail: '#dde2ea',
  railHover: '#d2d8e2',
  railInk: '#4a5566',
  border: '#e3e8ef',
  textPrimary: '#1b2533',
  textSecondary: '#5b6778',
  success: '#2e7d4f',
  warning: '#b7791f',
  /** Gold accent of the sign-in pages (monogram, rules). */
  accent: '#b8913a',
  error: '#b42318',
} as const;

/**
 * Chart colours (C11 dashboard), checked with the data-viz palette validator on the white card surface:
 * - `series`: three categorical slots in a fixed order, as CSS variables; the values per theme are in CHART_PALETTES
 *   (for the charts) and, the same, in styles/index.css and styles/modern.css (lightness band, chroma, colour-blind and normal-vision
 *   separation, 3:1 contrast all pass).
 * - `ordinal` (CHART_PALETTES): a one-hue light→dark ramp for ordered marks such as ageing buckets (monotone, step gaps,
 *   light end 2:1 all pass).
 */
export const CHART_PALETTES = {
  classic: { series: ['#2f6fb3', '#d9773a', '#2a9d8f'], ordinal: ['#8fb8e3', '#5f95cf', '#3a76b8', '#24599a', '#173f75', '#0e2a52'] },
  /** Client brand: navy, gold, garnet. */
  modern: { series: ['#34548f', '#bd8a30', '#9a4660'], ordinal: ['#93a7cf', '#6f87b8', '#50699d', '#374f82', '#213562', '#0b1a3a'] },
} as const;

export const chartColors = {
  series: ['var(--chart-1)', 'var(--chart-2)', 'var(--chart-3)'],
  grid: '#eef1f5',
  axis: '#c2cad6',
  /** Soft tints of the KPI tiles; the values are in styles/index.css and differ per theme. */
  tint: { blue: 'var(--tint-blue)', orange: 'var(--tint-orange)', teal: 'var(--tint-teal)', slate: 'var(--tint-slate)' },
  /** Outlines of the tinted KPI tiles. */
  tintBorder: { blue: 'var(--tint-border-blue)', orange: 'var(--tint-border-orange)', teal: 'var(--tint-border-teal)', slate: 'var(--tint-border-slate)' },
} as const;

/** Icon colours of the secondary navigation's menu groups, by position, with the soft tint behind the collapsed icon. */
export const navigationAccents = [
  { color: '#2f6fb3', tint: '#eaf1f9' },
  { color: '#1f7a6e', tint: '#e8f5f3' },
  { color: '#6a55a3', tint: '#f1eef8' },
  { color: '#b45309', tint: '#fbf0e8' },
  { color: '#5b6778', tint: '#eef1f5' },
] as const;

/** Sidebar width in px. */
export const SIDEBAR_WIDTH = { expanded: 240, collapsed: 64 } as const;

/** Module icons of the collapsed sidebar and the popups with their groups. */
export const sidebarMenuTheme: ThemeConfig = {
  components: {
    Menu: {
      itemHeight: 36,
      itemMarginInline: 8,
      itemBorderRadius: 6,
      iconSize: 16,
      collapsedWidth: SIDEBAR_WIDTH.collapsed - 1,
      collapsedIconSize: 18,
      itemBg: 'transparent',
      subMenuItemBg: 'transparent',
      popupBg: brandColors.surface,
      itemColor: brandColors.railInk,
      itemHoverBg: brandColors.railHover,
      itemSelectedBg: brandColors.railHover,
      itemSelectedColor: brandColors.textPrimary,
      subMenuItemSelectedColor: brandColors.textPrimary,
      activeBarBorderWidth: 0,
    },
  },
};

/** Navy shades of the Classic theme. Set by hand: the shades Ant Design derives from a colour this dark are muddy. */
const NAVY = { hover: '#1f3358', active: '#00050d', soft: '#eceff4', softHover: '#dfe4ec', line: '#b1b4b9', lineHover: '#636872' } as const;

const classicPrimaryToken = {
  colorPrimary: brandColors.primary, colorPrimaryHover: NAVY.hover, colorPrimaryActive: NAVY.active,
  colorPrimaryText: brandColors.primary, colorPrimaryTextHover: NAVY.hover, colorPrimaryTextActive: NAVY.active,
  colorPrimaryBg: NAVY.soft, colorPrimaryBgHover: NAVY.softHover, colorPrimaryBorder: NAVY.line, colorPrimaryBorderHover: NAVY.lineHover,
  colorInfo: brandColors.primary, colorInfoBg: NAVY.soft, colorInfoBgHover: NAVY.softHover, colorInfoBorder: NAVY.line,
  colorLink: brandColors.primary, colorLinkHover: NAVY.hover, colorLinkActive: NAVY.active,
} as const;

/** Tokens of both themes; the primary colour is added by each theme. */
export const sharedToken = {
  colorSuccess: brandColors.success,
  colorWarning: brandColors.warning,
  colorError: brandColors.error,
  colorTextBase: brandColors.textPrimary,
  colorBgLayout: brandColors.canvas,
  colorBorderSecondary: brandColors.border,
  fontFamily: FONT_FAMILY,
  fontSize: 14,
  borderRadius: 8,
  sizeUnit: 4,
  sizeStep: 4,
  motionDurationMid: '0.2s',
  boxShadowTertiary: '0 1px 2px rgba(16, 24, 40, 0.06), 0 1px 3px rgba(16, 24, 40, 0.08)',
} as const;

export const appTheme: ThemeConfig = {
  token: { ...sharedToken, ...classicPrimaryToken },
  components: {
    Layout: {
      headerBg: brandColors.panel,
      headerHeight: 56,
      headerPadding: '0 20px',
    },
    Card: {
      headerFontSize: 16,
    },
    // Column headers stay pure white in every state: no hover, sorted, filter-hover or fixed-column tint.
    Table: {
      // 40px rows (header and body) for the "middle" size used by every DataTable: 8.5 + 22px text line + 8.5 + 1px border.
      cellPaddingBlockMD: 8.5,
      headerBg: brandColors.surface,
      headerSortHoverBg: brandColors.surface,
      headerSortActiveBg: brandColors.surface,
      fixedHeaderSortActiveBg: brandColors.surface,
      headerFilterHoverBg: brandColors.surface,
    },
  },
};

/**
 * Card `styles` that inset the divider under the title to the card's content padding instead of running edge to edge.
 * The header's horizontal padding becomes a margin, so the title, the divider and the body content share one edge.
 */
export const insetCardHeaderStyles = {
  header: { marginInline: 'var(--ant-padding-lg)', paddingInline: 0 },
} as const;

/**
 * Icon colours of row actions, by meaning, so the same kind of action looks the same in every table. All reach at least
 * 4.5:1 on white (icons need 3:1), deeper than antd's preset colours for that reason.
 */
export const actionToneColors = {
  neutral: brandColors.textSecondary,
  edit: 'var(--color-brand-primary)',
  view: '#0e7490',
  success: brandColors.success,
  warning: '#b45309',
  danger: brandColors.error,
} as const;

export type ActionTone = keyof typeof actionToneColors;

/**
 * App-wide component defaults for the ConfigProvider. Cards are borderless: Ant Design gives them a soft elevation
 * shadow instead of an outline, and the divider under a card title is kept to separate its sections.
 */
export const componentDefaults = {
  card: { variant: 'borderless' },
} as const satisfies Pick<ConfigProviderProps, 'card'>;
