import { ConfigProvider } from 'antd';
import type { ReactNode } from 'react';

/**
 * Sets the disabled state of the Ant Design controls inside: true disables them (e.g. fixed walk-in fields), false enables
 * them inside a disabled form (tabs of the party drawer that are not part of the party form), undefined inherits.
 */
export function DisabledArea({ disabled, children }: { readonly disabled: boolean | undefined; readonly children: ReactNode }) {
  if (disabled === undefined) return children;
  return <ConfigProvider componentDisabled={disabled}>{children}</ConfigProvider>;
}
