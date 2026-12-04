import { Button, Result } from 'antd';
import { useNavigate } from 'react-router';

/** Shown for a 403 (missing permission). There is no retry and no refresh (IdentityAndAuthentication.md §1.7). */
export default function AccessDeniedPage() {
  const navigate = useNavigate();
  return (
    <Result
      status="403"
      title="Access denied"
      subTitle="You do not have permission to open this page or perform this action. Contact your administrator if you need access."
      extra={<Button type="primary" onClick={() => void navigate('/')}>Back to overview</Button>}
    />
  );
}
