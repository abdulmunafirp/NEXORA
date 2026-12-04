import { App, Button, Drawer, Form, Input, Skeleton, Space, Tag, Typography } from 'antd';
import { useState } from 'react';
import { LoadError } from '@/shared/components/LoadError';
import { useAction } from '@/shared/hooks/useAction';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import type { NotificationChannel, TemplateDetail, TemplateText } from '../../models/notificationModels';
import { notificationService } from '../../services/notificationService';
import { TemplatePreviewPane } from './TemplatePreviewPane';

interface Props {
  readonly typeCode: string;
  readonly channel: NotificationChannel;
  readonly canConfigure: boolean;
  readonly onClose: () => void;
  readonly onChanged: () => void;
}

interface EditorProps {
  readonly detail: TemplateDetail;
  readonly canConfigure: boolean;
  readonly onSaved: (detail: TemplateDetail) => void;
}

function TextFields({ channel, readOnly }: { readonly channel: NotificationChannel; readonly readOnly: boolean }) {
  return (
    <>
      {channel === 'Email'
        ? <Form.Item name="subject" label="Subject" rules={[{ required: true }]}><Input maxLength={200} readOnly={readOnly} /></Form.Item>
        : <Form.Item name="title" label="Title" rules={[{ required: true }]}><Input maxLength={200} readOnly={readOnly} /></Form.Item>}
      <Form.Item name="bodyText" label="Text" rules={[{ required: true }]}><Input.TextArea autoSize={{ minRows: 4, maxRows: 10 }} maxLength={8000} readOnly={readOnly} /></Form.Item>
      {channel === 'Email' && <Form.Item name="bodyHtml" label="HTML"><Input.TextArea autoSize={{ minRows: 4, maxRows: 10 }} maxLength={8000} readOnly={readOnly} /></Form.Item>}
    </>
  );
}

/** Editable texts with the placeholder list and a live preview; Save stores the company override, Reset removes it. */
function TemplateEditor({ detail, canConfigure, onSaved }: EditorProps) {
  const { modal } = App.useApp();
  const [form] = Form.useForm<TemplateText>();
  const [text, setText] = useState<TemplateText>(detail.effective);
  const { run, busy } = useAction();
  const save = () => void form.validateFields().then((values) => run(() => notificationService.saveTemplate(detail, { ...text, ...values }), { success: 'Template saved for the company.' })).then((d) => d && onSaved(d));
  const reset = () => modal.confirm({
    title: 'Reset to the standard text?', content: 'The company\'s own text of this template is removed.', okText: 'Reset',
    onOk: () => run(() => notificationService.resetTemplate(detail), { success: 'Template reset to the standard text.' }).then((d) => d && onSaved(d)),
  });
  return (
    <div className="flex flex-col gap-4">
      <Space wrap>{detail.placeholders.map((p) => <Tag key={p}>{`{{${p}}}`}</Tag>)}</Space>
      <Form form={form} layout="vertical" initialValues={detail.effective} onValuesChange={(_, all) => setText({ ...text, ...all })}>
        <TextFields channel={detail.channel} readOnly={!canConfigure} />
      </Form>
      <TemplatePreviewPane typeCode={detail.typeCode} channel={detail.channel} text={text} />
      {canConfigure && (
        <Space>
          <Button type="primary" loading={busy} onClick={save}>Save for this company</Button>
          {detail.overridden && <Button onClick={reset}>Reset to standard</Button>}
        </Space>
      )}
    </div>
  );
}

/** One template of the active company (Notifications.md §4): standard text unless the company saved its own. */
export function TemplateDrawer({ typeCode, channel, canConfigure, onClose, onChanged }: Props) {
  const { state, reload } = useAsyncData((signal) => notificationService.template(typeCode, channel, signal), [typeCode, channel]);
  const detail = state.data;
  const body = () => {
    if (state.phase === 'failed' && !detail) return <LoadError error={state.error} onRetry={() => void reload()} />;
    if (!detail) return <Skeleton active />;
    return <TemplateEditor key={`${detail.rowVersion ?? 'standard'}:${detail.overridden}`} detail={detail} canConfigure={canConfigure} onSaved={() => { void reload(); onChanged(); }} />;
  };
  return (
    <Drawer open width={720} onClose={onClose} destroyOnHidden
      title={detail ? <Space>{detail.typeTitle}<Tag>{channel === 'Email' ? 'Email' : 'In-app'}</Tag>{detail.overridden && <Tag color="blue">Company text</Tag>}</Space> : 'Template'}>
      {detail?.mandatory && <Typography.Paragraph type="secondary">Security notification – always sent, users cannot switch it off.</Typography.Paragraph>}
      {body()}
    </Drawer>
  );
}