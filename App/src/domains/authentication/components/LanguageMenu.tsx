import { CheckOutlined } from '@ant-design/icons';
import { Dropdown } from 'antd';
import { useState } from 'react';
import { u } from '@/shared/layout/referenceScale';

/** Languages of the application. The texts exist in English only; a further language needs its translations first. */
const LANGUAGES = [{ key: 'en-US', label: 'English (US)' }] as const;

type LanguageKey = (typeof LANGUAGES)[number]['key'];

/** Language choice of the sign-in page. */
export function LanguageMenu() {
  const [selected, setSelected] = useState<LanguageKey>(LANGUAGES[0].key);
  const [open, setOpen] = useState(false);
  const current = LANGUAGES.find(({ key }) => key === selected) ?? LANGUAGES[0];
  const items = LANGUAGES.map(({ key, label }) => ({ key, label, extra: key === selected ? <CheckOutlined /> : null, onClick: () => setSelected(key) }));
  return (
    <Dropdown trigger={['click']} placement="bottomRight" open={open} onOpenChange={setOpen} menu={{ items, selectable: true, selectedKeys: [selected] }}>
      <button type="button" aria-label={`Language: ${current.label}`} aria-haspopup="menu" aria-expanded={open}
        className="flex cursor-pointer items-center rounded-md hover:bg-canvas focus-visible:outline-2 focus-visible:outline-brand-primary" style={{ gap: u(7), padding: `${u(4)} ${u(8)}` }}>
        {current.label}
        <svg viewBox="0 0 8 5" aria-hidden="true" className={`transition-transform duration-150 ${open ? 'rotate-180' : ''}`} style={{ width: u(8), height: u(5) }}><path d="M0 0h8L4 5z" fill="#4b5270" /></svg>
      </button>
    </Dropdown>
  );
}
