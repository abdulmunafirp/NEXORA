import { Alert, Button, Spin, Typography } from 'antd';
import { AuthPageLayout } from '@/domains/authentication/components/AuthPageLayout';
import { toUserMessage } from '@/shared/errors/AppError';
import { SetupForm } from '../components/SetupForm';
import { useSetup } from '../hooks/useSetup';

const INTRO = 'Create the enterprise and its first company. You become their System Administrator and can then add the permanent administrator and the other users.';
const DONE = 'The organisation was created. Sign in again to continue as System Administrator. This temporary account is removed automatically at the next start-up once a permanent administrator has signed in.';
const CLOSED = 'Setup is not available for this account: it is already done or the account is no longer the temporary setup account.';

function SignInAgain({ message, type, onClick }: { readonly message: string; readonly type: 'success' | 'info'; readonly onClick: () => void }) {
  return (
    <>
      <Alert className="mb-6!" type={type} showIcon message={message} role="status" />
      <Button type="primary" block onClick={onClick}>Sign in again</Button>
    </>
  );
}

/**
 * First-time setup (TemporarySetupAccount.md): shown only to the temporary setup account while it has no organisation
 * (guarded by RequireSetupSession). After the organisation is created the account signs in again.
 */
export default function SetupPage() {
  const { state, submit, submitting, error, done, signInAgain } = useSetup();
  const onSignIn = () => void signInAgain();
  let content;
  if (done) {
    content = <SignInAgain type="success" message={DONE} onClick={onSignIn} />;
  } else if (state.phase === 'loading') {
    content = <Spin className="block" />;
  } else if (state.phase === 'failed') {
    content = <SignInAgain type="info" message={toUserMessage(state.error)} onClick={onSignIn} />;
  } else if (!state.data.open || !state.data.callerIsSetupAccount) {
    content = <SignInAgain type="info" message={CLOSED} onClick={onSignIn} />;
  } else {
    content = <><Typography.Paragraph type="secondary" className="mb-4! text-xs!">{INTRO}</Typography.Paragraph><SetupForm submitting={submitting} error={error} onSubmit={(values) => void submit(values)} /></>;
  }
  return <AuthPageLayout title="First-time setup" subtitle="Temporary setup account">{content}</AuthPageLayout>;
}
