import { Input, Select } from 'antd';
import { useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { UserPermissions } from '@/domains/users/models/userPermissions';
import { userService } from '@/domains/users/services/userService';
import { initialTableQuery } from '@/shared/components/data-table';
import { describeError } from '@/shared/errors/errorDetails';
import { logger } from '@/shared/logging/logger';

interface UserFilterSelectProps {
  readonly value?: string;
  readonly onChange?: (value: string | undefined) => void;
}

type Option = { readonly value: string; readonly label: string };

/** Searches users by name, username or email (needs `admin.user.view`). */
function useUserOptions() {
  const [options, setOptions] = useState<readonly Option[]>([]);
  const [loading, setLoading] = useState(false);
  const search = async (text: string) => {
    if (text.trim().length < 2) return;
    setLoading(true);
    try {
      const page = await userService.search(initialTableQuery({ search: text }));
      setOptions(page.items.map((u) => ({ value: u.id, label: `${u.displayName} (${u.username})` })));
    } catch (error) {
      logger.warn('User search for the audit filter failed.', { error: describeError(error) });
    } finally {
      setLoading(false);
    }
  };
  return { options, loading, search };
}

/** Acting user filter: a user search with `admin.user.view`, otherwise the user id as text. */
export function UserFilterSelect({ value, onChange }: UserFilterSelectProps) {
  const canSearch = usePermissions().has(UserPermissions.view);
  const { options, loading, search } = useUserOptions();
  if (!canSearch) {
    return <Input value={value ?? ''} onChange={(e) => onChange?.(e.target.value || undefined)} placeholder="User id" allowClear />;
  }
  return (
    <Select
      showSearch={{ filterOption: false, onSearch: (text) => void search(text) }}
      allowClear
      value={value}
      onChange={(id?: string) => onChange?.(id)}
      options={[...options]}
      loading={loading}
      placeholder="Type 2+ letters of a name"
      notFoundContent={null}
    />
  );
}
