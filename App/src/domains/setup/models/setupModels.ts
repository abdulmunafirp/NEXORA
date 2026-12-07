/**
 * First-time setup (TemporarySetupAccount.md): the temporary setup account creates the root enterprise and its first
 * company, then signs in again as a System Administrator of that company.
 */

/** GET /api/v1/setup/status. */
export interface SetupStatus {
  /** The setup account exists, is active and has no organisation yet. */
  readonly open: boolean;
  /** The caller is that setup account. */
  readonly callerIsSetupAccount: boolean;
  /** Setup was completed (the setup account was retired). */
  readonly completed: boolean;
}

/** One unit of the setup request (enterprise or company). */
export interface SetupUnitInput {
  readonly code: string;
  readonly name: string;
  readonly legalName: string | null;
  readonly registrationNumber: string | null;
  readonly baseCurrencyCode: string | null;
}

/** POST /api/v1/setup/organization. */
export interface SetupOrganizationRequest {
  readonly enterprise: SetupUnitInput;
  readonly company: SetupUnitInput;
}

export interface SetupOrganizationResult {
  readonly enterpriseId: string;
  readonly companyId: string;
  readonly setupAccountId: string;
}

/** Values of the setup form. */
export interface SetupFormValues {
  readonly enterpriseCode: string;
  readonly enterpriseName: string;
  readonly enterpriseLegalName?: string;
  readonly companyCode: string;
  readonly companyName: string;
  readonly companyLegalName?: string;
  readonly companyRegistrationNumber?: string;
  readonly baseCurrencyCode: string;
}

/** ISO 4217 style: three letters (sent upper-case). */
export const CURRENCY_CODE_PATTERN = /^[A-Za-z]{3}$/;

function optional(value: string | undefined): string | null {
  const trimmed = value?.trim();
  return trimmed ? trimmed : null;
}

/** Maps the form to the API request (trimmed; empty optional fields as null). */
export function toSetupRequest(values: SetupFormValues): SetupOrganizationRequest {
  return {
    enterprise: { code: values.enterpriseCode.trim(), name: values.enterpriseName.trim(), legalName: optional(values.enterpriseLegalName), registrationNumber: null, baseCurrencyCode: null },
    company: {
      code: values.companyCode.trim(),
      name: values.companyName.trim(),
      legalName: optional(values.companyLegalName),
      registrationNumber: optional(values.companyRegistrationNumber),
      baseCurrencyCode: values.baseCurrencyCode.trim().toUpperCase(),
    },
  };
}
