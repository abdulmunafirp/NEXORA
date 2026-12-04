import { useState } from 'react';
import { toUserMessage } from '@/shared/errors/AppError';
import { requestPasswordReset } from '../services/passwordResetApi';

/** Phase 3 C8: sends the forgot-password request; `sent` is the same for every account (the server answers 202). */
export function useForgotPassword() {
  const [sent, setSent] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const submit = async (usernameOrEmail: string) => {
    setSubmitting(true);
    setError(null);
    try {
      await requestPasswordReset(usernameOrEmail.trim());
      setSent(true);
    } catch (e) {
      setError(toUserMessage(e));
    } finally {
      setSubmitting(false);
    }
  };
  return { sent, submitting, error, submit };
}