import { Card, Descriptions } from 'antd';
import { appConfig } from '@/config/env';

/** Connection details of this client, useful when reporting issues. */
export function EnvironmentCard() {
  return (
    <Card title="Environment">
      <Descriptions
        column={1}
        size="small"
        items={[
          { key: 'mode', label: 'Mode', children: appConfig.mode },
          { key: 'api', label: 'API endpoint', children: appConfig.apiBaseUrl },
          { key: 'version', label: 'Client version', children: __APP_VERSION__ },
        ]}
      />
    </Card>
  );
}
