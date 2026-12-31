import { useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router';
import { errorCodeOf, toUserMessage } from '@/shared/errors/AppError';
import { AuthErrorCodes } from '../models/authModels';
import { safeReturnUrl } from '../navigation/returnUrl';
import { useAuth } from './authContext';

export interface LoginValues {
  readonly username: string;
  readonly password: string;
  readonly rememberMe: boolean;
}

const FAILURE_MESSAGES: Readonly<Record<string, string>> = {
  [AuthErrorCodes.authFailed]: 'Invalid username or password.',
  [AuthErrorCodes.rateLimited]: 'Too many attempts, try again later.',
};

/** Sign-in workflow: submit, map the outcome, navigate (forced change or return URL). */
export function useLoginForm() {
  const { login, sessionExpired } = useAuth();
  const navigate = useNavigate();
  const [params] = useSearchParams();
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const returnUrl = safeReturnUrl(params.get('returnUrl'));
  const expiredNotice = sessionExpired || params.get('expired') === '1';

  const submit = async (values: LoginValues) => {
    setSubmitting(true);
    setError(null);
    try {
      await login(values.username.trim(), values.password, values.rememberMe);
      void navigate(returnUrl, { replace: true });
    } catch (failure) {
      const code = errorCodeOf(failure);
      if (code === AuthErrorCodes.passwordChangeRequired) {
        void navigate('/change-password', { state: { username: values.username.trim(), rememberMe: values.rememberMe, returnUrl } });
        return;
      }
      setError(FAILURE_MESSAGES[code ?? ''] ?? toUserMessage(failure));
    } finally {
      setSubmitting(false);
    }
  };

  return { submit, submitting, error, expiredNotice, returnUrl };
}
