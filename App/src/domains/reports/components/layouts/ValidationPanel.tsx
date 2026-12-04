import { Alert } from 'antd';
import type { LayoutIssue, LayoutValidation } from '../../models/layoutModels';

function IssueList({ issues }: { readonly issues: readonly LayoutIssue[] }) {
  return <ul className="m-0 pl-4">{issues.map((i) => <li key={`${i.code}-${i.lineCode ?? ''}-${i.message}`}>{i.message}</li>)}</ul>;
}

/** Validation result of a layout: errors (red, refuse a save) and warnings (amber, e.g. unclassified accounts). */
export function ValidationPanel({ validation }: { readonly validation: LayoutValidation }) {
  if (validation.valid && validation.warnings.length === 0) return <Alert type="success" showIcon message="The layout is valid." />;
  return (
    <div className="flex flex-col gap-2">
      {validation.errors.length > 0 && <Alert type="error" showIcon message={`${validation.errors.length} errors`} description={<IssueList issues={validation.errors} />} />}
      {validation.warnings.length > 0 && <Alert type="warning" showIcon message={`${validation.warnings.length} warnings`} description={<IssueList issues={validation.warnings} />} />}
    </div>
  );
}
