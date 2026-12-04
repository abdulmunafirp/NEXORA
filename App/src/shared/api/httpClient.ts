import { appConfig } from '@/config/env';
import { AppError, errorKindForStatus } from '@/shared/errors/AppError';
import { logger } from '@/shared/logging/logger';
import { isApiEnvelope, type ApiEnvelope } from './apiTypes';

/**
 * Hooks registered by the authentication domain. The HTTP client knows nothing about the login mechanism; it only
 * asks for the current access token and reports a 401 (IdentityAndAuthentication.md §1.7, §1.13).
 */
export interface AuthHooks {
  /** The current access token, or null when signed out. */
  readonly getAccessToken: () => Promise<string | null>;
  /** Called once after a 401; resolves true when a new access token is available (the request is then retried once). */
  readonly refreshAfterUnauthorized: () => Promise<boolean>;
  /** Called when the session cannot be recovered (refresh failed, or a retried request was still 401). */
  readonly onSessionExpired: () => void;
}

export interface RequestOptions {
  readonly method?: 'GET' | 'POST' | 'PUT' | 'DELETE';
  readonly body?: unknown;
  readonly signal?: AbortSignal;
  readonly timeoutMs?: number;
  /** Send cookies (only the /api/auth/* calls of the authentication domain need the refresh cookie). */
  readonly withCredentials?: boolean;
  /** Extra request headers, e.g. the CSRF header of the cookie-based auth calls. */
  readonly headers?: Readonly<Record<string, string>>;
  /** Attach the bearer token and recover from a 401 (default true). The auth calls themselves pass false. */
  readonly authenticate?: boolean;
  /** `blob` returns the successful body as binary data (e.g. an image); errors are still read as the JSON envelope. */
  readonly responseType?: 'json' | 'blob';
}

const CORRELATION_HEADER = 'X-Correlation-ID';
const DEFAULT_TIMEOUT_MS = 30_000;
const noAuthHooks: AuthHooks = {
  getAccessToken: () => Promise.resolve(null),
  refreshAfterUnauthorized: () => Promise.resolve(false),
  onSessionExpired: () => undefined,
};
let authHooks: AuthHooks = noAuthHooks;

/** Registered once by the authentication domain at start-up. */
export function registerAuthHooks(hooks: AuthHooks): void {
  authHooks = hooks;
}

function buildUrl(path: string): string {
  if (!path.startsWith('/')) {
    throw new Error(`API paths must start with "/": ${path}`);
  }
  return `${appConfig.apiBaseUrl}${path}`;
}

async function buildHeaders(correlationId: string, options: RequestOptions): Promise<Headers> {
  const headers = new Headers({ Accept: 'application/json', [CORRELATION_HEADER]: correlationId, ...options.headers });
  // FormData (file uploads, Phase 3 C9): the browser sets the multipart boundary itself.
  if (options.body !== undefined && !(options.body instanceof FormData)) {
    headers.set('Content-Type', 'application/json');
  }
  if (options.authenticate === false) {
    return headers;
  }
  const token = await authHooks.getAccessToken();
  if (token) {
    headers.set('Authorization', `Bearer ${token}`);
  }
  return headers;
}

async function readJson(response: Response): Promise<unknown> {
  const text = await response.text();
  if (!text) {
    return null;
  }
  try {
    return JSON.parse(text) as unknown;
  } catch {
    return null;
  }
}

function toHttpError(response: Response, payload: unknown, correlationId: string): AppError {
  const envelope = isApiEnvelope(payload) ? payload : null;
  return new AppError(envelope?.message || `Request failed with status ${response.status}.`, {
    kind: errorKindForStatus(response.status),
    status: response.status,
    errors: envelope?.errors ?? [],
    correlationId,
  });
}

function toTransportError(error: unknown, timedOut: boolean, correlationId: string): AppError {
  if (error instanceof AppError) {
    return error;
  }
  const kind = timedOut ? 'timeout' : 'network';
  logger.warn('HTTP request failed before a response was received.', { kind, correlationId });
  return new AppError('The service could not be reached.', { kind, correlationId });
}

/** JSON for ordinary bodies; FormData (file uploads) as is. */
function requestBody(body: unknown): BodyInit {
  return body instanceof FormData ? body : JSON.stringify(body);
}

async function send(path: string, options: RequestOptions, correlationId: string): Promise<unknown> {
  const timeout = AbortSignal.timeout(options.timeoutMs ?? DEFAULT_TIMEOUT_MS);
  const signal = options.signal ? AbortSignal.any([options.signal, timeout]) : timeout;
  const hasBody = options.body !== undefined;
  const response = await fetch(buildUrl(path), {
    method: options.method ?? 'GET',
    headers: await buildHeaders(correlationId, options),
    body: hasBody ? requestBody(options.body) : null,
    credentials: options.withCredentials ? 'include' : 'omit',
    signal,
  });
  if (response.ok && options.responseType === 'blob') {
    return response.blob();
  }
  const payload = await readJson(response);
  if (!response.ok) {
    throw toHttpError(response, payload, correlationId);
  }
  return payload;
}

function isUnauthorized(error: unknown): boolean {
  return error instanceof AppError && error.status === 401;
}

/**
 * Sends once; after a 401 asks the authentication domain for a new token and retries exactly once. A 403 is never
 * retried (§1.7). When the session cannot be recovered the authentication domain is told and the 401 is rethrown.
 */
async function sendWithRecovery(path: string, options: RequestOptions, correlationId: string): Promise<unknown> {
  try {
    return await send(path, options, correlationId);
  } catch (error) {
    if (options.authenticate === false || !isUnauthorized(error)) {
      throw error;
    }
    if (!(await authHooks.refreshAfterUnauthorized())) {
      authHooks.onSessionExpired();
      throw error;
    }
  }
  try {
    return await send(path, options, correlationId);
  } catch (error) {
    if (isUnauthorized(error)) {
      authHooks.onSessionExpired();
    }
    throw error;
  }
}

/** Sends a request and returns the raw JSON body (for endpoints that do not use the envelope, such as health). */
export async function requestJson<T>(path: string, options: RequestOptions = {}): Promise<T> {
  const correlationId = crypto.randomUUID();
  try {
    return (await sendWithRecovery(path, options, correlationId)) as T;
  } catch (error) {
    if (options.signal?.aborted) {
      throw error;
    }
    throw toTransportError(error, error instanceof DOMException && error.name === 'TimeoutError', correlationId);
  }
}

/** Sends a request to a NEXORA API endpoint and unwraps the standard response envelope. */
export async function requestData<T>(path: string, options: RequestOptions = {}): Promise<T> {
  const payload = await requestJson<ApiEnvelope<T>>(path, options);
  if (!isApiEnvelope(payload) || !payload.success) {
    throw new AppError(payload?.message || 'The response was not in the expected format.', {
      kind: 'application',
      errors: payload?.errors ?? [],
    });
  }
  return payload.data as T;
}

/** Fetches binary content (e.g. a profile picture) with the usual authentication; null when the server answers 404. */
export async function requestBlob(path: string, options: RequestOptions = {}): Promise<Blob | null> {
  try {
    return await requestJson<Blob>(path, { ...options, responseType: 'blob' });
  } catch (error) {
    if (error instanceof AppError && error.status === 404) {
      return null;
    }
    throw error;
  }
}

export type StaticFileType = 'json' | 'blob';

/**
 * Reads a static file served with the application itself (e.g. `/config/pdf-settings.json`, `/branding/logo.png`):
 * same origin only, no API base URL, no token, no cookies, never served from a stale cache. Null when the file does
 * not exist. Absolute or protocol-relative URLs are refused, so configuration can never point requests elsewhere.
 */
export async function requestStaticFile(path: string, type: StaticFileType): Promise<unknown> {
  if (!path.startsWith('/') || path.startsWith('//')) {
    throw new Error(`Static file paths must be same-origin and start with "/": ${path}`);
  }
  const response = await fetch(path, { credentials: 'omit', cache: 'no-cache', signal: AbortSignal.timeout(DEFAULT_TIMEOUT_MS) });
  if (response.status === 404) {
    return null;
  }
  if (!response.ok) {
    throw new AppError(`Could not load ${path} (status ${response.status}).`, { kind: errorKindForStatus(response.status), status: response.status });
  }
  return type === 'blob' ? response.blob() : response.json();
}

/** Sends a request whose successful response has no body (204). */
export async function requestNoContent(path: string, options: RequestOptions = {}): Promise<void> {
  await requestJson<unknown>(path, options);
}
