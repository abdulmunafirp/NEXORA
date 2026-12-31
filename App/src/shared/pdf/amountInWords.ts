const ONES = ['', 'One', 'Two', 'Three', 'Four', 'Five', 'Six', 'Seven', 'Eight', 'Nine', 'Ten', 'Eleven', 'Twelve', 'Thirteen', 'Fourteen', 'Fifteen',
  'Sixteen', 'Seventeen', 'Eighteen', 'Nineteen'];
const TENS = ['', '', 'Twenty', 'Thirty', 'Forty', 'Fifty', 'Sixty', 'Seventy', 'Eighty', 'Ninety'];

/** 0–99 in words. */
function twoDigits(n: number): string {
  if (n < 20) return ONES[n] ?? '';
  const unit = n % 10;
  return `${TENS[Math.floor(n / 10)] ?? ''}${unit ? ` ${ONES[unit] ?? ''}` : ''}`;
}

/** 0–999 in words. */
function threeDigits(n: number): string {
  const hundreds = Math.floor(n / 100);
  const rest = n % 100;
  return [hundreds ? `${ONES[hundreds] ?? ''} Hundred` : '', rest ? twoDigits(rest) : ''].filter(Boolean).join(' ');
}

/** A whole number in words with Indian grouping: crore, lakh, thousand (12,34,56,789 → Twelve Crore Thirty Four Lakh …). */
export function numberInWords(value: number): string {
  let n = Math.floor(Math.abs(value));
  if (n === 0) return 'Zero';
  const parts: string[] = [];
  const crore = Math.floor(n / 10_000_000);
  n %= 10_000_000;
  if (crore) parts.push(`${numberInWords(crore)} Crore`);
  const groups: readonly [number, string][] = [[100_000, 'Lakh'], [1_000, 'Thousand']];
  for (const [size, name] of groups) {
    const count = Math.floor(n / size);
    n %= size;
    if (count) parts.push(`${twoDigits(count)} ${name}`);
  }
  if (n) parts.push(threeDigits(n));
  return parts.join(' ');
}

/** Rupees and paise in words for invoices: "Rupees One Lakh Eighty Three Thousand Six Hundred Sixty Five and Paise Fifty Only". */
export function amountInWords(amount: number): string {
  const paise = Math.round(Math.abs(amount) * 100) % 100;
  const rupees = Math.floor(Math.round(Math.abs(amount) * 100) / 100);
  return `Rupees ${numberInWords(rupees)}${paise ? ` and Paise ${twoDigits(paise)}` : ''} Only`;
}
