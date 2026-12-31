import { MenuOutlined } from '@ant-design/icons';
import { Button, Layout } from 'antd';
import { OrganizationSwitcher } from '@/domains/profile/components/OrganizationSwitcher';

/** Phone header: navigation button and organisation. Larger screens have no header; logo and name are in the navigation. */
export function AppHeader({ onOpenNavigation }: { readonly onOpenNavigation: () => void }) {
  return (
    <Layout.Header className="flex shrink-0 items-center justify-between gap-2 border-b border-line" style={{ paddingInline: 12 }}>
      <Button type="text" aria-label="Open navigation" icon={<MenuOutlined />} onClick={onOpenNavigation} />
      <OrganizationSwitcher />
    </Layout.Header>
  );
}
