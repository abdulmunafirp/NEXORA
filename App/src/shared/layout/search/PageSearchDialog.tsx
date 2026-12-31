import { AppstoreOutlined, SearchOutlined } from '@ant-design/icons';
import { Input, Modal } from 'antd';
import { useEffect, useMemo, useState, type KeyboardEvent } from 'react';
import { MENU_ICONS } from '../menuIcons';
import type { ShellNavigation } from '../navigation/useNavigation';
import { searchPages, type PageResult } from './pageSearch';

const LIST_ID = 'page-search-results';
const optionId = (index: number) => `${LIST_ID}-${index}`;
/** The field is the top of the dialog and always has the focus, so it draws no frame of its own. */
const INPUT_STYLE = { padding: '14px 18px', border: 'none', boxShadow: 'none', outline: 'none' } as const;
const DIALOG_STYLES = { container: { padding: 0, overflow: 'hidden' } } as const;

interface ResultRowProps {
  readonly result: PageResult;
  readonly index: number;
  readonly active: boolean;
  readonly onPick: () => void;
  readonly onHover: () => void;
}

function ResultRow({ result, index, active, onPick, onHover }: ResultRowProps) {
  const { title, module } = result;
  return (
    <li id={optionId(index)} role="option" aria-selected={active} onClick={onPick} onMouseMove={onHover}
      className={`flex cursor-pointer items-center gap-3 rounded-md px-3 py-2 ${active ? 'bg-panel-active text-brand-dark' : 'text-ink'}`}>
      <span aria-hidden="true" className="text-base text-ink-muted">{(module.icon && MENU_ICONS[module.icon]) || <AppstoreOutlined />}</span>
      <span className="min-w-0 flex-1 truncate">{title}</span>
      <span className="shrink-0 text-xs text-ink-muted">{module.title}</span>
    </li>
  );
}

/** Search term, matching pages and the highlighted one; arrow keys move the highlight, Enter opens it. */
function useResults(navigation: ShellNavigation, onClose: () => void) {
  const [term, setTerm] = useState('');
  const [active, setActive] = useState(0);
  const results = useMemo(() => searchPages(navigation.modules, term), [navigation.modules, term]);
  useEffect(() => { // braces: newer browsers return a promise here, which React would take for a cleanup function
    void document.getElementById(optionId(active))?.scrollIntoView({ block: 'nearest' });
  }, [active]);
  const pick = (result: PageResult | undefined) => {
    if (!result) return;
    onClose();
    navigation.open(result.route, result.module.key);
  };
  const onKeyDown = (event: KeyboardEvent) => {
    const step = { ArrowDown: 1, ArrowUp: -1 }[event.key];
    if (event.key === 'Enter') pick(results[active]);
    if (!step || results.length === 0) return;
    event.preventDefault();
    setActive((active + step + results.length) % results.length);
  };
  return { term, results, active, setActive, pick, onKeyDown, search: (value: string) => { setTerm(value); setActive(0); } };
}

function PageSearch({ navigation, onClose }: { readonly navigation: ShellNavigation; readonly onClose: () => void }) {
  const { term, results, active, setActive, pick, onKeyDown, search } = useResults(navigation, onClose);
  return (
    <>
      <Input autoFocus size="large" variant="borderless" prefix={<SearchOutlined className="mr-1 text-ink-muted" />} placeholder="Search pages"
        value={term} onChange={(event) => search(event.target.value)} onKeyDown={onKeyDown} style={INPUT_STYLE}
        role="combobox" aria-label="Search pages" aria-expanded aria-controls={LIST_ID} aria-activedescendant={results.length > 0 ? optionId(active) : undefined} />
      <ul id={LIST_ID} role="listbox" aria-label="Pages" className="m-0 max-h-[min(360px,50dvh)] list-none overflow-y-auto border-t border-line p-2">
        {results.map((result, index) => (
          <ResultRow key={result.route} result={result} index={index} active={index === active} onPick={() => pick(result)} onHover={() => setActive(index)} />
        ))}
      </ul>
      {results.length === 0 && <p className="m-0 px-5 pb-5 text-center text-ink-muted">No page found</p>}
      <p className="m-0 border-t border-line bg-canvas px-5 py-2 text-xs text-ink-muted">↑ ↓ to move · Enter to open · Esc to close</p>
    </>
  );
}

interface PageSearchDialogProps {
  readonly navigation: ShellNavigation;
  readonly open: boolean;
  readonly onClose: () => void;
}

/** Search for the pages of the user's menu, opened from the sidebar or with Ctrl+K. */
export function PageSearchDialog({ navigation, open, onClose }: PageSearchDialogProps) {
  return (
    <Modal open={open} onCancel={onClose} footer={null} title={null} closable={false} destroyOnHidden width={560} style={{ top: 96 }} styles={DIALOG_STYLES} aria-label="Search pages">
      <PageSearch navigation={navigation} onClose={onClose} />
    </Modal>
  );
}
