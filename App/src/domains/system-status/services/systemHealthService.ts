import { requestJson } from '@/shared/api/httpClient';
import { mapSystemHealth, type HealthResponseDto, type SystemHealth } from '../models/systemHealth';

const READINESS_PATH = '/health/ready';
const HEALTH_TIMEOUT_MS = 10_000;

/** Reads the API Gateway readiness status. */
export async function fetchGatewayHealth(signal?: AbortSignal): Promise<SystemHealth> {
  const dto = await requestJson<HealthResponseDto | null>(READINESS_PATH, {
    timeoutMs: HEALTH_TIMEOUT_MS,
    ...(signal ? { signal } : {}),
  });
  return mapSystemHealth(dto, new Date());
}
