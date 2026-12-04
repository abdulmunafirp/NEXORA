import type { ConfigProviderProps, ThemeConfig } from 'antd';

/**
 * NEXORA design tokens (see .claude/skills/frontend/Baseline.md):
 * muted corporate blue primary, neutral greys, 8px spacing grid, 8px radius, soft shadows, Roboto typeface.
 */
export const brandColors = {
  primary: '#1f4e79',
  primaryDark: '#163a5c',
  primaryDeep: '#0e2740',
  surface: '#ffffff',
  canvas: '#f4f6f9',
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
 * - `series`: three categorical slots in a fixed order (lightness band, chroma, colour-blind and normal-vision
 *   separation, 3:1 contrast all pass).
 * - `ordinal`: a one-hue light→dark ramp for ordered marks such as ageing buckets (monotone, step gaps,
 *   light end 2:1 all pass).
 */
export const chartColors = {
  series: ['#2f6fb3', '#d9773a', '#2a9d8f'],
  ordinal: ['#8fb8e3', '#5f95cf', '#3a76b8', '#24599a', '#173f75', '#0e2a52'],
  grid: '#eef1f5',
  axis: '#c2cad6',
  /** Soft tints behind the KPI tile icons. */
  tint: { blue: '#eaf1f9', orange: '#fbf0e8', teal: '#e8f5f3', slate: '#eef1f5' },
} as const;

/** Side navigation background: brand blue at the top easing into a deep navy at the bottom. */
export const sidebarGradient =`linear-gradient(180deg, ${brandColors.primary} 0%, ${brandColors.primaryDark} 55%, ${brandColors.primaryDeep} 100%)`;

/**
 * Menu states drawn as translucent white over the gradient, so they read the same at any height of the panel.
 * Resting text is 80% white (contrast above 5.5:1 even on the lightest part of the gradient).
 */
const sidebarMenu = {
  itemColor: 'rgba(255, 255, 255, 0.8)',
  hoverBg: 'rgba(255, 255, 255, 0.08)',
  selectedBg: 'rgba(255, 255, 255, 0.16)',
} as const;

export const appTheme: ThemeConfig = {
  token: {
    colorPrimary: brandColors.primary,
    colorInfo: brandColors.primary,
    colorSuccess: brandColors.success,
    colorWarning: brandColors.warning,
    colorError: brandColors.error,
    colorTextBase: brandColors.textPrimary,
    colorBgLayout: brandColors.canvas,
    colorBorderSecondary: brandColors.border,
    fontFamily: "'Roboto Variable', Roboto, ui-sans-serif, system-ui, -apple-system, 'Segoe UI', sans-serif",
    fontSize: 14,
    borderRadius: 8,
    sizeUnit: 4,
    sizeStep: 4,
    motionDurationMid: '0.2s',
    boxShadowTertiary: '0 1px 2px rgba(16, 24, 40, 0.06), 0 1px 3px rgba(16, 24, 40, 0.08)',
  },
  components: {
    Layout: {
      headerBg: brandColors.surface,
      siderBg: sidebarGradient,
      headerHeight: 64,
      headerPadding: '0 24px',
    },
    Menu: {
      // Transparent so the sidebar gradient shows through; collapsed-menu popups float over the page and stay solid.
      darkItemBg: 'transparent',
      darkSubMenuItemBg: 'transparent',
      darkPopupBg: brandColors.primaryDark,
      darkItemColor: sidebarMenu.itemColor,
      darkItemHoverColor: '#ffffff',
      darkItemHoverBg: sidebarMenu.hoverBg,
      darkItemSelectedColor: '#ffffff',
      darkItemSelectedBg: sidebarMenu.selectedBg,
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
  edit: brandColors.primary,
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
