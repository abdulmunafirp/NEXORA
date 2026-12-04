import { Typography } from 'antd';
import type { ReactNode } from 'react';

interface PageHeaderProps {
  readonly title: string;
  readonly subtitle?: string;
  readonly actions?: ReactNode;
  /** Small element shown right after the title (e.g. a screen's help icon). */
  readonly titleExtra?: ReactNode;
}

/** Title, short description and page-level actions, consistent across pages. */
export function PageHeader({ title, subtitle, actions, titleExtra }: PageHeaderProps) {
  return (
    <header className="flex flex-col gap-3 sm:flex-row sm:items-end sm:justify-between">
      <div>
        <div className="mb-1 flex items-center gap-1">
          <Typography.Title level={3} className="mb-0!">{title}</Typography.Title>
          {titleExtra}
        </div>
        {subtitle && <Typography.Text type="secondary">{subtitle}</Typography.Text>}
      </div>
      {actions && <div className="flex flex-wrap gap-2">{actions}</div>}
    </header>
  );
}
