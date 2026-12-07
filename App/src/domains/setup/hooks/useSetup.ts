import { useState } from 'react';
import { useNavigate } from 'react-router';
import { useAuth } from '@/domains/authentication/hooks/authContext';
import { toUserMessage } from '@/shared/errors/AppError';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { toSetupRequest, type SetupFormValues } from '../models/setupModels';
import { setupService } from '../services/setupService';

/** Setup workflow: status, the one-time organisation request, then a fresh sign-in as System Administrator. */
export function useSetup() {
  const { logout } = useAuth();
  const navigate = useNavigate();
  const { state } = useAsyncData((signal) => setupService.status(signal), []);
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [done, setDone] = useState(false);

  const submit = async (values: SetupFormValues) => {
    setSubmitting(true);
    setError(null);
    try {
      await setupService.createOrganization(toSetupRequest(values));
      setDone(true);
    } catch (failure) {
      setError(toUserMessage(failure));
    } finally {
      setSubmitting(false);
    }
  };

  const signInAgain = async () => {
    await logout();
    void navigate('/login', { replace: true });
  };

  return { state, submit, submitting, error, done, signInAgain };
}
