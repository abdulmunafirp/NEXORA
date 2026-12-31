import type { ThemeConfig } from 'antd';
import { appTheme, sharedToken } from './theme';

/**
 * Modern theme: the client's brand guide (docs/UI/reference/YOA.pdf) – navy #000916, gold #D2A552, creams #FAECDF and
 * #FFF6E9 (also in styles/modern.css). Gold text and links use a deeper gold, readable (4.5:1) on white and cream.
 */
const modernColors = {
  goldDeep: '#855f1c',
  ink: '#000916',
  canvas: '#fff6e9',
  cream: '#fff6e9',
  line: '#f1e0cb',
  /** Navy tint for helper text: readable on white and on the creams. */
  muted: '#565c69',
  blush: '#faecdf',
  goldLight: '#e4c896',
} as const;

const TABLE_HEADER = {
  headerBg: modernColors.cream, headerSortHoverBg: modernColors.cream, headerSortActiveBg: modernColors.cream,
  fixedHeaderSortActiveBg: modernColors.cream, headerFilterHoverBg: modernColors.cream,
} as const;

/** Brand font Quicksand; its digits differ in width, so figures come from the aligned digits in styles/modern.css. */
const MODERN_FONT = "'Aligned Digits', 'Quicksand Variable', Quicksand, ui-sans-serif, system-ui, sans-serif";

/** Ant Design tokens of the Modern theme; everything not named here stays as in the Classic theme. */
export const modernTheme: ThemeConfig = {
  token: {
    ...sharedToken,
    colorPrimary: modernColors.goldDeep,
    colorInfo: modernColors.goldDeep,
    colorLink: modernColors.goldDeep,
    colorInfoBg: modernColors.blush,
    colorInfoBorder: modernColors.goldLight,
    colorTextBase: modernColors.ink,
    colorTextDescription: modernColors.muted,
    colorBgLayout: modernColors.canvas,
    colorBorderSecondary: modernColors.line,
    fontFamily: MODERN_FONT,
    fontWeightStrong: 700,
    borderRadius: 10,
    boxShadowTertiary: '0 1px 2px rgba(0, 9, 22, 0.05), 0 6px 20px rgba(0, 9, 22, 0.06)',
  },
  components: { ...appTheme.components, Table: { ...appTheme.components?.Table, ...TABLE_HEADER } },
};
