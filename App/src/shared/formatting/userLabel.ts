/** Display text of a user name resolved by the server ("—" when the record has no user). User ids are never shown. */
export function userLabel(name: string | null | undefined): string {
  if (!name) return '—';
  return name.trim() || '—';
}
