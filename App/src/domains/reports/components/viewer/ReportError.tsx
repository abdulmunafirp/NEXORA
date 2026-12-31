import { Alert, Button, Result } from 'antd';
import { AppError } from '@/shared/errors/AppError';
import { LoadError } from '@/shared/components/LoadError';
import { isNotReady } from '../../hooks/useReportData';
import { NOT_READY_MAX_TRIES, NOT_READY_RETRY_MS } from '../../models/reportModels';

interface ReportErrorProps {
  readonly error: unknown;
  readonly waiting: boolean;
  readonly tries: number;
  readonly onRetry: () => void;
}

/** The company's reporting data is still loading: automatic retries, then a Retry button. */
export function NotReady({ waiting, tries, onRetry }: Omit<ReportErrorProps, 'error'>) {
  if (waiting) {
    return (
      <Alert type="info" showIcon message="Reporting data is still being prepared"
        description={`The report is tried again automatically in ${NOT_READY_RETRY_MS / 1000} seconds (attempt ${tries + 1} of ${NOT_READY_MAX_TRIES}).`} />
    );
  }
  return (
    <Result status="info" title="Reporting data is still being prepared" subTitle="The company's reporting data is being loaded or upgraded. Try again in a moment."
      extra={<Button onClick={onRetry}>Retry</Button>} />
  );
}

/** Field messages of a 400 shown under the parameter bar. */
function Invalid({ error }: { readonly error: AppError }) {
  const items = error.errors.length > 0 ? error.errors.map((e) => e.message) : [error.message];
  return <Alert type="error" showIcon message="Check the parameters" description={<ul className="m-0 pl-4">{items.map((m) => <li key={m}>{m}</li>)}</ul>} />;
}

/**
 * Failure of a report request (plan §2.1): 503 → "still being prepared" with automatic retries, 413 → narrow the range,
 * 400 → the field messages, 403 → access denied, anything else → the message and Try again.
 */
export function ReportError({ error, waiting, tries, onRetry }: ReportErrorProps) {
  if (isNotReady(error)) return <NotReady waiting={waiting} tries={tries} onRetry={onRetry} />;
  if (error instanceof AppError && error.status === 413) {
    return <Alert type="warning" showIcon message="Too many lines for the screen" description={`${error.message} Background exports arrive with a later release.`} />;
  }
  if (error instanceof AppError && error.status === 400) return <Invalid error={error} />;
  return <LoadError error={error} onRetry={onRetry} />;
}
