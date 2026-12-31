import { formatAmount } from '@/domains/accounts/models/amountFormat';

interface TaxHeads {
  readonly cgst: number;
  readonly sgst: number;
  readonly utgst: number;
  readonly igst: number;
  readonly cess: number;
}

/** The tax heads of a row that are not zero ("CGST 2,674.73 · SGST 2,674.73"). */
export function taxSplit(r: TaxHeads): string {
  const heads: [string, number][] = [['CGST', r.cgst], ['SGST', r.sgst], ['UTGST', r.utgst], ['IGST', r.igst], ['Cess', r.cess]];
  return heads.filter(([, v]) => v !== 0).map(([n, v]) => `${n} ${formatAmount(v)}`).join(' · ');
}
