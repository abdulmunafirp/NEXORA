import { useState } from 'react';
import { AppError, errorCodeOf, toUserMessage } from '@/shared/errors/AppError';
import { AuthErrorCodes, type ChangePasswordInput } from '../models/authModels';
import { useAuth } from './authContext';

export interface ChangePasswordValues {
  readonly currentPassword: string;
  readonly newPassword: string;
  readonly confirmPassword: string;
}

export interface ChangePasswordFailure {
  readonly message: string;
  /** Policy rules reported by the server (PASSWORD_POLICY). */
  readonly rules: readonly string[];
}

const AUTH_FAILED_MESSAGE = 'The current password is not correct.';

function toFailure(error: unknown): ChangePasswordFailure {
  const code = errorCodeOf(error);
  if (code === AuthErrorCodes.passwordPolicy && error instanceof AppError) {
    return { message: 'The new password does not meet the password policy.', rules: error.errors.slice(1).map((e) => e.message) };
  }
  if (code === AuthErrorCodes.authFailed) {
    return { message: AUTH_FAILED_MESSAGE, rules: [] };
  }
  return { message: toUserMessage(error), rules: [] };
}

/** Change-password workflow shared by the forced page (with the sign-in from the login page) and the voluntary dialog. */
export function useChangePassword(signIn: Pick<ChangePasswordInput, 'username' | 'rememberMe'>, onSuccess: () => void) {
  const { changePassword } = useAuth();
  const [submitting, setSubmitting] = useState(false);
  const [failure, setFailure] = useState<ChangePasswordFailure | null>(null);

  const submit = async (values: ChangePasswordValues) => {
    setSubmitting(true);
    setFailure(null);
    try {
      await changePassword({ ...signIn, ...values });
      onSuccess();
    } catch (error) {
      setFailure(toFailure(error));
    } finally {
      setSubmitting(false);
    }
  };

  return { submit, submitting, failure, reset: () => setFailure(null) };
}
