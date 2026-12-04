import { requestStaticFile } from '@/shared/api/httpClient';
import { logger } from '@/shared/logging/logger';
import type { PdfSettings, PdfSettingsFile } from './pdfSettingsModel';
import { parsePdfSettingsFile } from './pdfSettingsParser';

/** Location of the client's PDF configuration, served with the application (replace per client; no rebuild). */
export const PDF_SETTINGS_PATH = '/config/pdf-settings.json';

let settingsFile: Promise<PdfSettingsFile> | null = null;
const images = new Map<string, Promise<string | null>>();

async function readSettingsFile(): Promise<PdfSettingsFile> {
  try {
    const raw = await requestStaticFile(PDF_SETTINGS_PATH, 'json');
    if (raw === null) logger.warn('PDF settings file not found; built-in defaults are used.', { path: PDF_SETTINGS_PATH });
    return parsePdfSettingsFile(raw);
  } catch (error) {
    logger.warn('PDF settings could not be read; built-in defaults are used.', { path: PDF_SETTINGS_PATH, error: String(error) });
    return { exports: {} };
  }
}

/** The parsed configuration file, loaded once per page load (a reload picks up a replaced file). */
export function loadPdfSettingsFile(): Promise<PdfSettingsFile> {
  settingsFile ??= readSettingsFile();
  return settingsFile;
}

function toDataUrl(blob: Blob): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(String(reader.result));
    reader.onerror = () => reject(reader.error ?? new Error('The image could not be read.'));
    reader.readAsDataURL(blob);
  });
}

async function readImage(path: string): Promise<string | null> {
  try {
    const blob = await requestStaticFile(path, 'blob');
    if (blob instanceof Blob && /^image\/(png|jpeg)$/.test(blob.type)) return await toDataUrl(blob);
    logger.warn('PDF image missing or not a PNG/JPEG; it is left out.', { path });
  } catch (error) {
    logger.warn('PDF image could not be loaded; it is left out.', { path, error: String(error) });
  }
  return null;
}

/** An image of the configuration as a data URL for pdfmake (cached); null when missing or invalid. */
export function loadPdfImage(path: string | null): Promise<string | null> {
  if (!path) return Promise.resolve(null);
  if (!images.has(path)) images.set(path, readImage(path));
  return images.get(path)!;
}

/** Header images of the given settings, loaded in parallel. */
export async function loadHeaderImages(settings: PdfSettings): Promise<PdfHeaderImages> {
  const [logo, background, accent] = await Promise.all([
    loadPdfImage(settings.company.logo), loadPdfImage(settings.header.backgroundImage), loadPdfImage(settings.header.accentImage),
  ]);
  return { logo, background, accent };
}

export interface PdfHeaderImages {
  readonly logo: string | null;
  readonly background: string | null;
  readonly accent: string | null;
}
