import { Button, Result } from 'antd';
import { useEffect } from 'react';
import { useRouteError } from 'react-router';
import { logger } from '@/shared/logging/logger';

/** Shown when a route fails to load or render (for example a failed lazy chunk). */
export function RouteErrorPage() {
  const error = useRouteError();

  useEffect(() => {
    logger.error('Route failed to load.', { message: error instanceof Error ? error.message : String(error) });
  }, [error]);

  return (
    <Result
      status="error"
      title="This page could not be loaded"
      subTitle="Please reload the page. If the problem continues, contact your administrator."
      extra={<Button type="primary" onClick={() => window.location.reload()}>Reload page</Button>}
    />
  );
}
