import { ApartmentOutlined } from '@ant-design/icons';
import { App, Divider, Select } from 'antd';
import { useState } from 'react';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { AuthErrorCodes } from '@/domains/authentication/models/authModels';
import { errorCodeOf } from '@/shared/errors/AppError';
import { describeError } from '@/shared/errors/errorDetails';
import { logger } from '@/shared/logging/logger';import { useMyProfile } from '../hooks/useProfileData';
import type { MyOrganization } from '../models/profileModels';

/**
 * Inactive organisations stay visible (the user is still assigned) but cannot be chosen. A session organisation that is
 * no longer assigned is shown by name instead of its id.
 */
function toOptions(organizations: readonly MyOrganization[], activeId: string) {
  const options = organizations.map((o) => ({
    value: o.organizationId,
    label: o.active ? `${o.code} – ${o.name}` : `${o.code} – ${o.name} (inactive)`,
    disabled: !o.active,
  }));
  return options.some((o) => o.value === activeId) ? options : [{ value: activeId, label: 'Current organisation (no longer assigned)', disabled: true }, ...options];
}

function failureMessage(error: unknown): string {
  return errorCodeOf(error) === AuthErrorCodes.organizationNotAssigned
    ? 'You are no longer assigned to that organisation.'
    : describeError(error);
}

/** Switches the session's organisation; the page, permissions and menu reload with the new token. */
function useSwitch(reloadProfile: () => Promise<void>) {
  const { switchOrganization } = useAuth();
  const { message } = App.useApp();
  const [busy, setBusy] = useState(false);
  const change = async (organizationId: string) => {
    setBusy(true);
    try {
      await switchOrganization(organizationId);
    } catch (error) {
      logger.warn('Organisation switch failed.', { error: describeError(error) });
      void message.error(failureMessage(error));
      await reloadProfile();
    } finally {
      setBusy(false);
    }
  };
  return { change, busy };
}

/** Secondary header text: smaller and lighter than the username beside it. Inline so it also wins over antd's Select. */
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
 * Header organisation switcher (IdentityAndAuthentication.md §1.12–§1.13): the organisations assigned to the user from
 * GET /api/v1/me. The active organisation belongs to this session only. Shown as plain text before a vertical separator (the user menu follows);
 * a borderless dropdown only when another active organisation can be chosen.
 */
export function OrganizationSwitcher() {
  const { session } = useAuth();
  const { state, reload } = useMyProfile();
  const { change, busy } = useSwitch(reload);
  const organizations = state.data?.organizations ?? [];
  if (!session || organizations.length === 0) {
    return null;
  }
  const activeId = session.claims.organizationId;
  const options = toOptions(organizations, activeId);
  const canSwitch = organizations.some((o) => o.active && o.organizationId !== activeId);
  return (
    <>
      {canSwitch ? (
        <Select aria-label="Active organisation" variant="borderless" className="max-w-48 sm:max-w-72" style={SUBTLE_TEXT} prefix={<ApartmentOutlined />}
          value={activeId} options={options} loading={busy} disabled={busy} onChange={(id: string) => void change(id)} popupMatchSelectWidth={false} />
      ) : (
        <OrganizationLabel label={options.find((o) => o.value === activeId)?.label ?? ''} />
      )}
      <Divider orientation="vertical" className="mx-1!" />
    </>
  );
}
