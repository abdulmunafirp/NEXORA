import { App } from 'antd';
import { useState } from 'react';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { AuthErrorCodes } from '@/domains/authentication/models/authModels';
import { errorCodeOf } from '@/shared/errors/AppError';
import { describeError } from '@/shared/errors/errorDetails';
import { logger } from '@/shared/logging/logger';
import type { MyOrganization } from '../models/profileModels';
import { useMyProfile } from './useProfileData';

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

/** The organisations assigned to the user (GET /api/v1/me), the active one of this session, and switching to another. */
export function useOrganizationSwitch() {
  const { session } = useAuth();
  const { state, reload } = useMyProfile();
  const { change, busy } = useSwitch(reload);
  const organizations = state.data?.organizations ?? [];
  const activeId = session?.claims.organizationId ?? '';
  return {
    activeId, busy, change, email: state.data?.email ?? '',
    known: Boolean(session) && organizations.length > 0,
    active: organizations.find((o) => o.organizationId === activeId),
    options: toOptions(organizations, activeId),
    canSwitch: organizations.some((o) => o.active && o.organizationId !== activeId),
  };
}
