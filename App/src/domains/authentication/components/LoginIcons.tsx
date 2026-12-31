import type { SVGProps } from 'react';
import { u } from '@/shared/layout/referenceScale';

type IconProps = SVGProps<SVGSVGElement>;

const sized = (pixels: number) => ({ width: u(pixels), height: u(pixels), flexShrink: 0 });

function LineIcon({ children, ...props }: IconProps) {
  return (
    <svg viewBox="0 0 24 24" fill="none" stroke="#5f6782" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" style={sized(18)} {...props}>
      {children}
    </svg>
  );
}

export function MicrosoftLogo() {
  return (
    <svg viewBox="0 0 17 17" aria-hidden="true" style={sized(17)}>
      <path fill="#f25022" d="M0 0h8v8H0z" />
      <path fill="#7fba00" d="M9 0h8v8H9z" />
      <path fill="#00a4ef" d="M0 9h8v8H0z" />
      <path fill="#ffb900" d="M9 9h8v8H9z" />
    </svg>
  );
}

export function GoogleLogo() {
  return (
    <svg viewBox="0 0 48 48" aria-hidden="true" style={sized(17)}>
      <path fill="#ea4335" d="M24 9.5c3.54 0 6.71 1.22 9.21 3.6l6.85-6.85C35.9 2.38 30.47 0 24 0 14.62 0 6.51 5.38 2.56 13.22l7.98 6.19C12.43 13.72 17.74 9.5 24 9.5z" />
      <path fill="#4285f4" d="M46.98 24.55c0-1.57-.15-3.09-.38-4.55H24v9.02h12.94c-.58 2.96-2.26 5.48-4.78 7.18l7.73 6c4.51-4.18 7.09-10.36 7.09-17.65z" />
      <path fill="#fbbc05" d="M10.53 28.59c-.48-1.45-.76-2.99-.76-4.59s.27-3.14.76-4.59l-7.98-6.19C.92 16.46 0 20.12 0 24c0 3.88.92 7.54 2.56 10.78l7.97-6.19z" />
      <path fill="#34a853" d="M24 48c6.48 0 11.93-2.13 15.89-5.81l-7.73-6c-2.15 1.45-4.92 2.3-8.16 2.3-6.26 0-11.57-4.22-13.47-9.91l-7.98 6.19C6.51 42.62 14.62 48 24 48z" />
    </svg>
  );
}

export function UserIcon() {
  return (
    <LineIcon aria-hidden="true">
      <circle cx="12" cy="8" r="4.5" />
      <path d="M3.5 21a8.5 8.5 0 0 1 17 0" />
    </LineIcon>
  );
}

/** Password is hidden; activating the icon shows it (the field supplies the handlers). */
export function PasswordHiddenIcon(props: IconProps) {
  return (
    <LineIcon role="img" aria-label="Show password" cursor="pointer" {...props}>
      <path d="M10.7 5.1A10.7 10.7 0 0 1 22 12a10.8 10.8 0 0 1-1.5 2.6M14.1 14.2a3 3 0 0 1-4.2-4.2M17.5 17.5A10.7 10.7 0 0 1 2 12a10.8 10.8 0 0 1 4.5-5.2M2 2l20 20" />
    </LineIcon>
  );
}

export function PasswordShownIcon(props: IconProps) {
  return (
    <LineIcon role="img" aria-label="Hide password" cursor="pointer" {...props}>
      <path d="M2 12a10.7 10.7 0 0 1 20 0 10.7 10.7 0 0 1-20 0z" />
      <circle cx="12" cy="12" r="3" />
    </LineIcon>
  );
}
