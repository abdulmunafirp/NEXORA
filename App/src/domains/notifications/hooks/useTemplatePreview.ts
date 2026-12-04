import { useEffect, useState } from 'react';
import { useAsyncData } from '@/shared/hooks/useAsyncData';
import type { NotificationChannel, TemplateText } from '../models/notificationModels';
import { notificationService } from '../services/notificationService';

const PREVIEW_DELAY_MS = 400;

/** Preview of the draft text with the type's sample values, refreshed shortly after the user stops typing; nothing is sent. */
export function useTemplatePreview(typeCode: string, channel: NotificationChannel, text: TemplateText) {
  const [draft, setDraft] = useState(text);
  useEffect(() => {
    const timer = window.setTimeout(() => setDraft(text), PREVIEW_DELAY_MS);
    return () => window.clearTimeout(timer);
  }, [text]);
  return useAsyncData((signal) => notificationService.preview(typeCode, channel, draft, signal), [typeCode, channel, draft]).state;
}