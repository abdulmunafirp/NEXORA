import { MENU_ICONS } from '@/shared/layout/menuIcons';

interface IconTone {
  /** Icon colour: a bright mid tone, never dark. */
  readonly color: string;
  /** Chip background: a pale tint of the same hue. */
  readonly background: string;
}

/**
 * One light, distinct colour per menu icon (menu configuration screen only; the side navigation keeps white icons on
 * its gradient). Pale chip with a brighter icon of the same hue, so each icon stays visible on white.
 */
const ICON_TONES: Readonly<Record<string, IconTone>> = {
  DashboardOutlined: { color: '#0ea5e9', background: '#e0f2fe' }, // sky
  TeamOutlined: { color: '#3b82f6', background: '#dbeafe' }, // blue
  SafetyCertificateOutlined: { color: '#10b981', background: '#d1fae5' }, // emerald
  ApartmentOutlined: { color: '#8b5cf6', background: '#ede9fe' }, // violet
  AuditOutlined: { color: '#f59e0b', background: '#fef3c7' }, // amber
  SettingOutlined: { color: '#f97316', background: '#ffedd5' }, // orange
  ControlOutlined: { color: '#14b8a6', background: '#ccfbf1' }, // teal
  AppstoreOutlined: { color: '#6366f1', background: '#e0e7ff' }, // indigo
  MenuOutlined: { color: '#06b6d4', background: '#cffafe' }, // cyan
  StarOutlined: { color: '#ec4899', background: '#fce7f3' }, // pink
};

/** Icons without their own tone (e.g. added to the icon list later). */
const FALLBACK_TONE: IconTone = { color: '#94a3b8', background: '#f1f5f9' };

const BADGE_SIZE = 24;

/**
 * A menu icon in a small rounded chip of its colour. Inactive items show it faded. Renders nothing for an unknown
 * icon name (the navigation shows no icon for those either).
 */
export function MenuIconBadge({ name, inactive = false }: { readonly name: string; readonly inactive?: boolean }) {
  const icon = MENU_ICONS[name];
  if (!icon) return null;
  const tone = ICON_TONES[name] ?? FALLBACK_TONE;
  return (
    <span aria-hidden className="inline-flex shrink-0 items-center justify-center rounded-md text-sm"
      style={{ width: BADGE_SIZE, height: BADGE_SIZE, color: tone.color, background: tone.background, opacity: inactive ? 0.5 : 1 }}>
      {icon}
    </span>
  );
}
