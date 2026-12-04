import { useState } from 'react';
import { AppError, errorCodeOf, toUserMessage } from '@/shared/errors/AppError';
import { AuthErrorCodes } from '../models/authModels';
import { resetPassword } from '../services/passwordResetApi';
import type { ChangePasswordFailure } from './useChangePassword';

export interface ResetPasswordValues {
  readonly newPassword: string;
  readonly confirmPassword: string;
}

export type ResetPhase = 'form' | 'done' | 'invalid';

const INVALID_TOKEN = 'password_reset.invalid_token';

/** The token from `?token=` – read once, then removed from the address bar so it is not kept in the history. */
function takeTokenFromUrl(): string | null {
  const url = new URL(window.location.href);
  const token = url.searchParams.get('token');
  if (token) {
    url.searchParams.delete('token');
    window.history.replaceState(window.history.state, '', `${url.pathname}${url.search}${url.hash}`);
  }
  return token;
}

function toFailure(error: unknown): ChangePasswordFailure {
  if (errorCodeOf(error) === AuthErrorCodes.passwordPolicy && error instanceof AppError) {
    return { message: 'The new password does not meet the password policy.', rules: error.errors.slice(1).map((e) => e.message) };
  }
  return { message: toUserMessage(error), rules: [] };
}

/** Reset with the emailed link: form → done, or invalid when the link is unknown, used or expired. */
export function useResetPassword() {
  const [token] = useState(takeTokenFromUrl);
  const [phase, setPhase] = useState<ResetPhase>(token ? 'form' : 'invalid');
  const [submitting, setSubmitting] = useState(false);
  const [failure, setFailure] = useState<ChangePasswordFailure | null>(null);
  const submit = async (values: ResetPasswordValues) => {
    if (!token) return;
    setSubmitting(true);
    setFailure(null);
    try {
      await resetPassword(token, values.newPassword, values.confirmPassword);
      setPhase('done');
    } catch (error) {
      if (error instanceof AppError && error.errors.some((e) => e.code === INVALID_TOKEN)) setPhase('invalid');
      else setFailure(toFailure(error));
    } finally {
      setSubmitting(false);
    }
  };
  return { phase, submitting, failure, submit };
}