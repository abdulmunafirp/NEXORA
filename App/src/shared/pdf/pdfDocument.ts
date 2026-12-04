import type { Content, DynamicContent, Style, StyleDictionary, TDocumentDefinitions } from 'pdfmake/interfaces';
import { firstPageHeader, firstPageSpacer, mm } from './pdfHeader';
import { resolvePdfSettings } from './pdfSettingsMerge';
import type { PdfOverrides, PdfSettings } from './pdfSettingsModel';
import { loadHeaderImages, loadPdfSettingsFile, type PdfHeaderImages } from './pdfSettingsService';

/** What a PDF export provides; page layout, header and footer come from the client's PDF settings. */
export interface PdfDocumentInput {
  /** Key of `exports.<key>` in `pdf-settings.json`, e.g. `users`. */
  readonly exportKey: string;
  readonly title: string;
  readonly content: Content[];
  readonly generatedAt: Date;
  /** The component's own defaults (e.g. landscape for a wide report); the client's `exports.<key>` still wins. */
  readonly overrides?: PdfOverrides;
  readonly defaultStyle?: Style;
  readonly styles?: StyleDictionary;
}

type PdfMakeModule = typeof import('pdfmake/build/pdfmake');

const NO_IMAGES: PdfHeaderImages = { logo: null, background: null, accent: null };

/** Loads pdfmake and its bundled fonts on first use only, so the library is not part of the main bundle. */
async function loadPdfMake(): Promise<PdfMakeModule> {
  const [pdfMakeModule, fontsModule] = await Promise.all([import('pdfmake/build/pdfmake'), import('pdfmake/build/vfs_fonts')]);
  const pdfMake = ((pdfMakeModule as { default?: PdfMakeModule }).default ?? pdfMakeModule) as PdfMakeModule;
  const vfs = (fontsModule as { default?: unknown }).default ?? fontsModule;
  pdfMake.addVirtualFileSystem(vfs as Parameters<PdfMakeModule['addVirtualFileSystem']>[0]);
  return pdfMake;
}

function footer(settings: PdfSettings, generatedAt: Date): DynamicContent | undefined {
  const { text, pageNumbers } = settings.footer;
  if (!text && !pageNumbers) return undefined;
  const line = text.replaceAll('{year}', String(generatedAt.getFullYear())).replaceAll('{company}', settings.company.name);
  const { left, right, bottom } = settings.page.marginsMm;
  return (page, pages) => ({
    columns: [{ text: line, width: '*' }, pageNumbers ? { text: `Page ${page} of ${pages}`, alignment: 'right', width: 'auto' } : { text: '', width: 0 }],
    columnGap: 8,
    margin: [mm(left), Math.max(4, mm(bottom) * 0.3), mm(right), 0],
    fontSize: 8,
    color: '#5B6778',
  });
}

/** Page frame from the settings: size, orientation, margins, first-page-only header, footer on every page. */
function definition(settings: PdfSettings, images: PdfHeaderImages, input: PdfDocumentInput): TDocumentDefinitions {
  const { top, right, bottom, left } = settings.page.marginsMm;
  const spacer = firstPageSpacer(settings);
  const pageFooter = footer(settings, input.generatedAt);
  return {
    pageSize: settings.page.size,
    pageOrientation: settings.page.orientation,
    pageMargins: [mm(left), mm(top), mm(right), mm(bottom)],
    info: { title: input.title, author: settings.company.name, creator: 'NEXORA', producer: 'NEXORA' },
    ...(settings.header.visible ? { background: (page: number, size: { width: number }) => (page === 1 ? firstPageHeader(settings, images, size.width) : null) } : {}),
    content: spacer ? [spacer, ...input.content] : input.content,
    ...(pageFooter ? { footer: pageFooter } : {}),
    ...(input.defaultStyle ? { defaultStyle: input.defaultStyle } : {}),
    ...(input.styles ? { styles: input.styles } : {}),
  };
}

/** The effective settings of an export (exposed so content can adapt, e.g. show the company name without a header). */
export async function pdfSettingsFor(exportKey: string, overrides?: PdfOverrides): Promise<PdfSettings> {
  return resolvePdfSettings(await loadPdfSettingsFile(), exportKey, overrides);
}

/** Builds the PDF with the client's settings and returns it as a Blob. */
export async function createPdf(input: PdfDocumentInput): Promise<Blob> {
  const settings = await pdfSettingsFor(input.exportKey, input.overrides);
  const [images, pdfMake] = await Promise.all([settings.header.visible ? loadHeaderImages(settings) : Promise.resolve(NO_IMAGES), loadPdfMake()]);
  return pdfMake.createPdf(definition(settings, images, input)).getBlob();
}
