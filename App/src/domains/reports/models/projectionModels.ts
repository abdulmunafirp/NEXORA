/** Permission keys of the Reporting service (Phase3_Overview.md §4.5). */
export const ReportsPermissions = {
  projectionView: 'reports.projection.view',
  projectionRebuild: 'reports.projection.rebuild',
} as const;

/** Load state of a company in the reporting store (ReportingProjections.md §1.1). */
export type CompanyStatus = 'NotLoaded' | 'Loading' | 'Live' | 'Rebuilding' | 'Faulted';

export interface Freshness {
  /** Posting time of the newest GL row applied in Reporting. */
  readonly dataAsOf: string | null;
  /** GL rows the Accounting Engine had at the last check that Reporting has not applied yet. */
  readonly pendingPostings: number;
  readonly lagSeconds: number;
  /** Lag above the reports.freshness.warn-seconds setting. */
  readonly stale: boolean;
  /** Last successful check of the Accounting Engine (frozen while the Engine is unavailable). */
  readonly engineCheckedAt: string | null;
}

export interface RebuildRun {
  readonly id: string;
  /** Ledger runs (InitialLoad, Manual, Upgrade) and the C12a operational runs (OperationalLoad, OperationalRebuild). */
  readonly kind: 'InitialLoad' | 'Manual' | 'Upgrade' | 'OperationalLoad' | 'OperationalRebuild';
  readonly status: 'Running' | 'Completed' | 'Failed';
  readonly reason: string | null;
  readonly requestedByName: string | null;
  readonly requestedAt: string;
  readonly completedAt: string | null;
  readonly entriesLoaded: number;
  readonly openItemsLoaded: number;
  readonly liveRowsMerged: number;
  readonly matched: boolean | null;
  readonly message: string | null;
}

export interface ReconciliationRun {
  readonly id: string;
  readonly trigger: 'Scheduled' | 'Manual';
  readonly status: 'Running' | 'Matched' | 'Drift' | 'Failed';
  readonly requestedByName: string | null;
  readonly startedAt: string;
  readonly completedAt: string | null;
  readonly keysCompared: number;
  readonly differences: number;
  readonly engineEntryCount: number;
  readonly reportingEntryCount: number;
  readonly message: string | null;
}

export interface ReconciliationDifference {
  readonly seq: number;
  /** `Reference`: a chart, calendar or party row that differs from its owning service (re-read requested automatically). */
  readonly kind: 'Balance' | 'EntryCount' | 'OpenItem' | 'Reference' | 'Allocation';
  readonly account: string | null;
  readonly branch: string | null;
  readonly period: string | null;
  readonly party: string | null;
  readonly reportingDebit: number;
  readonly reportingCredit: number;
  readonly engineDebit: number;
  readonly engineCredit: number;
  readonly detail: string | null;
}

export interface ProjectionStatus {
  readonly organizationId: string;
  readonly organizationCode: string;
  readonly organizationName: string;
  readonly status: CompanyStatus;
  readonly loadStartedAt: string | null;
  readonly loadedAt: string | null;
  readonly lastEventAt: string | null;
  readonly reconciliationStatus: 'NotRun' | 'Matched' | 'Drift';
  readonly lastReconciledAt: string | null;
  readonly faultMessage: string | null;
  readonly nextAttemptAt: string | null;
  readonly pendingSyncs: readonly string[];
  readonly counts: { readonly groups: number; readonly accounts: number; readonly years: number; readonly periods: number; readonly parties: number };
  readonly freshness: Freshness;
  readonly ledgerLines: number;
  readonly lastRebuild: RebuildRun | null;
  readonly lastReconciliation: ReconciliationRun | null;
  /** A load or run is in progress: the screen refreshes every few seconds. */
  readonly running: boolean;
  /** Operational data (projected Sales / Purchasing documents and orders; OperationalReports.md §1.3). */
  readonly operational: OperationalDataStatus;
}

/** Load state of the operational data: loaded lazily on the first operational report, kept by the owners' events. */
export interface OperationalDataStatus {
  readonly status: CompanyStatus;
  readonly loadedAt: string | null;
  readonly lastEventAt: string | null;
  /** Record kinds waiting to be read again after a reconciliation difference. */
  readonly pendingResyncs: readonly string[];
  readonly lastRun: RebuildRun | null;
  readonly running: boolean;
}

export interface RunRequested {
  readonly runId: string;
}

/** Rebuild reason length (server rule). */
export const RebuildReasonLimits = { min: 10, max: 500 } as const;

/** Refresh interval while a load or run is in progress (C2 plan §6.2). */
export const RUNNING_REFRESH_MS = 5000;
