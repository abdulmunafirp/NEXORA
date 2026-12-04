import { App as AntApp, ConfigProvider } from 'antd';
import { AuthProvider } from '@/domains/authentication/hooks/AuthProvider';
import { PermissionsProvider } from '@/domains/authentication/hooks/PermissionsProvider';
import { DisplayPreferencesProvider } from '@/domains/settings/hooks/DisplayPreferencesProvider';
import { ErrorBoundary } from '@/shared/errors/ErrorBoundary';
import { appTheme, componentDefaults } from '@/shared/theme/theme';
import { AppRouter } from './router/AppRouter';

export function App() {
  return (
    <ErrorBoundary>
      <ConfigProvider theme={appTheme} {...componentDefaults}>
        <AntApp>
          <AuthProvider>
            <PermissionsProvider>
              <DisplayPreferencesProvider>
                <AppRouter />
              </DisplayPreferencesProvider>
            </PermissionsProvider>
          </AuthProvider>
        </AntApp>
      </ConfigProvider>
    </ErrorBoundary>
  );
}
