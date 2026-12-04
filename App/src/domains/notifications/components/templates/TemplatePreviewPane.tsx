import { Alert, Card, Spin, Typography } from 'antd';
import { describeError } from '@/shared/errors/errorDetails';
import { useTemplatePreview } from '../../hooks/useTemplatePreview';
import type { NotificationChannel, TemplateText } from '../../models/notificationModels';

interface Props {
  readonly typeCode: string;
  readonly channel: NotificationChannel;
  readonly text: TemplateText;
}

/** Rendered draft: subject / title, plain text and the HTML body in a sandboxed frame (no scripts, no same-origin access). */
export function TemplatePreviewPane({ typeCode, channel, text }: Props) {
  const state = useTemplatePreview(typeCode, channel, text);
  if (state.phase === 'failed') return <Alert type="warning" showIcon message="The template cannot be previewed" description={describeError(state.error)} />;
  const preview = state.data;
  const heading = channel === 'Email' ? preview?.subject : preview?.title;
  return (
    <Spin spinning={state.phase === 'loading'}>
      <Card size="small" title={heading ?? 'Preview'}>
        <Typography.Paragraph className="whitespace-pre-wrap">{preview?.bodyText}</Typography.Paragraph>
        {preview?.bodyHtml && <iframe title="HTML preview" sandbox="" srcDoc={preview.bodyHtml} className="h-48 w-full rounded border border-line bg-white" />}
      </Card>
    </Spin>
  );
}