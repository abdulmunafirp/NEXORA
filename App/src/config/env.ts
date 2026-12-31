/**
 * Application configuration.
 * Runtime values (window.__NEXORA_CONFIG__, written by the container at startup) take precedence over
 * build-time VITE_* values, so one image can be promoted across environments.
 */
interface RuntimeConfig {
  apiBaseUrl?: string;
  appName?: string;
  appTagline?: string;
  contactPhone?: string;
  contactEmail?: string;
  contactAddress?: string;
}

declare global {
  interface Window {
    __NEXORA_CONFIG__?: RuntimeConfig;
  }
}

/** Contact details on the public homepage; undefined ones are not shown. */
export interface ContactConfig {
  readonly phone: string | undefined;
  readonly email: string | undefined;
  readonly address: string | undefined;
}

export interface AppConfig {
  readonly apiBaseUrl: string;
  readonly appName: string;
  /** Text below the client name; undefined: the active organisation is shown there. */
  readonly appTagline: string | undefined;
  readonly contact: ContactConfig;
  readonly mode: string;
}

function pickValue(runtimeValue: string | undefined, buildValue: string | undefined): string | undefined {
  const runtime = runtimeValue?.trim();
  if (runtime) {
    return runtime;
  }
  return buildValue?.trim() || undefined;
}

function requireHttpUrl(value: string | undefined, name: string): string {
  if (!value) {
    throw new Error(`Configuration value "${name}" is missing.`);
  }
  const url = new URL(value);
  if (url.protocol !== 'http:' && url.protocol !== 'https:') {
    throw new Error(`Configuration value "${name}" must be an http(s) URL.`);
  }
  return `${url.origin}${url.pathname.replace(/\/+$/, '')}`;
}

function loadConfig(): AppConfig {
  const runtime = window.__NEXORA_CONFIG__ ?? {};
  return Object.freeze({
    apiBaseUrl: requireHttpUrl(pickValue(runtime.apiBaseUrl, import.meta.env.VITE_API_BASE_URL), 'apiBaseUrl'),
    appName: pickValue(runtime.appName, import.meta.env.VITE_APP_NAME) ?? 'NEXORA',
    appTagline: pickValue(runtime.appTagline, import.meta.env.VITE_APP_TAGLINE),
    contact: {
      phone: pickValue(runtime.contactPhone, import.meta.env.VITE_CONTACT_PHONE),
      email: pickValue(runtime.contactEmail, import.meta.env.VITE_CONTACT_EMAIL),
      address: pickValue(runtime.contactAddress, import.meta.env.VITE_CONTACT_ADDRESS),
    },
    mode: import.meta.env.MODE,
  });
}

export const appConfig: AppConfig = loadConfig();
