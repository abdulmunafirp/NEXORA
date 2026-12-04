import { Button, Result } from 'antd';
import { AppError } from '@/shared/errors/AppError';
import { describeError } from '@/shared/errors/errorDetails';

interface LoadErrorProps {
  readonly error: unknown;
  readonly onRetry?: () => void;
}

/** Load failure of a page or panel: "Access denied" for a 403 (no retry, §1.7), otherwise the message and a retry. */
export function LoadError({ error, onRetry }: LoadErrorProps) {
  if (error instanceof AppError && error.kind === 'forbidden') {
    return <Result status="403" title="Access denied" subTitle="You do not have permission to view this information." />;
  }
  return (
    <Result
      status="warning"
      title="The information could not be loaded"
      subTitle={describeError(error)}
      extra={onRetry && <Button onClick={onRetry}>Try again</Button>}
    />
  );
}
