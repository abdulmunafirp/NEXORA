import { Drawer, Skeleton } from 'antd';
import { LoadError } from '@/shared/components/LoadError';
import { useDrawerSize } from '@/shared/layout/useViewport';
import { useJournal } from '../../hooks/useJournalData';
import { JournalReadOnly } from './JournalReadOnly';

interface JournalViewDrawerProps {
  readonly journalId: string;
  readonly onClose: () => void;
  /** Opens another journal (original ↔ reversal) in the same drawer. */
  readonly onOpen: (journalId: string) => void;
}

/** A journal read-only (lines, totals, GL rows, approval trail) from the general ledger. */
export function JournalViewDrawer({ journalId, onClose, onOpen }: JournalViewDrawerProps) {
  const size = useDrawerSize(1100);
  const { state, reload } = useJournal(journalId);
  const body = () => {
    if (state.phase === 'failed') return <LoadError error={state.error} onRetry={() => void reload()} />;
    if (!state.data) return <Skeleton active paragraph={{ rows: 8 }} />;
    return <JournalReadOnly journal={state.data} onOpen={onOpen} />;
  };
  return (
    <Drawer open title={state.data ? state.data.number ?? state.data.draftNumber : 'Journal'} onClose={onClose} size={size} destroyOnHidden>
      {body()}
    </Drawer>
  );
}
