/**
 * PDF export settings (next_step.md 2026-11-21): company identity, page layout and the first-page header. The values
 * come from the client's `public/config/pdf-settings.json`; nothing client-specific is hard-coded in components.
 */

export type PaperSize = 'A4' | 'A5';
export type PageOrientation = 'portrait' | 'landscape';
export type HeaderLayout = 'logo-left' | 'logo-right' | 'centered';

/** Paper sizes in millimetres (portrait). */
export const PAPER_SIZES_MM: Readonly<Record<PaperSize, { readonly width: number; readonly height: number }>> = {
  A4: { width: 210, height: 297 },
  A5: { width: 148, height: 210 },
};

export interface PageMarginsMm {
  readonly top: number;
  readonly right: number;
  readonly bottom: number;
  readonly left: number;
}

export interface PdfPageSettings {
  readonly size: PaperSize;
  readonly orientation: PageOrientation;
  readonly marginsMm: PageMarginsMm;
}

export interface PdfTaxId {
  readonly label: string;
  readonly value: string;
}

export interface PdfCompany {
  readonly name: string;
  /** Same-origin path of a PNG or JPEG, e.g. `/branding/logo.png`. */
  readonly logo: string | null;
  readonly addressLines: readonly string[];
  readonly phone: string | null;
  readonly email: string | null;
  readonly website: string | null;
  readonly taxId: PdfTaxId | null;
  /** Further lines printed under the contact details (e.g. a licence number). */
  readonly extraLines: readonly string[];
}

export interface PdfHeaderShow {
  readonly name: boolean;
  readonly address: boolean;
  readonly contact: boolean;
  readonly taxId: boolean;
}

export interface PdfHeaderSettings {
  /** The header is printed on the first page only. */
  readonly visible: boolean;
  readonly layout: HeaderLayout;
  readonly heightMm: number;
  readonly backgroundColor: string | null;
  /** Same-origin PNG/JPEG covering the whole header band. */
  readonly backgroundImage: string | null;
  /** Small mark in the corner opposite the logo. */
  readonly accentImage: string | null;
  readonly logoWidthMm: number;
  readonly detailsWidthMm: number;
  readonly textColor: string;
  readonly fontSize: number;
  readonly show: PdfHeaderShow;
}

export interface PdfFooterSettings {
  /** Placeholders: `{year}`, `{company}`. Empty = no footer text. */
  readonly text: string;
  readonly pageNumbers: boolean;
}

export interface PdfSettings {
  readonly company: PdfCompany;
  readonly page: PdfPageSettings;
  readonly header: PdfHeaderSettings;
  readonly footer: PdfFooterSettings;
}

/** Partial settings: what the JSON file, an export's `exports.<key>` entry or a component may override. */
export interface PdfOverrides {
  readonly page?: Partial<Omit<PdfPageSettings, 'marginsMm'>> & { readonly marginsMm?: Partial<PageMarginsMm> };
  readonly header?: Partial<Omit<PdfHeaderSettings, 'show'>> & { readonly show?: Partial<PdfHeaderShow> };
  readonly footer?: Partial<PdfFooterSettings>;
}

/** The parsed configuration file: company, defaults and per-export overrides keyed by export name (e.g. `users`). */
export interface PdfSettingsFile extends PdfOverrides {
  readonly company?: Partial<PdfCompany>;
  readonly exports: Readonly<Record<string, PdfOverrides>>;
}

/** Width of the printable area (paper width for the orientation minus the left and right margins), in millimetres. */
export function printableWidthMm(page: PdfPageSettings): number {
  const paper = PAPER_SIZES_MM[page.size];
  const width = page.orientation === 'landscape' ? paper.height : paper.width;
  return width - page.marginsMm.left - page.marginsMm.right;
}

/**
 * Built-in fallback when the configuration file is missing or invalid: no header band (the company name is printed
 * above the report instead), A4 landscape – the same output as before the configurable PDF settings existed.
 */
export const FALLBACK_PDF_SETTINGS: PdfSettings = {
  company: { name: 'NEXORA', logo: null, addressLines: [], phone: null, email: null, website: null, taxId: null, extraLines: [] },
  page: { size: 'A4', orientation: 'landscape', marginsMm: { top: 11, right: 11, bottom: 14, left: 11 } },
  header: {
    visible: false, layout: 'logo-left', heightMm: 24, backgroundColor: null, backgroundImage: null, accentImage: null,
    logoWidthMm: 40, detailsWidthMm: 80, textColor: '#1B2533', fontSize: 9,
    show: { name: true, address: true, contact: true, taxId: true },
  },
  footer: { text: '© {year} {company}. All rights reserved.', pageNumbers: true },
};
