import { logger } from '@/shared/logging/logger';
import type {
  HeaderLayout,
  PageOrientation,
  PaperSize,
  PdfCompany,
  PdfHeaderSettings,
  PdfOverrides,
  PdfSettingsFile,
} from './pdfSettingsModel';

/**
 * Validates the client's `pdf-settings.json` (untrusted input): every field is type-checked; a wrong value is
 * dropped with a warning so the default applies, and the export still works. Image paths must be same-origin PNG or
 * JPEG files (`/branding/logo.png`), so the configuration cannot make the browser load anything from elsewhere.
 */

type Raw = Readonly<Record<string, unknown>>;

const IMAGE_PATH = /^\/(?!\/)[\w./-]+\.(png|jpe?g)$/i;
const COLOR = /^#[0-9a-f]{6}$/i;

function isRecord(value: unknown): value is Raw {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function warn(field: string): undefined {
  logger.warn('Ignored an invalid PDF setting; the default is used.', { field });
  return undefined;
}

/** Keeps only the keys that have a value (exactOptionalPropertyTypes: optional keys must be absent, not undefined). */
function defined<T extends object>(values: { readonly [K in keyof T]: T[K] | undefined }): Partial<T> {
  return Object.fromEntries(Object.entries(values).filter(([, v]) => v !== undefined)) as Partial<T>;
}

function text(raw: Raw, key: string, max = 200): string | undefined {
  const value = raw[key];
  if (value === undefined) return undefined;
  return typeof value === 'string' && value.trim().length > 0 && value.length <= max ? value.trim() : warn(key);
}

function nullableText(raw: Raw, key: string): string | null | undefined {
  return raw[key] === null ? null : text(raw, key);
}

function lines(raw: Raw, key: string): readonly string[] | undefined {
  const value = raw[key];
  if (value === undefined) return undefined;
  const valid = Array.isArray(value) && value.length <= 10 && value.every((v) => typeof v === 'string' && v.length <= 200);
  return valid ? (value as string[]).map((v) => v.trim()).filter(Boolean) : warn(key);
}

function number(raw: Raw, key: string, min: number, max: number): number | undefined {
  const value = raw[key];
  if (value === undefined) return undefined;
  return typeof value === 'number' && Number.isFinite(value) && value >= min && value <= max ? value : warn(key);
}

function flag(raw: Raw, key: string): boolean | undefined {
  const value = raw[key];
  if (value === undefined) return undefined;
  return typeof value === 'boolean' ? value : warn(key);
}

function choice<T extends string>(raw: Raw, key: string, allowed: readonly T[]): T | undefined {
  const value = raw[key];
  if (value === undefined) return undefined;
  return allowed.includes(value as T) ? (value as T) : warn(key);
}

function imagePath(raw: Raw, key: string): string | null | undefined {
  const value = raw[key];
  if (value === undefined) return undefined;
  if (value === null) return null;
  return typeof value === 'string' && IMAGE_PATH.test(value) && !value.includes('..') ? value : warn(key);
}

function color(raw: Raw, key: string): string | null | undefined {
  const value = raw[key];
  if (value === undefined) return undefined;
  if (value === null) return null;
  return typeof value === 'string' && COLOR.test(value) ? value : warn(key);
}

function section(raw: Raw, key: string): Raw {
  const value = raw[key];
  return isRecord(value) ? value : {};
}

function taxId(raw: Raw): PdfCompany['taxId'] | undefined {
  const value = raw['taxId'];
  if (value === undefined) return undefined;
  if (value === null) return null;
  const label = isRecord(value) ? text(value, 'label', 40) : undefined;
  const id = isRecord(value) ? text(value, 'value', 60) : undefined;
  return label && id ? { label, value: id } : warn('taxId');
}

function parseCompany(raw: Raw): Partial<PdfCompany> {
  return defined<PdfCompany>({
    name: text(raw, 'name'),
    logo: imagePath(raw, 'logo'),
    addressLines: lines(raw, 'addressLines'),
    phone: nullableText(raw, 'phone'),
    email: nullableText(raw, 'email'),
    website: nullableText(raw, 'website'),
    taxId: taxId(raw),
    extraLines: lines(raw, 'extraLines'),
  });
}

function parsePage(raw: Raw): NonNullable<PdfOverrides['page']> {
  const margins = section(raw, 'marginsMm');
  const marginsMm = defined({
    top: number(margins, 'top', 0, 60), right: number(margins, 'right', 0, 60),
    bottom: number(margins, 'bottom', 0, 60), left: number(margins, 'left', 0, 60),
  });
  return {
    ...defined({ size: choice<PaperSize>(raw, 'size', ['A4', 'A5']), orientation: choice<PageOrientation>(raw, 'orientation', ['portrait', 'landscape']) }),
    ...(Object.keys(marginsMm).length > 0 ? { marginsMm } : {}),
  };
}

function parseHeader(raw: Raw): NonNullable<PdfOverrides['header']> {
  const show = section(raw, 'show');
  const showValues = defined({ name: flag(show, 'name'), address: flag(show, 'address'), contact: flag(show, 'contact'), taxId: flag(show, 'taxId') });
  const values = defined<Omit<PdfHeaderSettings, 'show'>>({
    visible: flag(raw, 'visible'), layout: choice<HeaderLayout>(raw, 'layout', ['logo-left', 'logo-right', 'centered']),
    heightMm: number(raw, 'heightMm', 10, 120), backgroundColor: color(raw, 'backgroundColor'),
    backgroundImage: imagePath(raw, 'backgroundImage'), accentImage: imagePath(raw, 'accentImage'),
    logoWidthMm: number(raw, 'logoWidthMm', 5, 120), detailsWidthMm: number(raw, 'detailsWidthMm', 30, 200),
    textColor: color(raw, 'textColor') ?? undefined, fontSize: number(raw, 'fontSize', 5, 16),
  });
  return { ...values, ...(Object.keys(showValues).length > 0 ? { show: showValues } : {}) };
}

/** Page, header and footer overrides of one level (file defaults or one `exports.<key>` entry). */
export function parseOverrides(raw: Raw): PdfOverrides {
  const footer = section(raw, 'footer');
  const footerValues = defined({ text: raw['footer'] !== undefined && footer['text'] === '' ? '' : text(footer, 'text'), pageNumbers: flag(footer, 'pageNumbers') });
  return {
    ...(isRecord(raw['page']) ? { page: parsePage(section(raw, 'page')) } : {}),
    ...(isRecord(raw['header']) ? { header: parseHeader(section(raw, 'header')) } : {}),
    ...(Object.keys(footerValues).length > 0 ? { footer: footerValues } : {}),
  };
}

/** The whole configuration file; anything that is not an object yields an empty file (all defaults). */
export function parsePdfSettingsFile(value: unknown): PdfSettingsFile {
  if (!isRecord(value)) {
    return { exports: {} };
  }
  const exports = Object.fromEntries(Object.entries(section(value, 'exports')).filter(([, v]) => isRecord(v)).map(([k, v]) => [k, parseOverrides(v as Raw)]));
  return { ...parseOverrides(value), company: parseCompany(section(value, 'company')), exports };
}
