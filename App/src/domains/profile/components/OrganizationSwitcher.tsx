
import { ApartmentOutlined } from '@ant-design/icons';
import { Select } from 'antd';
import { useOrganizationSwitch } from '../hooks/useOrganizationSwitch';

/** Secondary header text: small and light. Inline so it also wins over antd's Select. */
const SUBTLE_TEXT = { fontSize: 12, opacity: 0.65 } as const;

/** The active organisation as plain header text (nothing else to switch to). */
function OrganizationLabel({ label }: { readonly label: string }) {
  return (
    <span className="inline-flex min-w-0 items-center gap-1.5 text-ink" style={SUBTLE_TEXT} aria-label="Active organisation">
      <ApartmentOutlined />
      <span className="max-w-40 truncate sm:max-w-64" title={label}>{label}</span>
    </span>
  );
}

/**
 * Organisation switcher of the phone header (IdentityAndAuthentication.md §1.12–§1.13). The active organisation belongs
 * to this session only. Shown as plain text; a borderless dropdown only when another active organisation can be chosen.
 */
export function OrganizationSwitcher() {
  const { known, activeId, options, canSwitch, busy, change } = useOrganizationSwitch();
  if (!known) return null;
  if (!canSwitch) {
    return <OrganizationLabel label={options.find((o) => o.value === activeId)?.label ?? ''} />;
  }
  return (
    <Select aria-label="Active organisation" size="small" variant="borderless" className="max-w-48 sm:max-w-72" style={SUBTLE_TEXT} prefix={<ApartmentOutlined />}
      value={activeId} options={options} loading={busy} disabled={busy} onChange={(id: string) => void change(id)} popupMatchSelectWidth={false} />
  );
}
