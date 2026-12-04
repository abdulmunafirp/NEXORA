import type { Content } from 'pdfmake/interfaces';
import type { PdfSettings } from './pdfSettingsModel';
import type { PdfHeaderImages } from './pdfSettingsService';

/** Millimetres to PDF points. */
export function mm(value: number): number {
  return (value * 72) / 25.4;
}

const ACCENT_MM = 12;
const GAP_BELOW_HEADER_MM = 6;
const LINE_HEIGHT = 1.25;

interface Frame {
  readonly settings: PdfSettings;
  readonly images: PdfHeaderImages;
  readonly pageWidth: number;
  readonly bandHeight: number;
  readonly padding: number;
}

/** Company name, address, contact and extra lines, as configured to be shown. */
function detailLines({ company, header }: PdfSettings): Content[] {
  const lines: Content[] = [];
  if (header.show.name) lines.push({ text: company.name, bold: true });
  if (header.show.address) lines.push(...company.addressLines);
  if (header.show.contact) {
    if (company.phone) lines.push(`Ph : ${company.phone}`);
    if (company.email) lines.push(company.email);
    if (company.website) lines.push(company.website);
  }
  lines.push(...company.extraLines);
  return lines;
}

function taxIdText({ company, header }: PdfSettings): string | null {
  return header.show.taxId && company.taxId ? `${company.taxId.label} : ${company.taxId.value}` : null;
}

/** Centred layout: the same details in at most a few lines (address and contact each joined into one line). */
function compactLines(settings: PdfSettings): Content[] {
  const { company, header } = settings;
  const contact = header.show.contact ? [company.phone && `Ph : ${company.phone}`, company.email, company.website].filter(Boolean).join('   ·   ') : '';
  const tax = taxIdText(settings);
  return [
    ...(header.show.name ? [{ text: company.name, bold: true } as Content] : []),
    ...(header.show.address && company.addressLines.length > 0 ? [company.addressLines.join(' ')] : []),
    ...(contact ? [contact] : []),
    ...company.extraLines,
    ...(tax ? [tax] : []),
  ];
}

/** Share of the band the logo may use in the centred layout (the details sit below it). */
const CENTERED_LOGO_SHARE = 0.5;

function band({ settings, images, pageWidth, bandHeight }: Frame): Content[] {
  const parts: Content[] = [];
  if (settings.header.backgroundColor) {
    parts.push({ canvas: [{ type: 'rect', x: 0, y: 0, w: pageWidth, h: bandHeight, color: settings.header.backgroundColor }], absolutePosition: { x: 0, y: 0 } });
  }
  if (images.background) {
    parts.push({ image: images.background, cover: { width: pageWidth, height: bandHeight, align: 'center', valign: 'top' }, absolutePosition: { x: 0, y: 0 } });
  }
  return parts;
}

/** Left edge of an element of the given width for the layout (`start` = the logo's side). */
function edgeX(frame: Frame, width: number, side: 'start' | 'end'): number {
  const { layout } = frame.settings.header;
  const { left, right } = frame.settings.page.marginsMm;
  if (layout === 'centered' && side === 'start') return (frame.pageWidth - width) / 2;
  const onLeft = (layout === 'logo-right') === (side === 'end');
  return onLeft ? mm(left) : frame.pageWidth - mm(right) - width;
}

function marks(frame: Frame): Content[] {
  const parts: Content[] = [];
  const { logo, accent } = frame.images;
  const logoWidth = mm(frame.settings.header.logoWidthMm);
  const share = frame.settings.header.layout === 'centered' ? CENTERED_LOGO_SHARE : 1;
  if (logo) {
    parts.push({ image: logo, fit: [logoWidth, (frame.bandHeight - 2 * frame.padding) * share], absolutePosition: { x: edgeX(frame, logoWidth, 'start'), y: frame.padding } });
  }
  if (accent) {
    const size = mm(ACCENT_MM);
    parts.push({ image: accent, fit: [size, size], absolutePosition: { x: edgeX(frame, size, 'end'), y: frame.padding } });
  }
  return parts;
}

/**
 * The details block, anchored to the bottom of the band (like the reference) and shrunk when the configured font
 * would not fit the space: the band's height minus padding (and minus the logo area in the centred layout).
 */
/** Average glyph width of the PDF font (Roboto) relative to the font size, for estimating wrapped lines. */
const AVERAGE_GLYPH_WIDTH = 0.52;

/** Estimated number of printed lines once long lines wrap at the given width. */
function printedLines(lines: readonly Content[], fontSize: number, width: number): number {
  const perLine = Math.max(1, Math.floor(width / (fontSize * AVERAGE_GLYPH_WIDTH)));
  return lines.reduce<number>((total, line) => {
    const text = typeof line === 'string' ? line : String((line as { text?: unknown }).text ?? '');
    return total + Math.max(1, Math.ceil(text.length / perLine));
  }, 0);
}

function detailsWidth(frame: Frame, centered: boolean): number {
  const { left, right } = frame.settings.page.marginsMm;
  return centered ? frame.pageWidth - mm(left + right) : Math.min(mm(frame.settings.header.detailsWidthMm), frame.pageWidth / 2);
}

/** Text alignment of the details: left beside a left logo (the reference), mirrored for a right logo, centred otherwise. */
function detailsAlignment(layout: PdfSettings['header']['layout']): 'left' | 'right' | 'center' {
  if (layout === 'centered') return 'center';
  return layout === 'logo-right' ? 'right' : 'left';
}

function details(frame: Frame): Content[] {
  const { header } = frame.settings;
  const centered = header.layout === 'centered';
  const tax = taxIdText(frame.settings);
  const lines = centered ? compactLines(frame.settings) : [...detailLines(frame.settings), ...(tax && !taxIdInGap(frame) ? [tax] : [])];
  if (lines.length === 0) return [];
  const top = frame.padding + (centered && frame.images.logo ? (frame.bandHeight - 2 * frame.padding) * CENTERED_LOGO_SHARE + mm(1) : 0);
  const available = frame.bandHeight - frame.padding - top;
  const width = detailsWidth(frame, centered);
  const fontSize = Math.min(header.fontSize, available / (printedLines(lines, header.fontSize, width) * LINE_HEIGHT));
  const y = Math.max(top, frame.bandHeight - frame.padding - printedLines(lines, fontSize, width) * fontSize * LINE_HEIGHT);
  const x = centered ? (frame.pageWidth - width) / 2 : edgeX(frame, width, 'end');
  return [{ columns: [{ width, stack: lines, alignment: detailsAlignment(header.layout) }], absolutePosition: { x, y }, fontSize, color: header.textColor, lineHeight: LINE_HEIGHT }];
}

/** Horizontal gap between the logo and the details column (logo-left / logo-right layouts). */
function gapBetweenLogoAndDetails(frame: Frame): { readonly x: number; readonly width: number } {
  const { left, right } = frame.settings.page.marginsMm;
  const logo = mm(frame.settings.header.logoWidthMm);
  const detailsWidthPt = detailsWidth(frame, false);
  const start = frame.settings.header.layout === 'logo-right' ? mm(left) + detailsWidthPt : mm(left) + logo;
  const end = frame.settings.header.layout === 'logo-right' ? frame.pageWidth - mm(right) - logo : frame.pageWidth - mm(right) - detailsWidthPt;
  return { x: start, width: Math.max(0, end - start) };
}

/** The tax id goes in the gap between logo and details when it fits there (the reference), otherwise into the details. */
function taxIdInGap(frame: Frame): boolean {
  const tax = taxIdText(frame.settings);
  if (!tax || frame.settings.header.layout === 'centered') return false;
  return gapBetweenLogoAndDetails(frame).width >= tax.length * frame.settings.header.fontSize * AVERAGE_GLYPH_WIDTH + mm(6);
}

/** The tax id centred in the gap near the bottom of the band. */
function taxIdLine(frame: Frame): Content[] {
  const tax = taxIdText(frame.settings);
  if (!tax || !taxIdInGap(frame)) return [];
  const { fontSize, textColor } = frame.settings.header;
  const gap = gapBetweenLogoAndDetails(frame);
  return [{ columns: [{ width: gap.width, text: tax, alignment: 'center' }], absolutePosition: { x: gap.x, y: frame.bandHeight - frame.padding - fontSize }, fontSize, color: textColor }];
}

/** The full-width header band of the first page (drawn as page background, so it can reach the paper edges). */
export function firstPageHeader(settings: PdfSettings, images: PdfHeaderImages, pageWidth: number): Content[] {
  const bandHeight = mm(settings.header.heightMm);
  const frame: Frame = { settings, images, pageWidth, bandHeight, padding: Math.min(mm(7), bandHeight * 0.15) };
  return [...band(frame), ...marks(frame), ...details(frame), ...taxIdLine(frame)];
}

/** Space the first page's content leaves above itself so it starts below the header band. */
export function firstPageSpacer(settings: PdfSettings): Content | null {
  if (!settings.header.visible) return null;
  const height = mm(settings.header.heightMm + GAP_BELOW_HEADER_MM - settings.page.marginsMm.top);
  return height > 0 ? { text: '', margin: [0, height, 0, 0] } : null;
}
