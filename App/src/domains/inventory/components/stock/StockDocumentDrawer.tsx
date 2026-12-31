import { Alert, Button, Drawer, Form, Popconfirm, Skeleton, Space } from 'antd';
import type { FormInstance } from 'antd';
import { useEffect, useState } from 'react';
import { usePermissions } from '@/domains/authentication/hooks/permissionsContext';
import { initialTableQuery } from '@/shared/components/data-table';
import { LoadError } from '@/shared/components/LoadError';
import { applyFieldErrors } from '@/shared/errors/errorDetails';
import { useAction } from '@/shared/hooks/useAction';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import { useDrawerSize } from '@/shared/layout/useViewport';
import type { UnitOption } from '../../models/inventoryModels';
import { StockPermissions, type StockDocument, type StockPreview } from '../../models/stockModels';
import { stockDocumentService, stockService } from '../../services/stockService';
import { CountPanel } from './CountPanel';
import type { StockDocumentConfig } from './documentTypes';
import { fromDocument, toInput, type DocumentForm } from './stockDocumentInput';
import { DocumentFields } from './StockDocumentForm';
import type { LineChoices } from './StockLineFields';
import { DocumentFacts, DocumentLines, PreviewResult } from './StockDocumentView';

interface StockDocumentDrawerProps {
  readonly config: StockDocumentConfig;
  readonly documentId: string | null;
  readonly units: readonly UnitOption[];
  readonly onClose: () => void;
  readonly onChanged: () => void;
  readonly onOpen: (documentId: string) => void;
}

const OPEN_LOTS = initialTableQuery({ pageSize: 100, filters: { status: 'Open' } });

/** The document (none when new) and the branch's masters and open lots for the line grid. */
function useDrawerData(config: StockDocumentConfig, documentId: string | null, unitId: string | undefined) {
  const document = useAsyncData((signal) => (documentId ? stockDocumentService.get(config.type, documentId, signal) : Promise.resolve(null)), [config.type, documentId]);
  const choices = useAsyncData(async (signal): Promise<LineChoices | null> => {
    if (!unitId) return null;
    const [options, lots] = await Promise.all([stockService.formOptions(unitId, signal), stockService.lots(OPEN_LOTS, unitId, signal)]);
    return { options, lots: lots.items };
  }, [unitId]);
  return { document, choices };
}

interface DraftActionsProps {
  readonly config: StockDocumentConfig;
  readonly document: StockDocument | null;
  readonly form: FormInstance<DocumentForm>;
  readonly onSaved: (saved: StockDocument) => void;
  readonly onPreview: (preview: StockPreview | null) => void;
}

/** Save (create / update), preview and the type's action (post, dispatch, submit) of a draft. */
function DraftActions({ config, document, form, onSaved, onPreview }: DraftActionsProps) {
  const { run, busy } = useAction();
  const { has } = usePermissions();
  const values = async () => toInput(await form.validateFields(), config);
  const save = () => void run(async () => {
    const input = await values();
    return document ? stockDocumentService.update(document, input) : stockDocumentService.create(config.type, input);
  }, { success: 'Draft saved.', onError: (e) => applyFieldErrors(form, e) }).then((r) => r && onSaved(r));
  const preview = () => void run(async () => stockDocumentService.preview(config.type, await values())).then((r) => onPreview(r ?? null));
  const act = () => document && config.action && void run(() => stockDocumentService.act(document, config.action!.key), { success: `${config.action.label} done.` }).then((r) => r && onSaved(r));
  return (
    <Space wrap>
      <Button onClick={preview} loading={busy}>Preview</Button>
      <Button type="primary" onClick={save} loading={busy}>Save draft</Button>
      {document && config.action && has(config.action.permission) && <Popconfirm title={`${config.action.label} ${config.noun} ${document.draftRef}?`} onConfirm={act}><Button type="primary" loading={busy}>{config.action.label}</Button></Popconfirm>}
    </Space>
  );
}

/** Receive (target branch of a dispatched transfer) and cancel (draft or open count). */
function StateActions({ config, document, onSaved }: { readonly config: StockDocumentConfig; readonly document: StockDocument; readonly onSaved: (d: StockDocument) => void }) {
  const { run, busy } = useAction();
  const { has } = usePermissions();
  const act = (action: string, label: string) => void run(() => stockDocumentService.act(document, action), { success: `${label} done.` }).then((r) => r && onSaved(r));
  const canCancel = (document.status === 'Draft' || document.status === 'Open') && has(config.createPermission);
  return (
    <Space>
      {document.status === 'Dispatched' && has(StockPermissions.transferReceive) && <Popconfirm title="Receive the stock at the target location?" onConfirm={() => act('receive', 'Receipt')}><Button type="primary" loading={busy}>Receive</Button></Popconfirm>}
      {canCancel && <Popconfirm title={`Cancel ${config.noun} ${document.draftRef}?`} onConfirm={() => act('cancel', 'Cancel')}><Button danger loading={busy}>Cancel {config.noun}</Button></Popconfirm>}
    </Space>
  );
}

function DrawerBody({ config, document, units, choices, form, onSaved }: {
  readonly config: StockDocumentConfig; readonly document: StockDocument | null; readonly units: readonly UnitOption[]; readonly choices: LineChoices | null;
  readonly form: FormInstance<DocumentForm>; readonly onSaved: (d: StockDocument) => void;
}) {
  const [preview, setPreview] = useState<StockPreview | null>(null);
  const canCreate = usePermissions().has(config.createPermission);
  const editable = (!document || document.status === 'Draft') && canCreate;
  return (
    <div className="flex flex-col gap-4">
      {document && <DocumentFacts document={document} />}
      {document?.rejectionReason && <Alert type="error" showIcon message={`Rejected: ${document.rejectionReason}`} />}
      {editable && <Form form={form} layout="vertical"><DocumentFields config={config} units={units} choices={choices} form={form} locked={document !== null} /></Form>}
      {editable && <DraftActions config={config} document={document} form={form} onSaved={onSaved} onPreview={setPreview} />}
      {preview && <PreviewResult preview={preview} />}
      {document && document.status === 'Open' && config.type === 'Count' && <CountPanel count={document} lots={choices?.lots ?? []} onChanged={() => onSaved(document)} />}
      {document && !editable && <DocumentLines document={document} canSeeCost={choices?.options.canSeeCost ?? false} />}
      {document && <StateActions config={config} document={document} onSaved={onSaved} />}
    </div>
  );
}

/** A stock document of one type: draft with server preview, then its action; read-only once posted (StockManagement.md §1.5–§1.11). */
export function StockDocumentDrawer({ config, documentId, units, onClose, onChanged, onOpen }: StockDocumentDrawerProps) {
  const [form] = Form.useForm<DocumentForm>();
  const unitId = Form.useWatch<string | undefined>('unitId', form);
  const { document, choices } = useDrawerData(config, documentId, unitId);
  const current = document.state.data ?? null;
  useEffect(() => form.setFieldsValue(current ? fromDocument(current) : { unitId: units.find((u) => u.active)?.id ?? '', lines: [] }), [form, current, units]);
  const saved = (d: StockDocument) => { onChanged(); if (d.id !== documentId) onOpen(d.id); else void document.reload(); };
  const body = () => {
    if (document.state.phase === 'failed') return <LoadError error={document.state.error} onRetry={() => void document.reload()} />;
    if (documentId && !current) return <Skeleton active />;
    return <DrawerBody config={config} document={current} units={units} choices={choices.state.data ?? null} form={form} onSaved={saved} />;
  };
  return (
    <Drawer open title={current ? `${config.title}: ${current.number ?? current.draftRef}` : `New ${config.noun}`} onClose={onClose} size={useDrawerSize(1100)} destroyOnHidden>
      {body()}
    </Drawer>
  );
}
