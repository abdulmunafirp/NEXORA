import { Button, Result } from 'antd';
import { Component, type ErrorInfo, type ReactNode } from 'react';
import { logger } from '@/shared/logging/logger';

interface ErrorBoundaryProps {
  readonly children: ReactNode;
}

interface ErrorBoundaryState {
  readonly hasError: boolean;
}

/** Catches rendering errors anywhere below it, logs them and shows a recovery screen instead of a blank page. */
export class ErrorBoundary extends Component<ErrorBoundaryProps, ErrorBoundaryState> {
  override state: ErrorBoundaryState = { hasError: false };

  static getDerivedStateFromError(): ErrorBoundaryState {
    return { hasError: true };
  }

  override componentDidCatch(error: Error, info: ErrorInfo): void {
    logger.error('Unhandled rendering error.', { message: error.message, componentStack: info.componentStack });
  }

  override render(): ReactNode {
    if (!this.state.hasError) {
      return this.props.children;
    }
    return (
      <Result
        status="error"
        title="Something went wrong"
        subTitle="An unexpected error occurred while displaying this page."
        extra={<Button type="primary" onClick={() => window.location.reload()}>Reload page</Button>}
      />
    );
  }
}
