import type { Content, TableCell } from 'pdfmake/interfaces';
import { code128Svg } from '@/shared/barcode/code128';
import { downloadFile } from '@/shared/components/data-table';
import { createPdf } from '@/shared/pdf/pdfDocument';
import { formatWeight, type StockLabel } from '../../models/stockModels';

/** Labels per row of the sheet; page size, margins and header come from `exports.inventory.tag-labels` in pdf-settings.json. */
const LABELS_PER_ROW = 3;

/** One label: Code 128 of the tag no., the tag, category and karat, gross / net weight and the HUID (no cost, P4-Q21). */
function labelCell(label: StockLabel): TableCell {
  return {
    stack: [
      { svg: code128Svg(label.tagNo), width: 150, height: 34 },
      { text: label.tagNo, bold: true, fontSize: 10 },
      { text: `${label.categoryCode} ${label.purityCode}${label.designCode ? ` · ${label.designCode}` : ''}`, fontSize: 8 },
      { text: `G ${formatWeight(label.grossWeight)}  N ${formatWeight(label.netWeight)}`, fontSize: 8 },
      { text: label.huid ? `HUID ${label.huid}` : 'HUID —', fontSize: 8 },
    ],
    margin: [4, 4, 4, 4],
    unbreakable: true,
  };
}

function sheet(labels: readonly StockLabel[]): Content {
  const rows: TableCell[][] = [];
  for (let i = 0; i < labels.length; i += LABELS_PER_ROW) {
    const row = labels.slice(i, i + LABELS_PER_ROW).map(labelCell);
    while (row.length < LABELS_PER_ROW) row.push({ text: '' });
    rows.push(row);
  }
  return { table: { widths: Array<string>(LABELS_PER_ROW).fill('*'), body: rows, dontBreakRows: true } };
}

/** Builds and downloads the tag-label PDF of the pieces, in the order given. */
export async function printTagLabels(labels: readonly StockLabel[]): Promise<readonly StockLabel[]> {
  const blob = await createPdf({ exportKey: 'inventory.tag-labels', title: 'Tag labels', content: [sheet(labels)], generatedAt: new Date() });
  downloadFile(blob, labels.length === 1 ? `tag-${labels[0]!.tagNo}.pdf` : 'tag-labels.pdf');
  return labels;
}
