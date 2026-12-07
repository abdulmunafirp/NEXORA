import { requestData } from '@/shared/api/httpClient';
import type { SetupOrganizationRequest, SetupOrganizationResult, SetupStatus } from '../models/setupModels';

const SETUP = '/api/v1/setup';

/** First-time setup API of the User Administration service (through the gateway; setup-session tokens only). */
export const setupService = {
  status: (signal?: AbortSignal) => requestData<SetupStatus>(`${SETUP}/status`, signal ? { signal } : {}),
  createOrganization: (request: SetupOrganizationRequest) =>
    requestData<SetupOrganizationResult>(`${SETUP}/organization`, { method: 'POST', body: request }),
};
