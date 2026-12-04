/** Health status reported by a NEXORA service (/health/ready). */
export type HealthStatus = 'Healthy' | 'Degraded' | 'Unhealthy' | 'Unknown';

export interface DependencyHealth {
  readonly name: string;
  readonly status: HealthStatus;
  readonly durationMs: number;
}

export interface SystemHealth {
  readonly status: HealthStatus;
  readonly checks: readonly DependencyHealth[];
  readonly checkedAt: Date;
}

/** Raw response of the health endpoint. */
export interface HealthResponseDto {
  readonly status?: string;
  readonly checks?: ReadonlyArray<{ name?: string; status?: string; durationMs?: number }>;
}

const KNOWN_STATUSES: readonly HealthStatus[] = ['Healthy', 'Degraded', 'Unhealthy'];

function toStatus(value: string | undefined): HealthStatus {
  return KNOWN_STATUSES.find((status) => status === value) ?? 'Unknown';
}

/** Maps the raw health response into the UI model, tolerating missing fields. */
export function mapSystemHealth(dto: HealthResponseDto | null, checkedAt: Date): SystemHealth {
  return {
    status: toStatus(dto?.status),
    checkedAt,
    checks: (dto?.checks ?? []).map((check) => ({
      name: check.name ?? 'unknown',
      status: toStatus(check.status),
      durationMs: check.durationMs ?? 0,
    })),
  };
}
