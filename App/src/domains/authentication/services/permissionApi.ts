import { requestData } from '@/shared/api/httpClient';
import type { EffectivePermissionsDto } from '../models/permissionModels';

const MY_PERMISSIONS = '/api/v1/me/permissions';

/**
 * The signed-in user's effective permissions and menu for the token's organisation. The UI uses them only to show or
 * hide navigation and actions; every API call is still authorised by the server (§1.7).
 */
export const permissionApi = {
  mine: (signal?: AbortSignal) => requestData<EffectivePermissionsDto>(MY_PERMISSIONS, signal ? { signal } : {}),
};
