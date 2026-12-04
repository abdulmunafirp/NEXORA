import type { PdfOverrides, PdfSettings, PdfSettingsFile } from './pdfSettingsModel';
import { FALLBACK_PDF_SETTINGS } from './pdfSettingsModel';

/** Applies one level of overrides on top of complete settings (page margins and header `show` merge field by field). */
function apply(base: PdfSettings, overrides: PdfOverrides | undefined): PdfSettings {
  if (!overrides) return base;
  return {
    company: base.company,
    page: { ...base.page, ...overrides.page, marginsMm: { ...base.page.marginsMm, ...overrides.page?.marginsMm } },
    header: { ...base.header, ...overrides.header, show: { ...base.header.show, ...overrides.header?.show } },
    footer: { ...base.footer, ...overrides.footer },
  };
}

/**
 * The effective settings of one export. Precedence (lowest first): built-in fallback → the file's defaults → the
 * component's own overrides (e.g. a wide report asking for landscape) → the file's `exports.<exportKey>` entry, so a
 * client can always change any export without a code change.
 */
export function resolvePdfSettings(file: PdfSettingsFile, exportKey: string, componentOverrides?: PdfOverrides): PdfSettings {
  const withCompany: PdfSettings = { ...FALLBACK_PDF_SETTINGS, company: { ...FALLBACK_PDF_SETTINGS.company, ...file.company } };
  return apply(apply(apply(withCompany, file), componentOverrides), file.exports[exportKey]);
}

/** Export key from a title, e.g. "Audit log" → "audit-log" (used when an export does not name its key). */
export function toExportKey(title: string): string {
  return title.trim().toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/(^-|-$)/g, '');
}
