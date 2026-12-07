import type { AccessTokenClaims, AuthSession, TokenResponseDto } from './authModels';

function decodeBase64Url(segment: string): string {
  const base64 = segment.replace(/-/g, '+').replace(/_/g, '/');
  const padded = base64.padEnd(base64.length + ((4 - (base64.length % 4)) % 4), '=');
  const bytes = Uint8Array.from(atob(padded), (char) => char.charCodeAt(0));
  return new TextDecoder().decode(bytes);
}

function readString(payload: Record<string, unknown>, name: string): string | null {
  const value = payload[name];
  return typeof value === 'string' && value.length > 0 ? value : null;
}

/**
 * Reads the display claims of an access token (no signature check: the UI only uses them for display and timing;
 * every service validates the token itself). Returns null for a malformed token.
 */
export function readClaims(token: string): AccessTokenClaims | null {
  const parts = token.split('.');
  if (parts.length !== 3 || !parts[1]) {
    return null;
  }
  try {
    const payload = JSON.parse(decodeBase64Url(parts[1])) as Record<string, unknown>;
    const [userId, sessionId, organizationId] = ['sub', 'sid', 'org'].map((name) => readString(payload, name));
    // A setup session (temporary setup account, no organisation yet) is the only token without 'org'.
    const setupSession = !organizationId && readString(payload, 'nexora_setup') === 'true';
    if (!userId || !sessionId || !(organizationId || setupSession) || typeof payload.exp !== 'number') {
      return null;
    }
    return { userId, sessionId, organizationId: organizationId ?? '', displayName: readString(payload, 'name') ?? '', expiresAt: payload.exp * 1000, setupSession };
  } catch {
    return null;
  }
}

/** Builds the in-memory session from a token response, or null when the token cannot be read. */
export function toSession(dto: TokenResponseDto | null): AuthSession | null {
  if (!dto?.accessToken) {
    return null;
  }
  const claims = readClaims(dto.accessToken);
  return claims ? { accessToken: dto.accessToken, claims } : null;
}
