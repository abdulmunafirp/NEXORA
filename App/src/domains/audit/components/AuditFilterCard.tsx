import { DownOutlined, FilterOutlined } from '@ant-design/icons';
import { Button, Card, Typography, type FormInstance } from 'antd';
import { useId, useState } from 'react';
import { Collapsible } from '@/shared/components/Collapsible';
import { datePattern } from '@/shared/formatting/dateFormat';
import { insetCardHeaderStyles } from '@/shared/theme/theme';
import type { AuditFilterValues } from '../models/auditFilters';
import { AuditFilterBar } from './AuditFilterBar';

interface AuditFilterCardProps {
  readonly form: FormInstance<AuditFilterValues>;
  readonly initialValues: AuditFilterValues;
  /** The filters of the current results, summarised in the header while the card is collapsed. */
  readonly applied: AuditFilterValues;
  readonly onSearch: (values: AuditFilterValues) => void;
}

/** Short summary of the applied filters: the date range plus how many other filters are set. */
function summary({ range, ...others }: AuditFilterValues): string {
  const pattern = datePattern();
  const extra = Object.values(others).filter((v) => typeof v === 'string' && v.trim()).length;
  const dates = `${range[0].format(pattern)} – ${range[1].format(pattern)}`;
  return extra === 0 ? dates : `${dates} · ${extra} more filter${extra === 1 ? '' : 's'}`;
}

function CardTitle({ expanded, applied }: { readonly expanded: boolean; readonly applied: AuditFilterValues }) {
  return (
    <span className="flex min-w-0 items-center gap-2">
      <FilterOutlined />
      <span>Filters</span>
      {!expanded && <Typography.Text type="secondary" className="min-w-0 truncate text-sm font-normal">{summary(applied)}</Typography.Text>}
    </span>
  );
}

/**
 * Card styles: the body padding moves inside the animated area (so it collapses too) and the title divider fades out
 * with the body.
 */
function cardStyles(expanded: boolean) {
  return {
    header: { ...insetCardHeaderStyles.header, borderBottomColor: expanded ? undefined : 'transparent', transition: 'border-color 200ms ease' },
    body: { padding: 0 },
  };
}

/**
 * The audit log's filter bar in a card that expands and collapses from its header with a smooth height animation.
 * The form stays mounted while collapsed, so entered values, validation and searching are unchanged; the header then
 * shows the applied filters.
 */
export function AuditFilterCard({ form, initialValues, applied, onSearch }: AuditFilterCardProps) {
  const [expanded, setExpanded] = useState(false); // collapsed by default; the header shows the applied filters
  const bodyId = useId();
  const toggle = (
    <Button type="text" size="small" aria-expanded={expanded} aria-controls={bodyId} onClick={() => setExpanded((v) => !v)}
      icon={<DownOutlined className="collapsible-chevron" data-open={expanded} />} iconPlacement="end">
      {expanded ? 'Hide filters' : 'Show filters'}
    </Button>
  );
  return (
    <Card title={<CardTitle expanded={expanded} applied={applied} />} extra={toggle} styles={cardStyles(expanded)}>
      <Collapsible id={bodyId} open={expanded}>
        <div style={{ padding: 'var(--ant-padding-lg)' }}>
          <AuditFilterBar form={form} initialValues={initialValues} onSearch={onSearch} />
        </div>
      </Collapsible>
    </Card>
  );
}
