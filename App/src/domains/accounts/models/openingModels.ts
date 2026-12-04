import type { Journal, JournalLineRequest } from './journalModels';

/** The flagged Opening balance difference account and its balance (OpeningBalances.md §1.1). */
export interface OpeningDifferenceAccount {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly balance: number;
}

/** The company's opening journal (null before the first save), its fixed date and the difference account. */
export interface OpeningBalances {
  /** First day of the first financial year; null when the company has no year yet. */
  readonly date: string | null;
  readonly yearCode: string | null;
  readonly periodStatus: string | null;
  readonly journal: Journal | null;
  readonly differenceAccount: OpeningDifferenceAccount | null;
}

/** Body of save: the Engine sets the date; the generated difference line is never sent. */
export interface OpeningRequest {
  readonly organizationUnitId: string | null;
  readonly narration: string;
  readonly lines: readonly JournalLineRequest[];
  readonly rowVersion: number | null;
}

export const OpeningLimits = { maxLines: 2000 } as const;
