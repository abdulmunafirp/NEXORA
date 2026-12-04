import type { AccountGroup, AccountType, StatementClassification } from '../../models/chartModels';
import { AccountDrawer } from './AccountDrawer';
import type { ChartEditor } from './chartEditor';
import { GroupDrawer } from './GroupDrawer';

interface ChartEditorDrawerProps {
  readonly editor: ChartEditor | null;
  readonly types: readonly AccountType[];
  readonly groups: readonly AccountGroup[];
  readonly classifications: readonly StatementClassification[];
  readonly onClose: () => void;
  readonly onSaved: () => void;
}

/** The group or account drawer for the current editor (none when nothing is being edited). */
export function ChartEditorDrawer({ editor, types, groups, classifications, onClose, onSaved }: ChartEditorDrawerProps) {
  if (!editor) return null;
  if (editor.kind === 'group') {
    return <GroupDrawer editor={editor} types={types} onClose={onClose} onSaved={onSaved} />;
  }
  return <AccountDrawer editor={editor} types={types} groups={groups} classifications={classifications} onClose={onClose} onSaved={onSaved} />;
}
