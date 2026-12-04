import { QuestionCircleOutlined } from '@ant-design/icons';
import { Button, Tooltip } from 'antd';
import { useState } from 'react';
import { useLocation } from 'react-router';
import { helpForRoute } from '../helpRegistry';
import { ScreenHelpDrawer } from './ScreenHelpDrawer';

/**
 * Help icon of a menu screen, placed next to the page title (PageHeader `titleExtra`). It finds the help of the
 * current route in the registry and renders nothing on pages that are not menu screens.
 */
export function ScreenHelpButton() {
  const help = helpForRoute(useLocation().pathname);
  const [open, setOpen] = useState(false);
  if (!help) return null;
  return (
    <>
      <Tooltip title="Help for this screen">
        <Button type="text" shape="circle" aria-label={`Help for ${help.screen}`} aria-haspopup="dialog" icon={<QuestionCircleOutlined />} onClick={() => setOpen(true)} />
      </Tooltip>
      <ScreenHelpDrawer help={help} open={open} onClose={() => setOpen(false)} />
    </>
  );
}
