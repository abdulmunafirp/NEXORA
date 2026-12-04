import { Button, Tooltip } from 'antd';
import { forwardRef, type CSSProperties, type KeyboardEvent, type MouseEvent, type ReactNode } from 'react';
import { actionToneColors, type ActionTone } from '@/shared/theme/theme';

interface IconActionProps {
  /** Action name, shown as tooltip and used as the accessible label. */
  readonly title: string;
  readonly icon: ReactNode;
  readonly onClick?: ((event: MouseEvent<HTMLElement>) => void) | undefined;
  /** What the action does, which sets its colour: edit, view, success (activate), warning (reset), danger (deactivate). */
  readonly tone?: ActionTone;
  readonly loading?: boolean;
  readonly disabled?: boolean;
}

/**
 * The tone's colour for the icon and a faint tint of it behind the button on hover and press, through antd's own
 * button variables (disabled buttons keep antd's grey).
 */
function toneStyle(tone: ActionTone): CSSProperties {
  const color = actionToneColors[tone];
  return {
    '--ant-btn-text-color': color,
    '--ant-btn-text-color-hover': color,
    '--ant-btn-text-color-active': color,
    '--ant-btn-bg-color-hover': `color-mix(in srgb, ${color} 10%, transparent)`,
    '--ant-btn-bg-color-active': `color-mix(in srgb, ${color} 18%, transparent)`,
  } as CSSProperties;
}

/**
 * Icon-only action button (next_step.md R1/R4): the action name is the tooltip and the aria-label, the tone its colour.
 * Forwards its ref and the props a Popconfirm injects, so it can be a Popconfirm trigger. Place row buttons inside
 * {@link RowActions}.
 */
export const IconAction = forwardRef<HTMLButtonElement, IconActionProps>(function IconAction({ title, icon, tone = 'neutral', loading = false, ...rest }, ref) {
  return (
    <Tooltip title={title}>
      <Button {...rest} ref={ref} type="text" size="small" aria-label={title} icon={icon} loading={loading} style={toneStyle(tone)} />
    </Tooltip>
  );
});

const stop = (event: MouseEvent | KeyboardEvent) => event.stopPropagation();

/**
 * Container of a row's action buttons. Clicks and key presses inside it (including those in a Popconfirm opened from
 * it, which React routes through this element) never reach the row, so they do not open the row's record.
 */
export function RowActions({ children }: { readonly children: ReactNode }) {
  return (
    // The 24px small buttons overhang the 22px text line by 1px each side, so they keep table rows at the standard 40px.
    <div className="flex items-center gap-1" style={{ marginBlock: -1 }} onClick={stop} onKeyDown={stop}>
      {children}
    </div>
  );
}
