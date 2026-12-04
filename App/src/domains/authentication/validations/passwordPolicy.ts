/**
 * Client-side copy of the password policy (IdentityAndAuthentication.md §1.2, Q2) for immediate feedback. The Identity
 * Service enforces the policy and the history rule; its PASSWORD_POLICY answer is shown as well.
 */
export const PASSWORD_MIN_LENGTH = 12;
export const PASSWORD_MAX_LENGTH = 128;

interface PasswordRule {
  readonly message: string;
  readonly broken: (password: string, username: string) => boolean;
}

const RULES: readonly PasswordRule[] = [
  { message: `At least ${PASSWORD_MIN_LENGTH} characters`, broken: (p) => p.length < PASSWORD_MIN_LENGTH },
  { message: `At most ${PASSWORD_MAX_LENGTH} characters`, broken: (p) => p.length > PASSWORD_MAX_LENGTH },
  { message: 'An upper-case letter', broken: (p) => !/\p{Lu}/u.test(p) },
  { message: 'A lower-case letter', broken: (p) => !/\p{Ll}/u.test(p) },
  { message: 'A digit', broken: (p) => !/\d/.test(p) },
  { message: 'A special character', broken: (p) => !/[^\p{L}\p{N}\s]/u.test(p) },
  { message: 'Must not contain the username', broken: (p, u) => u.trim().length > 0 && p.toLowerCase().includes(u.trim().toLowerCase()) },
];

/** The rules a password breaks (empty when it complies). */
export function passwordPolicyViolations(password: string, username: string): readonly string[] {
  if (!password) {
    return [];
  }
  return RULES.filter((rule) => rule.broken(password, username)).map((rule) => rule.message);
}

/** Human-readable summary of the policy for help texts. */
export const PASSWORD_POLICY_HINT =
  `${PASSWORD_MIN_LENGTH}–${PASSWORD_MAX_LENGTH} characters with upper- and lower-case letters, a digit and a special character; not the username and not one of your last 5 passwords.`;
