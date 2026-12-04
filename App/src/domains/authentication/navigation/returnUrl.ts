const PUBLIC_PATHS = ['/login', '/change-password'];

/**
 * Accepts only same-application paths as a return target (no open redirect): must start with a single "/", must not
 * point back to a sign-in page. Anything else becomes "/".
 */
export function safeReturnUrl(value: string | null | undefined): string {
  if (!value || !value.startsWith('/') || value.startsWith('//') || value.includes('\\')) {
    return '/';
  }
  const path = value.split(/[?#]/)[0] ?? '/';
  return PUBLIC_PATHS.includes(path) ? '/' : value;
}

/** Builds the login URL for a page the user must return to after signing in. */
export function loginUrl(returnUrl: string, expired: boolean): string {
  const params = new URLSearchParams({ returnUrl: safeReturnUrl(returnUrl) });
  if (expired) {
    params.set('expired', '1');
  }
  return `/login?${params.toString()}`;
}
