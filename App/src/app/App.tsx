import { App as AntApp } from 'antd';
import { AuthProvider } from '@/domains/authentication/hooks/AuthProvider';
import { PermissionsProvider } from '@/domains/authentication/hooks/PermissionsProvider';
import { DisplayPreferencesProvider } from '@/domains/settings/hooks/DisplayPreferencesProvider';
import { ErrorBoundary } from '@/shared/errors/ErrorBoundary';
import { ThemeProvider } from '@/shared/theme/ThemeProvider';
import { AppRouter } from './router/AppRouter';

export function App() {
  return (
    <ErrorBoundary>
      <ThemeProvider>
        <AntApp>
          <AuthProvider>
            <PermissionsProvider>
              <DisplayPreferencesProvider>
                <AppRouter />
              </DisplayPreferencesProvider>
            </PermissionsProvider>
          </AuthProvider>
        </AntApp>
      </ThemeProvider>
    </ErrorBoundary>
  );
}
